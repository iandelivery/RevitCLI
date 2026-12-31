---
name: revit-cli
description: "Command-line client (revit-cli.exe) that drives Autodesk Revit through the RevitCLI Bridge HTTP API. Use when the user wants to control Revit from the command line, when an agent needs to create, query, modify, or transform Revit elements, automate Revit tasks, execute raw C# scripts inside Revit via execute_raw, or stream real-time progress (SSE) for long-running Revit operations. Owns bridge connection and instance discovery, command schema discovery, millimeter-based command units, raw-mode toggling, C# script hard constraints, execution discipline, and CLI troubleshooting."
metadata:
  author: "CHEN YIN"
  upstream: "https://github.com/iandelivery/RevitCLI"
---

# Revit CLI Client

A standalone command-line client written in Go that enables AI agents and users to drive Autodesk Revit through the Revit CLI Bridge HTTP API. It communicates with the bridge server running inside Revit via HTTP, converts CLI commands into Revit API operations, and streams real-time SSE progress.

The `revit-cli.exe` binary is located in the same directory as this markdown file.

This skill is the single source of truth for *how to talk to Revit through RevitCLI*: connection, command discovery, raw script execution, script constraints, and fault handling.

## Skill Installation

This skill file travels with `revit-cli.exe`. To register it with an AI coding agent (Claude Code, Cursor, Codex, Trae, Trae CN, CodeBuddy, WorkBuddy, Kimi), run:

```bash
# 1. Discover candidate agent directories (non-destructive)
revit-cli.exe skill install --list

# 2. Install non-interactively into the chosen agents
revit-cli.exe skill install --agent claude,codebuddy
```

Installation copies this file (plus `references/`) into `<agent>/skills/revit-cli/` and stages a machine-wide copy of the binary at `%LOCALAPPDATA%\revit-cli\bin\revit-cli.exe`; the `revit-cli.exe` reference above is rewritten to that stable path, so installs keep working when the original install folder moves or is upgraded. `skill update` refreshes both the markdown installs and the staged binary copy.

| Flag | Description |
|------|-------------|
| `--agent <ids>` | Comma-separated agent ids: `claude`, `cursor`, `codex`, `trae`, `trae-cn`, `codebuddy`, `workbuddy`, `kimi-work`, `kimi-code` |
| `--all` | Install into every detected agent directory |
| `--target <dir>` | Custom skills root; installs into `<dir>/revit-cli/` |
| `--project` | Project-level (cwd) agent directories instead of user-level (`~`, the default) |
| `--force` | Overwrite an existing installation |
| `--list` | Only list candidate targets; do not install |
| `--json` | Machine-readable output |

Related sub-commands: `skill show` (installation status), `skill update` (re-sync all installs after upgrading `revit-cli.exe`), `skill uninstall` (remove installs; only touches directories containing a revit-cli install manifest — the running exe's own directory is never deleted, only deregistered: tracking removed, files kept).

## When to Invoke

- The user wants to control Revit from the command line
- An agent needs to execute Revit API operations (create, query, modify, transform elements)
- The user asks to automate Revit tasks via CLI
- Raw C# code must run inside Revit (`execute_raw`)
- Real-time progress feedback for long-running Revit operations is needed

## Prerequisites

- **Revit** (2019–2024) must be running with the CLI Bridge add-in enabled (Ribbon toggle button; AI Mode auto-starts by default)
- The bridge server auto-selects a port based on Revit version (e.g. Revit 2024 → port 5061+)
- Verify connection with `revit-cli.exe ping`; list running instances with `revit-cli.exe list`
- Target against a specific instance with `--revit <version>`, `--pid <pid>`, or `--url <url>`

## Execution Strategy

Always follow this two-tier strategy to optimize performance and maintain stability:

1. **Dynamic Discovery** — run `revit-cli.exe commands` first to check available high-level commands, or inspect a command's parameters via `revit-cli.exe schema <name>`. If a high-level command exists for the task, **always use it**.
2. **Raw Code Fallback** — only if the discovered high-level commands **cannot** solve the task, search the API reference (`revit-cli.exe llms`) and execute C# scripts directly with `revit-cli.exe execute_raw`. Toggle raw mode with `revit-cli.exe raw-mode --enable` / `revit-cli.exe raw-mode --disable` (raw execution is enabled by default; the toggle is in-memory and resets to the `allow_raw_execution` config value on Revit restart).

Raw scripts compiled by the bridge are subject to **hard constraints** (ASCII-only payload, LF endings, no `using` directives, flat parallel arrays, single transaction, mm↔feet units). Violating any of them fails the run. Read [references/csharp-scripting.md](references/csharp-scripting.md) before writing any raw script.

## Quick Usage

```bash
revit-cli.exe ping                                  # test connection
revit-cli.exe list                                  # running Revit instances
revit-cli.exe --revit 2022 ping                     # target a specific version
revit-cli.exe commands                              # discover high-level commands
revit-cli.exe schema create_wall                    # inspect one command
revit-cli.exe get_elements --category OST_Walls         # query elements by category
revit-cli.exe create_wall --start-x 0 --start-y 0 --end-x 5000 --end-y 0 --level_id 3001   # mm
revit-cli.exe create_text_note --text "Kitchen note" --x 3000 --y 2000             # mm, active view
revit-cli.exe create_text_note --text "Tagged" --x 3000 --y 5000 --leader straight --leader-end-x 2500 --leader-end-y 4500
revit-cli.exe create_spot_elevation --element-id 176804 --view-id 312      # top-face spot on one element
revit-cli.exe create_detail_lines --points 0,0,0,3000,0,0,3000,2000,0 --close   # polyline of detail lines, mm
revit-cli.exe raw -j '{"command":"create_filled_region","parameters":{"loops":[[[0,0,0],[4000,0,0],[2000,3000,0]]]}}'   # nested loops need raw -j
revit-cli.exe execute_raw --lang csharp --code "return doc.Title;"
Get-Content script.cs -Raw | revit-cli.exe execute_raw --stdin   # pipe a script
revit-cli.exe raw -j '{"command":"ping"}'           # raw JSON command
revit-cli.exe next --task abc123                   # the one next action for a task, as JSON
```

## Exit Codes, Timeouts, and Long Tasks

Every command exits with exactly one of:

- `0` — success
- `1` — usage error or unknown command
- `2` — bridge unreachable or API key rejected
- `3` — timed out; the command still runs in Revit, outcome unknown until read back
- `4` — command failed, rolled back, an unknown outcome on a write, or a write refused while a person is owed (the `next_action:` line then names `wait_for_human` or `human_decides`)
- `5` — waiting for a human (a dialog, a destructive step, a foreign window, a decision); returned by `next`, `wait`, `decide`, `task answer` and `run resume`
- `6` — not started; resend with a new request id
- `7` — host unresponsive; stop enqueueing and ask the human

**The one next action.** After a command exits 2, 3 or 4 the client prints one stderr line, `next_action: <do> | <command>`. `revit-cli.exe next [--task <id> | --request-id <id>]` prints the same answer as JSON (`exit_code`, `next_action: {do, run}`, `facts`) for a task or, without a task, for the host alone, and exits with that code. The full table lives in [references/cli-reference.md](references/cli-reference.md#exit-codes-and-the-next-action); the rules it encodes: never resend a running or unknown write (read it back through `task <id>`), skip or wait for a pending task, answer a held dialog with `task answer <id> --button <b>` or `decide <id> <choice>`, and leave destructive steps and foreign windows to a human (`wait --human`).

Global flags (usable on any command):

- `--timeout <seconds>` — per-command budget. Default: the bridge's `default_timeout_seconds` (180) when it publishes one, else 120. Raise this for long `batch_export` or `execute_raw` runs. The deadline reports `timeout` but cannot stop a running command (see exit code 3).
- `--no-wait` — submit the command, print `task_id: <id>` to stdout, and exit 0 immediately. Poll later with `revit-cli.exe task -ti <id> --wait 30`. Use this when the calling harness kills processes at its own limit.
- `--request-id <id>` — stable retry key. If the bridge already holds a task with the same ID, it returns that task instead of running the command again. Pass the same value on every retry of the same logical request.
- `--fingerprint <key>` — derive the request id from the key, the command and its parameters, so re-running the same logical step replays the bridge's task. Same effect as `--request-id` without inventing an id; the two flags conflict (exit 1).
- `--expect-document <title or full path>` — refuse the command (exit 4, `document_mismatch`) unless the active document's title or full path matches; `document_info` reports both.
- `--run <id>` — journal every execute of a multi-step run (request id, task id, status, outcome, document, bridge instance). If the agent restarts, `revit-cli.exe run resume <id>` says which steps finished, which to resend with a new request id and which writes to read back; `revit-cli.exe run continue <id>` resends from there, each step bound to the document it was recorded against.
- `--units <kind=unit | project>` — request units for the invocation; repeatable (`--units length=ft --units angle=rad`) or `--units project` to follow the document's display units. See Units below.
- `--dry-run` is not a global flag. Put it after the command name. Before the command name, the client exits 1 and does not run the command.

A timed-out task may still have committed its Revit transaction, because the Revit API cannot be canceled mid-call. Treat exit code 3 as "outcome unknown": check the model with a query command before retrying, and never resend a running or unknown write. The task record keeps what happened after the deadline: run `revit-cli task -ti <id> --wait 30` (or `revit-cli task --request-id <id>`) and read `late_outcome` — `status: "completed"` or `"failed"` with the result, or `"skipped"` when the command never started, which is safe to resend (with a new request id; the old one was released). The key is absent when nothing was recorded: do not resend until the model is read back. `--wait` (0 to 60) holds the request until the next outcome, and the client prints one stderr line that names the case. After a write answers with `resolved_failures` or a rolled-back error, or to review what warned today, run `revit-cli.exe failures` to list the commands the bridge journaled.

**Streams**: stdout carries the result JSON only (plus the `task_id:` line under `--no-wait`). Progress lines, `task_id`, and error payloads otherwise go to stderr, so `revit-cli.exe <command> 2>$null` yields parseable JSON. A paged command that returns a cut page adds one stderr line — `has_more: true. Run again with --offset <offset+count> for the next page.` — so page through (raise `--offset` by the returned `count`) until it stops appearing.

**Units (the units contract)**: an agent never sees a Revit internal unit. Every dimensional value a command takes or returns is expressed in the request unit of its kind, and every response carries a `units` echo naming the units used. Canonical defaults: `length=mm`, `area=m2`, `volume=m3`, `angle=deg`. Allowed per kind: length `mm cm m ft in`, area `m2 mm2 ft2`, volume `m3 cm3 mm3 ft3 in3 l`, angle `deg rad`. Choose per invocation with the `--units` flag (`--units length=ft`, or `--units project` to mirror the document's decimal display units — query them with `get_units`). Outputs round to 3 decimals; inputs are never rounded. Fields whose kind the contract does not convert yet (e.g. flow, pressure) report `unit_kind: "raw"` and pass through unchanged. Raw C# scripts bypass this conversion and talk to the Revit API directly in internal feet — see the units constraint in [references/csharp-scripting.md](references/csharp-scripting.md).

Full command table, argument shortcuts, dynamic discovery, SSE events, and configuration: [references/cli-reference.md](references/cli-reference.md).

## Safety Rules

> [!CAUTION]
> A document opened as read-only still accepts modifications through the bridge. Always verify the target document before writing.

Always ask for user confirmation before:

- Open, close, save, save as file
- Batch operations
- Interacting with a central Revit file (sync with central, load latest worksets)
- Modifying links (unload link, reload link with a different file)

Execution discipline (probe first, single-element experiment before batches, immediate re-validation, save confirmation) is defined in [references/csharp-scripting.md](references/csharp-scripting.md); apply it to every write session.

## References

| File | Contents |
|------|----------|
| [references/cli-reference.md](references/cli-reference.md) | Built-in commands, argument shortcuts, the exit-code and next-action table, the run journal, dynamic command discovery and schema cache, llms.txt API reference workflow, SSE events, bridge configuration and port allocation, architecture notes |
| [references/csharp-scripting.md](references/csharp-scripting.md) | Bridge compile template, transaction failure preprocessor, the 12 hard constraints for raw C# scripts, code-generator helpers, execution discipline |
| [references/troubleshooting.md](references/troubleshooting.md) | Symptom → cause → fix quick reference (connection failures, 401, Invalid JSON, compile cascades, garbled text, deletion deadlocks, timeouts) |
