package main

import (
	"context"
	"encoding/json"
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
	"revit-cli/internal/client/nextaction"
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
	if id, err := requestIDFor(ctx, globalOptions{}, "ping", nil, nil); err != nil || len(id) != 8 {
		t.Fatalf("random id = %q, %v", id, err)
	}
	if id, _ := requestIDFor(ctx, globalOptions{requestID: "req-7"}, "ping", nil, nil); id != "req-7" {
		t.Fatalf("--request-id id = %q", id)
	}
	params := map[string]interface{}{"start_x": 0}
	fields := map[string]interface{}{"units": map[string]interface{}{"length": "ft"}}
	id, err := requestIDFor(ctx, globalOptions{fingerprint: "step-1"}, "create_wall", params, fields)
	if err != nil {
		t.Fatal(err)
	}
	want, _ := fingerprint.Derive("step-1", "create_wall", params, fields)
	if id != want {
		t.Fatalf("fingerprint id = %q, want %q", id, want)
	}
	if bare, _ := fingerprint.Derive("step-1", "create_wall", params, nil); bare == id {
		t.Fatal("the request fields did not change the fingerprint id")
	}
	withCtx := context.WithValue(ctx, client.RequestIDKey{}, "fresh01")
	if id, _ := requestIDFor(withCtx, globalOptions{requestID: "req-7", fingerprint: "k"}, "create_wall", params, nil); id != "fresh01" {
		t.Fatalf("a resend must carry its own id, got %q", id)
	}
	if _, err := requestIDFor(ctx, globalOptions{fingerprint: "k"}, "ping", make(chan int), nil); err == nil {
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

	base := newStep("demo", "create_wall", map[string]interface{}{"start_x": 0}, "abcd1234", true, "Expected.rvt", "inst-1",
		map[string]interface{}{"length": "ft"}, map[string]interface{}{"dry_run": true}, ctx)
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
	if !reflect.DeepEqual(first.Units, map[string]interface{}{"length": "ft"}) || first.Extra["dry_run"] != true {
		t.Fatalf("sent line request fields = %+v", first)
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
	if !reflect.DeepEqual(got.Units, map[string]interface{}{"length": "ft"}) || got.Extra["dry_run"] != true {
		t.Fatalf("answered line request fields = %+v", got)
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

	refused := journalSent(newStep("bad id", "ping", nil, "abcd1234", false, "", "", nil, nil, ctx))
	if refused.RunID != "" || refused.Step != 0 {
		t.Fatalf("a refused sent line = %+v, want a zero step", refused)
	}

	base := newStep("demo", "ping", nil, "abcd1234", false, "", "", nil, nil, ctx)
	journalStep(base, refused, 0, sse)

	steps, err := runjournal.Read("demo")
	if err != nil || len(steps) != 1 || steps[0].Step != 1 || steps[0].TaskID != "t1" || steps[0].Command != "ping" {
		t.Fatalf("journal = %+v, %v", steps, err)
	}
}

func TestMakeSendJournalsAndResendsTheUnitsOfAStep(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })

	var payloads []map[string]interface{}
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/api/health":
			_, _ = w.Write([]byte(`{"status":"ok","host":{"ui_state":"running","bridge_instance_id":"inst-1"}}`))
		case "/api/documents":
			_, _ = w.Write([]byte(`{"documents":[{"title":"A.rvt","path":"C:\\A.rvt","is_active":true}],"active_path":"C:\\A.rvt"}`))
		case "/api/execute":
			var p map[string]interface{}
			_ = json.NewDecoder(r.Body).Decode(&p)
			payloads = append(payloads, p)
			_, _ = w.Write([]byte(`{"task_id":"t1","status":"completed","result":{"status":"success","outcome":"applied"}}`))
		default:
			_, _ = w.Write([]byte(`{"name":"create_wall","read_only":false}`))
		}
	}))
	defer srv.Close()

	ctx := context.Background()
	ft := map[string]interface{}{"length": "ft"}
	send := makeSend(srv.URL, globalOptions{runID: "demo", units: []string{"length=ft"}})
	if code := send(ctx, "create_wall", map[string]interface{}{"start_x": 0}, map[string]interface{}{"dry_run": true}); code != 0 {
		t.Fatalf("first execute exited %d", code)
	}
	if !reflect.DeepEqual(payloads[0]["units"], ft) || payloads[0]["dry_run"] != true {
		t.Fatalf("first payload = %v", payloads[0])
	}
	steps, err := runjournal.Read("demo")
	if err != nil || len(steps) != 2 {
		t.Fatalf("journal = %+v, %v", steps, err)
	}
	recorded := steps[1]
	if !reflect.DeepEqual(recorded.Units, ft) || recorded.Extra["dry_run"] != true || recorded.DocumentTitle != "A.rvt" {
		t.Fatalf("recorded step = %+v", recorded)
	}

	continueSend := makeSend(srv.URL, globalOptions{runID: "demo"})
	resendCtx := context.WithValue(ctx, client.UnitsKey{}, client.UnitsOverride{Spec: recorded.Units})
	resendCtx = context.WithValue(resendCtx, client.ResendOfKey{}, recorded.Step)
	if code := continueSend(resendCtx, recorded.Command, map[string]interface{}{"start_x": 0}, recorded.Extra,
		map[string]interface{}{"expected_document": recorded.DocumentTitle}); code != 0 {
		t.Fatalf("resend exited %d", code)
	}
	if !reflect.DeepEqual(payloads[1]["units"], ft) || payloads[1]["dry_run"] != true || payloads[1]["expected_document"] != "A.rvt" {
		t.Fatalf("resent payload = %v, want the recorded units and request fields", payloads[1])
	}

	pinned := makeSend(srv.URL, globalOptions{runID: "demo", units: []string{"length=ft"}})
	bareCtx := context.WithValue(ctx, client.UnitsKey{}, client.UnitsOverride{})
	if code := pinned(bareCtx, "create_wall", nil); code != 0 {
		t.Fatalf("bare execute exited %d", code)
	}
	if units, ok := payloads[2]["units"]; ok {
		t.Fatalf("a step recorded without units was sent with %v", units)
	}

	steps, _ = runjournal.Read("demo")
	if len(steps) != 6 {
		t.Fatalf("journal has %d lines, want 6", len(steps))
	}
	if !reflect.DeepEqual(steps[3].Units, ft) || steps[5].Units != nil {
		t.Fatalf("resent lines = %+v / %+v, want the recorded units and then none", steps[3], steps[5])
	}
}

func TestHintFactsReadsTheOutcomeAfterADeadline(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	auth.SetCacheDir("")
	t.Cleanup(func() { auth.SetCacheDir("") })
	var hits int
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		hits++
		_, _ = w.Write([]byte(`{"task_id":"t1","status":"timeout","outcome":"not_started","late_outcome":{"status":"skipped","outcome":"not_started"}}`))
	}))
	defer srv.Close()
	ctx := context.Background()

	deadline := client.NewSseClient(srv.URL)
	deadline.LastTaskID = "t1"
	deadline.LastStatus = "timeout"
	facts := hintFacts(ctx, deadline, srv.URL, client.ExitTimeout, true)
	if hits != 1 || facts.TaskOutcome != "not_started" {
		t.Fatalf("facts = %+v after %d lookups, want the recorded not_started", facts, hits)
	}
	if action, ok := nextaction.Hint(client.ExitTimeout, facts); !ok || action.Do != nextaction.DoResend {
		t.Fatalf("hint = %+v, want resend", action)
	}

	running := client.NewSseClient(srv.URL)
	running.LastTaskID = "t1"
	running.LastOutcome = "unknown"
	if facts = hintFacts(ctx, running, srv.URL, client.ExitTimeout, true); hits != 1 || facts.TaskOutcome != "unknown" {
		t.Fatalf("a remembered outcome must not be looked up: %+v after %d lookups", facts, hits)
	}

	done := client.NewSseClient(srv.URL)
	done.LastTaskID = "t1"
	if facts = hintFacts(ctx, done, srv.URL, client.ExitSuccess, true); hits != 1 || facts.TaskOutcome != "" {
		t.Fatalf("only a deadline is looked up: %+v after %d lookups", facts, hits)
	}
}
