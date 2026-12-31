package builtin

import (
	"context"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"
)

func captureStderr(t *testing.T, fn func()) string {
	t.Helper()
	r, w, err := os.Pipe()
	if err != nil {
		t.Fatal(err)
	}
	orig := os.Stderr
	os.Stderr = w
	fn()
	w.Close()
	os.Stderr = orig
	data, _ := io.ReadAll(r)
	return string(data)
}

func taskServer(t *testing.T, status int, body string, hit *string) TaskHandler {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if hit != nil {
			*hit = r.URL.RequestURI()
		}
		w.WriteHeader(status)
		_, _ = w.Write([]byte(body))
	}))
	t.Cleanup(srv.Close)
	return TaskHandler{BaseURL: srv.URL, Client: srv.Client()}
}

var noopSend = func(context.Context, string, interface{}, ...map[string]interface{}) int { return 0 }

func TestTaskHandler_BuildsThePathFromTheFlags(t *testing.T) {
	cases := []struct {
		name string
		args []string
		want string
	}{
		{"list", nil, "/api/task"},
		{"by id", []string{"-ti", "abc 123"}, "/api/task/abc%20123"},
		{"by id with wait", []string{"-ti", "abc", "--wait", "30"}, "/api/task/abc?wait=30"},
		{"by request id", []string{"--request-id", "req 7"}, "/api/task?request_id=req+7"},
		{"by request id with wait", []string{"--request-id", "req-7", "--wait", "0"}, "/api/task?request_id=req-7&wait=0"},
		{"json changes nothing", []string{"-ti", "abc", "--json"}, "/api/task/abc"},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var hit string
			h := taskServer(t, 200, `{"task_id":"abc","status":"completed","result":{"status":"success"}}`, &hit)

			if code := h.Handle(context.Background(), tc.args, noopSend); code != 0 {
				t.Fatalf("exit code = %d, want 0", code)
			}
			if hit != tc.want {
				t.Fatalf("request = %q, want %q", hit, tc.want)
			}
		})
	}
}

func TestTaskHandler_HintsFromLateOutcomeAndStatus(t *testing.T) {
	cases := []struct {
		name string
		body string
		want string
	}{
		{"skipped", `{"status":"timeout","late_outcome":{"status":"skipped"}}`,
			"Never started. The request can be sent again.\n"},
		{"late completed", `{"status":"timeout","late_outcome":{"status":"completed","result":{"status":"success"}}}`,
			"Revit finished after the timeout. The response is in late_outcome.result.\n"},
		{"timeout without outcome", `{"status":"timeout","result":{"status":"error"}}`,
			"No outcome yet. Do not resend until the model is read back. Run again with --wait 30.\n"},
		{"still waiting", `{"status":"running","progress":40,"waited_seconds":30,"still_waiting":true}`,
			"Still running. Run again with --wait 30.\n"},
		{"cut page", `{"status":"completed","result":{"status":"success","data":{"count":1,"offset":0,"limit":1,"has_more":true}}}`,
			"has_more: true. Run again with --offset 1 for the next page.\n"},
		{"finished", `{"status":"completed","result":{"status":"success","data":{"count":1,"offset":0,"limit":1,"has_more":false}}}`, ""},
		{"pending", `{"status":"pending","progress":0}`, ""},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			h := taskServer(t, 200, tc.body, nil)
			var code int
			stderr := captureStderr(t, func() { code = h.Handle(context.Background(), []string{"-ti", "abc"}, noopSend) })

			if code != 0 {
				t.Fatalf("exit code = %d, want 0", code)
			}
			if stderr != tc.want {
				t.Fatalf("stderr = %q, want %q", stderr, tc.want)
			}
		})
	}
}

func TestTaskHandler_RejectsABadWaitBeforeAnyRequest(t *testing.T) {
	cases := []struct {
		name string
		args []string
		want string
	}{
		{"wait without an id", []string{"--wait", "30"}, "Error: --wait needs -ti <id> or --request-id <id>"},
		{"wait not a number", []string{"-ti", "abc", "--wait", "soon"}, `Error: --wait must be an integer from 0 to 60, got "soon"`},
		{"wait too long", []string{"-ti", "abc", "--wait", "61"}, `Error: --wait must be an integer from 0 to 60, got "61"`},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var hits int
			h := taskServer(t, 200, `{}`, nil)
			h.Client = &http.Client{Transport: countingTransport{&hits}}

			var code int
			stderr := captureStderr(t, func() { code = h.Handle(context.Background(), tc.args, noopSend) })

			if code != 1 {
				t.Fatalf("exit code = %d, want 1", code)
			}
			if !strings.Contains(stderr, tc.want) {
				t.Fatalf("stderr = %q, want it to contain %q", stderr, tc.want)
			}
			if hits != 0 {
				t.Fatalf("made %d requests, want none", hits)
			}
		})
	}
}

type countingTransport struct{ hits *int }

func (c countingTransport) RoundTrip(r *http.Request) (*http.Response, error) {
	*c.hits++
	return http.DefaultTransport.RoundTrip(r)
}

func TestTaskHandler_MissingTaskKeepsTheExitCodeAndPrintsNoHint(t *testing.T) {
	h := taskServer(t, 404, `{"error":"Task 'nope' not found.","hint":"Finished tasks are kept for 900 seconds"}`, nil)

	var code int
	stderr := captureStderr(t, func() { code = h.Handle(context.Background(), []string{"-ti", "nope"}, noopSend) })

	if code != 1 {
		t.Fatalf("exit code = %d, want 1", code)
	}
	if stderr != "" {
		t.Fatalf("stderr = %q, want empty", stderr)
	}
}

func TestTaskHandler_SkipPostsTheSkipRoute(t *testing.T) {
	var method, path, body string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		method, path, body = r.Method, r.URL.RequestURI(), readBody(t, r)
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte(`{"task_id":"t1","status":"timeout","outcome":"not_started"}`))
	}))
	defer srv.Close()
	h := TaskHandler{BaseURL: srv.URL, Client: srv.Client()}

	var code int
	stderr := captureStderr(t, func() { code = h.Handle(context.Background(), []string{"skip", "t1"}, noopSend) })

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if method != http.MethodPost || path != "/api/task/t1/skip" {
		t.Fatalf("request = %s %s, want POST /api/task/t1/skip", method, path)
	}
	if body != "{}" {
		t.Fatalf("body = %q, want {}", body)
	}
	if stderr != "" {
		t.Fatalf("stderr = %q, want empty", stderr)
	}
}

func TestTaskHandler_SkipExitCodes(t *testing.T) {
	cases := []struct {
		name   string
		status int
		want   int
	}{
		{"skipped", http.StatusOK, 0},
		{"unknown task", http.StatusNotFound, 1},
		{"no longer pending", http.StatusConflict, 4},
		{"auth refused", http.StatusUnauthorized, 2},
		{"bridge stopping", http.StatusServiceUnavailable, 2},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			h := taskServer(t, tc.status, `{"error":"x"}`, nil)
			if code := h.Handle(context.Background(), []string{"skip", "t1"}, noopSend); code != tc.want {
				t.Fatalf("exit code = %d, want %d", code, tc.want)
			}
		})
	}
}

func TestTaskHandler_SkipWithoutAnIDAsksForOneAndSendsNothing(t *testing.T) {
	var hits int
	h := taskServer(t, 200, `{}`, nil)
	h.Client = &http.Client{Transport: countingTransport{&hits}}

	var code int
	stderr := captureStderr(t, func() { code = h.Handle(context.Background(), []string{"skip"}, noopSend) })

	if code != 1 {
		t.Fatalf("exit code = %d, want 1", code)
	}
	if !strings.Contains(stderr, "task skip needs a task id") {
		t.Fatalf("stderr = %q, want the usage line", stderr)
	}
	if hits != 0 {
		t.Fatalf("made %d requests, want none", hits)
	}
}
