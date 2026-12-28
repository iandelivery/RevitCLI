package builtin

import (
	"context"
	"encoding/json"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"
	"time"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client/auth"
)

func runCommand(t *testing.T, h abstractions.CliCommand, args []string) (code int, stdout, stderr string) {
	t.Helper()
	return runCommandWith(t, h, args, noopSend)
}

func runCommandWith(t *testing.T, h abstractions.CliCommand, args []string, send abstractions.SendCommandFunc) (code int, stdout, stderr string) {
	t.Helper()
	outR, outW, err := os.Pipe()
	if err != nil {
		t.Fatal(err)
	}
	errR, errW, err := os.Pipe()
	if err != nil {
		t.Fatal(err)
	}
	origOut, origErr := os.Stdout, os.Stderr
	os.Stdout, os.Stderr = outW, errW
	outC, errC := drain(outR), drain(errR)
	code = h.Handle(context.Background(), args, send)
	outW.Close()
	errW.Close()
	os.Stdout, os.Stderr = origOut, origErr
	return code, <-outC, <-errC
}

type recordedRequest struct {
	Method string
	Path   string
	Auth   string
	Body   string
}

func readBody(t *testing.T, r *http.Request) string {
	t.Helper()
	data, err := io.ReadAll(r.Body)
	if err != nil {
		t.Fatal(err)
	}
	return string(data)
}

func recordingServer(t *testing.T, status int, body string, hit *recordedRequest) *httptest.Server {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if hit != nil {
			hit.Method = r.Method
			hit.Path = r.URL.RequestURI()
			hit.Auth = r.Header.Get("Authorization")
			hit.Body = readBody(t, r)
		}
		w.Header().Set("Content-Type", "application/json")
		w.WriteHeader(status)
		_, _ = w.Write([]byte(body))
	}))
	t.Cleanup(srv.Close)
	return srv
}

func TestTaskHandler_AnswerPostsTheButton(t *testing.T) {
	cases := []struct {
		name   string
		status int
		want   int
	}{
		{"answered", 200, 0},
		{"unknown button", 400, 1},
		{"unknown task", 404, 1},
		{"hold ended", 409, 5},
		{"rejected key", 401, 2},
		{"bridge stopping", 503, 2},
		{"refused", 418, 4},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var hit recordedRequest
			srv := recordingServer(t, tc.status, `{"task_id":"t1","answered":true,"button":"close","code":8}`, &hit)
			h := TaskHandler{BaseURL: srv.URL, Client: srv.Client()}

			code, stdout, stderr := runCommand(t, h, []string{"answer", "t1", "--button", "close"})

			if code != tc.want {
				t.Fatalf("exit code = %d, want %d", code, tc.want)
			}
			if hit.Method != "POST" || hit.Path != "/api/task/t1/answer" {
				t.Fatalf("request = %s %s", hit.Method, hit.Path)
			}
			if hit.Body != `{"button":"close"}` {
				t.Fatalf("body = %s", hit.Body)
			}
			if stderr != "" {
				t.Fatalf("stderr = %q, want empty", stderr)
			}
			var got map[string]interface{}
			if err := json.Unmarshal([]byte(stdout), &got); err != nil || got["answered"] != true {
				t.Fatalf("stdout = %q, want the task payload", stdout)
			}
		})
	}
}

func TestTaskHandler_AnswerRejectsBadArgsBeforeAnyRequest(t *testing.T) {
	cases := [][]string{
		{"answer"},
		{"answer", "t1"},
		{"answer", "--button", "close"},
		{"answer", "t1", "--button"},
	}
	for _, args := range cases {
		h := TaskHandler{BaseURL: "http://127.0.0.1:1", Client: &http.Client{}}
		code, stdout, stderr := runCommand(t, h, args)
		if code != 1 {
			t.Fatalf("%v: exit code = %d, want 1", args, code)
		}
		if stdout != "" || !strings.Contains(stderr, "task answer needs") {
			t.Fatalf("%v: stdout = %q, stderr = %q", args, stdout, stderr)
		}
	}
}

func TestTaskHandler_AnswerReportsAnUnreachableBridge(t *testing.T) {
	srv := httptest.NewServer(http.NotFoundHandler())
	srv.Close()
	h := TaskHandler{BaseURL: srv.URL, Client: srv.Client()}
	code, _, stderr := runCommand(t, h, []string{"answer", "t1", "--button", "close"})
	if code != 2 || !strings.Contains(stderr, "Cannot answer task") {
		t.Fatalf("exit code = %d, stderr = %q; want 2 and the failed fetch", code, stderr)
	}
}

func TestDecideHandler_SendsTheBodyAndMapsTheStatus(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	cases := []struct {
		name   string
		status int
		want   int
	}{
		{"decided", 200, 0},
		{"unknown choice", 400, 1},
		{"rejected token", 401, 2},
		{"rule without a grant", 403, 5},
		{"409 without an error code", 409, 5},
		{"unknown decision", 404, 1},
		{"stopping", 503, 2},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var hit recordedRequest
			srv := recordingServer(t, tc.status, `{"outcome":"decided","decision":{"decision_id":"d_1","choice":"allow_once"}}`, &hit)
			if err := auth.SetAPIKey(srv.URL, "api-key"); err != nil {
				t.Fatal(err)
			}
			h := DecideHandler{BaseURL: srv.URL, Client: srv.Client()}

			code, stdout, stderr := runCommand(t, h, []string{"d_1", "allow_once", "--note", "looks fine", "--grant", "once"})

			if code != tc.want {
				t.Fatalf("exit code = %d, want %d", code, tc.want)
			}
			if hit.Method != "POST" || hit.Path != "/api/decisions/d_1/decide" {
				t.Fatalf("request = %s %s", hit.Method, hit.Path)
			}
			var body map[string]interface{}
			if err := json.Unmarshal([]byte(hit.Body), &body); err != nil {
				t.Fatalf("body = %s", hit.Body)
			}
			if body["choice"] != "allow_once" || body["note"] != "looks fine" || body["grant"] != "once" || len(body) != 3 {
				t.Fatalf("body = %v, want choice, note and grant only", body)
			}
			if hit.Auth != "Bearer api-key" {
				t.Fatalf("Authorization = %q, want the API key", hit.Auth)
			}
			if stderr != "" || !strings.Contains(stdout, `"outcome": "decided"`) {
				t.Fatalf("stdout = %q, stderr = %q", stdout, stderr)
			}
		})
	}
}

func TestDecideHandler_SettledDecisionExitsUsageAndReadsTheTaskBack(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	cases := []struct {
		name     string
		status   int
		body     string
		wantExit int
		wantHint string
	}{
		{"already decided", 409, `{"outcome":"conflict","error_code":"decision_conflict","decision":{"decision_id":"d_1","task_id":"t_1","kind":"destructive","state":"decided","choice":"allow_once"}}`,
			1, "next_action: read_back | revit-cli task -ti t_1"},
		{"expired", 409, `{"outcome":"expired","error_code":"decision_expired","decision":{"decision_id":"d_1","task_id":"t_1","kind":"destructive","state":"expired"}}`,
			1, "next_action: read_back | revit-cli task -ti t_1"},
		{"cancelled", 409, `{"outcome":"cancelled","error_code":"decision_cancelled","decision":{"decision_id":"d_1","task_id":"t_1","kind":"dialog","state":"cancelled"}}`,
			1, "next_action: read_back | revit-cli task -ti t_1"},
		{"settled without a task", 409, `{"outcome":"conflict","error_code":"decision_conflict","decision":{"decision_id":"d_1","kind":"review","state":"decided","choice":"accept"}}`,
			1, "next_action: read_back"},
		{"rule without a grant", 403, `{"outcome":"destructive_needs_human","error_code":"destructive_needs_human","decision":{"decision_id":"d_1","task_id":"t_1","kind":"destructive","state":"pending"}}`,
			5, ""},
		{"burned token", 409, `{"outcome":"token_burned","error_code":"token_burned","decision":{"decision_id":"d_1","task_id":"t_1","kind":"destructive","state":"pending"}}`,
			5, ""},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			srv := recordingServer(t, tc.status, tc.body, nil)
			if err := auth.SetAPIKey(srv.URL, "api-key"); err != nil {
				t.Fatal(err)
			}
			h := DecideHandler{BaseURL: srv.URL, Client: srv.Client()}

			code, stdout, stderr := runCommand(t, h, []string{"d_1", "allow_once"})

			if code != tc.wantExit {
				t.Fatalf("exit code = %d, want %d", code, tc.wantExit)
			}
			if got := strings.TrimSuffix(stderr, "\n"); got != tc.wantHint {
				t.Fatalf("stderr = %q, want the one line %q", stderr, tc.wantHint)
			}
			if !strings.Contains(stdout, `"error_code": "`) || !strings.Contains(stdout, `"decision_id": "d_1"`) {
				t.Fatalf("stdout = %q, want the bridge's answer with its error_code and the record", stdout)
			}
		})
	}
}

func TestDecideHandler_TokenTravelsAsTheBearer(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	var hit recordedRequest
	srv := recordingServer(t, 200, `{"outcome":"decided"}`, &hit)
	if err := auth.SetAPIKey(srv.URL, "api-key"); err != nil {
		t.Fatal(err)
	}
	t.Setenv(DecisionTokenEnv, "single-use-token")
	h := DecideHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, _, stderr := runCommand(t, h, []string{"d_1", "decline", "--token"})

	if code != 0 {
		t.Fatalf("exit code = %d, stderr = %q", code, stderr)
	}
	if hit.Auth != "Bearer single-use-token" {
		t.Fatalf("Authorization = %q, want the decision token instead of the API key", hit.Auth)
	}
	if strings.Contains(hit.Body, "token") {
		t.Fatalf("the token must not travel in the body: %s", hit.Body)
	}
}

func TestDecideHandler_RejectsBadInputBeforeAnyRequest(t *testing.T) {
	cases := []struct {
		name string
		args []string
		want string
	}{
		{"no choice", []string{"d_1"}, "needs a decision id and a choice"},
		{"nothing", nil, "needs a decision id and a choice"},
		{"bad grant", []string{"d_1", "allow_once", "--grant", "forever"}, "--grant must be once or task"},
		{"token without env", []string{"d_1", "allow_once", "--token"}, DecisionTokenEnv},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			t.Setenv(DecisionTokenEnv, "")
			h := DecideHandler{BaseURL: "http://127.0.0.1:1", Client: &http.Client{}}
			code, stdout, stderr := runCommand(t, h, tc.args)
			if code != 1 || stdout != "" || !strings.Contains(stderr, tc.want) {
				t.Fatalf("exit code = %d, stdout = %q, stderr = %q, want 1 and %q", code, stdout, stderr, tc.want)
			}
		})
	}
}

func TestWaitHandler_NeedsHuman(t *testing.T) {
	h := WaitHandler{BaseURL: "http://127.0.0.1:1", Client: &http.Client{}}
	code, stdout, stderr := runCommand(t, h, []string{"--wait", "10"})
	if code != 1 || stdout != "" || !strings.Contains(stderr, "--human") {
		t.Fatalf("exit code = %d, stdout = %q, stderr = %q", code, stdout, stderr)
	}
	code, _, stderr = runCommand(t, h, []string{"--human", "--wait", "soon"})
	if code != 1 || !strings.Contains(stderr, "--wait must be a non-negative") {
		t.Fatalf("exit code = %d, stderr = %q", code, stderr)
	}
}

func TestWaitHandler_ReturnsTheFirstPendingDecision(t *testing.T) {
	var paths []string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		paths = append(paths, r.URL.RequestURI())
		if len(paths) == 1 {
			time.Sleep(50 * time.Millisecond)
			_, _ = w.Write([]byte(`{"decision":null,"waited_seconds":60,"still_waiting":true}`))
			return
		}
		_, _ = w.Write([]byte(`{"decision":{"decision_id":"d_9","kind":"dialog","question":"Overwrite?","options":[{"id":"ok","label":"OK","destructive":false}],"state":"pending"},"waited_seconds":1.5}`))
	}))
	defer srv.Close()
	h := WaitHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, stdout, stderr := runCommand(t, h, []string{"--human", "--wait", "1"})

	if code != 5 {
		t.Fatalf("exit code = %d, want 5 (a person is needed); stderr = %q", code, stderr)
	}
	if len(paths) != 2 || !strings.HasPrefix(paths[0], "/api/decisions?wait=") || !strings.HasPrefix(paths[1], "/api/decisions?wait=") {
		t.Fatalf("requests = %v, want two decision polls", paths)
	}
	var got decisionRecord
	if err := json.Unmarshal([]byte(stdout), &got); err != nil || got.DecisionID != "d_9" || len(got.Options) != 1 {
		t.Fatalf("stdout = %q, want the decision record", stdout)
	}
}

func TestWaitHandler_NoDecisionWithinTheWait(t *testing.T) {
	var hit recordedRequest
	srv := recordingServer(t, 200, `{"decision":null,"waited_seconds":0,"still_waiting":true}`, &hit)
	h := WaitHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, stdout, stderr := runCommand(t, h, []string{"--human", "--wait", "0"})

	if code != 0 {
		t.Fatalf("exit code = %d, want 0; stderr = %q", code, stderr)
	}
	if hit.Path != "/api/decisions?wait=0" {
		t.Fatalf("request = %q", hit.Path)
	}
	var got map[string]interface{}
	if err := json.Unmarshal([]byte(stdout), &got); err != nil || got["still_waiting"] != true || got["decision"] != nil {
		t.Fatalf("stdout = %q, want still_waiting", stdout)
	}
}
