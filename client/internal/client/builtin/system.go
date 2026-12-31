// Package builtin implements the always-available CLI commands that do not
// require schema discovery. Mirrors C# RevitCliClient.BuiltIn.
package builtin

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"os"
	"strconv"
	"strings"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/auth"
)

func httpGet(client *http.Client, baseURL, path string) (string, int, error) {
	url := baseURL + path
	req, err := http.NewRequest(http.MethodGet, url, nil)
	if err != nil {
		return "", 1, err
	}
	auth.WithAuth(req, baseURL)

	resp, err := client.Do(req)
	if err != nil {
		return "", 1, err
	}
	defer resp.Body.Close()

	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return "", 1, err
	}

	var obj interface{}
	if err := json.Unmarshal(body, &obj); err == nil {
		pretty, err := json.MarshalIndent(obj, "", "  ")
		if err == nil {
			return string(pretty), exitCodeFromStatus(resp.StatusCode), nil
		}
	}
	return string(body), exitCodeFromStatus(resp.StatusCode), nil
}

func exitCodeFromStatus(code int) int {
	if code >= 200 && code < 300 {
		return 0
	}
	return 1
}

func printErr(msg string) {
	fmt.Fprintln(os.Stderr, msg)
}

// PingHandler tests the connection to Revit via the registered "ping" command.
// Mirrors C# RevitCliClient.BuiltIn.PingHandler.
type PingHandler struct{}

func (PingHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "ping",
		Description: "Test connection to Revit",
		Usage:       "ping [--json]",
		Category:    abstractions.CategorySystem,
		Examples:    []string{"revit-cli.exe ping", "revit-cli.exe ping --json"},
	}
}

func (PingHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	return send(ctx, "ping", nil)
}

// StatusHandler queries the server status via GET /api/status.
// Mirrors C# RevitCliClient.BuiltIn.StatusHandler.
type StatusHandler struct {
	BaseURL string
	Client  *http.Client
}

func (h StatusHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "status",
		Description: "Show service status",
		Usage:       "status [--json]",
		Category:    abstractions.CategorySystem,
		Examples:    []string{"revit-cli.exe status", "revit-cli.exe status --json"},
	}
}

func (h StatusHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	out, code, err := httpGet(h.Client, h.BaseURL, "/api/status")
	if err != nil {
		printErr(fmt.Sprintf("Cannot connect to Revit CLI server at %s: %v", h.BaseURL, err))
		return 1
	}
	fmt.Println(out)
	return code
}

// HealthHandler performs a health check via GET /api/health.
// Mirrors C# RevitCliClient.BuiltIn.HealthHandler.
type HealthHandler struct {
	BaseURL string
	Client  *http.Client
}

func (h HealthHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "health",
		Description: "Health check",
		Usage:       "health [--json]",
		Category:    abstractions.CategorySystem,
		Examples:    []string{"revit-cli.exe health", "revit-cli.exe health --json"},
	}
}

func (h HealthHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	out, code, err := httpGet(h.Client, h.BaseURL, "/api/health")
	if err != nil {
		printErr(fmt.Sprintf("Cannot connect to Revit CLI server at %s: %v", h.BaseURL, err))
		return 1
	}
	fmt.Println(out)
	return code
}

// TaskHandler queries task status. With a task ID, fetches a single task;
// with --request-id, the task that carries that request ID; with neither,
// lists recent tasks. --wait <seconds> holds a single-task request open
// until the task's next outcome or the wait ends. `task answer <id>
// --button <b>` answers the dialog a task holds open. Mirrors C#
// RevitCliClient.BuiltIn.TaskHandler.
type TaskHandler struct {
	BaseURL string
	Client  *http.Client
}

const taskWaitMaxSeconds = 60

func (h TaskHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "task",
		Description: "Query task status, answer a held dialog, or skip a pending task",
		Usage:       "task [-ti <id> | --request-id <id>] [--wait <seconds>] [--json] | task answer <id> --button <b> | task skip <id>",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe task",
			"revit-cli.exe task -ti abc123",
			"revit-cli.exe task -ti abc123 --wait 30",
			"revit-cli.exe task --request-id req-7",
			"revit-cli.exe task -ti abc123 --json",
			"revit-cli.exe task answer abc123 --button close",
			"revit-cli.exe task skip abc123",
		},
	}
}

func (h TaskHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	if name, rest := abstractions.FirstPositional(args); name == "answer" {
		return h.answer(ctx, rest)
	} else if name == "skip" {
		return h.skip(ctx, rest)
	}
	path, err := taskPath(args)
	if err != nil {
		printErr("Error: " + err.Error())
		return 1
	}
	out, code, err := httpGet(h.Client, h.BaseURL, path)
	if err != nil {
		printErr(fmt.Sprintf("Cannot fetch %s: %v", path, err))
		return 1
	}
	fmt.Println(out)
	printTaskHint(os.Stderr, out)
	return code
}

// answer posts the button that answers the dialog a task holds open:
// POST /api/task/{id}/answer with {"button": ...}. 200 answered, 400 an
// unknown button or a body without one, 404 an unknown task, 409 a task
// that holds no dialog or already holds an answer, 401 and 503 the
// contract's exit 2 for a refused key or a bridge that is stopping.
func (h TaskHandler) answer(ctx context.Context, rest []string) int {
	id := taskIDBefore(rest, "--button")
	button, hasButton := abstractions.FindArg(rest, "--button")
	if id == "" || !hasButton || button == "" {
		printErr("Error: task answer needs a task id and --button <b>: revit-cli task answer <id> --button ok")
		return 1
	}
	body, status, err := postJSON(ctx, h.Client, h.BaseURL, "/api/task/"+url.PathEscape(id)+"/answer", map[string]string{"button": button}, "")
	if err != nil {
		printErr(fmt.Sprintf("Cannot answer task %s: %v", id, err))
		return client.ExitConnect
	}
	printPretty(body)
	switch status {
	case http.StatusOK:
		return 0
	case http.StatusBadRequest, http.StatusNotFound:
		return 1
	case http.StatusConflict:
		return 5
	case http.StatusUnauthorized, http.StatusServiceUnavailable:
		return client.ExitConnect
	}
	return 4
}

// skip ends a pending task before it starts: POST /api/task/{id}/skip.
// 200 skipped, the payload being the ended task, 404 an unknown task,
// 409 a task that is no longer pending, which the agent fixes by
// reading the task instead, and 401 and 503 the contract's exit 2 for
// a refused key or a bridge that is stopping.
func (h TaskHandler) skip(ctx context.Context, rest []string) int {
	id, _ := abstractions.FirstPositional(rest)
	if id == "" || strings.HasPrefix(id, "-") {
		printErr("Error: task skip needs a task id: revit-cli task skip <id>")
		return 1
	}
	body, status, err := postJSON(ctx, h.Client, h.BaseURL, "/api/task/"+url.PathEscape(id)+"/skip", map[string]string{}, "")
	if err != nil {
		printErr(fmt.Sprintf("Cannot skip task %s: %v", id, err))
		return client.ExitConnect
	}
	printPretty(body)
	switch status {
	case http.StatusOK:
		return 0
	case http.StatusNotFound:
		return 1
	case http.StatusConflict:
		return 4
	case http.StatusUnauthorized, http.StatusServiceUnavailable:
		return client.ExitConnect
	}
	return 4
}

// taskIDBefore returns the first positional token of args that is not a
// flag and not the value of skip, a flag that takes one.
func taskIDBefore(args []string, skip string) string {
	for i := 0; i < len(args); i++ {
		a := args[i]
		if a == skip {
			i++
			continue
		}
		if strings.HasPrefix(a, "-") {
			continue
		}
		return a
	}
	return ""
}

func taskPath(args []string) (string, error) {
	path := "/api/task"
	taskID, hasTask := abstractions.FindArg(args, "--task-id", "-ti")
	requestID, hasRequest := abstractions.FindArg(args, "--request-id")
	switch {
	case hasTask && taskID != "":
		path = "/api/task/" + url.PathEscape(taskID)
	case hasRequest && requestID != "":
		path = "/api/task?request_id=" + url.QueryEscape(requestID)
	}

	wait, hasWait := abstractions.FindArg(args, "--wait")
	if !hasWait || wait == "" {
		return path, nil
	}
	if path == "/api/task" {
		return "", errors.New("--wait needs -ti <id> or --request-id <id>")
	}
	seconds, err := strconv.Atoi(wait)
	if err != nil || seconds < 0 || seconds > taskWaitMaxSeconds {
		return "", fmt.Errorf("--wait must be an integer from 0 to %d, got %q", taskWaitMaxSeconds, wait)
	}
	sep := "?"
	if strings.Contains(path, "?") {
		sep = "&"
	}
	return path + sep + "wait=" + strconv.Itoa(seconds), nil
}

func printTaskHint(w io.Writer, body string) {
	var task map[string]interface{}
	if err := json.Unmarshal([]byte(body), &task); err != nil {
		return
	}
	abstractions.PageNotice(w, task["result"])
	status, _ := task["status"].(string)
	late, _ := task["late_outcome"].(map[string]interface{})
	lateStatus, _ := late["status"].(string)
	switch {
	case lateStatus == "skipped":
		fmt.Fprintln(w, "Never started. The request can be sent again.")
	case lateStatus == "completed" || lateStatus == "failed":
		fmt.Fprintln(w, "Revit finished after the timeout. The response is in late_outcome.result.")
	case status == "timeout":
		fmt.Fprintln(w, "No outcome yet. Do not resend until the model is read back. Run again with --wait 30.")
	case task["still_waiting"] == true:
		fmt.Fprintf(w, "Still %s. Run again with --wait 30.\n", status)
	}
}

// RawHandler sends a raw JSON command payload to the bridge.
// Mirrors C# RevitCliClient.BuiltIn.RawHandler.
type RawHandler struct{}

func (RawHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "raw",
		Description: "Send raw JSON command",
		Usage:       "raw -j <json>",
		Category:    abstractions.CategoryRaw,
		Examples:    []string{`revit-cli.exe raw -j "{\"command\":\"ping\"}"`},
	}
}

func (RawHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	jsonStr, ok := abstractions.FindArg(args, "--json", "-j")
	if !ok {
		printErr("Error: --json is required")
		return 1
	}

	var payload map[string]interface{}
	if err := json.Unmarshal([]byte(jsonStr), &payload); err != nil {
		printErr(fmt.Sprintf("Error: Invalid JSON: %v", err))
		return 1
	}

	command, _ := payload["command"].(string)
	if command == "" {
		printErr(`Error: JSON must contain a "command" field`)
		return 1
	}

	parameters := payload["parameters"]

	extra := make(map[string]interface{})
	for k, v := range payload {
		if k != "command" && k != "parameters" {
			extra[k] = v
		}
	}
	return send(ctx, command, parameters, extra)
}
