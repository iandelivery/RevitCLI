# CLI Reference

Complete operational reference for `revit-cli.exe`. All details that are not trigger-critical live here so SKILL.md stays lean.

## Global Options and Instance Targeting

```
revit-cli.exe [--url <url> | --pid <pid> | --revit <version>] <command> [arguments]
```

- `--url <url>` — talk to an explicit bridge URL
- `--pid <pid>` — target a specific Revit process (e.g. `--pid 5678`)
- `--revit <version>` — target a Revit version (e.g. `--revit 2022`)
- `--timeout <seconds>`, `--no-wait`, `--request-id <id>`, `--units <spec>`, `--expect-document <title or path>` — execution flags, see the SKILL.md section on exit codes
- `--fingerprint <key>` — derive `X-Request-Id` from the key, the command name, the canonical JSON of its parameters and of its top-level request fields such as `units`, `expected_document` or a raw payload's `dry_run` (SHA-256 hex, 8 characters, the length the bridge mints). Re-running the same step replays the bridge's task; a changed request runs anew. Conflicts with `--request-id`: exit 1
- `--run <id>` — journal every execute to `%LOCALAPPDATA%\revit-cli\runs\<id>.jsonl`: one line when the step is sent (timestamp, run id, step number, command, parameters, units, top-level request fields, request id, write, document title, bridge instance id) and one with the same step number when the bridge answers (task id, status, outcome, exit code). A client killed mid-step leaves the sent line. The run id is 1 to 64 letters, digits, dots, underscores or dashes

Instance registry files are stored under `%LOCALAPPDATA%\revit-cli\instances\`, one JSON per running Revit (`revit-<year>-<pid>.json`).

## Built-in Commands

| Command | Description |
|---------|-------------|
| `ping` | Test connection to Revit |
| `list` | List running Revit instances. `--json` omits the API key |
| `llms [--save <path>]` | Show Revit API reference (llms.txt), optionally save to file |
| `status` | Show bridge server status |
| `health` | Health check |
| `task [-ti <id> \| --request-id <id>] [--wait <seconds>]` | Query task status (list all if no ID). `--wait` (0 to 60) holds the request until the task's next outcome |
| `task answer <id> --button <b>` | Answer the dialog a task holds open: `ok`, `cancel`, `yes`, `no`, `close`, `abort`, `retry`, `ignore`, `help`, `try again`, `continue`, `commandlink1`…`commandlink4`, or a result code. 200 exits 0; 400 (unknown button) and 404 exit 1; 409 (no hold, or an answer already held) exits 5; 401 and 503 exit 2 |
| `task skip <id>` | End a pending task before it starts (`POST /api/task/{id}/skip`). 200 exits 0 with the ended task; 404 exits 1; 409 (no longer pending) exits 4 and the body carries the task's current status; 401 and 503 exit 2 |
| `next [--task <id> \| --request-id <id>]` | The one next action for the host, a task and the oldest pending decision, printed as `{exit_code, next_action: {do, run}, facts}`; exits with that code. Without a task it judges the host alone |
| `decide <id> <choice> [--note <text>] [--grant once\|task] [--token]` | Answer a pending decision (`POST /api/decisions/{id}/decide`). `--token` sends the decision's single-use token from the environment variable `REVIT_CLI_DECISION_TOKEN` as the bearer instead of the API key; the token never appears in an argument. 200 exits 0; 400 (choice not an option) and 404 exit 1; a 409 whose body carries `error_code` `decision_conflict`, `decision_expired` or `decision_cancelled` also exits 1, with one stderr line `next_action: read_back \| revit-cli task -ti <task_id>`, because nobody waits for that decision any more; 401 (token rejected) and 503 exit 2; 403 (a rule without a grant) and any other 409 exit 5 |
| `wait --human [--wait <seconds>]` | Long-poll `GET /api/decisions?wait=N` (N from `--wait`, default 300, in spans of at most 60) for the first pending decision. The decision is printed and the command exits 5; when the wait passes with none, `still_waiting: true` and exit 0. Without `--human`: usage error, exit 1 |
| `run journal <run_id>` | Print the run journal |
| `run resume <run_id>` | Read-only. Asks the bridge for every open step, a step with only its sent line by request id: finished steps are `done` (a `late_outcome` of `completed` or `failed` counts as finished), a step whose task timed out without starting is `resend` with a new request id, any other task carrying `not_started` is a refusal the agent fixes (`fix_input`), an unknown write is `read_back`, a step from an earlier `bridge_instance_id` is `lost`. Prints the plan and the next step, exits with the table's code, or 2 when the bridge cannot be asked |
| `run continue <run_id>` | Executes from the next step: resends in order with the new request id, the recorded parameters, units and request fields, and the recorded document as `expected_document` (a closed document fails with `document_mismatch` instead of running on another model), stops at the first step that needs the agent or fails |
| `failures [--since <rfc3339>] [--command <name> \| -c <name>] [--outcome <value>] [--limit <n> \| -l <n>] [--json \| -j]` | List journaled command failures, newest first. A record exists for each command that warned, resolved a failure, rolled back, threw or answered with an error. `--since` takes an RFC 3339 timestamp with a UTC offset, `--outcome` is `committed`, `rolled_back`, `dry_run`, `failed` or `refused`, `--limit` is 1 to 500. A bad `--limit` or an offset-less `--since` fails before any request. The default output is a table (TIME, OUTCOME, COMMAND, TASK_ID, TEXT). `--json` prints the envelope |
| `commands [--refresh]` | List all commands (with local cache) |
| `catalog [--json]` | List all commands as a compact index (`GET /api/catalog`) |
| `schema <name>` | Show command parameter details |
| `raw -j <json>` | Send raw JSON command |
| `execute_raw --code <code> \| --file <path> \| --stdin` | Execute C# code on the bridge. `--dry-run` compiles the script and answers `Nothing was executed`; it never runs it |
| `raw-mode [--enable\|--disable]` | Query or toggle raw execution mode |
| `read-only [--enable\|--disable]` | Query or toggle the bridge's read-only lock |
| `configure <setup\|teardown\|check\|port>` | Manage bridge installation and configuration |
| `skill <install\|show\|update\|uninstall>` | Install and manage the AI agent skill (SKILL.md); see the Skill Installation section in SKILL.md |

Beyond these, the bridge exposes **112 high-level commands** (walls/doors/windows, cable trays, ducts, pipes, element queries, parameter modification, view export, document management). The full set is only discoverable at runtime via `commands`.

## Exit Codes and the Next Action

Exit codes: `0` success, `1` usage, `2` unreachable or auth refused, `3` timed out (the command still runs, outcome unknown), `4` failed or rolled back, a refusal (`fix_input`), an unknown outcome the payload names, or a write refused while a person is owed (the `next_action:` line then says `wait_for_human` or `human_decides`), `5` waiting for a human (from `next`, `wait`, `decide`, `task answer` and `run resume`), `6` not started and safe to resend (a timeout that never started, or a step the bridge never held), `7` host unresponsive.

One table in the client maps what the agent sees to the one next action. It is read top to bottom and the first row that matches wins. `revit-cli.exe next` prints the answer as JSON and exits with the code; after a command exits 2, 3 or 4 the client prints the same answer as one stderr line, `next_action: <do> | <command>`. `decide` prints `next_action: read_back | revit-cli task -ti <task_id>` when the bridge answers that the decision is already decided, expired or cancelled (exit 1).

| The agent sees | Exit | The one next action |
|---|---|---|
| `GET /api/health` refused | 2 | `revit-cli list`. If Revit is gone, stop or ask the human. Never kill an instance the bridge did not start |
| several instances, none pinned | 2 | `revit-cli list`, then `--pid <n>` |
| `pending` behind another task | 6 | `revit-cli task skip <id>` ends it at `POST /api/task/{id}/skip` (200 exits 0, 404 exits 1, 409 no longer pending exits 4), or wait |
| `running`, pump alive (or `timeout` with `unknown`, no `late_outcome` yet) | 3 | `revit-cli task <id> --wait 60` until `late_outcome`. Never resend. A `late_outcome` of `completed` or `failed` settles the task: `next --task` judges it by that outcome |
| `running`, `ui_state: unresponsive` | 7 | stop enqueueing, wait, then ask the human |
| dialog, a rule or a declared answer covers it (`answered_by`) | 0 | nothing; the bridge answered |
| dialog, no rule, hold open | 5 | `revit-cli decide <id> <choice>` or `revit-cli task answer <id> --button <b>` inside the hold |
| destructive dialog or operation, no grant | 5 | a human decides |
| foreign window, seen by the probe only | 5 | a human closes it in Revit |
| `waiting_for_user` | 5 | `revit-cli wait --human`, or end the turn and `revit-cli run resume` |
| the CLI died, the agent restarted | 0 | `revit-cli run resume <run_id>` |
| `bridge_instance_id` differs from the run journal | 0 | the call runs; `revit-cli run resume` marks the earlier open steps `lost`. Read back or ask the human |
| write with `outcome: unknown` | 4 | read back through the receipt (`revit-cli task <id>`), else a decision. Never resend |
| `failed`, `outcome: rolled_back` | 4 | read the warnings (`revit-cli failures`), fix the input, do not loop on the same input |
| completed with an empty receipt | 0 | record it as a no-op and continue |

The `next_action.do` codes, in that order: `list_instances`, `pin_instance`, `skip_or_wait`, `resend`, `wait_for_task`, `host_unresponsive`, `answered_by_bridge`, `decide`, `human_decides`, `human_closes_window`, `wait_for_human`, `resume_run`, `bridge_restarted`, `read_back`, `fix_input`, `no_op`; the zero state is `ready`.

**Decisions and the token.** The bridge raises a decision (`dialog`, `destructive`, `unknown_outcome` or `review`) when a person is owed an answer, and shows its single-use token once, where it was raised. A caller without the API key answers with `revit-cli decide <id> <choice> --token` after setting `REVIT_CLI_DECISION_TOKEN` to that token; the client sends it as `Authorization: Bearer <token>`, never in an argument or the body. `revit-cli wait --human` returns the oldest pending decision (`decision_id`, `kind`, `question`, `options[].id`); the `choice` of a decide is an option id.

**The run journal.** `--run <id>` makes every execute append two lines to `%LOCALAPPDATA%\revit-cli\runs\<id>.jsonl` (`REVIT_CLI_DATA_DIR` moves the root): one when the step is sent, with its request id, and one with the same step number when the bridge answers, with the task id and status. A client killed mid-step leaves the sent line. `revit-cli run journal <id>` prints it. `revit-cli run resume <id>` is read-only and prints, per step, a `disposition` of `done`, `resend` (with `resend_request_id`), `read_back`, `lost` or `open`, plus `bridge_restarted`, `next_step`, `next_action` and the exit code. `revit-cli run continue <id>` resends from there.

## When Revit Pops a Modal Dialog

Revit has two classes of modal dialog, and the agent's playbook differs.

**Gate-held dialogs** (TaskDialog-class, raised while a bridge command runs, e.g. the unresolved-references dialog of a `doc_open`): the bridge pauses the dialog for `dialog_wait_seconds` (default 15, hot-reloadable in the deployed config), parks the task `waiting_for_user`, and raises a `dialog` decision whose options are the dialog's buttons. Forward to the human, answer within the window:

- **Detect:** `next` (exit 5, `decide`/`wait_for_human`), or keyed `health`: `ui_state: waiting_for_user`, `host.dialog` with `dialog_id`, `message` and `buttons`, `pending_decisions`, `decision.elapsed_seconds` / `remaining_seconds`.
- **See it:** `GET /api/host/dialog.png` is a live screenshot of the dialog — show the image to the human.
- **Forward:** the blocking client prints one stdout JSON document `{"event":"waiting","task_id","status","decision":{...}}` and rewrites a stderr countdown `waiting for a person: N s left of M s`; `wait --human` long-polls and exits 5 with the decision.
- **Answer:** the human clicks the dialog's window in Revit, or relays a choice and the agent sends `revit-cli decide <decision_id> <button>` or `revit-cli task answer <task_id> --button <button>`. On expiry (code 0) the dialog goes native and can never be answered remotely again — widen `dialog_wait_seconds` in the deployed `cli_bridge_setting.json` before long relay round-trips; it hot-reloads.

**Probe-only dialogs** (Revit's failure-engine `Error - cannot be ignored` dialog, plain `MessageBox`es, or any dialog raised while no bridge command runs): these never fire the event the gate listens on, so the bridge cannot hold, name, or answer them. The main thread blocks until a human clicks in Revit. Signs: `health` reads `ui_state: waiting_for_user` with `host.dialog.source: "probe"` and no pending decision, commands time out, the task ends `timeout` / `outcome: unknown` and the truth arrives later as `late_outcome` once the human clicks. The only agent actions are `dialog.png` to show the human the box, and waiting for `DialogGone`. Never kill Revit.

**Raw scripts must prevent, not dismiss.** `execute_raw` runs the script's own transactions without the bridge's failure preprocessor. A commit with unresolved failures raises the probe-only error dialog and wedges the session. Wrap every model change in a transaction and call `t.ConfigureFailureHandling();` before `Commit` — one line, resolves warnings and errors in-transaction exactly like bridge commands (live: the same duplicate-wall script ran 296 s blocked without it and 389 ms clean with it).

## Units

The units contract: an agent never sees a Revit internal unit. Every dimensional argument and response value of a high-level command is expressed in the request unit of its kind, and every response carries a `units` echo naming the units used. Canonical defaults: `length=mm`, `area=m2`, `volume=m3`, `angle=deg`; allowed per kind: length `mm cm m ft in`, area `m2 mm2 ft2`, volume `m3 cm3 mm3 ft3 in3 l`, angle `deg rad`.

Choose units per invocation with the `--units` global flag: repeatable `kind=unit` pairs (`--units length=ft --units angle=rad`) or `--units project` to follow the active document's decimal display units (query them with `get_units`). Without the flag, canonical units apply. Outputs round to 3 decimals; inputs are never rounded. Command schemas declare `unit_kind` per dimensional parameter, and `get_parameters` reports each parameter's `unit_kind` (`raw` when the contract does not convert that spec yet).

```bash
revit-cli.exe get_element_boxes --element-ids 12345                      # mm
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345    # ft
revit-cli.exe --units project get_rooms                                  # document units
revit-cli.exe get_units                                                  # project/canonical/allowed matrices
```

This conversion applies ONLY to high-level commands; raw scripts via `execute_raw` deal with the Revit API directly in internal feet. In raw scripts, convert with `Autodesk.Revit.DB.UnitUtils.ConvertToInternalUnits` / `ConvertFromInternalUnits` — the unit-argument type changed in Revit 2021: `DisplayUnitType.DUT_MILLIMETERS` (≤2020, obsolete since 2021) vs `UnitTypeId.Millimeters` (≥2021) (see constraint 7 in [csharp-scripting.md](csharp-scripting.md)).

## Dynamic Command Discovery

Non-built-in commands are auto-discovered from the bridge schema endpoint (`GET /api/commands`). The schema is cached locally (30-min TTL) under `%LOCALAPPDATA%\revit-cli\cache\servers\`, one file per bridge, with ETag-based conditional requests and stale-cache fallback for offline resilience. Use `commands --refresh` to force a re-fetch.

The client forwards arguments untouched; the **bridge** executes them, so there is no client-side filtering step and no output-flag set: a flag the command's schema does not declare is refused as an unknown parameter (exit 1).

Commands with `supports_dry_run` also accept `--dry-run` after the command name. `--dry-run` before the command name is a usage error: the client prints `Error: --dry-run must come after the command name`, exits 1, and does not run the command.

## API Reference (llms.txt) and Raw Execution

The bridge exposes `GET /api/llms.txt`, a text index of raw Revit API elements, parameters, and classes. If and only if discovered high-level commands do not cover a need:

1. Run `revit-cli.exe llms` to see the full reference
2. Find the relevant element class, parameter, or filter
3. Execute it directly:
   ```
   revit-cli.exe execute_raw --lang csharp --code "return doc.Title;"
   ```
4. To run a generated script file (PowerShell):
   ```powershell
   revit-cli.exe raw-mode --enable
   revit-cli.exe execute_raw --lang csharp --code (Get-Content rebuild.csx -Raw)
   ```

Raw execution is enabled by default; the raw-mode toggle is **in-memory only**: a Revit restart resets it to the `allow_raw_execution` value in `cli_bridge_setting.json` (true for new installs). All raw scripts must satisfy the hard constraints in [csharp-scripting.md](csharp-scripting.md), including `t.ConfigureFailureHandling();` on every model-changing transaction — without it an unresolved failure shows Revit's probe-only error dialog and blocks the session (see [When Revit Pops a Modal Dialog](#when-revit-pops-a-modal-dialog)).

## SSE Real-Time Events

All command executions use Server-Sent Events for live progress updates:

- `event: accepted` — task queued
- `event: progress` — real-time progress percentage
- `event: waiting` — the task parked on a person for a decision; the client prints one JSON document on stdout, `{"event": "waiting", "task_id", "status": "waiting_for_user", "decision": {...}}`, where `decision` carries `decision_id`, `kind`, `question`, `options` (`id`, `label`, `destructive`), `created_at`, `expires_at` and `ttl_seconds`
- `event: heartbeat` — every 15 s; while it carries a pending `decision` (the same summary with `elapsed_seconds` and `remaining_seconds`), the client prints `waiting for a person: <remaining> s left of <ttl> s` on stderr, overwriting the line each beat, and ends it with a newline on the first beat without one. A client that attached mid-park prints the first heartbeat's decision to stdout in the `waiting` document's shape, once per decision id
- `event: completed` — final result
- `event: failed` — error result

stdout is therefore a stream of JSON documents in order: zero or more `waiting` documents, then the result. Forward a `waiting` document's `decision` to the person and answer it with `revit-cli decide` from a second process; the blocking call continues when the bridge records the answer. Progress, `task_id` and the countdown stay on stderr, so `2>$null` keeps stdout parseable.

Falls back to HTTP polling (`GET /api/task/{id}`, exposed as `revit-cli.exe task -ti <id> --wait <seconds>`) if SSE is unavailable. `--wait` holds the request on the HTTP thread until the task's next outcome or the wait ends, so one call replaces a poll loop.

## Argument Shortcuts

A dynamic command binds a short flag only when its schema declares `short_flag`. The bridge declares three today: `execute_raw -c` (`--code`), `execute_raw -l` (`--lang`) and `set_section_box -ids` (`--element_ids`). Every other parameter takes its long name only; `revit-cli schema <name>` lists a command's names and their `short_flag` when one exists. The built-ins have their own shortcuts, listed in their rows above (`-ti`, `-c`, `-l`, `-j`, `--save`).

## Configuration

Server-side config is read from `.config/cli_bridge_setting.json`:

| Key | Default | Meaning |
|-----|---------|---------|
| `port` | 5000 | Fallback port |
| `auto_port` | true | Dynamically allocate port based on Revit version |
| `default_timeout_seconds` | 180 | Command timeout in seconds. A timed-out command reports `timeout` and keeps running until it returns |
| `max_command_queue_size` | 100 | Command queue limit |
| `enabled` | true | AI Mode auto-start on Revit launch |
| `allow_raw_execution` | true | Persistent default for raw mode |

Port allocation scheme (when `auto_port` is true):

- Revit 2019 → 5011-5020
- Revit 2020 → 5021-5030
- Revit 2021 → 5031-5040
- Revit 2022 → 5041-5050
- Revit 2023 → 5051-5060
- Revit 2024 → 5061-5070

Port 5000 is reserved as a legacy fallback; if a version's range is exhausted, the bridge falls back to the configured port or an ephemeral OS-assigned port.

`configure check` talks to every discovered bridge with the API key and surfaces journal health:

```text
Connectivity:
  [✓] Revit 2019  PID 8124  port 5011: healthy  floorplan.rvt
      journal write failures: decisions 0 failures 2 operations 0 log 0

Schema cache:          C:\Users\me\AppData\Local\revit-cli\cache
Instance registry:     C:\Users\me\AppData\Local\revit-cli\instances
Data directory:        C:\Users\me\AppData\Local\revit-cli
Log directory:         C:\Users\me\AppData\Local\RevitCliBridge\Logs
Client binary:         C:\Users\me\AppData\Local\revit-cli\bin\revit-cli.exe
```

The `journal write failures` line appears only when at least one counter is above zero; each nonzero counter is a line a journal or the log could not persist. `Log directory:` is the bridge's own log folder, taken from the first healthy instance's keyed `/api/health` answer. Without an API key, or when the instance is unreachable, neither line appears.

## Architecture Notes

This skill ships a Go port of the C# `RevitCliClient`, following the same patterns:

- Built-ins as cobra commands; dynamic commands from the schema on demand
- Lazy schema discovery (schema fetched only when needed)
- SSE transport with polling fallback
- Type-safe argument parsing (ArgHelper for built-ins, the bridge's grammars for dynamic commands)
- 30-min TTL local schema cache with ETag support

See `bridge/docs/README.md` in the upstream repository for the full protocol specification: https://github.com/iandelivery/RevitCLI
