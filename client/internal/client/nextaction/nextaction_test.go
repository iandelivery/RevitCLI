package nextaction

import "testing"

func TestDecideRows(t *testing.T) {
	running := Facts{TaskID: "t1", TaskStatus: StatusRunning, UiState: UiStateRunning}
	cases := []struct {
		name  string
		facts Facts
		want  Action
	}{
		{"health refused", Facts{HealthRefused: true},
			Action{DoListInstances, "revit-cli list", ExitConnect}},
		{"several instances, none pinned", Facts{InstanceCount: 2},
			Action{DoPinInstance, "revit-cli list, then --pid <n>", ExitConnect}},
		{"pending behind another task", Facts{TaskID: "t1", TaskStatus: StatusPending, UiState: UiStateRunning},
			Action{DoSkipOrWait, "revit-cli task skip t1", ExitNotStarted}},
		{"running, pump alive", running,
			Action{DoWaitForTask, "revit-cli task t1 --wait 60", ExitTimeout}},
		{"running, unresponsive", Facts{TaskID: "t1", TaskStatus: StatusRunning, UiState: UiStateUnresponsive, PumpMs: 90000},
			Action{DoHostUnresponsive, "", ExitUnresponsive}},
		{"dialog covered by a rule", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser, Dialog: DialogCovered, AnsweredBy: "rule"},
			Action{DoAnsweredByBridge, "", ExitSuccess}},
		{"dialog held open", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser, Dialog: DialogHoldOpen, DecisionID: "d1", DecisionKind: KindDialog},
			Action{DoDecide, "revit-cli decide d1 <choice> or revit-cli task answer t1 --button <b>", ExitWaitingHuman}},
		{"destructive without a grant", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser, DecisionID: "d2", DecisionKind: KindDestructive},
			Action{DoHumanDecides, "revit-cli decide d2 <choice>", ExitWaitingHuman}},
		{"foreign window", Facts{Dialog: DialogForeign},
			Action{DoHumanClosesWindow, "", ExitWaitingHuman}},
		{"waiting for user", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser},
			Action{DoWaitForHuman, "revit-cli wait --human", ExitWaitingHuman}},
		{"agent restarted", Facts{RunID: "r1", OpenSteps: 2},
			Action{DoResumeRun, "revit-cli run resume r1", ExitSuccess}},
		{"bridge instance changed", Facts{RunID: "r1", BridgeInstanceID: "b2", JournalInstanceID: "b1"},
			Action{DoBridgeRestarted, "revit-cli run resume r1", ExitSuccess}},
		{"write with unknown outcome", Facts{TaskID: "t1", TaskStatus: StatusFailed, TaskOutcome: OutcomeUnknown, Write: true},
			Action{DoReadBack, "revit-cli task t1", ExitCommandFail}},
		{"failed and rolled back", Facts{TaskID: "t1", TaskStatus: StatusFailed, TaskOutcome: OutcomeRolledBack},
			Action{DoFixInput, "revit-cli failures", ExitCommandFail}},
		{"completed with an empty receipt", Facts{TaskID: "t1", TaskStatus: StatusCompleted, ReceiptPresent: true, ReceiptEmpty: true},
			Action{DoNoOp, "", ExitSuccess}},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := Decide(tc.facts); got != tc.want {
				t.Fatalf("Decide() = %+v, want %+v", got, tc.want)
			}
		})
	}
}

func TestDecideZeroFactsIsReady(t *testing.T) {
	if got := Decide(Facts{}); got != (Action{DoReady, "", ExitSuccess}) {
		t.Fatalf("zero Facts = %+v, want ready/0", got)
	}
}

func TestDecideFirstRowWins(t *testing.T) {
	cases := []struct {
		name  string
		facts Facts
		want  string
	}{
		{"unresponsive beats pump alive", Facts{TaskID: "t1", TaskStatus: StatusRunning, UiState: UiStateUnresponsive, PumpMs: 0}, DoHostUnresponsive},
		{"pending beats running host", Facts{TaskID: "t1", TaskStatus: StatusPending, UiState: UiStateRunning}, DoSkipOrWait},
		{"health refused beats everything", Facts{HealthRefused: true, InstanceCount: 3, TaskID: "t1", TaskStatus: StatusPending, Dialog: DialogHoldOpen, DecisionID: "d1", Write: true, TaskOutcome: OutcomeUnknown}, DoListInstances},
		{"unpinned instances beat a pending task", Facts{InstanceCount: 2, TaskID: "t1", TaskStatus: StatusPending}, DoPinInstance},
		{"a pinned instance judges the task", Facts{InstanceCount: 2, Pinned: true, TaskID: "t1", TaskStatus: StatusPending}, DoSkipOrWait},
		{"a covered dialog beats the hold", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser, Dialog: DialogCovered, AnsweredBy: "rule", DecisionID: "d1", DecisionKind: KindDialog}, DoAnsweredByBridge},
		{"a hold beats a pending decision", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser, Dialog: DialogHoldOpen, DecisionID: "d1", DecisionKind: KindDialog}, DoDecide},
		{"a destructive decision beats waiting", Facts{TaskID: "t1", TaskStatus: StatusWaitingForUser, DecisionID: "d1", DecisionKind: KindDestructive}, DoHumanDecides},
		{"waiting for user beats completed", Facts{TaskID: "t1", TaskStatus: StatusCompleted, TaskOutcome: OutcomeApplied, UiState: UiStateWaitingForUser}, DoWaitForHuman},
		{"a waiting refusal beats failed", Facts{TaskID: "t1", TaskStatus: StatusFailed, TaskOutcome: OutcomeNotStarted, ErrorCode: ErrorCodeWaitingForUser}, DoWaitForHuman},
		{"rolled back beats empty receipt", Facts{TaskID: "t1", TaskStatus: StatusFailed, TaskOutcome: OutcomeRolledBack, ReceiptEmpty: true}, DoFixInput},
		{"lost write reads back", Facts{TaskID: "t1", TaskStatus: StatusLost, TaskOutcome: OutcomeUnknown, Write: true}, DoReadBack},
		{"lost read is fixed input", Facts{TaskID: "t1", TaskStatus: StatusLost, TaskOutcome: OutcomeUnknown}, DoFixInput},
		{"timeout while pending is not started", Facts{TaskID: "t1", TaskStatus: StatusTimeout, TaskOutcome: OutcomeNotStarted}, DoSkipOrWait},
		{"timeout while running waits", Facts{TaskID: "t1", TaskStatus: StatusTimeout, TaskOutcome: OutcomeUnknown}, DoWaitForTask},
		{"timeout unknown write still waits for the late outcome", Facts{TaskID: "t1", TaskStatus: StatusTimeout, TaskOutcome: OutcomeUnknown, Write: true}, DoWaitForTask},
		{"open steps beat a changed instance", Facts{RunID: "r1", OpenSteps: 1, BridgeInstanceID: "b2", JournalInstanceID: "b1"}, DoResumeRun},
		{"same instance is not a restart", Facts{RunID: "r1", BridgeInstanceID: "b1", JournalInstanceID: "b1"}, DoReady},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := Decide(tc.facts); got.Do != tc.want {
				t.Fatalf("Decide().Do = %q, want %q (%+v)", got.Do, tc.want, got)
			}
		})
	}
}

func TestDialogStatePrecedence(t *testing.T) {
	cases := []struct {
		source, inCommand, answeredBy string
		want                          string
	}{
		{"", "", "", DialogNone},
		{"event", "", "", DialogHoldOpen},
		{"probe", "doc_save", "", DialogHoldOpen},
		{"probe", "", "", DialogForeign},
		{"event", "doc_save", "rule", DialogCovered},
		{"probe", "", "declared", DialogCovered},
	}
	for _, tc := range cases {
		if got := DialogState(tc.source, tc.inCommand, tc.answeredBy); got != tc.want {
			t.Errorf("DialogState(%q, %q, %q) = %q, want %q", tc.source, tc.inCommand, tc.answeredBy, got, tc.want)
		}
	}
}

func TestHint(t *testing.T) {
	cases := []struct {
		name   string
		exit   int
		facts  Facts
		want   Action
		wantOK bool
	}{
		{"instance failure", ExitConnect, Facts{}, Action{DoListInstances, "revit-cli list", ExitConnect}, true},
		{"timeout of a running write", ExitTimeout, Facts{TaskID: "t1", TaskOutcome: OutcomeUnknown, Write: true}, Action{DoWaitForTask, "revit-cli task t1 --wait 60", ExitTimeout}, true},
		{"deadline on a pending task", ExitTimeout, Facts{TaskID: "t1", TaskOutcome: OutcomeNotStarted}, Action{DoSkipOrWait, "revit-cli task skip t1", ExitNotStarted}, true},
		{"unknown write", ExitCommandFail, Facts{TaskID: "t1", TaskOutcome: OutcomeUnknown, Write: true}, Action{DoReadBack, "revit-cli task t1", ExitCommandFail}, true},
		{"rolled back", ExitCommandFail, Facts{TaskID: "t1", TaskOutcome: OutcomeRolledBack, Write: true}, Action{DoFixInput, "revit-cli failures", ExitCommandFail}, true},
		{"waiting refusal", ExitCommandFail, Facts{TaskID: "t1", TaskOutcome: OutcomeNotStarted, ErrorCode: ErrorCodeWaitingForUser, Write: true}, Action{DoWaitForHuman, "revit-cli wait --human", ExitWaitingHuman}, true},
		{"destructive refusal", ExitCommandFail, Facts{TaskID: "t1", TaskOutcome: OutcomeNotStarted, ErrorCode: ErrorCodeDestructiveNeedsHuman, Write: true}, Action{DoHumanDecides, "revit-cli decide <id> <choice>", ExitWaitingHuman}, true},
		{"success names nothing", ExitSuccess, Facts{TaskID: "t1"}, Action{}, false},
		{"usage names nothing", ExitUsage, Facts{TaskID: "t1"}, Action{}, false},
		{"host unresponsive names nothing", ExitUnresponsive, Facts{TaskID: "t1"}, Action{}, false},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got, ok := Hint(tc.exit, tc.facts)
			if ok != tc.wantOK || got != tc.want {
				t.Fatalf("Hint(%d, %+v) = %+v, %v; want %+v, %v", tc.exit, tc.facts, got, ok, tc.want, tc.wantOK)
			}
		})
	}
}

func TestHintLine(t *testing.T) {
	if got := HintLine(Action{DoWaitForTask, "revit-cli task t1 --wait 60", ExitTimeout}); got != "next_action: wait_for_task | revit-cli task t1 --wait 60" {
		t.Fatalf("HintLine = %q", got)
	}
	if got := HintLine(Action{DoHumanClosesWindow, "", ExitWaitingHuman}); got != "next_action: human_closes_window" {
		t.Fatalf("HintLine without a command = %q", got)
	}
}
