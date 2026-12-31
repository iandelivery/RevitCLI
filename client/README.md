# RevitCliClient

A standalone command-line client written in Go that enables AI agents to drive
Autodesk Revit through the Revit CLI Bridge HTTP API.

This is a Go port of the C# `RevitCliClient`, following the same architectural
patterns: command registry, lazy schema discovery, SSE streaming with polling
fallback, and type-safe argument parsing.

**Pure Go · Zero Revit Dependency · Single Static Binary**

## How It Works

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     Revit CLI Bridge         │
│  CLI Client  │   stream                 │     (Revit Add-in)           │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE Event Stream       │  Receives HTTP requests,     │
│              │◄───────────────────────  │  executes on Revit main      │
│              │   event: accepted        │  thread, streams progress.   │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

## Requirements

- **Go 1.26+** — for building
- **Revit** (2019–2024) — with the CLI Bridge add-in installed and running

## Build

The project ships with `build.ps1`, a PowerShell script that compiles the Go
binary and packages it as an Open Skill beside the repo-maintained `SKILL.md`.

### Prerequisites

- **Go 1.26+** — on `PATH` (install with `winget install GoLang.Go` if missing)
- **PowerShell 5+** (preinstalled on Windows)

### Build the skill (default)

```powershell
.\build.ps1
```

This runs `go vet`, then `go build -o revit-cli.exe ./cmd/revit-cli`, and
finally drops the executable into `skills\revit-cli\` beside the
repo-maintained `SKILL.md` (kept as is; the script never overwrites it).

Output:

```
skills\revit-cli\
  revit-cli.exe
  SKILL.md
```

### Build with a custom skill name

```powershell
.\build.ps1 -SkillName "revit-cli-bridge"
```

Produces `skills\revit-cli-bridge\` with the binary; the skill file keeps the
name `SKILL.md` in every skill directory. The default is `revit-cli`.

### Skip `go vet` (faster iteration)

```powershell
.\build.ps1 -SkipVet
```

### Build the binary directly (no skill packaging)

If you only need the raw executable without the skill wrapper:

```bash
go build -o revit-cli.exe ./cmd/revit-cli
```

## Quick Start

1. Start Revit and enable the CLI Bridge (via the Ribbon toggle button)
2. Verify the connection:

```bash
revit-cli.exe ping
```

3. Run commands:

```bash
revit-cli.exe get_levels
revit-cli.exe get_elements --category OST_Walls
revit-cli.exe create_wall --start-x 0 --start-y 0 --end-x 5000 --end-y 0 --level_id 3001
```

## Units

Commands speak the **units contract**: an agent never sees a Revit internal unit. Every dimensional argument and response value is expressed in the request unit of its kind, and every response carries a `units` echo naming the units used. Canonical defaults: `length=mm`, `area=m2`, `volume=m3`, `angle=deg`; allowed per kind: length `mm cm m ft in`, area `m2 mm2 ft2`, volume `m3 cm3 mm3 ft3 in3 l`, angle `deg rad`.

Choose units per invocation with the `--units` flag — repeatable `kind=unit` pairs, or `project` to follow the active document's decimal display units (`get_units` reports them):

```bash
revit-cli.exe get_element_boxes --element-ids 12345                      # mm
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345    # ft
revit-cli.exe --units length=m --units angle=rad get_element_locations --element-ids 12345
revit-cli.exe --units project get_rooms                                  # document units
revit-cli.exe get_units                                                  # project/canonical/allowed matrices
```

Invalid specs (`--units bogus`) and mixing `project` with pairs fail with a usage error before connecting. Outputs round to 3 decimals; inputs are never rounded. Command schemas declare `unit_kind` per dimensional parameter, and `get_parameters` reports each parameter's `unit_kind` (`raw` when the contract does not convert that spec yet). `execute_raw` scripts bypass the contract and talk to the Revit API directly in internal feet.

## Multi-Instance Usage

When multiple Revit instances are running, use instance discovery to target a specific one:

```bash
# List all running Revit instances
revit-cli.exe list

# Connect to a specific Revit version
revit-cli.exe --revit 2022 ping

# Connect to a specific instance by PID
revit-cli.exe --pid 5678 ping

# Explicit URL override (highest priority)
revit-cli.exe --url http://localhost:5041 ping
```

If only one Revit instance is running, it is auto-selected. If multiple instances are found and no selector is provided, the client displays the instance list and exits.

## Configuration

| Option | Default | Description |
|--------|---------|-------------|
| `--url <url>` | auto-discover | Revit CLI server address |
| `--pid <pid>` | — | Connect to a specific Revit instance by process ID |
| `--revit <version>` | — | Connect to a specific Revit version (e.g. 2022) |
| `--timeout <seconds>` | bridge default | Per-command budget sent as `timeout_seconds`. Without the flag nothing is sent and the bridge applies its `default_timeout_seconds` (180 unless configured; the client then waits that long, or 120 s for a bridge that publishes none). Reports `timeout`; cannot stop the command |
| `--no-wait` | off | Submit, print `task_id`, exit 0; poll later with `task -ti <id> --wait 30` |
| `--request-id <id>` | random | Stable retry key; the bridge returns the existing task on a repeat |
| `--fingerprint <key>` | — | Derive the request id from the key, the command name, its canonical parameters and its top-level request fields such as `--units` (SHA-256, 8 hex chars), so a re-run of the same logical step replays the bridge's task while a changed request runs anew. Conflicts with `--request-id` (exit 1) |
| `--run <id>` | — | Journal every execute to `<data dir>/runs/<id>.jsonl`: one line when the step is sent (request id, parameters, units, top-level request fields, document, bridge instance) and one when the bridge answers it (task id, status, outcome, exit code). A client killed mid-step leaves the sent line, so `run resume` and `run continue` still find the step by its request id |
| `--units <kind=unit \| project>` | canonical | Request units for the invocation, repeatable (`--units length=ft`); see [Units](#units) |
| `--expect-document <title or full path>` | — | Refuse the command with exit 4 unless the active document's title or full path matches (`document_info` reports both); the file name alone (`model.rvt`) is neither |
| `--help`, `-h` | — | Show help (dynamic commands answer from their schema) |

Exit codes: `0` success, `1` usage error, `2` bridge unreachable or auth rejected, `3` timed out and the command still runs, `4` command failed, rolled back, an unknown write, or a write refused while a person is owed (the `next_action:` line then says `wait_for_human` or `human_decides`), `5` waiting for a human (from `next`, `wait`, `decide`, `task answer` and `run resume`), `6` not started (resend with a new request id), `7` host unresponsive. After a command exits 2, 3 or 4 the client prints one stderr line, `next_action: <do> | <command>`, naming the one next step; `revit-cli next` answers the same for a task or the host, and `decide` prints `next_action: read_back | revit-cli task -ti <task_id>` when the decision is already settled (exit 1). stdout carries a stream of JSON documents in order: one `{"event": "waiting", "task_id", "status": "waiting_for_user", "decision": {...}}` document per decision a person owes while the task is parked (the decision's id, kind, question, options and time to live), then the result; progress, `task_id`, the `waiting for a person: <n> s left of <ttl> s` countdown, errors, and a `has_more: true. Run again with --offset <n> …` notice on a cut page go to stderr.

A typed flag whose value does not convert to the parameter's declared type is a usage error too. `revit-cli create_view --type 3d --template_id abc` prints `Error: Parameter 'template_id' must be an integer.` with the usage line and exits 1 before the bridge is contacted — the same sentence and grammar the bridge's shared validation case file carries, checked element by element for array flags: one bad element refuses the whole array and names the index (nothing is dropped with a warning any more), and `minimum`/`maximum` bounds from the schema are checked the same way. A value that converts is sent as its canonical JSON type — a number for `3` and for `"3.0"`, a boolean for `1` — and an omitted flag keeps its schema default, normalized like any other value.

Server-side config is read from `.config/cli_bridge_setting.json`. The client also reads instance registry files from the revit-cli data directory (the discovery order is documented in [ARCHITECTURE.md](ARCHITECTURE.md)) for auto-discovery.

## Built-in Commands

| Command | Description |
|---------|-------------|
| `ping` | Test connection to Revit |
| `list` | List running Revit instances |
| `llms [--save <path>]` | Show Revit API reference (llms.txt) |
| `status` | Show bridge server status |
| `health` | Health check |
| `task [-ti <id> \| --request-id <id>] [--wait <seconds>]` | Query task status (list all if no ID). `--wait` (0 to 60) holds the request until the task's next outcome. After the body, one stderr line explains `late_outcome` or `still_waiting` |
| `task answer <id> --button <b>` | Answer the dialog a task holds open (`ok`, `cancel`, `yes`, `no`, `close`, `commandlink1`…`4`, or a result code). 200 exits 0, 400 and 404 exit 1, 409 (no hold, or an answer already held) exits 5, 401 and 503 exit 2 |
| `task skip <id>` | End a pending task before it starts (`POST /api/task/{id}/skip`). 200 exits 0 with the ended task, 404 exits 1, 409 (no longer pending) exits 4, 401 and 503 exit 2 |
| `next [--task <id> \| --request-id <id>]` | Print `{exit_code, next_action: {do, run}, facts}` for the host, a task and the oldest pending decision, and exit with that code. Without a task it judges the host alone |
| `decide <id> <choice> [--note <text>] [--grant once\|task] [--token]` | Answer a pending decision through `POST /api/decisions/{id}/decide`. `--token` sends `REVIT_CLI_DECISION_TOKEN` as the bearer instead of the API key. 200 exits 0; 400 and 404 exit 1; a settled decision (409 with `error_code` `decision_conflict`, `decision_expired` or `decision_cancelled`) also exits 1 and prints `next_action: read_back \| revit-cli task -ti <task_id>`; 401 and 503 exit 2; 403 (a rule without a grant) and any other 409 exit 5 |
| `wait --human [--wait <seconds>]` | Long-poll `GET /api/decisions` until the first pending decision (exit 5, decision printed) or `--wait` seconds pass (exit 0, `still_waiting: true`). Default 300. Without `--human`: usage error |
| `run <journal\|resume\|continue> <run_id>` | `journal` prints the run journal; `resume` is read-only and names the next step with the table's exit code (2 when the bridge cannot be asked; finished steps skipped, a timeout that never started resent with a new request id, other refusals planned as `fix_input`, unknown writes read back, steps from an earlier bridge instance lost); `continue` resends from there with the recorded parameters, units and request fields, `expected_document` set to the recorded document, and stops at the first step that needs the agent |
| `failures [--since <rfc3339>] [--command <name>] [-c <name>] [--outcome <value>] [--limit <n>] [-l <n>] [--json] [-j]` | List journaled command failures, newest first. A record exists for each command that warned, resolved a failure, rolled back, threw, answered with an error, or was refused before it ran (`outcome` `refused`). `--since` takes an RFC 3339 timestamp with a UTC offset, `--limit` is 1 to 500, `--json` prints the envelope |
| `commands [--refresh]` | List all commands (with local cache) |
| `catalog [--json]` | List all commands as a compact index (`GET /api/catalog`) |
| `raw-mode [--enable \| --disable]` | Query or toggle raw execution mode |
| `read-only [--enable \| --disable]` | Query or toggle the bridge's read-only lock |
| `schema <name>` | Show command parameter details |
| `raw -j <json>` | Send raw JSON command |
| `execute_raw --code <code> \| --file <path> \| --stdin` | Execute C# code on the bridge; `--stdin` reads a piped script |
| `configure <setup\|teardown\|check\|port>` | Manage bridge installation and configuration |
| `skill <install\|show\|update\|uninstall>` | Install and manage the AI agent skill (SKILL.md) |

### configure Sub-commands

| Sub-command | Description |
|-------------|-------------|
| `configure setup` | Install bridge add-in for all detected Revit versions |
| `configure teardown` | Remove bridge add-in from all Revit versions |
| `configure check` | Verify installation health and connectivity |
| `configure port` | Show port assignments for all Revit versions |

### skill Sub-commands

| Sub-command | Description |
|-------------|-------------|
| `skill install --list` | List candidate agent directories (ids: `claude`, `cursor`, `codex`, `trae`, `trae-cn`, `codebuddy`, `workbuddy`, `kimi-work`, `kimi-code`) |
| `skill install --agent <ids>` | Install non-interactively into the named agents (comma-separated) |
| `skill install --target <dir>` / `--project` / `--all` / `--force` | Custom skills root / project-level (cwd) dirs / every detected dir / overwrite |
| `skill show` | Report the local SKILL.md source and install status |
| `skill update` | Re-sync every installed location from the current executable |
| `skill uninstall` | Remove installs (only directories containing a revit-cli manifest; the running exe's own directory is deregistered, not deleted) |

## Use with AI Agents

The packaged `SKILL.md` teaches AI coding agents to drive Revit through this CLI. After running `.\build.ps1`, register the freshly built skill with the agents detected at user level (the default; `--project` targets the current directory instead):

```powershell
.\skills\revit-cli\revit-cli.exe skill install --list
.\skills\revit-cli\revit-cli.exe skill install --agent claude,codebuddy
```

Installation stages a machine-wide binary copy at `%LOCALAPPDATA%\revit-cli\bin\revit-cli.exe` and rewrites the `revit-cli.exe` reference inside `SKILL.md` to that stable path, so agents invoke the right binary even after the original install folder moves or is rebuilt. Use `skill show` to inspect status (it flags a stale binary copy) and `skill update` after rebuilding to refresh both the markdown installs and the staged copy.

## API Reference (llms.txt)

The `llms` command fetches a text reference from `GET /api/llms.txt` that describes the raw Revit API elements, parameters, and classes available in the running instance. Use it when the built-in commands don't cover a specific need:

```bash
# View the reference
revit-cli.exe llms

# Save it to a file
revit-cli.exe llms --save revit-api-ref.txt

# Then use execute_raw for uncovered operations
revit-cli.exe execute_raw --lang csharp --code "return doc.Title;"
```

## Architecture

The CLI client mirrors the C# `RevitCliClient` architecture:

- **Built-in commands** (20) — always available without server contact
- **The agent contract** — one table in `internal/client/nextaction` maps the facts of the host, a task and the pending decisions to the one next action and its exit code; `next` and the `next_action:` stderr line both answer from it (see [ARCHITECTURE.md](ARCHITECTURE.md#10-the-agent-contract))
- **Instance discovery** — reads registry files from the revit-cli data directory (resolved via cascading strategy)
- **Lazy schema discovery** — schema fetched only when a non-built-in command is invoked; dynamic commands answer `--help` from the schema, and unknown names get "Did you mean" suggestions (offline via the stale cache)
- **Local cache** — schema cached with 30-min TTL, stale fallback on network error
- **SSE streaming** — real-time progress and the decision a parked task waits for via Server-Sent Events with polling fallback
- **Embedded config** — default configuration embedded in the binary at compile time

See [../bridge/docs/README.md](../bridge/docs/README.md) for the full protocol spec.

## License

MIT
