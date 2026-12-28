package builtin

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/url"
	"os"
	"strconv"
	"time"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/nextaction"
)

// DecisionTokenEnv carries the single-use token of a decision. The token
// never travels in an argument, where a process listing would show it.
const DecisionTokenEnv = "REVIT_CLI_DECISION_TOKEN"

// decisionPollMaxSeconds is the longest wait the bridge holds open for
// one GET /api/decisions?wait=N; the client repeats the poll until the
// caller's --wait is spent.
const decisionPollMaxSeconds = 60

const defaultHumanWaitSeconds = 300

type decisionOption struct {
	ID          string `json:"id"`
	Label       string `json:"label"`
	Destructive bool   `json:"destructive"`
}

type decisionRecord struct {
	DecisionID string           `json:"decision_id"`
	TaskID     string           `json:"task_id"`
	Kind       string           `json:"kind"`
	Question   string           `json:"question"`
	Options    []decisionOption `json:"options"`
	State      string           `json:"state"`
	Choice     string           `json:"choice"`
}

type decisionsWaitPayload struct {
	Decision      *decisionRecord `json:"decision"`
	WaitedSeconds float64         `json:"waited_seconds"`
	StillWaiting  bool            `json:"still_waiting"`
}

// DecideHandler answers a decision through POST /api/decisions/{id}/decide
// with {"choice", "note", "grant"}. With --token the decision's single-use
// token, read from REVIT_CLI_DECISION_TOKEN, is the bearer of the request
// instead of the API key.
type DecideHandler struct {
	BaseURL string
	Client  *http.Client
}

func (DecideHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "decide",
		Description: "Answer a pending decision",
		Usage:       "decide <id> <choice> [--note <text>] [--grant once|task] [--token]",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe decide d_3f9c allow_once",
			`revit-cli.exe decide d_3f9c decline --note "Not this model"`,
			"revit-cli.exe decide d_3f9c allow_for_task --grant task",
		},
	}
}

func (h DecideHandler) Handle(ctx context.Context, args []string, _ abstractions.SendCommandFunc) int {
	id, rest := abstractions.FirstPositional(args)
	choice, _ := abstractions.FirstPositional(rest)
	if id == "" || choice == "" {
		printErr("Error: decide needs a decision id and a choice: revit-cli decide <id> <choice>")
		return 1
	}
	body := map[string]interface{}{"choice": choice}
	if note, ok := abstractions.FindArg(args, "--note"); ok && note != "" {
		body["note"] = note
	}
	if grant, ok := abstractions.FindArg(args, "--grant"); ok && grant != "" {
		if grant != "once" && grant != "task" {
			printErr(fmt.Errorf("Error: --grant must be once or task, got %q", grant).Error())
			return 1
		}
		body["grant"] = grant
	}
	bearer := ""
	if abstractions.HasFlag(args, "--token") {
		bearer = os.Getenv(DecisionTokenEnv)
		if bearer == "" {
			printErr("Error: --token needs the decision token in " + DecisionTokenEnv)
			return 1
		}
	}

	respBody, status, err := postJSON(ctx, h.Client, h.BaseURL, "/api/decisions/"+url.PathEscape(id)+"/decide", body, bearer)
	if err != nil {
		printErr(fmt.Sprintf("Cannot decide %s: %v", id, err))
		return client.ExitConnect
	}
	printPretty(respBody)
	var answer decideAnswer
	_ = json.Unmarshal(respBody, &answer)
	exit, hint := decideExit(status, answer)
	if hint != "" {
		fmt.Fprintln(os.Stderr, hint)
	}
	return exit
}

// decideAnswer is what POST /api/decisions/{id}/decide answers: the record
// as the client reads it, and for a refusal the error_code that tells the
// refusals apart.
type decideAnswer struct {
	ErrorCode string          `json:"error_code"`
	Decision  *decisionRecord `json:"decision"`
}

// decideExit maps the decide answer to the exit code and, for a decision
// nobody waits for any more, the stderr line that reads its task back. The
// body's error_code settles a 409: decision_conflict, decision_expired and
// decision_cancelled exit 1, because no person can change that answer.
// Every other answer maps by status: 200 decided, 400 a choice that is not
// an option or a malformed body, 401 a rejected token, 403 a rule without a
// grant, 404 an unknown decision, 409 any other refusal, so 403 and 409
// keep exit 5 for a person still owed.
func decideExit(status int, answer decideAnswer) (int, string) {
	switch answer.ErrorCode {
	case "decision_conflict", "decision_expired", "decision_cancelled":
		run := ""
		if answer.Decision != nil && answer.Decision.TaskID != "" {
			run = "revit-cli task -ti " + answer.Decision.TaskID
		}
		return 1, nextaction.HintLine(nextaction.Action{Do: nextaction.DoReadBack, Run: run})
	}
	switch status {
	case http.StatusOK:
		return 0, ""
	case http.StatusBadRequest, http.StatusNotFound:
		return 1, ""
	case http.StatusUnauthorized:
		return client.ExitConnect, ""
	case http.StatusForbidden, http.StatusConflict:
		return nextaction.ExitWaitingHuman, ""
	case http.StatusServiceUnavailable:
		return client.ExitConnect, ""
	}
	return client.ExitCommandFail, ""
}

// WaitHandler waits for a person to be needed. With --human it long-polls
// GET /api/decisions?wait=N and prints the first pending decision.
type WaitHandler struct {
	BaseURL string
	Client  *http.Client
}

func (WaitHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "wait",
		Description: "Wait for the first decision a person owes (--human)",
		Usage:       "wait --human [--wait <seconds>]",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe wait --human",
			"revit-cli.exe wait --human --wait 60",
		},
	}
}

func (h WaitHandler) Handle(ctx context.Context, args []string, _ abstractions.SendCommandFunc) int {
	if !abstractions.HasFlag(args, "--human") {
		printErr("Error: wait needs --human: revit-cli wait --human [--wait <seconds>]")
		return 1
	}
	total := defaultHumanWaitSeconds
	if raw, ok := abstractions.FindArg(args, "--wait"); ok && raw != "" {
		n, err := strconv.Atoi(raw)
		if err != nil || n < 0 {
			printErr(fmt.Errorf("Error: --wait must be a non-negative number of seconds, got %q", raw).Error())
			return 1
		}
		total = n
	}
	deadline := time.Now().Add(time.Duration(total) * time.Second)
	for {
		remaining := time.Until(deadline)
		if remaining < 0 {
			remaining = 0
		}
		seconds := int(remaining/time.Second) + 1
		if seconds > decisionPollMaxSeconds {
			seconds = decisionPollMaxSeconds
		}
		if total == 0 {
			seconds = 0
		}
		var payload decisionsWaitPayload
		err := getJSON(ctx, h.Client, h.BaseURL, "/api/decisions?wait="+strconv.Itoa(seconds), &payload)
		if err != nil {
			printErr("Error: " + err.Error())
			return client.ExitConnect
		}
		if payload.Decision != nil {
			printJSON(payload.Decision)
			return nextaction.ExitWaitingHuman
		}
		if total == 0 || !time.Now().Before(deadline) {
			printJSON(map[string]interface{}{
				"decision":       nil,
				"still_waiting":  true,
				"waited_seconds": total,
			})
			return 0
		}
	}
}

func printPretty(body []byte) {
	var obj interface{}
	if json.Unmarshal(body, &obj) == nil {
		pretty, err := json.MarshalIndent(obj, "", "  ")
		if err == nil {
			fmt.Println(string(pretty))
			return
		}
	}
	fmt.Println(string(body))
}
