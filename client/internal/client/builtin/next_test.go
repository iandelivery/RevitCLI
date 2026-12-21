package builtin

import (
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"testing"

	"revit-cli/internal/client/auth"
)

type nextServer struct {
	health    string
	task      string
	decisions string
	hits      []string
}

func (s *nextServer) start(t *testing.T) *httptest.Server {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		s.hits = append(s.hits, r.URL.RequestURI())
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.URL.Path == "/api/health":
			_, _ = w.Write([]byte(s.health))
		case strings.HasPrefix(r.URL.Path, "/api/task"):
			_, _ = w.Write([]byte(s.task))
		case r.URL.Path == "/api/decisions":
			_, _ = w.Write([]byte(s.decisions))
		case strings.HasPrefix(r.URL.Path, "/api/commands/"):
			name := r.URL.Path[len("/api/commands/"):]
			readOnly := name == "get_elements"
			fmt.Fprintf(w, `{"name":%q,"read_only":%v}`, name, readOnly)
		default:
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(srv.Close)
	return srv
}

const healthyHost = `{"status":"ok","host":{"ui_state":"idle","active_task":null,"queue_depth":0,"dialog":null,"last_pump_ms":0,"bridge_instance_id":"inst-1","since":"2026-12-19T00:00:00Z"},"pending_decisions":0,"decision":null}`

type nextOutput struct {
	ExitCode   int `json:"exit_code"`
	NextAction struct {
		Do  string `json:"do"`
		Run string `json:"run"`
	} `json:"next_action"`
	Facts map[string]interface{} `json:"facts"`
}

func runNext(t *testing.T, args []string) (nextOutput, string) {
	t.Helper()
	var out nextOutput
	code, stdout, stderr := runCommand(t, NextHandler{}, args)
	if code != 0 && stderr != "" {
		t.Fatalf("next failed with %d: %s", code, stderr)
	}
	if err := json.Unmarshal([]byte(stdout), &out); err != nil {
		t.Fatalf("stdout is not the next JSON: %v\n%s", err, stdout)
	}
	if out.ExitCode != code {
		t.Fatalf("printed exit_code %d but exited %d", out.ExitCode, code)
	}
	return out, stderr
}

func TestNextHandler_HealthRefusedNamesList(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	srv := httptest.NewServer(http.NotFoundHandler())
	srv.Close()

	out, _ := runNext(t, []string{"--url", srv.URL})

	if out.ExitCode != 2 || out.NextAction.Do != "list_instances" || out.NextAction.Run != "revit-cli list" {
		t.Fatalf("next = %+v, want list_instances/2", out)
	}
	if out.Facts["health_refused"] != true {
		t.Fatalf("facts = %v, want health_refused", out.Facts)
	}
}

func TestNextHandler_SeveralInstancesNonePinned(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("REVIT_CLI_DATA_DIR", dir)
	pid := os.Getpid()
	if err := os.MkdirAll(filepath.Join(dir, "instances"), 0o755); err != nil {
		t.Fatal(err)
	}
	for i, port := range []int{5041, 5042} {
		data := fmt.Sprintf(`{"pid":%d,"version":2022,"port":%d,"started_at":"2026-12-19T00:00:00Z"}`, pid, port)
		if err := os.WriteFile(filepath.Join(dir, "instances", "revit-2022-"+strconv.Itoa(i)+".json"), []byte(data), 0o644); err != nil {
			t.Fatal(err)
		}
	}

	out, _ := runNext(t, nil)
	if out.ExitCode != 2 || out.NextAction.Do != "pin_instance" || !strings.Contains(out.NextAction.Run, "--pid <n>") {
		t.Fatalf("next = %+v, want pin_instance/2", out)
	}
	if out.Facts["instance_count"] != float64(2) || out.Facts["pinned"] != false {
		t.Fatalf("facts = %v", out.Facts)
	}
}

func TestNextHandler_JudgesTheHostAndTheTask(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	cases := []struct {
		name      string
		health    string
		task      string
		decisions string
		args      []string
		wantDo    string
		wantExit  int
	}{
		{"host alone", healthyHost, "", `{"decision":null,"still_waiting":true}`, nil, "ready", 0},
		{"liveness alone, no key accepted", `{"status":"ok","timestamp":"2026-12-21T00:00:00Z","read_only":false}`, ``, ``, nil, "list_instances", 2},
		{"running with a live pump", `{"status":"ok","host":{"ui_state":"running","active_task":"t1","last_pump_ms":12,"bridge_instance_id":"inst-1","dialog":null}}`,
			`{"task_id":"t1","status":"running","progress":40}`, `{"decision":null}`, []string{"--task", "t1"}, "wait_for_task", 3},
		{"running and unresponsive", `{"status":"ok","host":{"ui_state":"unresponsive","active_task":"t1","last_pump_ms":90000,"bridge_instance_id":"inst-1","dialog":null}}`,
			`{"task_id":"t1","status":"running"}`, `{"decision":null}`, []string{"--task", "t1"}, "host_unresponsive", 7},
		{"pending behind another task", healthyHost,
			`{"task_id":"t1","status":"pending"}`, `{"decision":null}`, []string{"--request-id", "req-7"}, "skip_or_wait", 6},
		{"waiting for a person", `{"status":"ok","host":{"ui_state":"waiting_for_user","active_task":"t1","bridge_instance_id":"inst-1","dialog":{"source":"event","buttons":["OK"],"in_command":"doc_save"}}}`,
			`{"task_id":"t1","status":"waiting_for_user","command":"doc_save"}`,
			`{"decision":{"decision_id":"d_1","kind":"dialog","options":[{"id":"ok","label":"OK","destructive":false}],"state":"pending"}}`,
			[]string{"--task", "t1"}, "decide", 5},
		{"destructive decision", `{"status":"ok","host":{"ui_state":"waiting_for_user","active_task":"t1","bridge_instance_id":"inst-1","dialog":null}}`,
			`{"task_id":"t1","status":"waiting_for_user"}`,
			`{"decision":{"decision_id":"d_2","kind":"destructive","options":[{"id":"allow_once","label":"Allow once","destructive":true}],"state":"pending"}}`,
			[]string{"--task", "t1"}, "human_decides", 5},
		{"foreign window", `{"status":"ok","host":{"ui_state":"waiting_for_user","active_task":null,"bridge_instance_id":"inst-1","dialog":{"source":"probe","title":"Revit","buttons":["OK"]}}}`,
			``, `{"decision":null,"still_waiting":true}`, nil, "human_closes_window", 5},
		{"unknown write reads back", healthyHost,
			`{"task_id":"t1","command":"create_wall","status":"failed","outcome":"unknown","receipt":{"commit_status":"rolled_back","created":[],"deleted":[],"modified":[]}}`,
			`{"decision":null}`, []string{"--task", "t1"}, "read_back", 4},
		{"rolled back fixes the input", healthyHost,
			`{"task_id":"t1","command":"create_wall","status":"failed","outcome":"rolled_back"}`,
			`{"decision":null}`, []string{"--task", "t1"}, "fix_input", 4},
		{"empty receipt is a no-op", healthyHost,
			`{"task_id":"t1","command":"create_wall","status":"completed","outcome":"applied","receipt":{"created":[],"deleted":[],"modified":[]}}`,
			`{"decision":null}`, []string{"--task", "t1"}, "no_op", 0},
		{"timed out and still running", healthyHost,
			`{"task_id":"t1","command":"execute_raw","status":"timeout","outcome":"unknown","result":{"status":"error","message":"Revit API execution timed out."}}`,
			`{"decision":null}`, []string{"--task", "t1"}, "wait_for_task", 3},
		{"a late outcome ended the task", healthyHost,
			`{"task_id":"t1","command":"create_wall","status":"timeout","outcome":"unknown","result":{"status":"error","message":"Revit API execution timed out."},"late_outcome":{"status":"completed","outcome":"applied","result":{"status":"success","outcome":"applied","receipt":{"created":[],"deleted":[],"modified":[]}}}}`,
			`{"decision":null}`, []string{"--task", "t1"}, "no_op", 0},
		{"a late outcome skipped the task", healthyHost,
			`{"task_id":"t1","command":"create_wall","status":"timeout","outcome":"not_started","late_outcome":{"status":"skipped","outcome":"not_started","message":"skipped, never started"}}`,
			`{"decision":null}`, []string{"--task", "t1"}, "resend", 6},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			s := &nextServer{health: tc.health, task: tc.task, decisions: tc.decisions}
			srv := s.start(t)
			args := append([]string{"--url", srv.URL}, tc.args...)

			out, _ := runNext(t, args)

			if out.ExitCode != tc.wantExit || out.NextAction.Do != tc.wantDo {
				t.Fatalf("next = %+v, want %s/%d", out, tc.wantDo, tc.wantExit)
			}
			if tc.task == "" {
				for _, hit := range s.hits {
					if strings.HasPrefix(hit, "/api/task") {
						t.Fatalf("the host alone was judged with a task request: %v", s.hits)
					}
				}
			}
		})
	}
}

func TestNextHandler_CoveredDialogBeatsTheHold(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	s := &nextServer{
		health:    `{"status":"ok","host":{"ui_state":"waiting_for_user","active_task":"t1","bridge_instance_id":"inst-1","dialog":{"source":"event","buttons":["OK"],"in_command":"doc_save"}}}`,
		task:      `{"task_id":"t1","status":"completed","result":{"status":"success","answered_by":"rule"}}`,
		decisions: `{"decision":{"decision_id":"d_1","kind":"dialog","options":[{"id":"ok","label":"OK"}],"state":"decided"}}`,
	}
	srv := s.start(t)

	out, _ := runNext(t, []string{"--url", srv.URL, "--task", "t1"})

	if out.ExitCode != 0 || out.NextAction.Do != "answered_by_bridge" {
		t.Fatalf("next = %+v, want answered_by_bridge/0", out)
	}
	if out.Facts["dialog"] != "covered" || out.Facts["answered_by"] != "rule" {
		t.Fatalf("facts = %v", out.Facts)
	}
}

func TestNextHandler_UnknownTaskIsAnError(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	s := &nextServer{health: healthyHost, task: `{"error":"Task 'nope' not found."}`}
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/api/health" {
			_, _ = w.Write([]byte(s.health))
			return
		}
		w.WriteHeader(http.StatusNotFound)
		_, _ = w.Write([]byte(s.task))
	}))
	defer srv.Close()

	code, stdout, stderr := runCommand(t, NextHandler{}, []string{"--url", srv.URL, "--task", "nope"})

	if code != 1 || stdout != "" || !strings.Contains(stderr, "404") {
		t.Fatalf("exit code = %d, stdout = %q, stderr = %q", code, stdout, stderr)
	}
}
