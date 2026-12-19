// Package nextaction is the agent contract of the revit-cli client. One
// table maps the facts a caller gathers to the one next action and its
// exit code. The table is read top to bottom and the first row that
// matches wins. The next builtin and the execute path share it.
package nextaction

// Exit codes of the contract: 0 success, 1 usage error, 2 unreachable or
// auth refused, 3 timed out and the command still runs, 4 failed, rolled
// back or an unknown outcome, 5 waiting for a human, 6 not started, 7 host
// unresponsive.
const (
	ExitSuccess      = 0
	ExitUsage        = 1
	ExitConnect      = 2
	ExitTimeout      = 3
	ExitCommandFail  = 4
	ExitWaitingHuman = 5
	ExitNotStarted   = 6
	ExitUnresponsive = 7
)

// Dialog states of Facts.Dialog.
const (
	DialogNone     = "none"
	DialogCovered  = "covered"
	DialogHoldOpen = "hold_open"
	DialogForeign  = "foreign"
)

// Task status wire names.
const (
	StatusPending        = "pending"
	StatusRunning        = "running"
	StatusWaitingForUser = "waiting_for_user"
	StatusCompleted      = "completed"
	StatusFailed         = "failed"
	StatusTimeout        = "timeout"
	StatusLost           = "lost"
)

// Task outcome wire names.
const (
	OutcomeApplied    = "applied"
	OutcomeRolledBack = "rolled_back"
	OutcomeNotStarted = "not_started"
	OutcomeUnknown    = "unknown"
)

// Host ui_state and error codes the table reads.
const (
	UiStateRunning                 = "running"
	UiStateUnresponsive            = "unresponsive"
	UiStateWaitingForUser          = "waiting_for_user"
	ErrorCodeWaitingForUser        = "host_waiting_for_user"
	ErrorCodeDestructiveNeedsHuman = "destructive_needs_human"
	KindDialog                     = "dialog"
	KindDestructive                = "destructive"
)

// The Do codes of Action.
const (
	DoReady             = "ready"
	DoListInstances     = "list_instances"
	DoPinInstance       = "pin_instance"
	DoSkipOrWait        = "skip_or_wait"
	DoResend            = "resend"
	DoWaitForTask       = "wait_for_task"
	DoHostUnresponsive  = "host_unresponsive"
	DoAnsweredByBridge  = "answered_by_bridge"
	DoDecide            = "decide"
	DoHumanDecides      = "human_decides"
	DoHumanClosesWindow = "human_closes_window"
	DoWaitForHuman      = "wait_for_human"
	DoResumeRun         = "resume_run"
	DoBridgeRestarted   = "bridge_restarted"
	DoReadBack          = "read_back"
	DoFixInput          = "fix_input"
	DoNoOp              = "no_op"
)

// Facts is what the agent sees. The zero value is a host at rest.
type Facts struct {
	HealthRefused     bool     `json:"health_refused"`
	InstanceCount     int      `json:"instance_count"`
	Pinned            bool     `json:"pinned"`
	TaskID            string   `json:"task_id,omitempty"`
	TaskStatus        string   `json:"task_status,omitempty"`
	TaskOutcome       string   `json:"task_outcome,omitempty"`
	UiState           string   `json:"ui_state,omitempty"`
	PumpMs            int      `json:"pump_ms,omitempty"`
	Dialog            string   `json:"dialog,omitempty"`
	DialogDestructive bool     `json:"dialog_destructive,omitempty"`
	AnsweredBy        string   `json:"answered_by,omitempty"`
	DecisionID        string   `json:"decision_id,omitempty"`
	DecisionKind      string   `json:"decision_kind,omitempty"`
	DecisionOptions   []string `json:"decision_options,omitempty"`
	ReceiptPresent    bool     `json:"receipt_present,omitempty"`
	ReceiptEmpty      bool     `json:"receipt_empty,omitempty"`
	Write             bool     `json:"write,omitempty"`
	ErrorCode         string   `json:"error_code,omitempty"`
	BridgeInstanceID  string   `json:"bridge_instance_id,omitempty"`
	JournalInstanceID string   `json:"journal_instance_id,omitempty"`
	RunID             string   `json:"run_id,omitempty"`
	OpenSteps         int      `json:"open_steps,omitempty"`
}

// Action is the one next action: Do, a stable snake_case code; Run, the
// command text of the table's right column, empty when the row has none;
// Exit, the exit code of the row.
type Action struct {
	Do   string
	Run  string
	Exit int
}

// Decide returns the first row of the table that matches f.
func Decide(f Facts) Action {
	task := idOr(f.TaskID, "<id>")
	decision := idOr(f.DecisionID, "<id>")
	switch {
	case f.HealthRefused:
		return Action{DoListInstances, "revit-cli list", ExitConnect}
	case f.InstanceCount > 1 && !f.Pinned:
		return Action{DoPinInstance, "revit-cli list, then --pid <n>", ExitConnect}
	case f.TaskStatus == StatusPending:
		return Action{DoSkipOrWait, "revit-cli task skip " + task, ExitNotStarted}
	case f.TaskStatus == StatusTimeout && f.TaskOutcome == OutcomeNotStarted:
		return Action{DoResend, "resend with a new request id", ExitNotStarted}
	case inFlight(f) && f.UiState != UiStateUnresponsive:
		return Action{DoWaitForTask, "revit-cli task " + task + " --wait 60", ExitTimeout}
	case f.UiState == UiStateUnresponsive:
		return Action{DoHostUnresponsive, "", ExitUnresponsive}
	case f.Dialog == DialogCovered:
		return Action{DoAnsweredByBridge, "", ExitSuccess}
	case f.Dialog == DialogHoldOpen || (f.DecisionID != "" && f.DecisionKind == KindDialog):
		return Action{DoDecide, "revit-cli decide " + decision + " <choice> or revit-cli task answer " + task + " --button <b>", ExitWaitingHuman}
	case f.DialogDestructive || (f.DecisionID != "" && f.DecisionKind == KindDestructive) || f.ErrorCode == ErrorCodeDestructiveNeedsHuman:
		return Action{DoHumanDecides, "revit-cli decide " + decision + " <choice>", ExitWaitingHuman}
	case f.Dialog == DialogForeign:
		return Action{DoHumanClosesWindow, "", ExitWaitingHuman}
	case f.TaskStatus == StatusWaitingForUser || f.UiState == UiStateWaitingForUser || f.ErrorCode == ErrorCodeWaitingForUser || f.DecisionID != "":
		return Action{DoWaitForHuman, "revit-cli wait --human", ExitWaitingHuman}
	case f.RunID != "" && f.OpenSteps > 0:
		return Action{DoResumeRun, "revit-cli run resume " + f.RunID, ExitSuccess}
	case f.BridgeInstanceID != "" && f.JournalInstanceID != "" && f.BridgeInstanceID != f.JournalInstanceID:
		return Action{DoBridgeRestarted, "revit-cli run resume " + idOr(f.RunID, "<run_id>"), ExitSuccess}
	case f.Write && (f.TaskOutcome == OutcomeUnknown || f.TaskStatus == StatusLost):
		return Action{DoReadBack, "revit-cli task " + task, ExitCommandFail}
	case f.TaskStatus == StatusFailed || f.TaskStatus == StatusLost || f.TaskOutcome == OutcomeRolledBack:
		return Action{DoFixInput, "revit-cli failures", ExitCommandFail}
	case f.TaskStatus == StatusCompleted && f.ReceiptEmpty:
		return Action{DoNoOp, "", ExitSuccess}
	}
	return Action{DoReady, "", ExitSuccess}
}

// inFlight reports whether the task is still running on the main thread:
// running now, or timed out after the command started so only a late
// outcome can tell what Revit did.
func inFlight(f Facts) bool {
	switch f.TaskStatus {
	case StatusRunning:
		return true
	case StatusTimeout:
		return f.TaskOutcome == "" || f.TaskOutcome == OutcomeUnknown
	}
	return false
}

// DialogState classifies the host's dialog. A rule or a declared answer
// that already covered it wins, then a hold the bridge keeps open for an
// answer, which keeps the event as its source, then a window only the
// probe saw. An empty source means no dialog.
func DialogState(source, answeredBy string) string {
	switch {
	case source == "":
		return DialogNone
	case answeredBy != "":
		return DialogCovered
	case source == "event":
		return DialogHoldOpen
	}
	return DialogForeign
}

// Hint returns the action the execute path names after a dynamic command
// or raw exited with code. Only exit 2, 3 and 4 name one.
func Hint(exit int, f Facts) (Action, bool) {
	switch exit {
	case ExitConnect:
		return Decide(Facts{HealthRefused: true}), true
	case ExitTimeout:
		return Decide(Facts{TaskID: f.TaskID, TaskStatus: StatusTimeout, TaskOutcome: f.TaskOutcome, UiState: f.UiState, Write: f.Write}), true
	case ExitCommandFail:
		return Decide(Facts{TaskID: f.TaskID, TaskStatus: StatusFailed, TaskOutcome: f.TaskOutcome, ErrorCode: f.ErrorCode, Write: f.Write}), true
	}
	return Action{}, false
}

// HintLine is the one stderr line the execute path prints for a.
func HintLine(a Action) string {
	if a.Run == "" {
		return "next_action: " + a.Do
	}
	return "next_action: " + a.Do + " | " + a.Run
}

func idOr(id, placeholder string) string {
	if id == "" {
		return placeholder
	}
	return id
}
