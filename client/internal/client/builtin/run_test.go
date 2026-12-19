package builtin

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"reflect"
	"strings"
	"testing"

	"revit-cli/internal/client"
	"revit-cli/internal/client/auth"
	"revit-cli/internal/client/runjournal"
)

type runServer struct {
	bridgeID string
	tasks    map[string]string
	requests map[string]string
	hits     []string
}

func (s *runServer) start(t *testing.T) *httptest.Server {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		s.hits = append(s.hits, r.URL.RequestURI())
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.URL.Path == "/api/health":
			fmt.Fprintf(w, `{"status":"ok","host":{"ui_state":"running","active_task":"t2","bridge_instance_id":%q,"dialog":null}}`, s.bridgeID)
		case r.URL.Path == "/api/documents":
			_, _ = w.Write([]byte(`{"documents":[{"title":"A.rvt","path":"C:\\A.rvt","is_active":true}],"active_path":"C:\\A.rvt"}`))
		case strings.HasPrefix(r.URL.Path, "/api/task/"):
			s.serve(w, s.tasks[r.URL.Path[len("/api/task/"):]])
		case r.URL.Path == "/api/task":
			s.serve(w, s.requests[r.URL.Query().Get("request_id")])
		default:
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(srv.Close)
	return srv
}

func (s *runServer) serve(w http.ResponseWriter, body string) {
	if body == "" {
		w.WriteHeader(http.StatusNotFound)
		_, _ = w.Write([]byte(`{"error":"Task not found."}`))
		return
	}
	_, _ = w.Write([]byte(body))
}

func writeRun(t *testing.T, steps []runjournal.Step) {
	t.Helper()
	for _, s := range steps {
		if _, err := runjournal.Append(s); err != nil {
			t.Fatal(err)
		}
	}
}

type resumeOutput struct {
	ExitCode        int  `json:"exit_code"`
	BridgeRestarted bool `json:"bridge_restarted"`
	Steps           []struct {
		Step        int    `json:"step"`
		Status      string `json:"status"`
		Disposition string `json:"disposition"`
		Resend      string `json:"resend_request_id"`
	} `json:"steps"`
	NextStep *struct {
		Step        int    `json:"step"`
		Command     string `json:"command"`
		Disposition string `json:"disposition"`
	} `json:"next_step"`
	NextAction struct {
		Do  string `json:"do"`
		Run string `json:"run"`
	} `json:"next_action"`
}

func TestRunHandler_JournalResumeAndContinue(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	writeRun(t, []runjournal.Step{
		{RunID: "demo", Command: "get_elements", RequestID: "r1", TaskID: "t1", Status: "completed", ExitCode: 0},
		{RunID: "demo", Command: "create_wall", Parameters: json.RawMessage(`{"start_x":0}`), RequestID: "r2", TaskID: "t2", Status: "running", ExitCode: 3, Write: true, DocumentTitle: "A.rvt", BridgeInstanceID: "inst-1"},
	})
	s := &runServer{bridgeID: "inst-1", tasks: map[string]string{
		"t1": `{"task_id":"t1","status":"completed","outcome":"applied"}`,
		"t2": `{"task_id":"t2","status":"running","progress":40}`,
	}}
	srv := s.start(t)
	h := RunHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, stdout, stderr := runCommand(t, h, []string{"journal", "demo"})
	if code != 0 || stderr != "" {
		t.Fatalf("journal: exit code = %d, stderr = %q", code, stderr)
	}
	var steps []runjournal.Step
	if err := json.Unmarshal([]byte(stdout), &steps); err != nil || len(steps) != 2 || steps[1].Command != "create_wall" {
		t.Fatalf("journal stdout = %s", stdout)
	}

	code, stdout, stderr = runCommand(t, h, []string{"resume", "demo"})
	if code != 3 {
		t.Fatalf("resume: exit code = %d, stderr = %q", code, stderr)
	}
	var out resumeOutput
	if err := json.Unmarshal([]byte(stdout), &out); err != nil {
		t.Fatalf("resume stdout = %s", stdout)
	}
	if out.ExitCode != 3 || out.BridgeRestarted {
		t.Fatalf("resume = %+v", out)
	}
	if out.Steps[0].Disposition != "done" || out.Steps[1].Disposition != "open" {
		t.Fatalf("dispositions = %+v", out.Steps)
	}
	if out.NextStep == nil || out.NextStep.Step != 2 || out.NextAction.Do != "wait_for_task" {
		t.Fatalf("next = %+v / %+v", out.NextStep, out.NextAction)
	}
	for _, hit := range s.hits {
		if hit != "/api/health" && hit != "/api/task/t1" && hit != "/api/task/t2" {
			t.Fatalf("resume is read-only and asks only for the host and the open tasks; got %v", s.hits)
		}
	}

	nothingSent := func(context.Context, string, interface{}, ...map[string]interface{}) int {
		t.Fatal("continue with an open step must not send anything")
		return 0
	}
	code, _, _ = runCommandWith(t, h, []string{"continue", "demo"}, nothingSent)
	if code != 3 {
		t.Fatalf("continue with an open step: exit code = %d; want 3", code)
	}

	s.bridgeID = "inst-2"
	code, stdout, _ = runCommand(t, h, []string{"resume", "demo"})
	out = resumeOutput{}
	_ = json.Unmarshal([]byte(stdout), &out)
	if code != 4 || !out.BridgeRestarted || out.Steps[1].Disposition != "lost" || out.NextAction.Do != "read_back" {
		t.Fatalf("resume after a restart = %d %+v, want the write lost and read back", code, out)
	}
}

func TestRunHandler_ContinueResendsWithANewRequestID(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	writeRun(t, []runjournal.Step{
		{RunID: "demo", Command: "create_wall", Parameters: json.RawMessage(`{"start_x":0,"end_x":5000}`), RequestID: "r1", Status: "running", ExitCode: 2, Write: true, DocumentTitle: "A.rvt", BridgeInstanceID: "inst-1"},
	})
	s := &runServer{bridgeID: "inst-1"}
	srv := s.start(t)
	h := RunHandler{BaseURL: srv.URL, Client: srv.Client()}

	var gotRequestID, gotRunID, gotDoc, gotCmd string
	var gotResendOf int
	fakeSend := func(ctx context.Context, cmd string, params interface{}, extra ...map[string]interface{}) int {
		gotCmd = cmd
		gotRequestID, _ = ctx.Value(client.RequestIDKey{}).(string)
		gotRunID, _ = ctx.Value(client.RunIDKey{}).(string)
		gotResendOf, _ = ctx.Value(client.ResendOfKey{}).(int)
		for _, e := range extra {
			if v, ok := e["expected_document"].(string); ok {
				gotDoc = v
			}
		}
		if p, ok := params.(map[string]interface{}); !ok || p["end_x"] != float64(5000) {
			t.Errorf("resent parameters = %v", params)
		}
		_, err := runjournal.Append(runjournal.Step{
			RunID: gotRunID, Command: cmd, RequestID: gotRequestID, TaskID: "t9",
			Status: "completed", Outcome: "applied", ExitCode: 0, ResendOf: gotResendOf,
		})
		if err != nil {
			t.Fatal(err)
		}
		return 0
	}

	code, stdout, stderr := runCommandWith(t, h, []string{"continue", "demo"}, fakeSend)

	if code != 0 {
		t.Fatalf("continue: exit code = %d, stderr = %q, stdout = %s", code, stderr, stdout)
	}
	if gotCmd != "create_wall" || gotRunID != "demo" || gotResendOf != 1 || gotDoc != "A.rvt" {
		t.Fatalf("resent %q run %q of step %d against %q", gotCmd, gotRunID, gotResendOf, gotDoc)
	}
	if gotRequestID == "" || gotRequestID == "r1" || len(gotRequestID) != 8 {
		t.Fatalf("request id of the resend = %q, want a fresh one", gotRequestID)
	}
	steps, _ := runjournal.Read("demo")
	if len(steps) != 2 || steps[1].ResendOf != 1 {
		t.Fatalf("journal after the resend = %+v, want the new line to name step 1", steps)
	}
}

func TestRunHandler_ResendKeepsTheRecordedUnitsAndRequestFields(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	writeRun(t, []runjournal.Step{
		{RunID: "demo", Command: "create_wall", Parameters: json.RawMessage(`{"start_x":0,"end_x":10}`), RequestID: "r1", Write: true, DocumentTitle: "A.rvt", BridgeInstanceID: "inst-1",
			Units: map[string]interface{}{"length": "ft"}, Extra: map[string]interface{}{"dry_run": true}},
		{RunID: "demo", Command: "get_elements", Parameters: json.RawMessage(`{"category":"OST_Walls"}`), RequestID: "r2"},
	})
	srv := (&runServer{bridgeID: "inst-1"}).start(t)
	h := RunHandler{BaseURL: srv.URL, Client: srv.Client()}

	type resent struct {
		units    client.UnitsOverride
		hasUnits bool
		sent     map[string]interface{}
		of       int
	}
	var resents []resent
	fakeSend := func(ctx context.Context, cmd string, params interface{}, extra ...map[string]interface{}) int {
		requestID, _ := ctx.Value(client.RequestIDKey{}).(string)
		r := resent{sent: map[string]interface{}{}}
		r.units, r.hasUnits = ctx.Value(client.UnitsKey{}).(client.UnitsOverride)
		r.of, _ = ctx.Value(client.ResendOfKey{}).(int)
		for _, e := range extra {
			for k, v := range e {
				r.sent[k] = v
			}
		}
		resents = append(resents, r)
		_, err := runjournal.Append(runjournal.Step{
			RunID: "demo", Command: cmd, RequestID: requestID, TaskID: "t9" + requestID,
			Status: "completed", Outcome: "applied", ResendOf: r.of,
		})
		if err != nil {
			t.Fatal(err)
		}
		return 0
	}

	code, _, stderr := runCommandWith(t, h, []string{"continue", "demo"}, fakeSend)
	if code != 0 {
		t.Fatalf("continue: exit code = %d, stderr = %q", code, stderr)
	}
	if len(resents) != 2 {
		t.Fatalf("resent %d steps, want 2", len(resents))
	}
	write, read := resents[0], resents[1]
	if !write.hasUnits || !reflect.DeepEqual(write.units.Spec, map[string]interface{}{"length": "ft"}) {
		t.Fatalf("units of the resent write = %+v, want the recorded length=ft", write.units)
	}
	if write.sent["dry_run"] != true || write.sent["expected_document"] != "A.rvt" {
		t.Fatalf("request fields of the resent write = %v", write.sent)
	}
	if !read.hasUnits || read.units.Spec != nil {
		t.Fatalf("a step recorded without units must be resent without any, got %+v", read.units)
	}
	if len(read.sent) != 0 {
		t.Fatalf("request fields of the resent read = %v, want none", read.sent)
	}
	if write.of != 1 || read.of != 2 {
		t.Fatalf("the resends replace steps %d and %d", write.of, read.of)
	}
}

func TestRunHandler_ResumeAsksAKilledStepByItsRequestID(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	writeRun(t, []runjournal.Step{
		{RunID: "demo", Command: "get_elements", RequestID: "r1", TaskID: "t1", Status: "completed", ExitCode: 0},
		{RunID: "demo", Command: "execute_raw", RequestID: "r2", Write: true, DocumentTitle: "A.rvt", BridgeInstanceID: "inst-1"},
	})
	s := &runServer{bridgeID: "inst-1", requests: map[string]string{
		"r2": `{"task_id":"t2","command":"execute_raw","status":"waiting_for_user","progress":0}`,
	}}
	srv := s.start(t)
	h := RunHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, stdout, stderr := runCommand(t, h, []string{"resume", "demo"})
	if code != 5 || stderr != "" {
		t.Fatalf("resume: exit code = %d, stderr = %q", code, stderr)
	}
	var out resumeOutput
	if err := json.Unmarshal([]byte(stdout), &out); err != nil {
		t.Fatalf("resume stdout = %s", stdout)
	}
	if len(out.Steps) != 2 || out.Steps[0].Disposition != "done" || out.Steps[1].Disposition != "open" {
		t.Fatalf("a killed step is open, by its request id: %+v", out.Steps)
	}
	if out.NextStep == nil || out.NextStep.Step != 2 || out.NextStep.Command != "execute_raw" || out.NextAction.Do != "wait_for_human" {
		t.Fatalf("next = %+v / %+v", out.NextStep, out.NextAction)
	}
	if len(s.hits) != 2 || s.hits[0] != "/api/health" || s.hits[1] != "/api/task?request_id=r2" {
		t.Fatalf("resume asked %v, want the host and the request id of the killed step", s.hits)
	}
}

func TestRunHandler_ResumeReadsTheLateOutcome(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	writeRun(t, []runjournal.Step{
		{RunID: "demo", Command: "execute_raw", RequestID: "r1", TaskID: "t1", Status: "timeout", Outcome: "unknown", ExitCode: 3, Write: true, DocumentTitle: "A.rvt", BridgeInstanceID: "inst-1"},
	})
	s := &runServer{bridgeID: "inst-1", tasks: map[string]string{
		"t1": `{"task_id":"t1","status":"timeout","outcome":"unknown","result":{"status":"error","message":"Revit API execution timed out."},"late_outcome":{"status":"completed","outcome":"applied","result":{"status":"success","receipt":{"created":[{"id":311}],"deleted":[],"modified":[]}}}}`,
	}}
	srv := s.start(t)
	h := RunHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, stdout, stderr := runCommand(t, h, []string{"resume", "demo"})
	if code != 0 || stderr != "" {
		t.Fatalf("resume: exit code = %d, stderr = %q", code, stderr)
	}
	var out resumeOutput
	if err := json.Unmarshal([]byte(stdout), &out); err != nil {
		t.Fatalf("resume stdout = %s", stdout)
	}
	if len(out.Steps) != 1 || out.Steps[0].Disposition != "done" || out.Steps[0].Status != "timeout" || out.NextStep != nil {
		t.Fatalf("a step the bridge finished after its deadline is done and keeps the facts the client saw: %+v", out)
	}
}

func TestRunHandler_ResumeExitsTwoWhenTheBridgeCannotBeAsked(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	writeRun(t, []runjournal.Step{
		{RunID: "demo", Command: "get_elements", RequestID: "r1"},
	})

	closed := httptest.NewServer(http.NotFoundHandler())
	closed.Close()
	h := RunHandler{BaseURL: closed.URL, Client: closed.Client()}
	code, _, stderr := runCommand(t, h, []string{"resume", "demo"})
	if code != 2 || !strings.Contains(stderr, "cannot read the host") {
		t.Fatalf("resume against a closed bridge: exit code = %d, stderr = %q; want 2", code, stderr)
	}
	if code, _, _ = runCommand(t, h, []string{"continue", "demo"}); code != 2 {
		t.Fatalf("continue against a closed bridge: exit code = %d; want 2", code)
	}

	failing := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/api/health" {
			_, _ = w.Write([]byte(`{"host":{"ui_state":"running","bridge_instance_id":"inst-1"}}`))
			return
		}
		http.Error(w, "boom", http.StatusBadGateway)
	}))
	defer failing.Close()
	h = RunHandler{BaseURL: failing.URL, Client: failing.Client()}
	code, _, stderr = runCommand(t, h, []string{"resume", "demo"})
	if code != 2 || !strings.Contains(stderr, "/api/task?request_id=r1") {
		t.Fatalf("resume when the task lookup fails: exit code = %d, stderr = %q; want 2", code, stderr)
	}
}

func TestRunHandler_RejectsBadInput(t *testing.T) {
	h := RunHandler{BaseURL: "http://127.0.0.1:1", Client: &http.Client{}}
	cases := []struct {
		name string
		args []string
		want string
	}{
		{"no sub", []string{"demo"}, "sub-command required"},
		{"no id", []string{"resume"}, "run id"},
		{"bad id", []string{"resume", "../x"}, "run id"},
		{"unknown sub", []string{"start", "demo"}, "sub-command required"},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			code, stdout, stderr := runCommand(t, h, tc.args)
			if code != 1 || stdout != "" || !strings.Contains(stderr, tc.want) {
				t.Fatalf("exit code = %d, stdout = %q, stderr = %q", code, stdout, stderr)
			}
		})
	}

	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	code, _, stderr := runCommand(t, h, []string{"resume", "nothing"})
	if code != 1 || !strings.Contains(stderr, "no journal for run nothing") {
		t.Fatalf("exit code = %d, stderr = %q", code, stderr)
	}
}
