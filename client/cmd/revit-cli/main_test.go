package main

import (
	"context"
	"net/http"
	"net/http/httptest"
	"os"
	"reflect"
	"strings"
	"testing"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/auth"
	"revit-cli/internal/client/discovery"
	"revit-cli/internal/client/fingerprint"
	"revit-cli/internal/client/runjournal"
)

func newRejectedFetcher(t *testing.T) (*discovery.SchemaFetcher, string, func()) {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(http.StatusUnauthorized)
		_, _ = w.Write([]byte(`{"error":"Unauthorized. Provide 'Authorization: Bearer <api_key>' header.","auth_enabled":true}`))
	}))
	f := discovery.NewSchemaFetcher(srv.URL, srv.Client())
	if f.FetchCommand("create_wall") != nil {
		t.Fatal("expected no command definition from a 401 server")
	}
	return f, srv.URL, srv.Close
}

func TestRejectAuthError_NoKeyHintsSetupAndUpdate(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })

	f, url, closeSrv := newRejectedFetcher(t)
	defer closeSrv()

	var code int
	var handled bool
	stderr := captureStderrMain(t, func() {
		code, handled = rejectAuthError(url, f)
	})

	if !handled {
		t.Fatal("expected rejectAuthError to handle the rejection")
	}
	if code != 2 {
		t.Fatalf("expected exit code 2, got %d", code)
	}
	if !strings.Contains(stderr, "no API key is available") {
		t.Fatalf("expected the missing-key hint, got %q", stderr)
	}
	if !strings.Contains(stderr, "restart Revit") {
		t.Fatalf("expected the restart remedy, got %q", stderr)
	}
}

func TestRejectAuthError_RejectedKeyHintsResync(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })

	f, url, closeSrv := newRejectedFetcher(t)
	defer closeSrv()
	if err := auth.SetAPIKey(url, "wrong-key"); err != nil {
		t.Fatal(err)
	}

	var code int
	var handled bool
	stderr := captureStderrMain(t, func() {
		code, handled = rejectAuthError(url, f)
	})

	if !handled {
		t.Fatal("expected rejectAuthError to handle the rejection")
	}
	if code != 2 {
		t.Fatalf("expected exit code 2, got %d", code)
	}
	if !strings.Contains(stderr, "rejected the API key") {
		t.Fatalf("expected the rejected-key hint, got %q", stderr)
	}
	if !strings.Contains(stderr, "re-sync") {
		t.Fatalf("expected the re-sync remedy, got %q", stderr)
	}
}

func TestRejectAuthError_NoRejectionMeansNotHandled(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(http.StatusNotFound)
	}))
	defer srv.Close()
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })

	f := discovery.NewSchemaFetcher(srv.URL, srv.Client())
	f.FetchCommand("missing_command")

	var handled bool
	stderr := captureStderrMain(t, func() {
		_, handled = rejectAuthError(srv.URL, f)
	})

	if handled {
		t.Fatal("expected rejectAuthError not to handle a 404")
	}
	if stderr != "" {
		t.Fatalf("expected no output for a non-401, got %q", stderr)
	}
}

func captureStderrMain(t *testing.T, fn func()) string {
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
	data := make([]byte, 1024)
	n, _ := r.Read(data)
	return string(data[:n])
}

func TestParseUnitsSpecE(t *testing.T) {
	tests := []struct {
		name    string
		specs   []string
		want    interface{}
		wantErr bool
	}{
		{name: "empty", specs: nil, want: nil},
		{name: "project", specs: []string{"project"}, want: "project"},
		{
			name:  "pairs",
			specs: []string{"length=ft", "angle=rad"},
			want:  map[string]interface{}{"length": "ft", "angle": "rad"},
		},
		{name: "garbage", specs: []string{"feet"}, wantErr: true},
		{name: "missing unit", specs: []string{"length="}, wantErr: true},
		{name: "missing kind", specs: []string{"=ft"}, wantErr: true},
		{name: "mixed after project", specs: []string{"project", "length=ft"}, wantErr: true},
		{name: "mixed before project", specs: []string{"length=ft", "project"}, wantErr: true},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			got, err := parseUnitsSpecE(tt.specs)
			if tt.wantErr {
				if err == nil {
					t.Fatalf("expected error, got %v", got)
				}
				return
			}
			if err != nil {
				t.Fatalf("unexpected error: %v", err)
			}
			if !reflect.DeepEqual(got, tt.want) {
				t.Fatalf("got %v, want %v", got, tt.want)
			}
		})
	}
}

func TestParseGlobalOptions_UnitsRepeatable(t *testing.T) {
	opts := parseGlobalOptions([]string{"--units", "length=ft", "--pid", "42", "--units", "angle=rad"})
	if opts.pid != 42 {
		t.Fatalf("pid = %d, want 42", opts.pid)
	}
	if len(opts.units) != 2 || opts.units[0] != "length=ft" || opts.units[1] != "angle=rad" {
		t.Fatalf("units = %v", opts.units)
	}
	inline := parseGlobalOptions([]string{"--units=length=ft", "get_units"})
	if len(inline.units) != 1 || inline.units[0] != "length=ft" {
		t.Fatalf("inline units = %v", inline.units)
	}
}

func TestParseGlobalOptions_FingerprintAndRun(t *testing.T) {
	opts := parseGlobalOptions([]string{"--fingerprint", " step-1 ", "--run", "demo-run", "create_wall", "--start-x", "0"})
	if opts.fingerprint != "step-1" || opts.runID != "demo-run" {
		t.Fatalf("fingerprint/run = %q/%q", opts.fingerprint, opts.runID)
	}
	inline := parseGlobalOptions([]string{"--fingerprint=key", "--run=run_2", "get_elements"})
	if inline.fingerprint != "key" || inline.runID != "run_2" {
		t.Fatalf("inline fingerprint/run = %q/%q", inline.fingerprint, inline.runID)
	}
	name, rest := abstractions.FirstPositional([]string{"--run", "demo-run", "--fingerprint", "k", "next", "--task", "t1"})
	if name != "next" || len(rest) != 2 || rest[1] != "t1" {
		t.Fatalf("FirstPositional with the new flags = %q %v", name, rest)
	}

	if err := contractFlagError(opts); err != nil {
		t.Fatalf("valid flags refused: %v", err)
	}
	if err := contractFlagError(globalOptions{fingerprint: "k", requestID: "r1"}); err == nil {
		t.Fatal("--fingerprint beside --request-id accepted")
	}
	if err := contractFlagError(globalOptions{runID: "../x"}); err == nil {
		t.Fatal("a run id that escapes the runs directory accepted")
	}
}

func TestRequestIDFor(t *testing.T) {
	ctx := context.Background()
	if id, err := requestIDFor(ctx, globalOptions{}, "ping", nil); err != nil || len(id) != 8 {
		t.Fatalf("random id = %q, %v", id, err)
	}
	if id, _ := requestIDFor(ctx, globalOptions{requestID: "req-7"}, "ping", nil); id != "req-7" {
		t.Fatalf("--request-id id = %q", id)
	}
	params := map[string]interface{}{"start_x": 0}
	id, err := requestIDFor(ctx, globalOptions{fingerprint: "step-1"}, "create_wall", params)
	if err != nil {
		t.Fatal(err)
	}
	want, _ := fingerprint.Derive("step-1", "create_wall", params)
	if id != want {
		t.Fatalf("fingerprint id = %q, want %q", id, want)
	}
	withCtx := context.WithValue(ctx, client.RequestIDKey{}, "fresh01")
	if id, _ := requestIDFor(withCtx, globalOptions{requestID: "req-7", fingerprint: "k"}, "create_wall", params); id != "fresh01" {
		t.Fatalf("a resend must carry its own id, got %q", id)
	}
	if _, err := requestIDFor(ctx, globalOptions{fingerprint: "k"}, "ping", make(chan int)); err == nil {
		t.Fatal("an unserializable parameter was accepted")
	}
}

func TestIsWriteFollowsTheSchema(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/api/commands/get_elements":
			_, _ = w.Write([]byte(`{"name":"get_elements","read_only":true}`))
		case "/api/commands/create_wall":
			_, _ = w.Write([]byte(`{"name":"create_wall","read_only":false}`))
		default:
			w.WriteHeader(http.StatusNotFound)
		}
	}))
	defer srv.Close()
	fetcher := discovery.NewSchemaFetcher(srv.URL, srv.Client())

	if isWrite(fetcher, "get_elements") {
		t.Fatal("a read-only command counted as a write")
	}
	if !isWrite(fetcher, "create_wall") {
		t.Fatal("a write counted as a read")
	}
	if !isWrite(fetcher, "unknown_command") {
		t.Fatal("a command the schema does not describe must count as a write")
	}
}

func TestJournalStepRecordsWhatTheBridgeReported(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	sse := client.NewSseClient("http://localhost:1")
	sse.LastTaskID = "t1"
	sse.LastStatus = "timeout"
	sse.LastOutcome = "unknown"
	sse.LastDocumentTitle = "FromReceipt.rvt"
	ctx := context.WithValue(context.Background(), client.ResendOfKey{}, 3)

	base := newStep("demo", "create_wall", map[string]interface{}{"start_x": 0}, "abcd1234", true, "Expected.rvt", "inst-1", ctx)
	sent := journalSent(base)
	journalStep(base, sent, 3, sse)

	steps, err := runjournal.Read("demo")
	if err != nil || len(steps) != 2 {
		t.Fatalf("journal = %+v, %v", steps, err)
	}
	first, got := steps[0], steps[1]
	if first.Step != 1 || first.RequestID != "abcd1234" || first.TaskID != "" || first.Status != "" || first.ExitCode != 0 || !first.Write || first.ResendOf != 3 {
		t.Fatalf("sent line = %+v", first)
	}
	if first.DocumentTitle != "Expected.rvt" || first.BridgeInstanceID != "inst-1" || first.Timestamp == "" {
		t.Fatalf("sent line context = %+v", first)
	}
	if got.Step != 1 || got.Command != "create_wall" || got.RequestID != "abcd1234" || got.TaskID != "t1" {
		t.Fatalf("step = %+v", got)
	}
	if got.Status != "timeout" || got.Outcome != "unknown" || got.ExitCode != 3 || !got.Write || got.ResendOf != 3 {
		t.Fatalf("step facts = %+v", got)
	}
	if got.DocumentTitle != "FromReceipt.rvt" || got.BridgeInstanceID != "inst-1" || got.Timestamp == "" {
		t.Fatalf("step context = %+v", got)
	}
	if string(got.Parameters) != `{"start_x":0}` {
		t.Fatalf("parameters = %s", got.Parameters)
	}
}

func TestJournalStepRecordsAFreshLineWithoutASentLine(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	ctx := context.Background()
	sse := client.NewSseClient("http://localhost:1")
	sse.LastTaskID = "t1"
	sse.LastStatus = "completed"

	refused := journalSent(newStep("bad id", "ping", nil, "abcd1234", false, "", "", ctx))
	if refused.RunID != "" || refused.Step != 0 {
		t.Fatalf("a refused sent line = %+v, want a zero step", refused)
	}

	base := newStep("demo", "ping", nil, "abcd1234", false, "", "", ctx)
	journalStep(base, refused, 0, sse)

	steps, err := runjournal.Read("demo")
	if err != nil || len(steps) != 1 || steps[0].Step != 1 || steps[0].TaskID != "t1" || steps[0].Command != "ping" {
		t.Fatalf("journal = %+v, %v", steps, err)
	}
}
