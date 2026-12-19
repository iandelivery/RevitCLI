// Command revit-cli is the entry point for the Go Revit CLI client.
// It uses cobra for command dispatch and help generation, and lazily
// discovers command schemas from the bridge for dynamic commands.
package main

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"os"
	"strconv"
	"strings"
	"time"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/auth"
	"revit-cli/internal/client/builtin"
	"revit-cli/internal/client/discovery"
	"revit-cli/internal/client/fingerprint"
	"revit-cli/internal/client/nextaction"
	"revit-cli/internal/client/runjournal"
	"revit-cli/internal/instance"
	"revit-cli/internal/models"

	"github.com/spf13/cobra"
)

// Version is set at build time via -ldflags "-X main.Version=...".
var Version = "dev"

// Author is set at build time via -ldflags "-X main.Author=...".
var Author = "Ian Chan"

const banner = ".-./`)    ____    ,---.   .--.            _______   .---.  .---.    ____    ,---.   .--. \n" +
	"\\ .-.') .'  __ `. |    \\  |  |           /   __  \\  |   |  |_ _|  .'  __ `. |    \\  |  | \n" +
	"/ `-' \\/   '  \\  \\|  ,  \\ |  |          | ,_/  \\__) |   |  ( ' ) /   '  \\  \\|  ,  \\ |  | \n" +
	" `-'`\"`|___|  /  ||  |\\_ \\|  |        ,-./  )       |   '-(_{;}_)|___|  /  ||  |\\_ \\|  | \n" +
	" .---.    _.-`   ||  _( )_\\  |        \\  '_ '`)     |      (_,_)    _.-`   ||  _( )_\\  | \n" +
	" |   | .'   _    || (_ o _)  |         > (_)  )  __ | _ _--.   | .'   _    || (_ o _)  | \n" +
	" |   | |  _( )_  ||  (_,_)\\  |        (  .  .-'_/  )|( ' ) |   | |  _( )_  ||  (_,_)\\  | \n" +
	" |   | \\ (_ o _) /|  |    |  |         `-'`-'     / (_{;}_)|   | \\ (_ o _) /|  |    |  | \n" +
	" '---'  '.(_,_).' '--'    '--'           `._____.'  '(_,_) '---'  '.(_,_).' '--'    '--'"

var exitCode int

var (
	flagURL         string
	flagPID         int
	flagRevit       int
	flagTimeout     int
	flagNoWait      bool
	flagRequestID   string
	flagFingerprint string
	flagRun         string
)

// globalOptions carries the parsed global flags shared by every execution
// path: connection targeting (--url/--pid/--revit) and the execution
// contract flags (--timeout/--no-wait/--request-id/--fingerprint/--run).
type globalOptions struct {
	url            string
	pid            int
	revit          int
	timeout        int
	noWait         bool
	requestID      string
	fingerprint    string
	runID          string
	units          []string
	expectDocument string
}

// parseGlobalOptions scans args for the global flags in both "--flag value"
// and inline "--flag=value" forms. Invalid values exit the process with a
// usage error, matching the historical resolveBaseURL behavior.
func parseGlobalOptions(args []string) globalOptions {
	var opts globalOptions
	for i := 0; i < len(args); i++ {
		a := args[i]

		if a == "--no-wait" {
			opts.noWait = true
			continue
		}
		if !abstractions.IsGlobalValueFlag(a) {
			continue
		}

		var val string
		if idx := strings.Index(a, "="); idx >= 0 {
			val = a[idx+1:]
		} else {
			if i+1 >= len(args) {
				if a == "--expect-document" {
					fmt.Fprintln(os.Stderr, "Error: --expect-document requires a value (a document title or full path)")
					os.Exit(1)
				}
				continue
			}
			val = args[i+1]
			i++
		}

		name := a
		if idx := strings.Index(a, "="); idx >= 0 {
			name = a[:idx]
		}

		switch name {
		case "--url":
			opts.url = strings.TrimRight(val, "/")
		case "--pid":
			v, err := strconv.Atoi(val)
			if err != nil || v <= 0 {
				fmt.Fprintf(os.Stderr, "Invalid --pid value: %s (expected positive integer)\n", val)
				os.Exit(1)
			}
			opts.pid = v
		case "--revit":
			if v, ok := instance.ParseVersion(val); ok {
				opts.revit = v
			} else {
				fmt.Fprintf(os.Stderr, "Invalid --revit version: %s (expected e.g. 2022)\n", val)
				os.Exit(1)
			}
		case "--timeout":
			v, err := strconv.Atoi(val)
			if err != nil || v < 1 {
				fmt.Fprintf(os.Stderr, "Invalid --timeout value: %s (expected a positive number of seconds)\n", val)
				os.Exit(1)
			}
			opts.timeout = v
		case "--request-id":
			opts.requestID = val
		case "--fingerprint":
			opts.fingerprint = strings.TrimSpace(val)
		case "--run":
			opts.runID = strings.TrimSpace(val)
		case "--units":
			opts.units = append(opts.units, val)
		case "--expect-document":
			if strings.TrimSpace(val) == "" {
				fmt.Fprintln(os.Stderr, "Error: --expect-document requires a non-empty document title or full path")
				os.Exit(1)
			}
			opts.expectDocument = val
		}
	}
	if err := contractFlagError(opts); err != nil {
		fmt.Fprintln(os.Stderr, "Error: "+err.Error())
		os.Exit(1)
	}
	return opts
}

// contractFlagError names the first invalid combination of the execution
// contract flags: --fingerprint beside --request-id, or a --run id that
// would not name a journal file.
func contractFlagError(opts globalOptions) error {
	if opts.fingerprint != "" && opts.requestID != "" {
		return errors.New("--fingerprint and --request-id are mutually exclusive")
	}
	if opts.runID != "" && !runjournal.ValidRunID(opts.runID) {
		return fmt.Errorf("--run needs a run id of 1 to 64 letters, digits, dots, underscores or dashes, got %q", opts.runID)
	}
	return nil
}

func main() {
	auth.SetFallbackResolver(instance.APIKeyFor)
	builtin.ClientVersion = Version
	root := newRootCmd()
	if err := root.Execute(); err != nil && exitCode == 0 {
		os.Exit(1)
	}
	os.Exit(exitCode)
}

const skillHint = "AI agent integration: run 'revit-cli skill install' to register this tool with Claude Code / Cursor / Trae / CodeBuddy."

const contractHint = "Global flags: --url <url>, --pid <pid>, --revit <version>, --timeout <seconds>, --no-wait, --request-id <id>, --fingerprint <key>, --run <id>, --units <project|kind=unit>, --expect-document <title or full path>\n" +
	"Exit codes: 0 success, 1 usage error, 2 bridge unreachable or auth rejected, 3 timed out and the command still runs, 4 command failed, rolled back or an unknown write, 5 waiting for a human, 6 not started (resend with a new request id), 7 host unresponsive"

func newRootCmd() *cobra.Command {
	longDesc := fmt.Sprintf("%s\n\nRevit CLI Client (Go) v%s\nCommand-line tool for AI agents to drive Autodesk Revit.\nDeveloped by %s.\n\n%s\n\n%s",
		banner, Version, Author, skillHint, contractHint)
	root := &cobra.Command{
		Use:                "revit-cli [flags] <command> [args]",
		Short:              "Command-line tool for AI agents to drive Autodesk Revit",
		Long:               longDesc,
		DisableFlagParsing: true,
		SilenceUsage:       true,
		SilenceErrors:      true,
		Args:               cobra.ArbitraryArgs,
		RunE: func(cmd *cobra.Command, args []string) error {
			if len(args) == 0 {
				return cmd.Help()
			}
			if helpName, _ := abstractions.FirstPositional(args); abstractions.HasFlag(args, "--help", "-h") && helpName == "" {
				return cmd.Help()
			}
			for _, a := range args {
				if a == "--version" || a == "-V" {
					fmt.Println(banner)
					fmt.Printf("revit-cli %s\n", Version)
					fmt.Printf("Author: %s\n", Author)
					fmt.Println(skillHint)
					return nil
				}
			}
			exitCode = dispatchDynamic(args)
			return nil
		},
	}

	root.PersistentFlags().StringVar(&flagURL, "url", "", "Revit CLI server address (default: auto-discover)")
	root.PersistentFlags().IntVar(&flagPID, "pid", 0, "Connect to a specific Revit instance by process ID")
	root.PersistentFlags().IntVar(&flagRevit, "revit", 0, "Connect to a specific Revit version (e.g. 2022)")
	root.PersistentFlags().IntVar(&flagTimeout, "timeout", 0, "Per-command timeout in seconds. Without it the bridge applies its default_timeout_seconds (180 unless configured). Cannot stop a running command; read late_outcome before you resend")
	root.PersistentFlags().BoolVar(&flagNoWait, "no-wait", false, "Submit the command and return the task ID immediately")
	root.PersistentFlags().StringVar(&flagRequestID, "request-id", "", "Stable request ID; the bridge deduplicates retries that reuse it")
	root.PersistentFlags().StringVar(&flagFingerprint, "fingerprint", "", "Derive the request ID from this key, the command and its parameters, so a re-run replays the bridge's task. Conflicts with --request-id")
	root.PersistentFlags().StringVar(&flagRun, "run", "", "Journal every execute of this run to <data dir>/runs/<id>.jsonl; revit-cli run resume|continue <id> reads it")

	registerBuiltinCmds(root)
	return root
}

func resolveBaseURL(args []string) string {
	opts := parseGlobalOptions(args)
	return instance.ResolveURL(opts.url, opts.pid, opts.revit)
}

// parseUnitsSpec turns repeated --units values into the bridge's units
// field: "project" alone resolves against the document's display units, and
// kind=unit pairs (length=ft) select the request unit per kind. Returns nil
// when no flag was given; exits with a usage error on anything the bridge
// would reject anyway.
func parseUnitsSpec(specs []string) interface{} {
	units, err := parseUnitsSpecE(specs)
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
	return units
}

func parseUnitsSpecE(specs []string) (interface{}, error) {
	if len(specs) == 0 {
		return nil, nil
	}

	pairs := map[string]interface{}{}
	sawProject := false
	for _, spec := range specs {
		if spec == "project" {
			sawProject = true
			continue
		}
		idx := strings.Index(spec, "=")
		if idx <= 0 || idx == len(spec)-1 {
			return nil, fmt.Errorf("invalid --units value: %s (expected 'project' or kind=unit, e.g. length=ft)", spec)
		}
		pairs[spec[:idx]] = spec[idx+1:]
	}

	if sawProject {
		if len(pairs) > 0 {
			return nil, fmt.Errorf("cannot mix 'project' with kind=unit pairs in --units")
		}
		return "project", nil
	}
	return pairs, nil
}

func makeSend(baseURL string, opts globalOptions) abstractions.SendCommandFunc {
	sseClient := client.NewSseClient(baseURL)
	sseClient.TimeoutSeconds = opts.timeout
	sseClient.DefaultTimeoutSeconds = instance.DefaultTimeoutFor(baseURL)
	sseClient.NoWait = opts.noWait
	units := parseUnitsSpec(opts.units)
	fetcher := discovery.NewSchemaFetcher(baseURL, &http.Client{Timeout: 0})
	return abstractions.SendCommandFunc(func(ctx context.Context, cmd string, params interface{}, extra ...map[string]interface{}) int {
		stepUnits := units
		if override, ok := ctx.Value(client.UnitsKey{}).(client.UnitsOverride); ok {
			stepUnits = override.Spec
		}
		recorded := topLevel(extra)
		if stepUnits != nil {
			extra = append(extra, map[string]interface{}{"units": stepUnits})
		}
		expectDocument := opts.expectDocument
		if expectDocument != "" {
			extra = append(extra, map[string]interface{}{"expected_document": expectDocument})
		}
		for _, e := range extra {
			if v, ok := e["expected_document"].(string); ok && v != "" {
				expectDocument = v
			}
		}
		requestID, err := requestIDFor(ctx, opts, cmd, params, topLevel(extra))
		if err != nil {
			fmt.Fprintln(os.Stderr, "Error: "+err.Error())
			return client.ExitUsage
		}
		sseClient.RequestID = requestID
		runID := opts.runID
		if v, ok := ctx.Value(client.RunIDKey{}).(string); ok && v != "" {
			runID = v
		}
		write := isWrite(fetcher, cmd)
		var bridgeInstanceID, documentTitle string
		if runID != "" {
			probeCtx, cancel := context.WithTimeout(ctx, runProbeTimeout)
			bridgeInstanceID, documentTitle = probeRun(probeCtx, baseURL)
			cancel()
		}
		var base, sent runjournal.Step
		if runID != "" {
			base = newStep(runID, cmd, params, requestID, write, firstNonEmpty(documentTitle, expectDocument), bridgeInstanceID, stepUnits, recorded, ctx)
			sent = journalSent(base)
		}
		exit := sseClient.Execute(ctx, cmd, params, extra...)
		if runID != "" {
			journalStep(base, sent, exit, sseClient)
		}
		facts := hintFacts(ctx, sseClient, baseURL, exit, write)
		if action, ok := nextaction.Hint(exit, facts); ok {
			fmt.Fprintln(os.Stderr, nextaction.HintLine(action))
		}
		return exit
	})
}

const runProbeTimeout = 5 * time.Second

var probeClient = &http.Client{Timeout: runProbeTimeout}

// hintFacts is what the execute path knows of the task for the hint: what
// the SseClient remembers and, after a deadline, the outcome the bridge
// records, because the deadline frame carries none.
func hintFacts(ctx context.Context, sseClient *client.SseClient, baseURL string, exit int, write bool) nextaction.Facts {
	facts := nextaction.Facts{TaskID: sseClient.LastTaskID, TaskOutcome: sseClient.LastOutcome, ErrorCode: sseClient.LastErrorCode, Write: write}
	if exit == client.ExitTimeout && facts.TaskID != "" && facts.TaskOutcome == "" {
		probeCtx, cancel := context.WithTimeout(ctx, runProbeTimeout)
		defer cancel()
		facts.TaskOutcome = builtin.TaskOutcome(probeCtx, probeClient, baseURL, facts.TaskID)
	}
	return facts
}

// requestIDFor picks the X-Request-Id of one execute: the step's own id
// when a run resends it, else --request-id, else the id --fingerprint
// derives from the command, its parameters and its top-level request
// fields, else a fresh random id.
func requestIDFor(ctx context.Context, opts globalOptions, cmd string, params interface{}, topLevel map[string]interface{}) (string, error) {
	if v, ok := ctx.Value(client.RequestIDKey{}).(string); ok && v != "" {
		return v, nil
	}
	if opts.requestID != "" {
		return opts.requestID, nil
	}
	if opts.fingerprint != "" {
		return fingerprint.Derive(opts.fingerprint, cmd, params, topLevel)
	}
	return generateRequestID(), nil
}

// isWrite reports whether a command changes the model. A command the
// schema does not describe counts as a write, so an unknown outcome is
// read back rather than resent.
func isWrite(fetcher *discovery.SchemaFetcher, cmd string) bool {
	def := fetcher.FetchCommand(cmd)
	return def == nil || !def.ReadOnly
}

// probeRun reads the bridge instance and the active document before a
// journaled execute, so the step line names the model it ran against.
func probeRun(ctx context.Context, baseURL string) (bridgeInstanceID, documentTitle string) {
	if host, err := client.FetchHost(ctx, probeClient, baseURL); err == nil {
		bridgeInstanceID = host.BridgeInstanceID
	}
	return bridgeInstanceID, client.FetchDocumentTitle(ctx, probeClient, baseURL)
}

// newStep is the journal line of a step before it is sent, with the units
// spec and the top-level request fields it is sent with.
func newStep(runID, cmd string, params interface{}, requestID string, write bool, documentTitle, bridgeInstanceID string,
	units interface{}, extra map[string]interface{}, ctx context.Context) runjournal.Step {
	step := runjournal.Step{
		RunID:            runID,
		Command:          cmd,
		RequestID:        requestID,
		Write:            write,
		DocumentTitle:    documentTitle,
		BridgeInstanceID: bridgeInstanceID,
		Units:            units,
		Extra:            extra,
	}
	if params != nil {
		step.Parameters, _ = json.Marshal(params)
	}
	if n, ok := ctx.Value(client.ResendOfKey{}).(int); ok {
		step.ResendOf = n
	}
	return step
}

// journalSent records a step before the bridge is asked, so a client that
// dies mid-step leaves the request id a resume looks the step up by. It
// returns the line as written, or a zero step when the journal refused it.
func journalSent(step runjournal.Step) runjournal.Step {
	sent, err := runjournal.Append(step)
	if err != nil {
		fmt.Fprintf(os.Stderr, "Cannot journal the step to run %s: %v\n", step.RunID, err)
		return runjournal.Step{}
	}
	return sent
}

// journalStep records what the bridge reported for a step on a second
// line with the number of its sent line, or on a fresh line when the
// sent one was refused.
func journalStep(base, sent runjournal.Step, exit int, sseClient *client.SseClient) {
	step := base
	if sent.Step > 0 {
		step = sent
	}
	step.Timestamp = ""
	step.TaskID = sseClient.LastTaskID
	step.Status = sseClient.LastStatus
	step.Outcome = sseClient.LastOutcome
	step.ExitCode = exit
	if sseClient.LastDocumentTitle != "" {
		step.DocumentTitle = sseClient.LastDocumentTitle
	}
	if _, err := runjournal.Append(step); err != nil {
		fmt.Fprintf(os.Stderr, "Cannot journal the step to run %s: %v\n", step.RunID, err)
	}
}

func firstNonEmpty(values ...string) string {
	for _, v := range values {
		if v != "" {
			return v
		}
	}
	return ""
}

// topLevel merges the top-level request maps of one execute into one, as
// the bridge receives them.
func topLevel(extra []map[string]interface{}) map[string]interface{} {
	if len(extra) == 0 {
		return nil
	}
	merged := make(map[string]interface{})
	for _, e := range extra {
		for k, v := range e {
			merged[k] = v
		}
	}
	return merged
}

func generateRequestID() string {
	b := make([]byte, 4)
	if _, err := rand.Read(b); err != nil {
		return fmt.Sprintf("%d", time.Now().UnixNano())
	}
	return hex.EncodeToString(b)
}

func dispatchDynamic(args []string) int {
	opts := parseGlobalOptions(args)
	baseURL := instance.ResolveURL(opts.url, opts.pid, opts.revit)

	cmdIndex, cmdName, cmdArgs := abstractions.FirstPositionalAt(args)
	if cmdName == "" {
		return 0
	}

	if abstractions.HasLeadingFlag(args, cmdIndex, "--dry-run") {
		fmt.Fprintln(os.Stderr, "Error: --dry-run must come after the command name")
		return client.ExitUsage
	}

	httpClient := &http.Client{Timeout: 0}
	fetcher := discovery.NewSchemaFetcher(baseURL, httpClient)

	if def := fetcher.FetchCommand(cmdName); def != nil {
		dynCmd := discovery.NewDynamicCommand(*def)
		dynCmd.SuggestCommands = suggestCommandsFromFetcher(fetcher, def.Name)
		send := makeSend(baseURL, opts)
		return dynCmd.Handle(context.Background(), cmdArgs, send)
	}

	schema := fetcher.Fetch(false)
	if schema == nil {
		if code, handled := rejectAuthError(baseURL, fetcher); handled {
			return code
		}
		fmt.Fprintf(os.Stderr, "Unknown command: %s\n", cmdName)
		fmt.Fprintln(os.Stderr, "Run 'revit-cli commands' to see available commands.")
		return 1
	}

	for _, def := range schema.Commands {
		if def.Name != cmdName {
			matched := false
			for _, alias := range def.Aliases {
				if alias == cmdName {
					matched = true
					break
				}
			}
			if !matched {
				continue
			}
		}
		dynCmd := discovery.NewDynamicCommand(def)
		dynCmd.SuggestCommands = func(param string) []string {
			return discovery.CommandsAcceptingParam(param, schema.Commands, def.Name)
		}
		send := makeSend(baseURL, opts)
		return dynCmd.Handle(context.Background(), cmdArgs, send)
	}

	if code, handled := rejectAuthError(baseURL, fetcher); handled {
		return code
	}
	fmt.Fprintf(os.Stderr, "Unknown command: %s\n", cmdName)
	if suggestions := suggestFromSchema(cmdName, schema.Commands); len(suggestions) > 0 {
		fmt.Fprintf(os.Stderr, "Did you mean: %s?\n", abstractions.JoinSuggestions(suggestions))
	}
	fmt.Fprintln(os.Stderr, "Run 'revit-cli commands' to see available commands.")
	return 1
}

// suggestCommandsFromFetcher returns a DynamicCommand.SuggestCommands
// callback backed by the fetcher's full schema (TTL-cached, so the extra
// fetch on the unknown-parameter error path is one revalidation at most).
func suggestCommandsFromFetcher(fetcher *discovery.SchemaFetcher, exclude string) func(string) []string {
	return func(param string) []string {
		schema := fetcher.Fetch(false)
		if schema == nil {
			return nil
		}
		return discovery.CommandsAcceptingParam(param, schema.Commands, exclude)
	}
}

// rejectAuthError reports whether the bridge rejected a schema request with
// 401; when it did, it prints guidance that depends on whether the client
// had a key at all, and returns the exit code.
func rejectAuthError(baseURL string, fetcher *discovery.SchemaFetcher) (int, bool) {
	if !fetcher.AuthRejected() {
		return 0, false
	}
	if auth.GetAPIKey(baseURL) == "" {
		fmt.Fprintf(os.Stderr, "The bridge at %s rejected the request: no API key is available (401).\n", baseURL)
		fmt.Fprintln(os.Stderr, "Run 'revit-cli configure setup' to sync keys, or update the bridge add-in and restart Revit so it publishes its key.")
	} else {
		fmt.Fprintf(os.Stderr, "The bridge at %s rejected the API key (401).\n", baseURL)
		fmt.Fprintln(os.Stderr, "Run 'revit-cli configure setup' to re-sync keys, or restart Revit if you just updated the bridge add-in.")
	}
	return client.ExitConnect, true
}

func suggestFromSchema(typed string, defs []models.CommandDef) []string {
	candidates := make([]abstractions.SuggestCandidate, 0, len(defs))
	for _, def := range defs {
		candidates = append(candidates, abstractions.SuggestCandidate{
			Name:    def.Name,
			Aliases: def.Aliases,
		})
	}
	return abstractions.SuggestNames(typed, candidates)
}

func registerBuiltinCmds(root *cobra.Command) {
	root.AddCommand(newBuiltinCmd(
		"ping [--json]", "Test connection to Revit",
		[]string{"revit-cli ping", "revit-cli ping --json"},
		true,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.PingHandler{}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"raw -j <json>", "Send raw JSON command",
		[]string{`revit-cli raw -j "{\"command\":\"ping\"}"`},
		true,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.RawHandler{}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"execute_raw --code <code> | --file <path> | --stdin [--lang csharp]",
		"Execute C# code on the bridge",
		[]string{
			`revit-cli execute_raw --lang csharp --code "return doc.Title;"`,
			`revit-cli execute_raw --file script.cs --lang csharp`,
			`Get-Content script.cs -Raw | revit-cli execute_raw --stdin`,
		},
		true,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.ExecuteRawHandler{}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"status [--json]", "Show service status",
		[]string{"revit-cli status", "revit-cli status --json"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.StatusHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"health [--json]", "Health check",
		[]string{"revit-cli health", "revit-cli health --json"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.HealthHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"task [-ti <id> | --request-id <id>] [--wait <seconds>] [--json] | task answer <id> --button <b>", "Query task status or answer a held dialog",
		[]string{"revit-cli task", "revit-cli task -ti abc123 --wait 30", "revit-cli task --request-id req-7", "revit-cli task -ti abc123 --json", "revit-cli task answer abc123 --button close"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.TaskHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"next [--task <id> | --request-id <id>]", "Name the one next action for the host or a task, with its exit code",
		[]string{"revit-cli next", "revit-cli next --task abc123", "revit-cli next --request-id 5b2f8d41"},
		false,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.NextHandler{}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"decide <id> <choice> [--note <text>] [--grant once|task] [--token]", "Answer a pending decision",
		[]string{`revit-cli decide d_3f9c allow_once`, `revit-cli decide d_3f9c decline --note "Not this model"`, "revit-cli decide d_3f9c allow_for_task --grant task"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.DecideHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"wait --human [--wait <seconds>]", "Wait for the first decision a person owes",
		[]string{"revit-cli wait --human", "revit-cli wait --human --wait 60"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.WaitHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"run <journal|resume|continue> <run_id>", "Read a run journal, plan its resume, or continue it",
		[]string{"revit-cli run journal demo-run", "revit-cli run resume demo-run", "revit-cli run continue demo-run"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.RunHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"failures [--since <rfc3339>] [--command <name>] [-c <name>] [--outcome <value>] [--limit <n>] [-l <n>] [--json] [-j]",
		"List journaled command failures, newest first",
		[]string{"revit-cli failures", "revit-cli failures --outcome rolled_back", "revit-cli failures --since 2026-12-16T00:00:00+08:00", "revit-cli failures --limit 10", "revit-cli failures --json"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.FailuresHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"commands [--refresh]", "List all commands (with cache)",
		[]string{"revit-cli commands", "revit-cli commands --refresh"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.CommandsHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"catalog [--json]", "List all commands (compact index)",
		[]string{"revit-cli catalog", "revit-cli catalog --json"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.CatalogHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"schema <command>", "Show command parameter details",
		[]string{"revit-cli schema create_wall"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.SchemaHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"raw-mode [--enable | --disable]", "Query or toggle raw execution mode",
		[]string{"revit-cli raw-mode", "revit-cli raw-mode --enable", "revit-cli raw-mode --disable"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.RawModeHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"read-only [--enable | --disable]", "Query or toggle the bridge's read-only lock",
		[]string{"revit-cli read-only", "revit-cli read-only --enable", "revit-cli read-only --disable"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.ReadOnlyHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"llms [--save <path>]", "Show Revit API reference (llms.txt)",
		[]string{"revit-cli llms", "revit-cli llms --save llms.txt"},
		true,
		func(baseURL string, httpClient *http.Client) abstractions.CliCommand {
			return builtin.LlmsHandler{BaseURL: baseURL, Client: httpClient}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"list [--json]", "List running Revit instances",
		[]string{"revit-cli list", "revit-cli list --json"},
		false,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.ListHandler{}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"configure <setup|teardown|check|port> [options]",
		"Manage bridge installation and configuration",
		[]string{"revit-cli configure setup", "revit-cli configure check", "revit-cli configure teardown", "revit-cli configure port"},
		false,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.ConfigureHandler{}
		},
	))

	root.AddCommand(newBuiltinCmd(
		"skill <install|show|update|uninstall> [options]",
		"Install and manage the AI agent skill (SKILL.md)",
		[]string{"revit-cli skill install --list", "revit-cli skill install --agent claude,codebuddy", "revit-cli skill update"},
		false,
		func(_ string, _ *http.Client) abstractions.CliCommand {
			return builtin.SkillHandler{}
		},
	))
}

func newBuiltinCmd(use, short string, examples []string, needsURL bool,
	factory func(baseURL string, httpClient *http.Client) abstractions.CliCommand,
) *cobra.Command {
	return &cobra.Command{
		Use:                use,
		Short:              short,
		Example:            strings.Join(examples, "\n"),
		DisableFlagParsing: true,
		SilenceUsage:       true,
		SilenceErrors:      true,
		RunE: func(cmd *cobra.Command, args []string) error {
			for _, a := range args {
				if a == "--help" || a == "-h" {
					return cmd.Help()
				}
			}

			var send abstractions.SendCommandFunc
			var baseURL string
			var httpClient *http.Client

			if needsURL {
				opts := parseGlobalOptions(args)
				baseURL = instance.ResolveURL(opts.url, opts.pid, opts.revit)
				httpClient = &http.Client{Timeout: 0}
				send = makeSend(baseURL, opts)
			} else {
				send = abstractions.SendCommandFunc(func(_ context.Context, _ string, _ interface{}, _ ...map[string]interface{}) int {
					fmt.Fprintln(os.Stderr, "Error: this command does not use the bridge connection.")
					return 1
				})
			}

			h := factory(baseURL, httpClient)
			exitCode = h.Handle(context.Background(), args, send)
			return nil
		},
	}
}
