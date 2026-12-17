package builtin

import (
	"context"
	"encoding/json"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"reflect"
	"strconv"
	"strings"
	"testing"
)

func failuresServer(t *testing.T, status int, body string, hit *string) FailuresHandler {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if hit != nil {
			*hit = r.URL.RequestURI()
		}
		w.WriteHeader(status)
		_, _ = w.Write([]byte(body))
	}))
	t.Cleanup(srv.Close)
	return FailuresHandler{BaseURL: srv.URL, Client: srv.Client()}
}

func runFailures(t *testing.T, h FailuresHandler, args []string) (code int, stdout, stderr string) {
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
	code = h.Handle(context.Background(), args, noopSend)
	outW.Close()
	errW.Close()
	os.Stdout, os.Stderr = origOut, origErr
	return code, <-outC, <-errC
}

func drain(r io.Reader) <-chan string {
	ch := make(chan string, 1)
	go func() {
		data, _ := io.ReadAll(r)
		ch <- string(data)
	}()
	return ch
}

func fixtureEnvelope(t *testing.T) string {
	t.Helper()
	data, err := os.ReadFile(filepath.Join("..", "..", "..", "..", "bridge", "RevitCliBridge.Tests", "Fixtures", "failures", "sample.jsonl"))
	if err != nil {
		t.Fatal(err)
	}
	var records []string
	for _, line := range strings.Split(string(data), "\n") {
		if line = strings.TrimSpace(line); line != "" {
			records = append(records, line)
		}
	}
	return `{"failures":[` + strings.Join(records, ",") + `],"count":` + strconv.Itoa(len(records)) + `}`
}

func TestFailuresHandler_BuildsThePathFromTheFlags(t *testing.T) {
	cases := []struct {
		name string
		args []string
		want string
	}{
		{"list", nil, "/api/failures"},
		{"since", []string{"--since", "2026-12-16T00:00:00+08:00"}, "/api/failures?since=2026-12-16T00%3A00%3A00%2B08%3A00"},
		{"since in utc", []string{"--since", "2026-12-16T00:00:00Z"}, "/api/failures?since=2026-12-16T00%3A00%3A00Z"},
		{"since west of utc", []string{"--since", "2026-12-15T19:00:00-05:00"}, "/api/failures?since=2026-12-15T19%3A00%3A00-05%3A00"},
		{"command", []string{"--command", "create wall"}, "/api/failures?command=create+wall"},
		{"outcome", []string{"--outcome", "rolled_back"}, "/api/failures?outcome=rolled_back"},
		{"limit", []string{"--limit", "25"}, "/api/failures?limit=25"},
		{"smallest limit", []string{"--limit", "1"}, "/api/failures?limit=1"},
		{"largest limit", []string{"--limit", "500"}, "/api/failures?limit=500"},
		{"all together", []string{"--since", "2026-12-16T00:00:00Z", "--command", "create wall", "--outcome", "rolled_back", "--limit", "25"},
			"/api/failures?command=create+wall&limit=25&outcome=rolled_back&since=2026-12-16T00%3A00%3A00Z"},
		{"long names", []string{"--command", "create wall", "--limit", "25"}, "/api/failures?command=create+wall&limit=25"},
		{"short aliases", []string{"-c", "create wall", "-l", "25"}, "/api/failures?command=create+wall&limit=25"},
		{"json changes nothing", []string{"--json"}, "/api/failures"},
		{"short json changes nothing", []string{"-j"}, "/api/failures"},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var hit string
			h := failuresServer(t, 200, `{"failures":[],"count":0}`, &hit)

			code, _, _ := runFailures(t, h, tc.args)

			if code != 0 {
				t.Fatalf("exit code = %d, want 0", code)
			}
			if hit != tc.want {
				t.Fatalf("request = %q, want %q", hit, tc.want)
			}
		})
	}
}

func TestFailuresHandler_RejectsBadFlagsBeforeAnyRequest(t *testing.T) {
	cases := []struct {
		name string
		args []string
		want []string
	}{
		{"limit not a number", []string{"--limit", "many"},
			[]string{`Error: --limit must be an integer from 1 to 500, got "many"`}},
		{"limit below one", []string{"--limit", "0"},
			[]string{`Error: --limit must be an integer from 1 to 500, got "0"`}},
		{"limit above 500", []string{"--limit", "501"},
			[]string{`Error: --limit must be an integer from 1 to 500, got "501"`}},
		{"since without a zone", []string{"--since", "2026-12-16T00:00:00"},
			[]string{"Error: --since", "RFC 3339", "2026-12-16T00:00:00+08:00", `"2026-12-16T00:00:00"`}},
		{"since date only", []string{"--since", "2026-12-16"},
			[]string{"Error: --since", "RFC 3339", "2026-12-16T00:00:00+08:00", `"2026-12-16"`}},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var hits int
			h := failuresServer(t, 200, `{}`, nil)
			h.Client = &http.Client{Transport: countingTransport{&hits}}

			code, stdout, stderr := runFailures(t, h, tc.args)

			if code != 1 {
				t.Fatalf("exit code = %d, want 1", code)
			}
			if stdout != "" {
				t.Fatalf("stdout = %q, want empty", stdout)
			}
			for _, want := range tc.want {
				if !strings.Contains(stderr, want) {
					t.Errorf("stderr = %q, want it to contain %q", stderr, want)
				}
			}
			if hits != 0 {
				t.Fatalf("made %d requests, want none", hits)
			}
		})
	}
}

type failureRow struct{ when, outcome, command, taskID, text string }

func TestFailuresHandler_RendersOneRowPerRecord(t *testing.T) {
	h := failuresServer(t, 200, fixtureEnvelope(t), nil)

	code, stdout, stderr := runFailures(t, h, nil)

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if stderr != "" {
		t.Fatalf("stderr = %q, want empty", stderr)
	}
	want := []failureRow{
		{"2026-12-16 21:46", "committed", "execute_raw", "6eb6dc81-87f5-455c-961f-1ab8c868840b",
			"Room is not in a properly enclosed region"},
		{"2026-12-16 22:09", "rolled_back", "execute_raw", "386de2f8-d49f-4907-9059-f378cebd04b0",
			"Room is not in a properly enclosed region"},
		{"2026-12-16 22:15", "dry_run", "walls.move", "0d4b7c33-6f2a-4b1e-9c58-2f1f5f0a9b21",
			"Highlighted walls overlap. One of them may be ignored when Revit finds room boundaries. Use Cut Geometry to embed one wall within the other."},
		{"2026-12-16 22:21", "failed", "get_parameters", "e6b7412e-7888-48e9-ac23-1e8e678b8fb4",
			"System.FormatException: Input string was not in a correct format."},
		{"2026-12-16 22:30", "committed", "rooms.create", "3c8a5e17-9d4b-4f6a-8b21-c7e0d3f4a596",
			"Element id 1093199 is not in a properly enclosed region"},
	}
	rows := rowsWithTaskIDs(stdout, want)
	if len(rows) != len(want) {
		t.Fatalf("got %d rows, want %d:\n%s", len(rows), len(want), stdout)
	}
	for i, w := range want {
		for _, cell := range []string{w.when, w.outcome, w.command, w.taskID} {
			if !strings.Contains(rows[i], cell) {
				t.Errorf("row %d = %q, want it to contain %q", i, rows[i], cell)
			}
		}
		got := textAfter(rows[i], w.taskID)
		if len([]rune(w.text)) > 60 {
			checkCut(t, i, got, w.text)
		} else if got != w.text {
			t.Errorf("row %d text = %q, want %q", i, got, w.text)
		}
	}
}

func rowsWithTaskIDs(out string, want []failureRow) []string {
	var rows []string
	for _, line := range strings.Split(out, "\n") {
		for _, w := range want {
			if strings.Contains(line, w.taskID) {
				rows = append(rows, line)
				break
			}
		}
	}
	return rows
}

func textAfter(row, taskID string) string {
	return strings.TrimLeft(row[strings.Index(row, taskID)+len(taskID):], " ")
}

func checkCut(t *testing.T, row int, got, full string) {
	t.Helper()
	stem := strings.TrimSuffix(got, "...")
	n := len([]rune(got))
	if n > 60 || n < 50 || !strings.HasSuffix(got, "...") || !strings.HasPrefix(full, stem) {
		t.Errorf("row %d text = %q (%d runes), want %q cut to about 60 runes", row, got, n, full)
	}
}

func TestFailuresHandler_PrefersWarningThenResolvedFailureThenError(t *testing.T) {
	h := failuresServer(t, 200, `{"failures":[
		{"timestamp":"2026-12-16T21:00:00+08:00","outcome":"committed","task_id":"task-a","command":"one","error":"the error","warnings":["the warning"],"resolved_failures":["the resolved failure"]},
		{"timestamp":"2026-12-16T22:00:00+08:00","outcome":"committed","task_id":"task-b","command":"two","error":"the error","warnings":[],"resolved_failures":["the resolved failure"]}
	],"count":2}`, nil)

	code, stdout, stderr := runFailures(t, h, nil)

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if stderr != "" {
		t.Fatalf("stderr = %q, want empty", stderr)
	}
	for taskID, want := range map[string]string{"task-a": "the warning", "task-b": "the resolved failure"} {
		if got := textAfter(rowFor(t, stdout, taskID), taskID); got != want {
			t.Errorf("text for %s = %q, want %q", taskID, got, want)
		}
	}
}

func rowFor(t *testing.T, out, taskID string) string {
	t.Helper()
	for _, line := range strings.Split(out, "\n") {
		if strings.Contains(line, taskID) {
			return line
		}
	}
	t.Fatalf("no row for task %q in:\n%s", taskID, out)
	return ""
}

func TestFailuresHandler_JsonPrintsTheEnvelopeThrough(t *testing.T) {
	for _, flag := range []string{"--json", "-j"} {
		t.Run(flag, func(t *testing.T) {
			body := fixtureEnvelope(t)
			h := failuresServer(t, 200, body, nil)

			code, stdout, stderr := runFailures(t, h, []string{flag})

			if code != 0 {
				t.Fatalf("exit code = %d, want 0", code)
			}
			if stderr != "" {
				t.Fatalf("stderr = %q, want empty", stderr)
			}
			var got, want any
			if err := json.Unmarshal([]byte(stdout), &got); err != nil {
				t.Fatalf("stdout is not JSON: %v\n%s", err, stdout)
			}
			if err := json.Unmarshal([]byte(body), &want); err != nil {
				t.Fatal(err)
			}
			if !reflect.DeepEqual(got, want) {
				t.Fatalf("stdout JSON = %v, want the server envelope %v", got, want)
			}
			if !strings.Contains(stdout, "\n  \"failures\"") {
				t.Fatalf("stdout is not pretty-printed:\n%s", stdout)
			}
		})
	}
}

func TestFailuresHandler_NoRecordsSaysSo(t *testing.T) {
	h := failuresServer(t, 200, `{"failures":[],"count":0}`, nil)

	code, stdout, stderr := runFailures(t, h, nil)

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if stderr != "" {
		t.Fatalf("stderr = %q, want empty", stderr)
	}
	if stdout != "No journaled failures.\n" {
		t.Fatalf("stdout = %q, want %q", stdout, "No journaled failures.\n")
	}
}

func TestFailuresHandler_RejectsWhatTheServerRejects(t *testing.T) {
	const serverText = "Invalid request: outcome must be one of committed, rolled_back, dry_run, failed"
	cases := []struct {
		name       string
		args       []string
		wantStdout string
		wantStderr string
	}{
		{"table", nil, "", "Error: " + serverText + "\n"},
		{"json", []string{"--json"}, "{\n  \"error\": \"" + serverText + "\"\n}\n", ""},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			h := failuresServer(t, 400, `{"error":"`+serverText+`"}`, nil)

			code, stdout, stderr := runFailures(t, h, append([]string{"--outcome", "bogus"}, tc.args...))

			if code != 1 {
				t.Fatalf("exit code = %d, want 1", code)
			}
			if stdout != tc.wantStdout || stderr != tc.wantStderr {
				t.Fatalf("stdout = %q, want %q\nstderr = %q, want %q", stdout, tc.wantStdout, stderr, tc.wantStderr)
			}
		})
	}
}

func TestFailuresHandler_ReportsAnUnreachableServerOnStderr(t *testing.T) {
	srv := httptest.NewServer(http.NotFoundHandler())
	srv.Close()
	h := FailuresHandler{BaseURL: srv.URL, Client: srv.Client()}

	code, stdout, stderr := runFailures(t, h, nil)

	if code != 1 {
		t.Fatalf("exit code = %d, want 1", code)
	}
	if stdout != "" {
		t.Fatalf("stdout = %q, want empty", stdout)
	}
	if !strings.Contains(stderr, "Cannot fetch /api/failures") {
		t.Fatalf("stderr = %q, want it to name the failed fetch", stderr)
	}
}
