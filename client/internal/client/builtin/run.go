package builtin

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"net/url"
	"os"
	"time"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/nextaction"
	"revit-cli/internal/client/runjournal"
)

// RunHandler reads a run journal, plans what a resume does with its open
// steps, or executes from there: `run journal <id>` prints the journal,
// `run resume <id>` is read-only and names the next step with the exit
// code of the contract's table, and `run continue <id>` resends the steps
// the bridge never started until one needs the agent.
type RunHandler struct {
	BaseURL string
	Client  *http.Client
}

func (RunHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "run",
		Description: "Read a run journal, plan its resume, or continue it",
		Usage:       "run <journal|resume|continue> <run_id>",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe run journal demo-run",
			"revit-cli.exe run resume demo-run",
			"revit-cli.exe run continue demo-run",
		},
	}
}

func (h RunHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	sub, rest := abstractions.FirstPositional(args)
	if sub != "journal" && sub != "resume" && sub != "continue" {
		printErr("Error: run sub-command required (journal, resume, continue)")
		return 1
	}
	runID, _ := abstractions.FirstPositional(rest)
	if runID == "" || !runjournal.ValidRunID(runID) {
		printErr(fmt.Errorf("Error: run needs a run id of 1 to 64 letters, digits, dots, underscores or dashes, got %q", runID).Error())
		return 1
	}
	switch sub {
	case "journal":
		return h.journal(runID)
	case "resume":
		plan, err := h.plan(ctx, runID)
		if err != nil {
			printErr("Error: " + err.Error())
			return planExit(err)
		}
		printPlan(runID, plan)
		return plan.Exit
	default:
		return h.continueRun(ctx, runID, send)
	}
}

// bridgeUnreachable marks a plan failure that means the bridge could not
// be asked at all, so the caller exits 2 instead of 1.
type bridgeUnreachable struct{ err error }

func (e *bridgeUnreachable) Error() string { return e.err.Error() }

func (e *bridgeUnreachable) Unwrap() error { return e.err }

// planExit is the exit code of a failed plan: 2 when the bridge could not
// be asked, 1 for anything else, such as a journal the planner cannot read.
func planExit(err error) int {
	var unreachable *bridgeUnreachable
	if errors.As(err, &unreachable) {
		return client.ExitConnect
	}
	return 1
}

func (h RunHandler) journal(runID string) int {
	steps, err := runjournal.Read(runID)
	if err != nil {
		printErr("Error: " + err.Error())
		return 1
	}
	if len(steps) == 0 {
		printErr(fmt.Sprintf("Error: no journal for run %s at %s", runID, runjournal.Path(runID)))
		return 1
	}
	printJSON(steps)
	return 0
}

// plan reads the journal, asks the bridge for every open step and returns
// what a resume does with each. The bridge instance the host publishes
// now flags the steps an earlier instance left open.
func (h RunHandler) plan(ctx context.Context, runID string) (*runjournal.Plan, error) {
	steps, err := runjournal.Read(runID)
	if err != nil {
		return nil, err
	}
	if len(steps) == 0 {
		return nil, fmt.Errorf("no journal for run %s at %s", runID, runjournal.Path(runID))
	}
	host, err := client.FetchHost(ctx, h.Client, h.BaseURL)
	if err != nil {
		return nil, &bridgeUnreachable{fmt.Errorf("cannot read the host of %s: %v", h.BaseURL, err)}
	}
	lookup := func(s runjournal.Step) (runjournal.Live, error) {
		if s.TaskID == "" && s.RequestID == "" {
			return runjournal.Live{}, nil
		}
		path := "/api/task?request_id=" + url.QueryEscape(s.RequestID)
		if s.TaskID != "" {
			path = "/api/task/" + url.PathEscape(s.TaskID)
		}
		var task taskPayload
		err := getJSON(ctx, h.Client, h.BaseURL, path, &task)
		if isNotFound(err) {
			return runjournal.Live{}, nil
		}
		if err != nil {
			return runjournal.Live{}, &bridgeUnreachable{err}
		}
		live := runjournal.Live{Found: true}
		live.Status, live.Outcome = task.settled()
		_, receipt := task.answers()
		if len(receipt) > 0 && string(receipt) != "null" {
			var r receiptPayload
			if json.Unmarshal(receipt, &r) == nil {
				live.ReceiptEmpty = r.empty()
			}
		}
		return live, nil
	}
	plan, err := runjournal.PlanResume(steps, host.BridgeInstanceID, lookup, newRequestID)
	if err != nil {
		return nil, fmt.Errorf("cannot plan run %s: %w", runID, err)
	}
	return &plan, nil
}

// continueRun executes from the next step: every step that only needs a
// resend runs in order with a new request id, the parameters, units,
// top-level request fields and document it was recorded against, until a
// step needs the agent or a command fails.
func (h RunHandler) continueRun(ctx context.Context, runID string, send abstractions.SendCommandFunc) int {
	resent := map[int]bool{}
	for {
		plan, err := h.plan(ctx, runID)
		if err != nil {
			printErr("Error: " + err.Error())
			return planExit(err)
		}
		printPlan(runID, plan)
		if plan.Next == nil {
			return 0
		}
		next := *plan.Next
		if next.Disposition != runjournal.DispositionResend && next.ResendRequestID == "" {
			return plan.Exit
		}
		if resent[next.Step] {
			printErr(fmt.Sprintf("Error: step %d of run %s did not record a new journal line; stopping", next.Step, runID))
			return 1
		}
		resent[next.Step] = true
		if code := h.resend(ctx, runID, next, send); code != 0 {
			return code
		}
	}
}

func (h RunHandler) resend(ctx context.Context, runID string, step runjournal.Step, send abstractions.SendCommandFunc) int {
	var params map[string]interface{}
	if len(step.Parameters) > 0 {
		if err := json.Unmarshal(step.Parameters, &params); err != nil {
			printErr(fmt.Sprintf("Error: step %d of run %s has parameters the client cannot read: %v", step.Step, runID, err))
			return 1
		}
	}
	var extra []map[string]interface{}
	if len(step.Extra) > 0 {
		extra = append(extra, step.Extra)
	}
	if step.DocumentTitle != "" {
		extra = append(extra, map[string]interface{}{"expected_document": step.DocumentTitle})
	}
	stepCtx := context.WithValue(ctx, client.RequestIDKey{}, step.ResendRequestID)
	stepCtx = context.WithValue(stepCtx, client.RunIDKey{}, runID)
	stepCtx = context.WithValue(stepCtx, client.ResendOfKey{}, step.Step)
	stepCtx = context.WithValue(stepCtx, client.UnitsKey{}, client.UnitsOverride{Spec: step.Units})
	fmt.Fprintf(os.Stderr, "Resending step %d: %s (request id %s)\n", step.Step, step.Command, step.ResendRequestID)
	return send(stepCtx, step.Command, params, extra...)
}

func printPlan(runID string, plan *runjournal.Plan) {
	steps := make([]map[string]interface{}, 0, len(plan.Steps))
	for _, s := range plan.Steps {
		step := map[string]interface{}{
			"step":       s.Step,
			"command":    s.Command,
			"request_id": s.RequestID,
			"task_id":    s.TaskID,
			"status":     s.Status,
			"outcome":    s.Outcome,
			"exit_code":  s.ExitCode,
			"write":      s.Write,
		}
		if s.Disposition != "" {
			step["disposition"] = s.Disposition
		}
		if s.ResendRequestID != "" {
			step["resend_request_id"] = s.ResendRequestID
		}
		steps = append(steps, step)
	}
	out := map[string]interface{}{
		"run_id":           runID,
		"bridge_restarted": plan.BridgeRestarted,
		"steps":            steps,
		"next_step":        nil,
		"next_action":      nil,
		"exit_code":        plan.Exit,
	}
	if plan.Next != nil {
		action := planAction(plan.Next)
		out["next_step"] = map[string]interface{}{
			"step":        plan.Next.Step,
			"command":     plan.Next.Command,
			"task_id":     plan.Next.TaskID,
			"status":      plan.Next.Status,
			"outcome":     plan.Next.Outcome,
			"disposition": plan.Next.Disposition,
		}
		out["next_action"] = map[string]interface{}{"do": action.Do, "run": action.Run}
	}
	printJSON(out)
}

// planAction names what the agent does with the next step: the table's
// action for a step still open or read back, and a resend otherwise.
func planAction(s *runjournal.Step) nextaction.Action {
	switch s.Disposition {
	case runjournal.DispositionReadBack:
		return nextaction.Decide(nextaction.Facts{TaskID: s.TaskID, TaskStatus: nextaction.StatusLost, Write: true})
	case runjournal.DispositionLost:
		if s.Write {
			return nextaction.Decide(nextaction.Facts{TaskID: s.TaskID, TaskStatus: nextaction.StatusLost, Write: true})
		}
	case runjournal.DispositionOpen:
		return nextaction.Decide(nextaction.Facts{TaskID: s.TaskID, TaskStatus: s.Status, TaskOutcome: s.Outcome, Write: s.Write})
	}
	return nextaction.Action{Do: "resend", Run: fmt.Sprintf("revit-cli run continue %s", s.RunID)}
}

func newRequestID() string {
	b := make([]byte, 4)
	if _, err := rand.Read(b); err != nil {
		return fmt.Sprintf("%d", time.Now().UnixNano())
	}
	return hex.EncodeToString(b)
}
