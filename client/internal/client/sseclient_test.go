package client

import (
	"context"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"

	"revit-cli/internal/client/auth"
)

func newLegacyResponse(t *testing.T, status int, body string) *http.Response {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(status)
		_, _ = w.Write([]byte(body))
	}))
	t.Cleanup(srv.Close)

	resp, err := srv.Client().Get(srv.URL)
	if err != nil {
		t.Fatalf("request failed: %v", err)
	}
	t.Cleanup(func() { resp.Body.Close() })
	return resp
}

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

func captureStdout(t *testing.T, fn func()) string {
	t.Helper()
	r, w, err := os.Pipe()
	if err != nil {
		t.Fatal(err)
	}
	orig := os.Stdout
	os.Stdout = w
	fn()
	w.Close()
	os.Stdout = orig
	data, _ := io.ReadAll(r)
	return string(data)
}

func TestHandleSSEEvent_HasMoreWarnsOnStderr(t *testing.T) {
	cases := []struct {
		name string
		data string
		want string
	}{
		{"cut page", `{"result":{"status":"completed","data":{"count":1,"offset":0,"limit":1,"has_more":true}}}`, "has_more: true. Run again with --offset 1 for the next page."},
		{"last page", `{"result":{"status":"completed","data":{"count":1,"offset":0,"limit":1,"has_more":false}}}`, ""},
		{"no numbers", `{"result":{"status":"completed","data":{"has_more":true}}}`, "has_more: true. Run again with a higher --offset for the next page."},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			c := NewSseClient("http://127.0.0.1:1")
			lastProgress := -1
			var code int
			var done bool
			var stdout string
			stderr := captureStderr(t, func() {
				stdout = captureStdout(t, func() {
					code, done = c.handleSSEEvent("completed", tc.data, &lastProgress)
				})
			})
			if code != ExitSuccess || !done {
				t.Fatalf("expected exit %d and a terminal event, got %d and %v", ExitSuccess, code, done)
			}
			if !strings.Contains(stdout, `"data"`) {
				t.Fatalf("expected stdout to carry the result JSON, got %q", stdout)
			}
			if !strings.Contains(stderr, tc.want) {
				t.Fatalf("expected stderr to contain %q, got %q", tc.want, stderr)
			}
			if tc.want == "" && stderr != "" {
				t.Fatalf("expected empty stderr on the last page, got %q", stderr)
			}
		})
	}
}

func TestHandleLegacyResponse_HasMoreWarnsOnStderr(t *testing.T) {
	resp := newLegacyResponse(t, http.StatusOK, `{"task_id":"t1","status":"completed","message":"Retrieved 2 items.","data":{"count":2,"offset":2,"limit":2,"has_more":true}}`)
	c := NewSseClient("http://127.0.0.1:1")
	var code int
	stderr := captureStderr(t, func() {
		code, _ = c.handleLegacyResponse(resp)
	})
	if code != ExitSuccess {
		t.Fatalf("expected exit %d, got %d", ExitSuccess, code)
	}
	want := "has_more: true. Run again with --offset 4 for the next page."
	if !strings.Contains(stderr, want) {
		t.Fatalf("expected stderr to contain %q, got %q", want, stderr)
	}
}

func TestHandleLegacyResponse_UnauthorizedWithoutStatusExitsConnect(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(http.StatusUnauthorized)
		_, _ = w.Write([]byte(`{"error":"Unauthorized. Provide 'Authorization: Bearer <api_key>' header.","auth_enabled":true}`))
	}))
	defer srv.Close()
	auth.SetCacheDir(t.TempDir())
	defer auth.SetCacheDir("")

	resp := newLegacyResponse(t, http.StatusUnauthorized,
		`{"error":"Unauthorized. Provide 'Authorization: Bearer <api_key>' header.","auth_enabled":true}`)

	c := NewSseClient(srv.URL)
	var code int
	stderr := captureStderr(t, func() {
		code, _ = c.handleLegacyResponse(resp)
	})

	if code != ExitConnect {
		t.Fatalf("expected exit code %d for a 401, got %d", ExitConnect, code)
	}
	if !strings.Contains(stderr, "No API key is available") {
		t.Fatalf("expected the missing-key hint on stderr, got %q", stderr)
	}
}

func TestHandleLegacyResponse_RejectedKeyHintsResync(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(http.StatusUnauthorized)
		_, _ = w.Write([]byte(`{"error":"Unauthorized. Provide 'Authorization: Bearer <api_key>' header.","auth_enabled":true}`))
	}))
	defer srv.Close()
	auth.SetCacheDir(t.TempDir())
	defer auth.SetCacheDir("")
	if err := auth.SetAPIKey(srv.URL, "wrong-key"); err != nil {
		t.Fatal(err)
	}

	resp := newLegacyResponse(t, http.StatusUnauthorized,
		`{"error":"Unauthorized. Provide 'Authorization: Bearer <api_key>' header.","auth_enabled":true}`)

	c := NewSseClient(srv.URL)
	var code int
	stderr := captureStderr(t, func() {
		code, _ = c.handleLegacyResponse(resp)
	})

	if code != ExitConnect {
		t.Fatalf("expected exit code %d for a 401, got %d", ExitConnect, code)
	}
	if !strings.Contains(stderr, "The API key was rejected") {
		t.Fatalf("expected the rejected-key hint on stderr, got %q", stderr)
	}
}

func TestHandleLegacyResponse_UnauthorizedWithStatusSkipsAuthHint(t *testing.T) {
	resp := newLegacyResponse(t, http.StatusUnauthorized,
		`{"status":"error","message":"Element with ID 999 not found.","task_id":"t-1"}`)

	c := NewSseClient("http://localhost:5012")
	var code int
	stderr := captureStderr(t, func() {
		code, _ = c.handleLegacyResponse(resp)
	})

	if code != ExitConnect {
		t.Fatalf("expected exit code %d for any 401, got %d", ExitConnect, code)
	}
	if strings.Contains(stderr, "API key") {
		t.Fatalf("expected no auth hint when the body carries a command status, got %q", stderr)
	}
}

func TestHandleLegacyResponse_ServerErrorStillExitsCommandFail(t *testing.T) {
	resp := newLegacyResponse(t, http.StatusInternalServerError, `{"message":"boom"}`)

	c := NewSseClient("http://localhost:5012")
	code, err := c.handleLegacyResponse(resp)

	if err != nil {
		t.Fatalf("expected no error, got %v", err)
	}
	if code != ExitCommandFail {
		t.Fatalf("expected exit code %d for a 500, got %d", ExitCommandFail, code)
	}
}

func TestHandleSSEEvent_RecordsTheTaskFacts(t *testing.T) {
	c := NewSseClient("http://localhost:1")
	last := -1
	captureStderr(t, func() { c.handleSSEEvent("accepted", `{"task_id":"t1","status":"pending"}`, &last) })
	if c.LastTaskID != "t1" || c.LastStatus != "" {
		t.Fatalf("after accepted = %+v", c)
	}
	captureStderr(t, func() {
		if _, done := c.handleSSEEvent("failed", `{"task_id":"t1","status":"timeout","result":{"status":"error","message":"Revit API execution timed out.","outcome":"unknown","receipt":{"document_title":"A.rvt","created":[],"deleted":[],"modified":[]}}}`, &last); !done {
			t.Fatal("failed frame is not terminal")
		}
	})
	if c.LastStatus != "timeout" || c.LastOutcome != "unknown" || !c.LastReceiptPresent || !c.LastReceiptEmpty || c.LastDocumentTitle != "A.rvt" {
		t.Fatalf("after the terminal frame = %+v", c)
	}

	c.handleSSEEvent("completed", `{"task_id":"t2","status":"completed","result":{"status":"success","error_code":"document_mismatch"}}`, &last)
	if c.LastTaskID != "t2" || c.LastStatus != "completed" || c.LastErrorCode != "document_mismatch" {
		t.Fatalf("after completed = %+v", c)
	}
}

func TestHandleLegacyResponse_RecordsTheTaskFacts(t *testing.T) {
	resp := newLegacyResponse(t, 200, `{"task_id":"t1","status":"failed","outcome":"rolled_back","result":{"status":"error","message":"nope"}}`)
	c := NewSseClient("http://localhost:1")
	captureStdout(t, func() {
		if code, err := c.handleLegacyResponse(resp); err != nil || code != ExitCommandFail {
			t.Fatalf("handleLegacyResponse = %d, %v", code, err)
		}
	})
	if c.LastTaskID != "t1" || c.LastStatus != "failed" || c.LastOutcome != "rolled_back" || c.LastReceiptPresent {
		t.Fatalf("facts = %+v", c)
	}
}

func TestExecute_NamesTheCharsetOnEveryJSONBody(t *testing.T) {
	contentTypes := make(chan string, 4)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		contentTypes <- r.Header.Get("Content-Type")
		w.Header().Set("Content-Type", "application/json")
		_, _ = w.Write([]byte(`{"task_id":"t1","status":"completed","outcome":"applied","result":{"status":"success","data":{}}}`))
	}))
	t.Cleanup(srv.Close)

	c := NewSseClient(srv.URL)
	c.NoWait = true
	_ = c.Execute(context.Background(), "get_units", nil)

	if got := <-contentTypes; got != "application/json; charset=utf-8" {
		t.Fatalf("Content-Type = %q, want the utf-8 charset named", got)
	}
}
