package builtin

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/url"
	"regexp"
	"strconv"
	"strings"
	"time"

	"revit-cli/internal/abstractions"
)

// FailuresHandler lists the commands the bridge journaled because Revit
// reported warnings or resolved failures, a policy rollback happened, or the
// command threw or answered with an error. GET /api/failures returns the
// records newest first; --since, --command and --outcome narrow them and
// --limit caps them at 500.
type FailuresHandler struct {
	BaseURL string
	Client  *http.Client
}

const (
	failuresLimitMax  = 500
	failuresTextWidth = 60
)

var zoneSuffix = regexp.MustCompile(`[+-]\d{2}:\d{2}$`)

func (h FailuresHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "failures",
		Description: "List journaled command failures, newest first",
		Usage:       "failures [--since <rfc3339>] [--command <name>] [-c <name>] [--outcome <value>] [--limit <n>] [-l <n>] [--json] [-j]",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe failures",
			"revit-cli.exe failures --outcome rolled_back",
			"revit-cli.exe failures --since 2026-12-16T00:00:00+08:00",
			"revit-cli.exe failures --limit 10",
			"revit-cli.exe failures --json",
		},
	}
}

func (h FailuresHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	path, err := failuresPath(args)
	if err != nil {
		printErr("Error: " + err.Error())
		return 1
	}
	out, code, err := httpGet(h.Client, h.BaseURL, path)
	if err != nil {
		printErr(fmt.Sprintf("Cannot fetch %s: %v", path, err))
		return 1
	}
	if abstractions.HasFlag(args, "--json", "-j") {
		fmt.Println(out)
		return code
	}
	if code != 0 {
		printErr("Error: " + serverError(out))
		return code
	}
	var envelope failuresEnvelope
	if err := json.Unmarshal([]byte(out), &envelope); err != nil {
		printErr(fmt.Sprintf("Error: cannot parse the failure journal: %v", err))
		return 1
	}
	if len(envelope.Failures) == 0 {
		fmt.Println("No journaled failures.")
		return 0
	}
	fmt.Printf("%-16s %-11s %-20s %-36s %s\n", "TIME", "OUTCOME", "COMMAND", "TASK_ID", "TEXT")
	for _, r := range envelope.Failures {
		fmt.Printf("%-16s %-11s %-20s %-36s %s\n", failureTime(r.Timestamp), r.Outcome, r.Command, r.TaskID, failureText(r))
	}
	return 0
}

func failuresPath(args []string) (string, error) {
	query := url.Values{}
	if since, ok := abstractions.FindArg(args, "--since"); ok && since != "" {
		if !strings.HasSuffix(since, "Z") && !zoneSuffix.MatchString(since) {
			return "", fmt.Errorf("--since must be an RFC 3339 timestamp with an offset, such as 2026-12-16T00:00:00+08:00, got %q", since)
		}
		query.Set("since", since)
	}
	if command, ok := abstractions.FindArg(args, "--command", "-c"); ok && command != "" {
		query.Set("command", command)
	}
	if outcome, ok := abstractions.FindArg(args, "--outcome"); ok && outcome != "" {
		query.Set("outcome", outcome)
	}
	if limit, ok := abstractions.FindArg(args, "--limit", "-l"); ok && limit != "" {
		n, err := strconv.Atoi(limit)
		if err != nil || n < 1 || n > failuresLimitMax {
			return "", fmt.Errorf("--limit must be an integer from 1 to %d, got %q", failuresLimitMax, limit)
		}
		query.Set("limit", strconv.Itoa(n))
	}
	path := "/api/failures"
	if encoded := query.Encode(); encoded != "" {
		path += "?" + encoded
	}
	return path, nil
}

type failureRecord struct {
	Timestamp        string   `json:"timestamp"`
	Outcome          string   `json:"outcome"`
	TaskID           string   `json:"task_id"`
	Command          string   `json:"command"`
	Error            string   `json:"error"`
	Warnings         []string `json:"warnings"`
	ResolvedFailures []string `json:"resolved_failures"`
}

type failuresEnvelope struct {
	Failures []failureRecord `json:"failures"`
}

func failureTime(timestamp string) string {
	t, err := time.Parse(time.RFC3339, timestamp)
	if err != nil {
		return timestamp
	}
	return t.Format("2006-01-02 15:04")
}

func failureText(r failureRecord) string {
	switch {
	case len(r.Warnings) > 0:
		return cutFailureText(r.Warnings[0])
	case len(r.ResolvedFailures) > 0:
		return cutFailureText(r.ResolvedFailures[0])
	}
	return cutFailureText(r.Error)
}

func cutFailureText(text string) string {
	runes := []rune(text)
	if len(runes) <= failuresTextWidth {
		return text
	}
	return strings.TrimRight(string(runes[:failuresTextWidth-3]), " ") + "..."
}

func serverError(body string) string {
	var e struct {
		Error string `json:"error"`
	}
	if json.Unmarshal([]byte(body), &e) == nil && e.Error != "" {
		return e.Error
	}
	return body
}
