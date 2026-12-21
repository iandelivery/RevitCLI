package builtin

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strings"
	"time"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/auth"
	"revit-cli/internal/client/discovery"
	"revit-cli/internal/client/nextaction"
	"revit-cli/internal/instance"
)

// NextHandler gathers the facts of the host, of a task when one is
// named and of the oldest pending decision, prints the one next action
// of the contract's table and exits with its code. Without a task it
// judges the host alone.
type NextHandler struct{}

func (NextHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "next",
		Description: "Name the one next action for the host or a task, with its exit code",
		Usage:       "next [--task <id> | --request-id <id>]",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe next",
			"revit-cli.exe next --task abc123",
			"revit-cli.exe next --request-id 5b2f8d41",
		},
	}
}

func (NextHandler) Handle(ctx context.Context, args []string, _ abstractions.SendCommandFunc) int {
	facts, err := GatherFacts(ctx, args, nil)
	if err != nil {
		printErr("Error: " + err.Error())
		return 1
	}
	action := nextaction.Decide(facts)
	printJSON(map[string]interface{}{
		"exit_code":   action.Exit,
		"next_action": map[string]interface{}{"do": action.Do, "run": action.Run},
		"facts":       facts,
	})
	return action.Exit
}

// Target is the bridge a command will talk to: its URL when one can be
// chosen, whether a flag pinned it and how many instances run.
type Target struct {
	BaseURL string
	Pinned  bool
	Count   int
}

// ResolveTarget applies the --url, --pid and --revit flags without
// exiting: several instances without a pin leave BaseURL empty, so the
// caller can name the pin action instead of failing.
func ResolveTarget(args []string) Target {
	explicit, _ := abstractions.FindArg(args, "--url")
	pid, hasPID := abstractions.GetInt(args, "--pid")
	revit, hasRevit := abstractions.GetInt(args, "--revit")
	t := Target{Pinned: explicit != "" || hasPID || hasRevit}
	if explicit != "" {
		t.BaseURL = strings.TrimRight(explicit, "/")
		return t
	}
	instances := instance.Discover()
	t.Count = len(instances)
	switch {
	case hasPID:
		for _, inst := range instances {
			if inst.Pid == pid {
				t.BaseURL = fmt.Sprintf("http://localhost:%d", inst.Port)
			}
		}
	case hasRevit:
		for _, inst := range instances {
			if inst.Version == revit {
				t.BaseURL = fmt.Sprintf("http://localhost:%d", inst.Port)
				break
			}
		}
	case len(instances) == 1:
		t.BaseURL = fmt.Sprintf("http://localhost:%d", instances[0].Port)
	}
	return t
}

const probeTimeout = 5 * time.Second

// GatherFacts reads GET /api/health, the task when args name one and
// GET /api/decisions?wait=0, and returns the facts the table decides on.
// A health check that cannot be answered is the fact health_refused,
// not an error.
func GatherFacts(ctx context.Context, args []string, httpClient *http.Client) (nextaction.Facts, error) {
	target := ResolveTarget(args)
	facts := nextaction.Facts{InstanceCount: target.Count, Pinned: target.Pinned}
	if target.BaseURL == "" {
		facts.HealthRefused = target.Pinned || target.Count == 0
		return facts, nil
	}
	if httpClient == nil {
		httpClient = &http.Client{Timeout: probeTimeout}
	}
	probeCtx, cancel := context.WithTimeout(ctx, probeTimeout)
	defer cancel()
	host, err := client.FetchHost(probeCtx, httpClient, target.BaseURL)
	if err != nil {
		facts.HealthRefused = true
		return facts, nil
	}
	facts.UiState = host.UiState
	facts.PumpMs = host.LastPumpMs
	facts.BridgeInstanceID = host.BridgeInstanceID
	if host.Dialog != nil {
		facts.Dialog = nextaction.DialogState(host.Dialog.Source, "")
		facts.DialogDestructive = host.Dialog.Destructive
	}

	if taskID, hasTask := abstractions.FindArg(args, "--task", "-ti", "--task-id"); hasTask && taskID != "" {
		if err := readTaskFacts(ctx, httpClient, target.BaseURL, "/api/task/"+url.PathEscape(taskID), &facts); err != nil {
			return facts, err
		}
	} else if requestID, has := abstractions.FindArg(args, "--request-id"); has && requestID != "" {
		if err := readTaskFacts(ctx, httpClient, target.BaseURL, "/api/task?request_id="+url.QueryEscape(requestID), &facts); err != nil {
			return facts, err
		}
	}

	var pending decisionsWaitPayload
	if err := getJSON(ctx, httpClient, target.BaseURL, "/api/decisions?wait=0", &pending); err == nil && pending.Decision != nil && pending.Decision.State == "pending" {
		facts.DecisionID = pending.Decision.DecisionID
		facts.DecisionKind = pending.Decision.Kind
		for _, o := range pending.Decision.Options {
			facts.DecisionOptions = append(facts.DecisionOptions, o.ID)
		}
	} else if host.Decision != nil {
		facts.DecisionID = host.Decision.DecisionID
		facts.DecisionKind = host.Decision.Kind
	}
	if host.Dialog != nil && facts.AnsweredBy != "" {
		facts.Dialog = nextaction.DialogState(host.Dialog.Source, facts.AnsweredBy)
	}
	return facts, nil
}

type taskPayload struct {
	TaskID      string          `json:"task_id"`
	Command     string          `json:"command"`
	Status      string          `json:"status"`
	Outcome     string          `json:"outcome"`
	Result      json.RawMessage `json:"result"`
	Receipt     json.RawMessage `json:"receipt"`
	LateOutcome *lateOutcome    `json:"late_outcome"`
}

// lateOutcome is what the bridge recorded after a task outlived its
// deadline: the status it ended with, or skipped when it never started.
type lateOutcome struct {
	Status  string          `json:"status"`
	Outcome string          `json:"outcome"`
	Result  json.RawMessage `json:"result"`
}

// settled reports whether the late outcome ended the task: a completed or
// failed one does; a skipped task stays a timeout that never started.
func (l *lateOutcome) settled() bool {
	return l != nil && (l.Status == nextaction.StatusCompleted || l.Status == nextaction.StatusFailed)
}

// settled returns the status and outcome the task ended with. A late
// outcome that ended the task outranks the deadline that timed it out.
func (t taskPayload) settled() (status, outcome string) {
	if t.LateOutcome.settled() {
		return t.LateOutcome.Status, t.LateOutcome.Outcome
	}
	return t.Status, t.Outcome
}

// answers returns the result and the receipt to read: the late outcome's
// when it ended the task, else the task's own.
func (t taskPayload) answers() (result, receipt json.RawMessage) {
	result, receipt = t.Result, t.Receipt
	if t.LateOutcome.settled() {
		result, receipt = t.LateOutcome.Result, nil
		var body struct {
			Receipt json.RawMessage `json:"receipt"`
		}
		if json.Unmarshal(result, &body) == nil {
			receipt = body.Receipt
		}
	}
	return result, receipt
}

// TaskOutcome returns the outcome the bridge records for a task, as next
// --task reads it: a late outcome that ended the task outranks the
// deadline. Empty when the bridge does not answer.
func TaskOutcome(ctx context.Context, httpClient *http.Client, baseURL, taskID string) string {
	var task taskPayload
	if err := getJSON(ctx, httpClient, baseURL, "/api/task/"+url.PathEscape(taskID), &task); err != nil {
		return ""
	}
	_, outcome := task.settled()
	return outcome
}

func readTaskFacts(ctx context.Context, httpClient *http.Client, baseURL, path string, facts *nextaction.Facts) error {
	var task taskPayload
	if err := getJSON(ctx, httpClient, baseURL, path, &task); err != nil {
		return err
	}
	facts.TaskID = task.TaskID
	facts.TaskStatus, facts.TaskOutcome = task.settled()
	result, receipt := task.answers()
	if len(result) > 0 {
		var body struct {
			AnsweredBy string `json:"answered_by"`
			ErrorCode  string `json:"error_code"`
			Outcome    string `json:"outcome"`
		}
		if json.Unmarshal(result, &body) == nil {
			facts.AnsweredBy = body.AnsweredBy
			facts.ErrorCode = body.ErrorCode
			if body.Outcome != "" {
				facts.TaskOutcome = body.Outcome
			}
		}
	}
	if len(receipt) > 0 && string(receipt) != "null" {
		var r receiptPayload
		if json.Unmarshal(receipt, &r) == nil {
			facts.ReceiptPresent = true
			facts.ReceiptEmpty = r.empty()
		}
	}
	if facts.ReceiptPresent {
		facts.Write = true
	} else if task.Command != "" {
		fetcher := discovery.NewSchemaFetcher(baseURL, httpClient)
		if def := fetcher.FetchCommand(task.Command); def != nil {
			facts.Write = !def.ReadOnly
		}
	}
	return nil
}

type receiptPayload struct {
	DocumentTitle string            `json:"document_title"`
	Created       []json.RawMessage `json:"created"`
	Deleted       []json.RawMessage `json:"deleted"`
	Modified      []json.RawMessage `json:"modified"`
}

func (r receiptPayload) empty() bool {
	return len(r.Created) == 0 && len(r.Deleted) == 0 && len(r.Modified) == 0
}

func getJSON(ctx context.Context, httpClient *http.Client, baseURL, path string, out interface{}) error {
	body, code, err := getBody(ctx, httpClient, baseURL, path)
	if err != nil {
		return err
	}
	if code != http.StatusOK {
		return &statusError{path: path, code: code, body: string(body)}
	}
	if err := json.Unmarshal(body, out); err != nil {
		return fmt.Errorf("cannot parse %s: %v", path, err)
	}
	return nil
}

func getBody(ctx context.Context, httpClient *http.Client, baseURL, path string) ([]byte, int, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, baseURL+path, nil)
	if err != nil {
		return nil, 0, err
	}
	auth.WithAuth(req, baseURL)
	resp, err := httpClient.Do(req)
	if err != nil {
		return nil, 0, err
	}
	defer resp.Body.Close()
	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, resp.StatusCode, err
	}
	return body, resp.StatusCode, nil
}

func printJSON(v interface{}) {
	b, err := json.MarshalIndent(v, "", "  ")
	if err != nil {
		printErr("Error: cannot print the result: " + err.Error())
		return
	}
	fmt.Println(string(b))
}

func postJSON(ctx context.Context, httpClient *http.Client, baseURL, path string, payload interface{}, bearer string) ([]byte, int, error) {
	body, err := json.Marshal(payload)
	if err != nil {
		return nil, 0, err
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, baseURL+path, strings.NewReader(string(body)))
	if err != nil {
		return nil, 0, err
	}
	req.Header.Set("Content-Type", client.JSONContentType)
	if bearer != "" {
		req.Header.Set("Authorization", "Bearer "+bearer)
	} else {
		auth.WithAuth(req, baseURL)
	}
	resp, err := httpClient.Do(req)
	if err != nil {
		return nil, 0, err
	}
	defer resp.Body.Close()
	respBody, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, resp.StatusCode, err
	}
	return respBody, resp.StatusCode, nil
}

func isNotFound(err error) bool {
	var statusErr *statusError
	return errors.As(err, &statusErr) && statusErr.code == http.StatusNotFound
}

type statusError struct {
	path string
	code int
	body string
}

func (e *statusError) Error() string {
	return fmt.Sprintf("GET %s answered %d: %s", e.path, e.code, serverError(e.body))
}
