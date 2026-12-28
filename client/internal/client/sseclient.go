package client

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"net/http"
	"os"
	"strings"
	"time"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client/auth"
)

// Process exit codes, shared by every execution path:
// 0 success, 1 usage error, 2 unreachable or auth rejected,
// 3 task timed out, 4 command ran and failed.
const (
	ExitSuccess     = 0
	ExitUsage       = 1
	ExitConnect     = 2
	ExitTimeout     = 3
	ExitCommandFail = 4
)

// fallbackWaitSeconds bounds this client's wait when neither --timeout nor
// the bridge's published default_timeout_seconds is known, which is the
// case for a bridge that predates the registry field. It is never sent.
const fallbackWaitSeconds = 120

// bridgeTimeoutMessage is the fixed text the bridge returns when a task
// exceeds its timeout. Both sides own this string; keep them in sync.
const bridgeTimeoutMessage = "Revit API execution timed out."

// SseClient handles command execution via SSE stream with legacy polling
// fallback. Mirrors C# RevitCliClient.SseClient.
type SseClient struct {
	httpClient    *http.Client
	baseURL       string
	lastSseTaskID string

	// TimeoutSeconds is the per-command budget from --timeout. Zero sends
	// no timeout_seconds, so the bridge applies its default_timeout_seconds.
	TimeoutSeconds int
	// DefaultTimeoutSeconds is the budget the bridge published in its
	// registry entry. It bounds this client's wait when TimeoutSeconds is 0.
	DefaultTimeoutSeconds int
	// NoWait submits the command asynchronously and returns the task ID
	// immediately instead of waiting for the result.
	NoWait bool
	// RequestID is sent as X-Request-Id. The bridge deduplicates retries
	// that reuse the same value instead of running the command twice.
	RequestID string

	// LastTaskID is the task the bridge accepted for the last Execute.
	LastTaskID string
	// LastStatus and LastOutcome are what the bridge last reported for
	// that task: pending, running, waiting_for_user, completed, failed,
	// timeout or lost, and applied, rolled_back, not_started or unknown.
	LastStatus  string
	LastOutcome string
	// LastErrorCode is the error code the result carried, such as
	// host_waiting_for_user or document_mismatch.
	LastErrorCode string
	// LastReceiptPresent and LastReceiptEmpty describe the receipt of a
	// write once the task ended.
	LastReceiptPresent bool
	LastReceiptEmpty   bool
	// LastDocumentTitle is the document the receipt named.
	LastDocumentTitle string

	printedDecisionID string
	countdownOpen     bool
}

// RequestIDKey carries the request id of one execute in a context, so a
// caller that resends several steps through one send function gives each
// its own X-Request-Id.
type RequestIDKey struct{}

// RunIDKey carries the run whose journal receives the execute's step.
type RunIDKey struct{}

// ResendOfKey carries the step number a resend replaces, so the journal
// line of the resend names the open step it closes.
type ResendOfKey struct{}

// UnitsOverride is the units spec a resent step was sent with, so the
// step's own units win over the --units of the run continue invocation.
// A nil Spec sends no units, as the step did.
type UnitsOverride struct{ Spec interface{} }

// UnitsKey carries the UnitsOverride of one execute.
type UnitsKey struct{}

// NewSseClient creates a new SSE client targeting the given base URL.
func NewSseClient(baseURL string) *SseClient {
	return &SseClient{
		httpClient: &http.Client{Timeout: 0},
		baseURL:    baseURL,
	}
}

// recordTask keeps what the bridge last reported for a task: the id, the
// status once it left pending, the outcome, the error code and the
// receipt of a write.
func (c *SseClient) recordTask(obj map[string]interface{}) {
	if v, ok := obj["task_id"].(string); ok && v != "" {
		c.LastTaskID = v
	}
	if v, ok := obj["status"].(string); ok && v != "" && v != "pending" && v != "error" && v != "success" {
		c.LastStatus = v
	}
	if v, ok := obj["outcome"].(string); ok && v != "" {
		c.LastOutcome = v
	}
	if v, ok := obj["error_code"].(string); ok && v != "" {
		c.LastErrorCode = v
	}
	if r, ok := obj["result"].(map[string]interface{}); ok {
		if v, ok := r["outcome"].(string); ok && v != "" {
			c.LastOutcome = v
		}
		if v, ok := r["error_code"].(string); ok && v != "" {
			c.LastErrorCode = v
		}
		if receipt, ok := r["receipt"].(map[string]interface{}); ok {
			c.recordReceipt(receipt)
		}
	}
	if receipt, ok := obj["receipt"].(map[string]interface{}); ok {
		c.recordReceipt(receipt)
	}
}

func (c *SseClient) recordReceipt(receipt map[string]interface{}) {
	c.LastReceiptPresent = true
	c.LastReceiptEmpty = listEmpty(receipt["created"]) && listEmpty(receipt["deleted"]) && listEmpty(receipt["modified"])
	if v, ok := receipt["document_title"].(string); ok {
		c.LastDocumentTitle = v
	}
}

func listEmpty(v interface{}) bool {
	list, ok := v.([]interface{})
	return !ok || len(list) == 0
}

// waitSeconds is how long the client waits for the task. It mirrors what
// the bridge will enforce: the request budget, else the bridge's published
// default, else the historical client budget.
func (c *SseClient) waitSeconds() int {
	if c.TimeoutSeconds > 0 {
		return c.TimeoutSeconds
	}
	if c.DefaultTimeoutSeconds > 0 {
		return c.DefaultTimeoutSeconds
	}
	return fallbackWaitSeconds
}

// Execute sends a command to the bridge and streams the result via SSE.
// Returns the process exit code (see Exit* constants).
// extraTopLevel maps are merged into the JSON payload's top level, letting
// callers forward bridge-level fields such as dry_run from raw JSON input.
// Mirrors C# SseClient.ExecuteAsync.
func (c *SseClient) Execute(ctx context.Context, command string, parameters interface{}, extraTopLevel ...map[string]interface{}) int {
	c.LastTaskID = ""
	c.LastStatus = ""
	c.LastOutcome = ""
	c.LastErrorCode = ""
	c.LastDocumentTitle = ""
	c.LastReceiptPresent = false
	c.LastReceiptEmpty = false
	c.printedDecisionID = ""
	c.countdownOpen = false
	exitCode, err := c.consumeSSEStream(ctx, command, parameters, extraTopLevel...)
	if err != nil {
		errResp := map[string]interface{}{
			"status":  "error",
			"message": fmt.Sprintf("Cannot connect to Revit CLI server at %s", c.baseURL),
			"detail":  err.Error(),
		}
		b, _ := json.MarshalIndent(errResp, "", "  ")
		fmt.Fprintln(os.Stderr, string(b))
		return ExitConnect
	}
	return exitCode
}

// consumeSSEStream returns (exitCode, error). A non-nil error indicates a
// connection-level failure; otherwise exitCode is the command result.
func (c *SseClient) consumeSSEStream(ctx context.Context, command string, parameters interface{}, extraTopLevel ...map[string]interface{}) (int, error) {
	payload := map[string]interface{}{
		"command": command,
	}
	if c.TimeoutSeconds > 0 {
		payload["timeout_seconds"] = c.TimeoutSeconds
	}
	if c.NoWait {
		payload["async"] = true
	}
	if parameters != nil {
		if pm, ok := parameters.(map[string]interface{}); ok {
			if dr, exists := pm["dry_run"]; exists {
				payload["dry_run"] = dr
				delete(pm, "dry_run")
			}
		}
		payload["parameters"] = parameters
	}
	for _, extra := range extraTopLevel {
		for k, v := range extra {
			payload[k] = v
		}
	}

	body, err := json.Marshal(payload)
	if err != nil {
		return ExitCommandFail, err
	}

	req, err := http.NewRequestWithContext(ctx, http.MethodPost, c.baseURL+"/api/execute", bytes.NewReader(body))
	if err != nil {
		return ExitCommandFail, err
	}
	req.Header.Set("Content-Type", JSONContentType)
	if !c.NoWait {
		req.Header.Set("Accept", "text/event-stream")
	}
	if c.RequestID != "" {
		req.Header.Set("X-Request-Id", c.RequestID)
	}
	auth.WithAuth(req, c.baseURL)

	resp, err := c.httpClient.Do(req)
	if err != nil {
		return ExitConnect, err
	}
	defer resp.Body.Close()

	ct := resp.Header.Get("Content-Type")
	if !strings.HasPrefix(ct, "text/event-stream") {
		return c.handleLegacyResponse(resp)
	}

	return c.readSSEStream(ctx, command, resp.Body)
}

// handleLegacyResponse processes a non-SSE JSON response: an async submit
// receipt (--no-wait), a task-status snapshot (request-id dedup), a
// CommandResponse error, or any other legacy JSON. Mirrors C#
// SseClient.HandleLegacyResponseAsync.
func (c *SseClient) handleLegacyResponse(resp *http.Response) (int, error) {
	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return ExitCommandFail, err
	}

	var obj map[string]interface{}
	if err := json.Unmarshal(body, &obj); err != nil {
		fmt.Println(string(body))
		return legacyHTTPExitCode(resp.StatusCode), nil
	}

	if resp.StatusCode == http.StatusUnauthorized {
		if _, hasStatus := obj["status"]; !hasStatus {
			if errMsg, ok := obj["error"].(string); ok && errMsg != "" {
				fmt.Fprintln(os.Stderr, errMsg)
			}
			if auth.GetAPIKey(c.baseURL) == "" {
				fmt.Fprintln(os.Stderr, "No API key is available for this bridge. Run 'revit-cli configure setup' to sync keys, or update the bridge add-in and restart Revit so it publishes its key.")
			} else {
				fmt.Fprintln(os.Stderr, "The API key was rejected. Run 'revit-cli configure setup' to re-sync keys, or restart Revit if you just updated the bridge add-in.")
			}
			return ExitConnect, nil
		}
	}

	switch status, _ := obj["status"].(string); status {
	case "pending":
		c.recordTask(obj)
		if taskID, ok := obj["task_id"].(string); ok {
			if c.NoWait {
				fmt.Printf("task_id: %s\n", taskID)
				return ExitSuccess, nil
			}
			fmt.Fprintf(os.Stderr, "Task submitted: %s. Polling for result...\n", taskID)
			return c.pollTaskResult(context.Background(), taskID, c.waitSeconds(), 500), nil
		}
	case "completed", "failed", "timeout":
		c.recordTask(obj)
		if result, ok := obj["result"]; ok {
			fmt.Println(formatJSON(result))
			abstractions.PageNotice(os.Stderr, result)
		} else {
			fmt.Println(string(body))
			abstractions.PageNotice(os.Stderr, obj)
		}
		switch status {
		case "completed":
			return ExitSuccess, nil
		case "timeout":
			return ExitTimeout, nil
		default:
			return ExitCommandFail, nil
		}
	case "error":
		fmt.Println(string(body))
		if resultMessage(obj) == bridgeTimeoutMessage {
			return ExitTimeout, nil
		}
		return legacyHTTPExitCode(resp.StatusCode), nil
	}

	fmt.Println(string(body))
	return legacyHTTPExitCode(resp.StatusCode), nil
}

// legacyHTTPExitCode maps an HTTP status to the exit-code contract:
// 401 means the bridge rejected the API key (or the client cannot reach it);
// other non-2xx statuses mean the command ran and failed.
func legacyHTTPExitCode(statusCode int) int {
	if statusCode == http.StatusUnauthorized {
		return ExitConnect
	}
	if statusCode >= 200 && statusCode < 300 {
		return ExitSuccess
	}
	return ExitCommandFail
}

// readSSEStream reads the SSE event stream and dispatches events.
// Mirrors C# SseClient.ReadSseStreamAsync. Returns the terminal exit code.
func (c *SseClient) readSSEStream(ctx context.Context, command string, body io.Reader) (int, error) {
	reader := bufio.NewReader(body)
	var currentEvent string
	var currentData strings.Builder
	lastProgress := -1
	heartbeatTimeout := 30 * time.Second

	for {
		select {
		case <-ctx.Done():
			return 1, ctx.Err()
		default:
		}

		line, err := readLineWithTimeout(ctx, reader, heartbeatTimeout)
		if err != nil {
			if err == io.EOF {
				log.Println("[SSE] Connection closed unexpectedly. Falling back to polling...")
			} else {
				log.Printf("[SSE] Stream I/O error: %v. Falling back to polling...", err)
			}
			return c.fallbackPollLastTask(command), nil
		}

		if line == "" {
			if currentEvent != "" && currentData.Len() > 0 {
				if exitCode, done := c.handleSSEEvent(currentEvent, currentData.String(), &lastProgress); done {
					return exitCode, nil
				}
			}
			currentEvent = ""
			currentData.Reset()
			continue
		}

		if strings.HasPrefix(line, ":") {
			continue
		}

		if strings.HasPrefix(line, "event: ") {
			currentEvent = strings.TrimPrefix(line, "event: ")
		} else if strings.HasPrefix(line, "data: ") {
			data := strings.TrimPrefix(line, "data: ")
			if currentData.Len() > 0 {
				currentData.WriteByte('\n')
			}
			currentData.WriteString(data)
		}
	}
}

// handleSSEEvent processes a single SSE event. Returns (exitCode, true) for
// terminal events, (0, false) to continue.
// Mirrors C# SseClient.HandleSseEvent.
func (c *SseClient) handleSSEEvent(eventName, data string, lastProgress *int) (int, bool) {
	var obj map[string]interface{}
	_ = json.Unmarshal([]byte(data), &obj)

	switch eventName {
	case "accepted":
		c.recordTask(obj)
		if taskID, ok := obj["task_id"].(string); ok {
			c.lastSseTaskID = taskID
			fmt.Fprintf(os.Stderr, "task_id: %s\n", taskID)
		}

	case "progress":
		if obj != nil {
			pct := -1
			if v, ok := obj["progress"]; ok {
				if f, ok := v.(float64); ok {
					pct = int(f)
				}
			}
			if pct != *lastProgress {
				*lastProgress = pct
				msg := ""
				if v, ok := obj["message"]; ok && v != nil {
					msg, _ = v.(string)
				}
				if msg != "" {
					fmt.Fprintf(os.Stderr, "\r  Progress: %d%% - %s    ", pct, msg)
				} else {
					fmt.Fprintf(os.Stderr, "\r  Progress: %d%%    ", pct)
				}
			}
		}

	case "waiting":
		if decision, _ := obj["decision"].(map[string]interface{}); decision != nil {
			c.printDecision(obj["task_id"], decision)
		}

	case "completed":
		c.recordTask(obj)
		if result, ok := obj["result"]; ok {
			fmt.Fprintf(os.Stdout, "\n%s\n", formatJSON(result))
			abstractions.PageNotice(os.Stderr, result)
		}
		return ExitSuccess, true

	case "failed":
		c.recordTask(obj)
		if result, ok := obj["result"]; ok {
			fmt.Fprintf(os.Stderr, "\n%s\n", formatJSON(result))
		}
		if resultMessage(obj) == bridgeTimeoutMessage {
			taskID, _ := obj["task_id"].(string)
			if taskID == "" {
				taskID = c.lastSseTaskID
			}
			fmt.Fprintf(os.Stderr, "Run 'revit-cli task -ti %s' later to read the outcome Revit reports.\n", taskID)
			return ExitTimeout, true
		}
		return ExitCommandFail, true

	case "heartbeat":
		decision, _ := obj["decision"].(map[string]interface{})
		if decision != nil {
			c.printDecision(decision["task_id"], decision)
			c.countdownOpen = true
			remaining, _ := decision["remaining_seconds"].(float64)
			ttl, _ := decision["ttl_seconds"].(float64)
			fmt.Fprintf(os.Stderr, "\rwaiting for a person: %d s left of %d s", int(remaining), int(ttl))
		} else if c.countdownOpen {
			c.countdownOpen = false
			fmt.Fprintln(os.Stderr)
		}
	}
	return 0, false
}

// printDecision writes the decision a task waits for to stdout as one JSON
// document, once per decision id: from the waiting event, or from the first
// heartbeat that carries it when the client attached mid-park.
func (c *SseClient) printDecision(taskID interface{}, decision map[string]interface{}) {
	id, _ := decision["decision_id"].(string)
	if id == c.printedDecisionID {
		return
	}
	c.printedDecisionID = id
	fmt.Fprintf(os.Stdout, "%s\n", formatJSON(map[string]interface{}{
		"event": "waiting", "task_id": taskID, "status": "waiting_for_user", "decision": decision,
	}))
}

// resultMessage extracts the human-readable message from either a
// CommandResponse ({"message": ...}) or an SSE terminal event whose result
// carries the message ({"result": {"message": ...}}).
func resultMessage(obj map[string]interface{}) string {
	if m, ok := obj["message"].(string); ok {
		return m
	}
	if r, ok := obj["result"].(map[string]interface{}); ok {
		if m, ok := r["message"].(string); ok {
			return m
		}
	}
	return ""
}

// fallbackPollLastTask polls the last known task ID after an SSE failure.
// Mirrors C# SseClient.FallbackPollLastTaskAsync.
func (c *SseClient) fallbackPollLastTask(command string) int {
	if c.lastSseTaskID == "" {
		log.Printf("[SSE] No task_id for fallback. Command: %s", command)
		return ExitConnect
	}
	return c.pollTaskResult(context.Background(), c.lastSseTaskID, c.waitSeconds(), 500)
}

// pollTaskResult polls GET /api/task/{id} until completion or timeout.
// Respects context cancellation for clean shutdown.
// Mirrors C# SseClient.PollTaskResultAsync.
func (c *SseClient) pollTaskResult(ctx context.Context, taskID string, maxWaitSeconds, pollIntervalMs int) int {
	start := time.Now()
	maxWait := time.Duration(maxWaitSeconds) * time.Second
	interval := time.Duration(pollIntervalMs) * time.Millisecond

	for time.Since(start) < maxWait {
		select {
		case <-ctx.Done():
			return 1
		default:
		}

		select {
		case <-ctx.Done():
			return 1
		case <-time.After(interval):
		}

		req, err := http.NewRequestWithContext(ctx, http.MethodGet, c.baseURL+"/api/task/"+taskID, nil)
		if err != nil {
			continue
		}
		auth.WithAuth(req, c.baseURL)
		resp, err := c.httpClient.Do(req)
		if err != nil {
			continue
		}
		body, _ := io.ReadAll(resp.Body)
		resp.Body.Close()

		var taskObj map[string]interface{}
		if err := json.Unmarshal(body, &taskObj); err != nil {
			continue
		}

		status, _ := taskObj["status"].(string)
		c.recordTask(taskObj)
		if status == "completed" || status == "failed" || status == "timeout" {
			if result, ok := taskObj["result"]; ok {
				fmt.Println(formatJSON(result))
				abstractions.PageNotice(os.Stderr, result)
			} else {
				fmt.Println(string(body))
				abstractions.PageNotice(os.Stderr, taskObj)
			}
			switch status {
			case "completed":
				return ExitSuccess
			case "timeout":
				return ExitTimeout
			default:
				return ExitCommandFail
			}
		}

		if progress, ok := taskObj["progress"]; ok && progress != nil {
			if f, ok := progress.(float64); ok {
				pct := int(f)
				if pct > 0 {
					msg := ""
					if v, ok := taskObj["progress_message"]; ok && v != nil {
						msg, _ = v.(string)
					}
					if msg != "" {
						fmt.Fprintf(os.Stderr, "\r  Progress: %d%% - %s    ", pct, msg)
					} else {
						fmt.Fprintf(os.Stderr, "\r  Progress: %d%%    ", pct)
					}
				}
			}
		}
	}

	fmt.Fprintf(os.Stderr, "\nTask %s timed out after %d seconds.\n", taskID, maxWaitSeconds)
	fmt.Fprintf(os.Stderr, "Run 'revit-cli task -ti %s --wait 30' to wait for the outcome Revit reports.\n", taskID)
	return ExitTimeout
}

func readLineWithTimeout(ctx context.Context, reader *bufio.Reader, timeout time.Duration) (string, error) {
	type result struct {
		line string
		err  error
	}
	ch := make(chan result, 1)

	readCtx, cancelRead := context.WithCancel(ctx)
	defer cancelRead()

	go func() {
		line, err := reader.ReadString('\n')
		select {
		case <-readCtx.Done():
			return
		case ch <- result{strings.TrimRight(line, "\r\n"), err}:
		}
	}()

	select {
	case res := <-ch:
		return res.line, res.err
	case <-time.After(timeout):
		return "", fmt.Errorf("heartbeat timeout (%s)", timeout)
	case <-ctx.Done():
		return "", ctx.Err()
	}
}

func formatJSON(v interface{}) string {
	b, err := json.MarshalIndent(v, "", "  ")
	if err != nil {
		return fmt.Sprintf("%v", v)
	}
	return string(b)
}
