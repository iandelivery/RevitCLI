# CLI Client Architecture

Go-based command-line client that sends commands to the Revit CLI Bridge via HTTP/SSE.

## Project Structure

```
client/
├── cmd/revit-cli/main.go          # Entry point: arg parsing, command dispatch
├── internal/
│   ├── abstractions/              # Contracts and shared utilities
│   │   ├── command.go             # CliCommand interface, CommandMetadata, SendCommandFunc
│   │   ├── categories.go          # CommandCategory enum, MapCategory, CategoryOrder
│   │   └── arghelper.go           # FindArg, HasFlag, GetInt, GetDouble, ParseIDs
│   ├── client/                    # Core client implementation
│   │   ├── registry.go            # CommandRegistry (case-insensitive, order-preserving)
│   │   ├── sseclient.go           # SSE transport with legacy polling fallback; keeps the task's last facts
│   │   ├── host.go                # FetchHost (GET /api/health), FetchDocumentTitle
│   │   ├── nextaction/            # The agent contract: Facts → one Action and exit code
│   │   ├── fingerprint/           # Deterministic X-Request-Id from a key, command and parameters
│   │   ├── runjournal/            # Run journal (JSON Lines, locked appends) and the resume planner
│   │   ├── helptext.go            # Help text generation
│   │   ├── builtin/               # Always-available commands (no server needed)
│   │   │   ├── system.go          # ping, status, health, task (status and answer), raw
│   │   │   ├── next.go            # next (facts → next action)
│   │   │   ├── decisions.go       # decide, wait --human
│   │   │   ├── run.go             # run journal | resume | continue
│   │   │   ├── executeraw.go      # execute_raw (forwards to bridge)
│   │   │   ├── failures.go        # failures (lists the bridge failure journal)
│   │   │   ├── rawmode.go         # raw-mode (query/toggle via /api/raw-mode)
│   │   │   ├── configure.go       # configure setup|teardown|check|port
│   │   │   ├── instances.go       # list (instance discovery)
│   │   │   ├── commands.go        # commands, schema (schema browsing)
│   │   │   └── llms.go            # llms (API reference)
│   │   └── discovery/             # Schema-driven command discovery
│   │       ├── cache.go           # SchemaCache (TTL, ETag, atomic writes, version-aware)
│   │       ├── fetcher.go         # SchemaFetcher (HTTP + ETag + version detection)
│   │       ├── dynamic.go         # DynamicCommand (schema → CLI handler)
│   │       └── instances.go       # Bridge-side instance discovery helpers
│   ├── config/                    # Configuration loading
│   │   ├── config.go              # CliBridgeConfig, Load, Validate
│   │   └── default_config.json   # Embedded defaults
│   ├── instance/                  # Instance discovery
│   │   └── discovery.go           # Discover, ResolveURL, isProcessAlive
│   └── models/                    # Data transfer objects
│       ├── schema.go              # CommandSchema, CommandDef, CommandParamSchema
│       ├── input.go               # RevitCommandInput
│       └── response.go            # CommandResponse, QueuedCommand
├── go.mod
├── build.ps1
└── README.md
```

## Request Flow

```
User runs: revit-cli.exe --revit 2022 get_elements -c OST_Walls
                    │
                    ▼
┌─────────────────────────────────────────────────────────────┐
│  main.go: run()                                             │
│  1. parseArgs() → resolve base URL                          │
│  2. registerBuiltIns() → populate CommandRegistry           │
│  3. Check registry for built-in command                     │
│  4. If not found → SchemaFetcher.Fetch() → DynamicCommand   │
│  5. cmd.Handle(ctx, args, sendCommand)                      │
└─────────────┬───────────────────────────────────────────────┘
              │
              ▼
┌─────────────────────────────────────────────────────────────┐
│  SseClient.Execute()                                        │
│  1. POST /api/execute with Accept: text/event-stream        │
│  2. Read SSE stream: accepted → progress → completed/failed │
│  3. On SSE failure → fallback to polling GET /api/task/{id} │
│  4. Return exit code (0 = success, 1 = failure)             │
└─────────────────────────────────────────────────────────────┘
```

## Component Details

### 1. Entry Point — `cmd/revit-cli/main.go`

**Responsibilities**: Argument parsing, URL resolution, command registration, dispatch.

**Arg Parsing** (`parseArgs`):
- Scans `--url`, `--pid`, `--revit` flags
- First non-flag argument is the command name
- Remaining arguments are command-specific

**Dispatch Strategy**:
1. Register all built-in commands
2. If command name matches a built-in → execute immediately (no network call)
3. If not found → lazy schema discovery → register dynamic commands → retry
4. If still not found → "Unknown command" error

**Version**: Injected at build time via `-ldflags "-X main.Version=$version"`.

### 2. Command Abstractions — `internal/abstractions/`

**CliCommand Interface**:
```go
type CliCommand interface {
    Metadata() CommandMetadata
    Handle(ctx context.Context, args []string, send SendCommandFunc) int
}
```

**SendCommandFunc**: `func(ctx context.Context, command string, parameters interface{}) int`
- The transport abstraction that decouples command logic from HTTP/SSE details
- Currently wired to `SseClient.Execute`

**CommandCategory**: Groups commands for help text display (System, Query, Create, Modify, etc.)

**ArgHelper**: Centralized argument parsing with type safety:
- `FindArg(args, flags...)` → `(string, bool)` — rejects values starting with `-`
- `HasFlag(args, flags...)` → `bool`
- `GetInt/GetDouble(args, flags...)` → typed value + ok
- `ParseIDs(ids)` → `[]int` — comma-separated integer list
- `TryParseValue(value)` → auto-detect int/float64/string

### 3. Command Registry — `internal/client/registry.go`

**Properties**:
- Case-insensitive name lookup
- Preserves registration order for help text
- Duplicate registration is rejected with a warning log (built-ins take priority)
- Alias support: `RegisterAlias("raw_exec", "execute_raw")`

**Thread Safety**: Not required — the registry is populated in `main()` before concurrent access.

### 4. SSE Client — `internal/client/sseclient.go`

**Transport**: HTTP POST with `Accept: text/event-stream` header.

**SSE Event Handling**:

| Event | Action |
|-------|--------|
| `accepted` | Capture `task_id` for fallback polling |
| `progress` | Display progress bar (pct + message) |
| `waiting` | Print the decision document to stdout as JSON, once per decision id |
| `completed` | Print result, return exit code 0 |
| `failed` | Print error, return exit code 1 |
| `heartbeat` | With a pending `decision`: print it to stdout once per decision id (mid-park attach) and the countdown to stderr; without one, end the countdown line |

**SSE Spec Compliance**:
- Comment lines (`:` prefix) are ignored
- Multi-line `data:` fields accumulated with `strings.Builder`
- Blank line dispatches the accumulated event

**Fallback Chain**:
1. SSE stream read error → `fallbackPollLastTask()`
2. Poll `GET /api/task/{id}` with 500ms interval, 120s max wait
3. Context-based cancellation via `select` instead of `time.Sleep`

**Heartbeat Timeout**: 30 seconds. If no data arrives within this window, the stream is considered dead and fallback polling begins.

**Goroutine Safety**: `readLineWithTimeout` uses `context.WithCancel` to ensure the read goroutine is always cleaned up, preventing leaks.

### 5. Schema Discovery — `internal/client/discovery/`

#### 5.1 SchemaFetcher

**Fetch Flow**:
```
Fetch(forceRefresh=false)
  │
  ├─ Cache hit (TTL valid, version matches) → return cached schema
  │
  ├─ Cache miss or expired:
  │   ├─ GET /api/commands with If-None-Match header
  │   │
  │   ├─ 304 Not Modified → Touch() TTL, return cached
  │   │
  │   ├─ 200 OK → parse, save to cache, save ETag, return
  │   │
  │   └─ Network error → return stale cache (graceful degradation)
  │
  └─ Version change detected → force re-fetch
```

**Version-Change Detection**: Compares `ServerInfo.BridgeVersion` in cached schema against the running server. If different, the cache is treated as stale even if TTL hasn't expired.

#### 5.2 SchemaCache

**Properties**:
- TTL: 30 minutes
- Thread-safe: `sync.Mutex` protects all file operations
- Atomic writes: temp file + `os.Rename` to prevent corruption
- ETag persistence for conditional revalidation
- `Touch()` refreshes TTL on 304 responses
- Stale-cache fallback when bridge is unreachable

**Cache Key**: Derived from server URL (e.g. `localhost_5041`). IPv6 brackets are stripped.

**Data Directory** (cascading resolution):

| Priority | Path | Use Case |
|----------|------|----------|
| 1 | `$REVIT_CLI_DATA_DIR` | CI/headless override |
| 2 | `%LOCALAPPDATA%\revit-cli\` | Windows best practice |
| 3 | `%USERPROFILE%\.revit-cli\` | Dot-folder fallback |
| 4 | `<exe dir>\.revit-cli\` | Portable mode |

#### 5.3 DynamicCommand

**Schema → Handler**: Converts a `CommandDef` from the bridge schema into a `CliCommand` implementation at runtime.

**Parameter Coercion** (`coerce()`):

| Schema Type | Go Type | Error Handling |
|-------------|---------|----------------|
| `int` | `int` | Falls back to string; the validator refuses it by name |
| `double` | `float64` | Falls back to string; the validator refuses it by name |
| `bool` | `bool` | Falls back to string; the validator refuses it by name |
| `int[]` | `[]interface{}` | Keeps the raw element; the validator refuses the array and names the index |
| `double[]` | `[]interface{}` | Keeps the raw element; the validator refuses the array and names the index |
| `bool[]` | `[]interface{}` | Keeps the raw element; the validator refuses the array and names the index |
| `string[]` | `[]string` | Comma-split with trim |
| `string` (default) | `string` | No conversion |

The scalar grammars are the bridge's (`parseIntValue`/`parseDoubleValue`/`parseBoolValue` in
`validate.go`), so `t`, `1_000` and `0x1p4` are refused before sending exactly as the
bridge's shared case file refuses them.

**Required Parameter Validation**: Missing required parameters produce per-parameter error messages and a usage hint.

**Built-in Priority**: Dynamic commands whose names match a built-in are silently skipped during registration.

### 6. Instance Discovery — `internal/instance/discovery.go`

**Discover Flow**:
1. Read all `revit-*.json` files from instances directory
2. Parse each as `InstanceInfo`
3. Check if PID is alive (Windows: `tasklist`, Unix: `Signal(0)`)
4. Clean up stale files (dead PID → delete file)
5. Sort by version (desc), then PID (asc)

**URL Resolution** (`ResolveURL`):

```
--url <url>          → use directly
--pid <pid>          → find instance with matching PID
--revit <version>    → find first instance of that version
auto-discover        → single instance → use it
                     → multiple → prompt user
no instances         → error: start Revit and enable the bridge
```

**Process Alive Detection**:
- **Windows**: `tasklist /FI "PID eq {pid}" /NH /FO CSV` — reliable since `os.FindProcess` always succeeds on Windows
- **Unix**: `os.FindProcess(pid).Signal(nil)` — standard approach

### 7. Built-in Commands — `internal/client/builtin/`

| Command | Type | Transport | Description |
|---------|------|-----------|-------------|
| `ping` | Bridge | SSE | Test connection via `execute ping` |
| `status` | HTTP | GET `/api/status` | Server status |
| `health` | HTTP | GET `/api/health` | Health check |
| `task` | HTTP | GET `/api/task/{id}?wait=N` or `/api/task?request_id=<id>`; POST `/api/task/{id}/answer` | Task status query; `--wait` holds the request until the next outcome; `answer` answers a held dialog |
| `next` | HTTP | GET `/api/health`, `/api/task/...`, `/api/decisions?wait=0` | Prints the one next action of the contract table with its exit code |
| `decide` | HTTP | POST `/api/decisions/{id}/decide` | Answer a decision; `--token` sends the decision token as the bearer; a settled decision (409 `decision_conflict`, `decision_expired`, `decision_cancelled`) exits 1 with a `read_back` line, 403 keeps exit 5 |
| `wait` | HTTP | GET `/api/decisions?wait=N` | `--human` long-polls for the first pending decision |
| `run` | HTTP + file | `<data dir>/runs/<id>.jsonl`; GET `/api/health`, `/api/task/...` | Journal, read-only resume plan, or continue from the next step |
| `failures` | HTTP | GET `/api/failures` | Failure journal query, newest first; `--since`, `--command` and `--outcome` filter, `--limit` caps at 500 |
| `raw` | Bridge | SSE | Send raw JSON command |
| `execute_raw` | Bridge | SSE | Execute C# code |
| `raw-mode` | HTTP | GET/POST `/api/raw-mode` | Query/toggle raw execution |
| `list` | Local | File system | List running instances |
| `commands` | HTTP | GET `/api/commands` | Browse command schemas |
| `schema` | HTTP | GET `/api/commands/{name}` | Single command schema |
| `llms` | HTTP | GET `/api/llms.txt` | Revit API reference |
| `configure` | Local | File system | setup/teardown/check/port |

**Command Categories**:
- **Bridge commands** (`ping`, `raw`, `execute_raw`): Sent to bridge via `SendCommandFunc` (SSE)
- **HTTP commands** (`status`, `health`, `task`, `next`, `decide`, `wait`, `run`, `failures`, `raw-mode`, `commands`, `schema`, `llms`): Direct HTTP GET/POST
- **Local commands** (`list`, `configure`): No server connection needed

### 8. Configuration — `internal/config/`

**CliBridgeConfig**:

| Field | Type | Default | Validation |
|-------|------|---------|------------|
| `schema_version` | `string` | `"1"` | — |
| `enabled` | `bool` | `true` | — |
| `port` | `int` | `5000` | 1–65535 |
| `auto_port` | `bool` | `true` | — |
| `default_timeout_seconds` | `int` | `180` | >= 1 |
| `max_command_queue_size` | `int` | `100` | >= 1 |
| `allow_raw_execution` | `bool` | `false` | — |

**Loading**: Embedded `default_config.json` provides compile-time defaults. Runtime config overrides from `.config/cli_bridge_setting.json`. Zero values are filled from defaults. Validation warns but does not reject.

### 9. Models — `internal/models/`

**Wire Contract**: All JSON field names use `snake_case` to match the C# bridge server.

**Key Types**:
- `CommandSchema` — Full schema response (`version`, `server_info`, `commands[]`)
- `CommandDef` — Single command metadata (`name`, `description`, `parameters[]`, `aliases[]`)
- `CommandParamSchema` — Parameter definition (`name`, `type`, `required`, `default`, `short_flag`, `enum_values`)
- `RevitCommandInput` — Command request (`command`, `parameters`, `task_id`, `timeout_seconds`, `async`, `dry_run`)
- `CommandResponse` — Command result (`task_id`, `status`, `message`, `data`, `error_details`)
- `QueuedCommand` — Internal queue item (`task_id`, `command`, `parameters`, `dry_run`)

### 10. The agent contract

One Go table is the single source of what an agent does next. `Facts` is what the agent sees (health reachable or refused, instance count and pin, task status and outcome, host `ui_state` and pump, dialog state `none | covered | hold_open | foreign`, pending decision kind, options and id, receipt empty or absent, write flag, error code, bridge instance ids, open journal steps). `Decide(Facts) Action` reads the table top to bottom and the first row that matches wins; `Action` is a stable snake_case `Do`, the command text `Run`, and the exit code. The zero `Facts` answer `ready`/0.

| The agent sees | Exit | The one next action (`Do` → `Run`) |
|---|---|---|
| `/api/health` refused | 2 | `list_instances` → `revit-cli list`. Never kill an instance the bridge did not start |
| several instances, none pinned | 2 | `pin_instance` → `revit-cli list`, then `--pid <n>` |
| `pending` behind another task | 6 | `skip_or_wait` → `revit-cli task skip <id>`, or wait |
| `timeout` with `not_started`, its request id released | 6 | `resend` → resend with a new request id |
| `running`, pump alive (or `timeout` with `unknown`, no `late_outcome` yet) | 3 | `wait_for_task` → `revit-cli task <id> --wait 60` until `late_outcome`. Never resend; a `late_outcome` of `completed` or `failed` settles the task |
| `ui_state: unresponsive` | 7 | `host_unresponsive` → stop enqueueing, ask the human |
| dialog covered by a rule or a declared answer (`answered_by`) | 0 | `answered_by_bridge` → nothing |
| dialog held open, or a pending `dialog` decision | 5 | `decide` → `revit-cli decide <id> <choice>` or `revit-cli task answer <id> --button <b>` |
| destructive dialog or operation, no grant | 5 | `human_decides` → a human decides |
| foreign window, seen by the probe only | 5 | `human_closes_window` → a human closes it in Revit |
| `waiting_for_user` (task, host or a pending decision) | 5 | `wait_for_human` → `revit-cli wait --human`, or end the turn and `revit-cli run resume` |
| open steps in the run journal | 0 | `resume_run` → `revit-cli run resume <run_id>` |
| `bridge_instance_id` differs from the journal | 0 | `bridge_restarted` → `revit-cli run resume <run_id>` marks them `lost`; read back or ask the human |
| write with `outcome: unknown` or `lost` | 4 | `read_back` → `revit-cli task <id>` for the receipt. Never resend |
| `failed` / `outcome: rolled_back` | 4 | `fix_input` → `revit-cli failures`; do not loop on the same input |
| completed with an empty receipt | 0 | `no_op` → continue |

Two callers share it. `revit-cli next` gathers the facts (`GET /api/health`, the task when `--task`/`--request-id` names one, `GET /api/decisions?wait=0`) and prints `{exit_code, next_action: {do, run}, facts}`. The execute path (`makeSend` in `main.go`) turns an exit of 2, 3 or 4 into the same action through `Hint` and prints one stderr line `next_action: <do> | <run>`; the SseClient keeps the task's last id, status, outcome, error code and receipt for it, and after a deadline, whose frame carries no outcome, it reads the outcome from `GET /api/task/{id}` so a task that never started hints `resend`. `decide` reads the body's `error_code` before the status. A decision the bridge answers settled, `decision_conflict`, `decision_expired` or `decision_cancelled`, exits 1 with the line `next_action: read_back | revit-cli task -ti <task_id>`, because nobody waits for it; the 403 of a rule without a grant keeps exit 5, since the window is still open.

**The run journal** (`internal/client/runjournal`). With `--run <id>` every execute appends two lines to `<data dir>/runs/<id>.jsonl` (`discovery.RunsDir()`, so `%LOCALAPPDATA%\revit-cli\runs`): one before the bridge is asked, with the timestamp, run id, step number, command, parameters, units spec, top-level request fields, request id, write flag, document title and `bridge_instance_id` (both probed before the call), and one after it answers, with the same number plus the task id, status, outcome and exit code. A client killed mid-step leaves the sent line, so a resume still knows the request id. Appends to one journal are serialized within the process and each line is one `Write` ending in `\n`; a torn last line is left alone and the next line starts on a new line. `PlanResume` is pure: a step counts by its last line, finished steps are `done`, a step the bridge never held, or one whose task timed out without starting, is `resend` with a new request id, any other task carrying `not_started` is a refusal the agent fixes and stays `open` with the bridge's status, an ended unknown write is `read_back`, a step from an earlier bridge instance is `lost`, the rest stay `open` with the bridge's current status. A `late_outcome` of `completed` or `failed` settles the task it belongs to, for the planner and for `next --task`; `skipped` stays a timeout that never started. `run resume` prints the plan and exits with the table's code; `run continue` resends in order through the same send function (the request id, run id, origin step and units spec travel in the context), carries the recorded top-level request fields and the recorded document as `expected_document`, and stops at the first step that needs the agent or fails.

**The fingerprint key** (`internal/client/fingerprint`). `--fingerprint <key>` derives `X-Request-Id` as `sha256(key "\n" command "\n" canonicalJSON(parameters) "\n" canonicalJSON(top-level request fields))` in lowercase hex, cut to the 8 characters the bridge itself mints, so a re-run of the same logical step replays the bridge's task. The top-level fields are the ones sent beside the parameters, such as `units`, `expected_document` or a raw payload's `dry_run`, so a request that means something else never replays the first task. It conflicts with `--request-id` (exit 1).

## Security Model

| Concern | Mitigation |
|---------|------------|
| Raw execution | Enabled by default (`allow_raw_execution: true`); runtime toggle via `raw-mode` command |
| Network exposure | Bridge listens on `localhost` only |
| Flag consumption | `FindArg` rejects values starting with `-` |
| Request body size | Bridge enforces 10 MB limit |
| Queue overflow | Bridge returns HTTP 429 when queue is full |

## Error Handling Strategy

| Layer | Strategy |
|-------|----------|
| Network | Graceful degradation: stale cache, fallback polling |
| Command | Exit code 1 + stderr message |
| Config | Warn and use defaults (non-fatal) |
| Cache | Log error, return nil (caller falls back) |
| Process alive | Conservative: assume alive if check fails |
