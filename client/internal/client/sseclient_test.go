package client

import (
	"context"
	"encoding/json"
	"fmt"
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

func TestExecute_NamesTheCharset(t *testing.T) {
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

const decisionSummary = `"decision_id":"d1","kind":"destructive","question":"Command 'delete_element' can destroy or overwrite work. Allow it?","options":[{"id":"allow_once","label":"Allow once","destructive":true},{"id":"decline","label":"Decline","destructive":false}],"created_at":"2026-12-28T10:00:00.0000000+08:00","expires_at":"2026-12-28T10:05:00.0000000+08:00","ttl_seconds":300`

func sseStream(frames ...[2]string) string {
	var stream strings.Builder
	for _, frame := range frames {
		fmt.Fprintf(&stream, "event: %s\ndata: %s\n\n", frame[0], frame[1])
	}
	return stream.String()
}

func heartbeat(elapsed, remaining int) [2]string {
	return [2]string{"heartbeat", fmt.Sprintf(`{"active_task":"t1","pending_decisions":1,"decision":{%s,"task_id":"t1","elapsed_seconds":%d,"remaining_seconds":%d}}`, decisionSummary, elapsed, remaining)}
}

var completedFrame = [2]string{"completed", `{"task_id":"t1","status":"completed","result":{"status":"success","deleted":[1]}}`}

func readStream(t *testing.T, stream string) (int, string, string) {
	t.Helper()
	c := NewSseClient("http://127.0.0.1:1")
	var code int
	var stdout, stderr string
	stderr = captureStderr(t, func() {
		stdout = captureStdout(t, func() {
			code, _ = c.readSSEStream(context.Background(), "delete_element", strings.NewReader(stream))
		})
	})
	return code, stdout, stderr
}

func documents(t *testing.T, stdout string) []map[string]interface{} {
	t.Helper()
	decoder := json.NewDecoder(strings.NewReader(stdout))
	var docs []map[string]interface{}
	for {
		var doc map[string]interface{}
		err := decoder.Decode(&doc)
		if err == io.EOF {
			return docs
		}
		if err != nil {
			t.Fatalf("stdout is not a stream of JSON documents: %v\n%s", err, stdout)
		}
		docs = append(docs, doc)
	}
}

func assertWaitingDocument(t *testing.T, doc map[string]interface{}) {
	t.Helper()
	if doc["event"] != "waiting" || doc["task_id"] != "t1" || doc["status"] != "waiting_for_user" {
		t.Fatalf("first document is not the waiting document: %v", doc)
	}
	decision := doc["decision"].(map[string]interface{})
	if decision["decision_id"] != "d1" || decision["ttl_seconds"] != float64(300) || decision["question"] != "Command 'delete_element' can destroy or overwrite work. Allow it?" {
		t.Fatalf("decision summary = %v", decision)
	}
	options := decision["options"].([]interface{})
	if len(options) != 2 || options[1].(map[string]interface{})["id"] != "decline" || options[1].(map[string]interface{})["destructive"] != false {
		t.Fatalf("options = %v", options)
	}
}

func TestReadSSEStream_WaitingThenCountdown_PrintsTwoDocumentsAndEndsTheLine(t *testing.T) {
	stream := sseStream(
		[2]string{"waiting", `{"event":"waiting","task_id":"t1","status":"waiting_for_user","decision":{` + decisionSummary + `}}`},
		heartbeat(60, 240),
		heartbeat(75, 225),
		[2]string{"heartbeat", `{"active_task":"t1","pending_decisions":0,"decision":null}`},
		completedFrame,
	)

	code, stdout, stderr := readStream(t, stream)

	if code != ExitSuccess {
		t.Fatalf("exit code = %d, want %d", code, ExitSuccess)
	}
	docs := documents(t, stdout)
	if len(docs) != 2 {
		t.Fatalf("stdout carries %d JSON documents, want 2:\n%s", len(docs), stdout)
	}
	assertWaitingDocument(t, docs[0])
	if docs[1]["status"] != "success" || docs[1]["deleted"] == nil {
		t.Fatalf("second document is not the result: %v", docs[1])
	}
	want := "\rwaiting for a person: 240 s left of 300 s\rwaiting for a person: 225 s left of 300 s\n"
	if stderr != want {
		t.Fatalf("stderr = %q, want %q", stderr, want)
	}
}

func TestReadSSEStream_AttachedMidPark_PrintsTheHeartbeatDecisionOncePerDecision(t *testing.T) {
	stream := sseStream(heartbeat(60, 240), heartbeat(75, 225), completedFrame)

	code, stdout, stderr := readStream(t, stream)

	if code != ExitSuccess {
		t.Fatalf("exit code = %d, want %d", code, ExitSuccess)
	}
	docs := documents(t, stdout)
	if len(docs) != 2 {
		t.Fatalf("stdout carries %d JSON documents, want 2:\n%s", len(docs), stdout)
	}
	assertWaitingDocument(t, docs[0])
	if decision := docs[0]["decision"].(map[string]interface{}); decision["remaining_seconds"] != float64(240) {
		t.Fatalf("the mid-park document carries a later beat than the first: %v", decision)
	}
	if docs[1]["status"] != "success" {
		t.Fatalf("second document is not the result: %v", docs[1])
	}
	want := "\rwaiting for a person: 240 s left of 300 s\rwaiting for a person: 225 s left of 300 s"
	if stderr != want {
		t.Fatalf("stderr = %q, want %q", stderr, want)
	}
}
