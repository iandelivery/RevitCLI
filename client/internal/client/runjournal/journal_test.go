package runjournal

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"

	"revit-cli/internal/client/nextaction"
)

func TestAppendNumbersAndReadsSteps(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	if got := Dir(); !strings.HasSuffix(filepath.ToSlash(got), "/runs") {
		t.Fatalf("Dir() = %q, want it to end in runs", got)
	}

	first, err := Append(Step{RunID: "run-1", Command: "get_elements", RequestID: "aaaa1111", TaskID: "t1", Status: "completed", ExitCode: 0})
	if err != nil {
		t.Fatal(err)
	}
	second, err := Append(Step{RunID: "run-1", Command: "create_wall", Parameters: json.RawMessage(`{"start_x":0}`), RequestID: "bbbb2222", Status: "running", ExitCode: 3, Write: true})
	if err != nil {
		t.Fatal(err)
	}
	if first.Step != 1 || second.Step != 2 {
		t.Fatalf("step numbers = %d, %d; want 1, 2", first.Step, second.Step)
	}
	if first.Timestamp == "" {
		t.Fatal("Append left the timestamp empty")
	}

	steps, err := Read("run-1")
	if err != nil {
		t.Fatal(err)
	}
	if len(steps) != 2 {
		t.Fatalf("Read = %d steps, want 2", len(steps))
	}
	if steps[0].Command != "get_elements" || steps[0].TaskID != "t1" || steps[0].Step != 1 {
		t.Fatalf("first step = %+v", steps[0])
	}
	if steps[1].Command != "create_wall" || string(steps[1].Parameters) != `{"start_x":0}` || !steps[1].Write {
		t.Fatalf("second step = %+v", steps[1])
	}

	data, err := os.ReadFile(Path("run-1"))
	if err != nil {
		t.Fatal(err)
	}
	if !strings.HasSuffix(string(data), "\n") || strings.Contains(string(data), "\r") {
		t.Fatalf("journal must be LF lines that end in a newline: %q", data)
	}
}

func TestAppendConcurrentlyProducesWholeLines(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	const writers, each = 8, 25
	var wg sync.WaitGroup
	nums := make(chan int, writers*each)
	for w := 0; w < writers; w++ {
		wg.Add(1)
		go func(w int) {
			defer wg.Done()
			for i := 0; i < each; i++ {
				s, err := Append(Step{RunID: "concurrent", Command: fmt.Sprintf("cmd_%d_%d", w, i), RequestID: "req"})
				if err != nil {
					t.Errorf("Append: %v", err)
					return
				}
				nums <- s.Step
			}
		}(w)
	}
	wg.Wait()
	close(nums)

	seen := map[int]bool{}
	for n := range nums {
		if seen[n] {
			t.Fatalf("step number %d handed out twice", n)
		}
		seen[n] = true
	}
	if len(seen) != writers*each {
		t.Fatalf("%d distinct step numbers, want %d", len(seen), writers*each)
	}

	steps, err := Read("concurrent")
	if err != nil {
		t.Fatal(err)
	}
	if len(steps) != writers*each {
		t.Fatalf("Read = %d whole steps, want %d", len(steps), writers*each)
	}
	data, _ := os.ReadFile(Path("concurrent"))
	if n := strings.Count(string(data), "\n"); n != writers*each {
		t.Fatalf("%d lines in the journal, want %d", n, writers*each)
	}
	for i, s := range steps {
		if s.Step != i+1 {
			t.Fatalf("step %d is numbered %d", i+1, s.Step)
		}
	}
}

func TestReadSkipsATornLastLineAndReportsBadIDs(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	if err := os.MkdirAll(Dir(), 0o755); err != nil {
		t.Fatal(err)
	}
	content := `{"timestamp":"2026-12-19T00:00:00Z","run_id":"torn","step":1,"command":"ping","exit_code":0}` + "\n" +
		`{"timestamp":"2026-12-19T00:00:01Z","run_id":"torn","step":2,"comm`
	if err := os.WriteFile(Path("torn"), []byte(content), 0o644); err != nil {
		t.Fatal(err)
	}
	steps, err := Read("torn")
	if err != nil {
		t.Fatal(err)
	}
	if len(steps) != 1 || steps[0].Command != "ping" {
		t.Fatalf("Read = %+v, want the one whole step", steps)
	}

	if _, err := Append(Step{RunID: "torn", Command: "ping"}); err != nil {
		t.Fatal(err)
	}
	steps, _ = Read("torn")
	if len(steps) != 2 || steps[1].Step != 2 {
		t.Fatalf("after the append Read = %+v, want the torn line replaced by step 2", steps)
	}

	steps, err = Read("missing")
	if err != nil || steps != nil {
		t.Fatalf("Read of a missing run = %+v, %v; want nil, nil", steps, err)
	}
	for _, bad := range []string{"", "..", "../x", "a/b", `a\b`, "run id", "x" + strings.Repeat("y", 70)} {
		if ValidRunID(bad) {
			t.Errorf("ValidRunID(%q) accepted", bad)
		}
		if _, err := Read(bad); err == nil {
			t.Errorf("Read(%q) accepted an invalid id", bad)
		}
	}
	for _, good := range []string{"r1", "run-2026_12", "a.b", "A"} {
		if !ValidRunID(good) {
			t.Errorf("ValidRunID(%q) refused", good)
		}
	}
}

func TestPlan(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	live := map[string]Live{
		"req-done":     {Found: true, Status: nextaction.StatusCompleted, Outcome: nextaction.OutcomeApplied},
		"req-failed":   {Found: true, Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeRolledBack},
		"req-running":  {Found: true, Status: nextaction.StatusRunning},
		"req-pending":  {Found: true, Status: nextaction.StatusPending},
		"req-waiting":  {Found: true, Status: nextaction.StatusWaitingForUser},
		"req-notstart": {Found: true, Status: nextaction.StatusTimeout, Outcome: nextaction.OutcomeNotStarted},
		"req-lost":     {Found: true, Status: nextaction.StatusLost, Outcome: nextaction.OutcomeUnknown},
	}
	lookup := func(s Step) (Live, error) { return live[s.RequestID], nil }
	nextID := func() string { return "new" }
	steps := []Step{
		{Step: 1, Command: "get_elements", RequestID: "req-done", TaskID: "t1", Status: nextaction.StatusCompleted, ExitCode: 0},
		{Step: 2, Command: "create_wall", RequestID: "req-failed", TaskID: "t2", Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeRolledBack, ExitCode: 4, Write: true},
		{Step: 3, Command: "create_wall", RequestID: "req-unknown", TaskID: "t3", Status: nextaction.StatusRunning, ExitCode: 3, Write: true, BridgeInstanceID: "b1"},
		{Step: 4, Command: "create_wall", RequestID: "req-notstart", TaskID: "t4", Status: nextaction.StatusTimeout, Outcome: nextaction.OutcomeNotStarted, ExitCode: 3, Write: true},
		{Step: 5, Command: "get_elements", RequestID: "req-missing", Status: nextaction.StatusRunning, ExitCode: 2},
		{Step: 6, Command: "get_elements", RequestID: "req-pending", TaskID: "t6", Status: nextaction.StatusPending, ExitCode: 3},
	}
	live["req-unknown"] = Live{Found: true, Status: nextaction.StatusTimeout, Outcome: nextaction.OutcomeUnknown}

	plan, err := PlanResume(steps, "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.BridgeRestarted {
		t.Fatal("the same bridge instance is not a restart")
	}
	want := []string{DispositionDone, DispositionDone, DispositionOpen, DispositionResend, DispositionResend, DispositionOpen}
	for i, d := range want {
		if plan.Steps[i].Disposition != d {
			t.Errorf("step %d disposition = %q, want %q", i+1, plan.Steps[i].Disposition, d)
		}
	}
	if plan.Next == nil || plan.Next.Step != 3 {
		t.Fatalf("Next = %+v, want step 3", plan.Next)
	}
	if plan.Exit != nextaction.ExitTimeout {
		t.Fatalf("Exit = %d, want %d (a running write waits for the late outcome)", plan.Exit, nextaction.ExitTimeout)
	}
	if plan.Steps[3].ResendRequestID != "new" || plan.Steps[4].ResendRequestID != "new" {
		t.Error("a resend carries no new request id")
	}
	if plan.Steps[3].Status != nextaction.StatusTimeout || plan.Steps[3].Outcome != nextaction.OutcomeNotStarted {
		t.Error("a resend must keep the recorded facts")
	}

	steps[2].RequestID = "req-lost"
	plan, err = PlanResume(steps, "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.Steps[2].Disposition != DispositionReadBack || plan.Exit != nextaction.ExitCommandFail {
		t.Fatalf("a lost write = %q/%d, want read_back/4", plan.Steps[2].Disposition, plan.Exit)
	}

	plan, err = PlanResume(steps, "b2", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if !plan.BridgeRestarted {
		t.Fatal("a changed bridge instance was not flagged")
	}
	if plan.Steps[2].Disposition != DispositionLost || plan.Exit != nextaction.ExitCommandFail {
		t.Fatalf("a write from the earlier instance = %q/%d, want lost/4", plan.Steps[2].Disposition, plan.Exit)
	}
	if plan.Steps[4].Disposition != DispositionResend {
		t.Fatalf("a step without a recorded instance = %q, want resend", plan.Steps[4].Disposition)
	}
	steps[4].BridgeInstanceID = "b1"
	plan, err = PlanResume(steps, "b2", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.Steps[4].Disposition != DispositionLost || plan.Steps[4].ResendRequestID != "new" {
		t.Fatalf("a read from the earlier instance = %+v, want lost with a new request id", plan.Steps[4])
	}

	delete(live, "req-notstart")
	plan, err = PlanResume(steps[3:4], "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.Steps[0].Disposition != DispositionResend || plan.Exit != nextaction.ExitNotStarted {
		t.Fatalf("a step the bridge never held = %q/%d, want resend/6", plan.Steps[0].Disposition, plan.Exit)
	}

	plan, err = PlanResume(steps[:2], "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.Next != nil || plan.Exit != 0 {
		t.Fatalf("a finished run = %+v/%d, want no next step and 0", plan.Next, plan.Exit)
	}

	failing := func(Step) (Live, error) { return Live{}, os.ErrNotExist }
	if _, err := PlanResume(steps[5:], "b1", failing, nextID); err == nil {
		t.Fatal("a failed lookup was swallowed")
	}

	plan, err = PlanResume(steps[5:], "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.Exit != nextaction.ExitNotStarted {
		t.Fatalf("a pending next step exits %d, want 6", plan.Exit)
	}
}

func TestPlanRefusedStepIsInputToFix(t *testing.T) {
	t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
	live := map[string]Live{
		"req-refused": {Found: true, Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeNotStarted},
	}
	lookup := func(s Step) (Live, error) { return live[s.RequestID], nil }
	nextID := func() string { return "new" }
	steps := []Step{
		{Step: 1, Command: "delete_element", RequestID: "req-refused", TaskID: "t1", Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeNotStarted, ExitCode: 4, Write: true, BridgeInstanceID: "b1"},
	}

	plan, err := PlanResume(steps, "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if plan.Steps[0].Disposition != DispositionOpen {
		t.Fatalf("a refused step = %q, want open (the agent fixes the input)", plan.Steps[0].Disposition)
	}
	if plan.Exit != nextaction.ExitCommandFail {
		t.Fatalf("Exit = %d, want %d (fix_input)", plan.Exit, nextaction.ExitCommandFail)
	}
}

func TestPlanKilledStepKeepsItsSentLine(t *testing.T) {
	live := map[string]Live{
		"req-1": {Found: true, Status: nextaction.StatusCompleted, Outcome: nextaction.OutcomeApplied},
		"req-2": {Found: true, Status: nextaction.StatusWaitingForUser},
	}
	var asked []Step
	lookup := func(s Step) (Live, error) { asked = append(asked, s); return live[s.RequestID], nil }
	nextID := func() string { return "new" }
	steps := []Step{
		{Step: 1, Command: "get_elements", RequestID: "req-1"},
		{Step: 1, Command: "get_elements", RequestID: "req-1", TaskID: "t1", Status: nextaction.StatusCompleted, Outcome: nextaction.OutcomeApplied, ExitCode: 0},
		{Step: 2, Command: "execute_raw", RequestID: "req-2", Write: true},
	}

	plan, err := PlanResume(steps, "b1", lookup, nextID)
	if err != nil {
		t.Fatal(err)
	}
	if len(plan.Steps) != 2 || plan.Steps[0].Disposition != DispositionDone || plan.Steps[1].Disposition != DispositionOpen {
		t.Fatalf("a step counts by its last line and a killed step stays open: %+v", plan.Steps)
	}
	if plan.Next == nil || plan.Next.Step != 2 || plan.Exit != nextaction.ExitWaitingHuman {
		t.Fatalf("next = %+v exit %d, want the parked step 2 and 5", plan.Next, plan.Exit)
	}
	if len(asked) != 1 || asked[0].TaskID != "" || asked[0].RequestID != "req-2" {
		t.Fatalf("the killed step must be asked for by its request id: %+v", asked)
	}

	live["req-2"] = Live{Found: true, Status: nextaction.StatusTimeout, Outcome: nextaction.OutcomeUnknown}
	plan, _ = PlanResume(steps, "b1", lookup, nextID)
	if plan.Exit != nextaction.ExitTimeout || plan.Steps[1].Status != nextaction.StatusTimeout {
		t.Fatalf("a step still running after the client died waits for the task: %+v exit %d", plan.Steps[1], plan.Exit)
	}

	delete(live, "req-2")
	plan, _ = PlanResume(steps, "b1", lookup, nextID)
	if plan.Steps[1].Disposition != DispositionResend || plan.Steps[1].ResendRequestID != "new" || plan.Exit != nextaction.ExitNotStarted {
		t.Fatalf("a step the bridge never held is resent: %+v exit %d", plan.Steps[1], plan.Exit)
	}

	steps = append(steps,
		Step{Step: 3, Command: "execute_raw", RequestID: "req-3", ResendOf: 2, Write: true},
		Step{Step: 3, Command: "execute_raw", RequestID: "req-3", TaskID: "t3", Status: nextaction.StatusCompleted, Outcome: nextaction.OutcomeApplied, ExitCode: 0, ResendOf: 2, Write: true},
	)
	plan, _ = PlanResume(steps, "b1", lookup, nextID)
	if len(plan.Steps) != 3 || plan.Steps[1].Disposition != DispositionDone || plan.Steps[2].Disposition != DispositionDone || plan.Next != nil || plan.Exit != 0 {
		t.Fatalf("a resend replaces its step once and ends the run: %+v exit %d", plan.Steps, plan.Exit)
	}
}

func TestIsOpen(t *testing.T) {
	cases := []struct {
		step Step
		open bool
	}{
		{Step{Status: nextaction.StatusCompleted, Outcome: nextaction.OutcomeApplied}, false},
		{Step{Status: nextaction.StatusCompleted, Outcome: nextaction.OutcomeUnknown}, true},
		{Step{Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeNotStarted}, true},
		{Step{Status: nextaction.StatusFailed}, true},
		{Step{Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeRolledBack}, false},
		{Step{Status: nextaction.StatusFailed, Outcome: nextaction.OutcomeUnknown}, true},
		{Step{Status: nextaction.StatusTimeout, Outcome: nextaction.OutcomeNotStarted}, true},
		{Step{Status: nextaction.StatusTimeout, Outcome: nextaction.OutcomeUnknown}, true},
		{Step{Status: nextaction.StatusRunning}, true},
		{Step{Status: nextaction.StatusPending}, true},
		{Step{Status: nextaction.StatusLost}, true},
		{Step{}, true},
	}
	for _, tc := range cases {
		if got := IsOpen(tc.step); got != tc.open {
			t.Errorf("IsOpen(%+v) = %v, want %v", tc.step, got, tc.open)
		}
	}
}
