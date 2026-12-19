# API Reference

> HTTP endpoints, request/response models, and configuration. For the command
> catalog see [commands.md](commands.md); for server internals see
> [components.md](components.md).

## Endpoints

| Method | Path | Auth | Function |
|------|------|:----:|------|
| POST | `/api/execute` | ✓ | Execute a command (sync, async, or SSE) |
| GET  | `/api/task/{task_id}` | ✓ | Query task status & result. `?wait=N` (0 to 60) holds the request until the next outcome |
| GET  | `/api/task` | ✓ | List all tasks (latest 50). With `?request_id=<id>`, that task's status instead |
| POST | `/api/task/{task_id}/skip` | ✓ | End a pending task with `outcome: "not_started"` and release its request ID. 409 once it has started |
| POST | `/api/task/{task_id}/answer` | ✓ | Answer the dialog a task is holding, with `{"button": "close"}`. 409 when the task holds no dialog, 400 for an unknown button |
| GET  | `/api/failures` | ✓ | Journaled commands that warned, rolled back, ran dry or failed, newest first. Filters: `since`, `command`, `outcome`, `limit` |
| GET  | `/api/status` | ✓ | Server status |
| GET  | `/api/metrics` | ✓ | Aggregate command metrics (count, errors, avg duration) |
| GET  | `/api/health` | — | Health check (public). Carries the `host` state |
| GET  | `/api/host` | ✓ | The host state: `ui_state`, `active_task`, `queue_depth`, `dialog`, `last_pump_ms`, `bridge_instance_id`, `since` |
| GET  | `/api/host/dialog.png` | ✓ | The open dialog as a PNG. 404 when none is open |
| GET  | `/api/identity` | — | Instance identity: version, PID, port, `bridge_instance_id` (public) |
| GET  | `/api/auth/status` | — | Whether API key auth is active (public) |
| GET  | `/api/commands` | ✓ | Full command schema (ETag support) |
| GET  | `/api/commands/{name}` | ✓ | Single command schema (ETag support) |
| GET  | `/api/catalog` | ✓ | Lightweight command index (~3–5 KB vs ~50–150 KB) |
| GET  | `/api/llms.txt` | ✓ | Revit API reference for AI agents |
| GET  | `/api/raw-mode` | ✓ | Whether `execute_raw` is currently enabled |
| POST | `/api/raw-mode` | ✓ | Enable/disable raw execution: `{"enabled": bool}` |

**Authentication**: All `/api/*` endpoints **except** `/api/health`,
`/api/identity`, `/api/auth/status` require
`Authorization: Bearer <api_key>`. Comparison is constant-time. The bridge
generates a key at load when the config has none, so no config value disables
auth. Server listens on `localhost` only.

**Request tracing**: Every response includes an `X-Request-Id` header. Clients
may pass their own `X-Request-Id` to correlate; otherwise a short ID is
generated. The ID appears in structured log lines as `request_id=xxx`. The ID
is reserved under one lock with the task's creation, so a second
`POST /api/execute` that carries the `X-Request-Id` of a kept task answers
that task's status instead of running the command again, and two requests with
the same ID that arrive together run once. A task that timed out before it
started releases its ID, so the resent request runs as a new task. After a
bridge restart the registry is empty, and the lookup reads the operation
ledger: a task the ledger left open answers `lost`, one that ended answers
its recorded status, and a released ID answers 404.

**Operation ledger**: Every task's arrival and every status transition is one
line in `operations\<date>.jsonl` under the data directory, written and
flushed before the bridge reports the transition. The line carries `seq`,
`timestamp`, `task_id`, `request_id`, `command`, `status`, `outcome`,
`dry_run`, `document_title` and, for a write, `receipt`. A request whose
arrival line cannot be written answers 503 and nothing runs. A transition
line that cannot be written is logged and the task still reports. Day files
older than 30 days are purged at startup, when every task the previous
session left open is also written as `lost`.

**SSE mode**: With `Accept: text/event-stream`, `POST /api/execute` answers
200 and streams an `accepted` frame, `progress` frames, a `heartbeat`
frame every 15 s, a `waiting` frame with `status: "waiting_for_user"` when
the task parks on a person, and one terminal `completed` or `failed` frame.
`accepted` is `{"task_id", "status": "pending", "command", "queue_position"}`,
where `queue_position` is how many tasks are ahead: the running one plus
every other pending one. Every `heartbeat` carries `active_task` and the
`host` state of `GET /api/host`, so a queued caller reads what it waits
behind without another request. The terminal frame is
`{"task_id", "status", "result"}`, with `status: "timeout"` when the task
timed out. The bridge keeps the stream open after that frame. The Go client
closes it at the first terminal frame.

## Command Versioning

Command names support an optional `@version` suffix for pinning a specific
handler version: `create_wall@v2`. Requests without a suffix resolve to the
default version (`v1`). The `version` field in the `/api/commands` schema
indicates each handler's version.

## Metrics Response — `GET /api/metrics`

```json
{
  "uptime_seconds": 3600,
  "total_commands": 1523,
  "total_errors": 12,
  "avg_duration_ms": 245,
  "active_tasks": 0,
  "by_command": {
    "get_elements": { "count": 450, "errors": 2, "avg_duration_ms": 180 },
    "create_wall":  { "count": 120, "errors": 5, "avg_duration_ms": 890 }
  }
}
```

A command counts under `total_errors` and `by_command.<name>.errors`
when its response has `status: "error"`. That is the rule that marks a task
`failed`, so an envelope error such as `limit=999999` is an error in both.

## Failure Journal — `GET /api/failures`

Every command that produced Revit warnings, resolved failures, a policy
rollback, an exception or an error response leaves one record in a local
journal, kept for 30 days. The endpoint returns the records newest first.

| Filter | Meaning |
|------|------|
| `since` | RFC 3339 timestamp **with** a UTC offset (`Z` or `±hh:mm`), inclusive. Percent-encode `+` as `%2B` |
| `command` | Exact command name |
| `outcome` | `committed`, `rolled_back`, `dry_run` or `failed` |
| `limit` | 1 to 500, default 50 |

```json
{
  "failures": [
    {
      "version": "1",
      "timestamp": "2026-12-16T22:21:47.950+08:00",
      "seq": 4,
      "outcome": "failed",
      "task_id": "e6b7412e-7888-48e9-ac23-1e8e678b8fb4",
      "request_id": "5b2f8d41",
      "command": "get_parameters",
      "policy": "suppress",
      "document_title": "rac_basic_sample_project.rvt",
      "error": "System.FormatException: Input string was not in a correct format.",
      "warnings": [],
      "resolved_failures": []
    }
  ],
  "count": 1
}
```

`error` appears only when `outcome` is `failed`; `request_id` is omitted
when the command has none. Each text is sanitized and cut to 500 characters,
with at most 20 texts per list. A `since` without a UTC offset, a `limit`
outside 1 to 500 or an unknown `outcome` answers 400 with
`{"error": "..."}`.

| Key | Meaning |
|------|------|
| `version` | `"1"`, the record format version |
| `timestamp` | RFC 3339 with milliseconds and the local UTC offset |
| `seq` | Position of the record in its day file, from 1 |
| `outcome` | `committed`, `rolled_back`, `dry_run` or `failed` |
| `task_id` | The task the command ran under |
| `request_id` | The `X-Request-Id` the execute request carried |
| `command` | The command name after name resolution, so `elements.create_wall` is stored as `create_wall` |
| `policy` | The `warning_policy` in force: `suppress` or `rollback` |
| `document_title` | Title of the active document, `null` when none was open |
| `error` | The exception type and message of a command that threw, or else the `message` the handler answered. Present only when `outcome` is `failed` |
| `warnings` | Warning texts Revit posted. A `rolled_back` record holds the failures that rolled the transaction back, and a dry run adds the ones it recorded |
| `resolved_failures` | Errors the failure preprocessor resolved. Empty unless `outcome` is `committed` or `failed` |

The keys appear in this order. The outcome is the first of these rules that
holds. A command that threw is `failed`. A command that is not a dry run
and whose transaction the `rollback` policy rolled back is `rolled_back`. A
command whose handler answered with an error is `failed`, which is how a
script that throws inside `execute_raw` is journaled. A dry run is
`dry_run`. Every other journaled command is `committed`. A rollback
therefore outranks a handler's own error, and an error outranks a dry run.
A refusal before the handler runs, such as a document mismatch, and a
command blocked in read-only mode leave no record. Neither does a command
that produced no error, warning, resolved failure or rollback.

The bridge appends each record as one line to
`%LOCALAPPDATA%\revit-cli\failures\yyyy-MM-dd.jsonl`. The file name is the
local date, and the encoding is UTF-8 without a BOM. `REVIT_CLI_DATA_DIR`
moves the `revit-cli` root. Each time the bridge starts, it deletes the day
files older than 30 days. A journal write that fails is logged as
`failure_journal_write_failed` and changes nothing in the command's result.

## Task Status — `GET /api/task/{task_id}` and `GET /api/task?request_id=<id>`

```json
{
  "task_id": "abc-123",
  "request_id": "req-7",
  "command": "create_walls",
  "status": "timeout",
  "outcome": "unknown",
  "progress": 100,
  "started_at": "2026-12-14T10:00:00.0000000+08:00",
  "completed_at": "2026-12-14T10:03:00.0000000+08:00",
  "result": { "task_id": "abc-123", "status": "error", "message": "Revit API execution timed out." },
  "late_outcome": { "status": "completed", "outcome": "applied", "result": { "task_id": "abc-123", "status": "success", "message": "Success" } },
  "waited_seconds": 12.4
}
```

Both paths answer the same payload. `request_id` is the `X-Request-Id` the
execute request carried. A missing task answers 404. A running task also
carries `progress` (0 to 100) and, while the handler reports one,
`progress_message`. `started_at` appears once the command is running.

`?wait=N`, an integer from 0 to 60, holds the request open on the HTTP thread
until the task's next outcome or N seconds, whichever comes first. The wait
reads the signal the Revit thread sets and holds no Revit object. With `wait`
the payload gains `waited_seconds`, and `still_waiting: true` when the wait
ended first.

`status` is `pending`, `running`, `waiting_for_user`, `completed`, `failed`,
`timeout` or `lost`. `outcome` is what the bridge knows about the model:
`applied`, `rolled_back`, `not_started` or `unknown`. It is absent until the
task ends or times out.

| `status` | `outcome` | Meaning |
|---|---|---|
| `pending`, `running`, `waiting_for_user` | absent | Not ended. A waiting task is parked on a person, and its deadline does not end it |
| `completed` | `applied` | Revit committed the command |
| `failed` | `rolled_back`, `not_started`, `applied` or `unknown` | The command answered with an error. `rolled_back` when `warning_policy=rollback` rolled the transaction back, `not_started` when the bridge refused before the handler ran, `applied` when the handler answered with an error after its transaction committed and changed something, `unknown` otherwise |
| `timeout` | `not_started` or `unknown` | `not_started` when the deadline fired while the task was still queued. The `request_id` is released at once. `unknown` once the command had started |
| `lost` | `unknown` | The bridge started again while the command was open. Written at startup for every task the previous session left open, and read from the ledger |

An error response carries the same `outcome` when the bridge knows it. A
timed-out task keeps `status: "timeout"` and reports what Revit did
afterwards in `late_outcome`, which carries its own `outcome`:

| `late_outcome.status` | `late_outcome.outcome` | Meaning | Next step |
|---|---|---|---|
| `skipped` | `not_started` | Revit never started the command | Send the request again |
| `completed` | `applied` | Revit finished after the timeout | Read `late_outcome.result` |
| `failed` | `rolled_back`, `not_started` or `unknown` | Revit failed after the timeout | Read `late_outcome.result` |
| absent | | Still running, or unknown | Read the model back before you resend |

`POST /api/task/{task_id}/skip` answers the task after it ends a `pending`
task with `status: "timeout"`, `outcome: "not_started"` and a result that
says the client skipped it. The main thread then skips the queued command
and records `late_outcome.status: "skipped"`. A running task answers 409,
because nothing in the bridge can stop a running call.

A write carries a `receipt` once the task ends:

```json
"receipt": {
  "commit_status": "committed",
  "transaction_name": "Create Wall",
  "dry_run": false,
  "document_title": "rac_basic_sample_project.rvt",
  "created": [123456],
  "deleted": [],
  "modified": [311]
}
```

`commit_status` describes the command's last transaction. A rolled back
commit clears the id lists, because a rollback also raises `DocumentChanged`
for the reverted elements. `modified` lists the elements Revit reported as
changed in the transaction. A read, a refusal before the handler ran, or a
command without a transaction carries no `receipt`.

## Host state — `GET /api/host`

What the Revit UI is doing, as far as the bridge can tell from the outside.
The same payload is the `host` object of `GET /api/health` and of every SSE
`heartbeat`. All three are served on HTTP threads and read the last
published snapshot; none touches a Revit object.

```json
{
  "ui_state": "waiting_for_user",
  "active_task": "abc-123",
  "queue_depth": 2,
  "dialog": {
    "source": "event",
    "dialog_id": "TaskDialog_1",
    "hwnd": 123456,
    "title": "Revit 2019",
    "text": "Overwrite the file?",
    "buttons": ["Yes", "No"],
    "destructive": false,
    "in_command": "doc_save"
  },
  "last_pump_ms": 0,
  "bridge_instance_id": "3f9c1d2e5b7a4c6d8e0f1a2b3c4d5e6f",
  "since": "2026-12-19T01:02:03.0000000+08:00"
}
```

| Key | Meaning |
|---|---|
| `ui_state` | `idle`, `running`, `waiting_for_user` or `unresponsive` |
| `active_task` | The task the main thread is running, or `null` |
| `queue_depth` | Tasks waiting for the main thread |
| `dialog` | The dialog the host is showing, or `null` |
| `dialog.source` | `event` when `DialogBoxShowing` named it, `probe` when only the window was read |
| `dialog.dialog_id` | Revit's dialog id for a dialog of its own, such as `TaskDialog_Default_Family_Template_File_Invalid`; empty for a message box or a task dialog raised through the API |
| `dialog.hwnd` | The window handle; `0` when the dialog has no readable window |
| `dialog.buttons` | Button captions read from the window: the common buttons and the command links of a task dialog, or the buttons of a message box. Empty for a window that exposes none |
| `dialog.destructive` | A caption names a destructive answer: Delete, Overwrite, Discard, Purge, Remove or Destroy |
| `dialog.in_command` | The task that was running when the dialog appeared, or `null` |
| `last_pump_ms` | Milliseconds since the main window last answered `WM_NULL` |
| `bridge_instance_id` | A new GUID on every bridge load, so a client sees a restart |
| `since` | When `ui_state` last changed |

Rules.

- `waiting_for_user` wins over every other state, because a dialog holds the
  main thread.
- `unresponsive` needs a running task, no dialog, and `last_pump_ms` at or
  past `hang_threshold_seconds` (60). It is advisory: it changes what a
  client does next, never the task. A silent main window with no task is
  `idle`. Measured on Revit 2019 with a command that sleeps for 90 s: the
  state flips about 3 s after the threshold, because Windows answers the
  last `WM_NULL` up to one tick before the thread stops pumping.
- A window is the dialog only while the main window is disabled, which is
  what a modal dialog does to its owner. A floating palette or a modeless
  window leaves the main window enabled and is never a dialog.
- Feeds. `UIControlledApplication.DialogBoxShowing` names a dialog before
  the window exists; the bridge keeps it for three seconds waiting for the
  window and clears it when no window comes. It is not raised for a
  `MessageBox`, which the probe alone finds. A background probe reads the
  windows every 250 ms: `EnumWindows` over the Revit UI thread,
  `IsWindowEnabled` on the main window, `WM_NULL` through
  `SendMessageCallback`, so the probe never waits on the UI thread, and
  `WM_GETTEXT` on a dialog's children inside 300 ms on a bounded reader.
  Progress windows, tooltips and the bridge's settings window are never
  the dialog.
- A Revit task dialog is two windows: a native frame with the title and
  the buttons, and a content pane beside it with the text. The probe
  reports the frame, which answers to a close, and borrows the pane's
  text. Revit prefixes the title with the add-in's name, so a task dialog
  raised by a bridge command reads `Revit CLI Bridge - <caption>`.
- Several dialogs at once: the topmost window is the dialog, because it is
  the one to answer first. When it goes, the next one takes its place.
- Stale windows: a window the probe saw is kept for one more tick after it
  disappears, then cleared. A disabled main window with no readable window
  still reports `waiting_for_user` with `hwnd: 0`, because a person is
  needed either way.
- `Idling` is not a feed. With no user activity Revit may not raise it for
  a long time.

`GET /api/host/dialog.png` returns the dialog window as a PNG through
`PrintWindow`, or the main window when the dialog has no readable window.
404 when no dialog is open, 504 when the window did not render within three
seconds. `GET /api/host` answers 503 while the bridge is stopping.

## Dialogs — the ladder

`UIControlledApplication.DialogBoxShowing` is checked in this order, for
every dialog a bridge command raises:

1. **Deny list.** The data file, the save, the discard and the overwrite
   family (`DataFile`, `Save`, `Discard`, `Overwrite` in the dialog id or
   the message). The bridge never answers these, not as a rule, not as a
   declared answer, not as "always". The dialog goes native and a person
   decides.
2. **Rules.** `%LOCALAPPDATA%\revit-cli\dialog_rules.json`, user edited and
   read again when the file changes: `[{"dialog": "<id or text>", "button":
   "<caption or code>"}]`. A rule names a dialog by Revit's dialog id or by
   a fragment of its message, because a task dialog raised through the API
   has an empty id. A rule with an unknown button is dropped with a
   `dialog_rule_dropped` log line.
3. **Declared answers.** The request's `dialog_answers`, validated before
   the task is created.
4. **Hold.** The bridge answers nothing, so it holds the dialog: the task
   parks on `waiting_for_user`, the UI thread waits on a dispatcher frame
   for `dialog_wait_seconds`, and a client answers through
   `POST /api/task/{task_id}/answer` with `{"button": "..."}`. The frame
   pumps, so Revit stays responsive and `last_pump_ms` stays near 0; the
   host state keeps `dialog.source: "event"` for the whole hold. External
   events do not run inside the frame, so a queued command waits for the
   held command. A second dialog raised inside the hold gets the deny list
   and the rules only.
5. **Native.** Nobody answered, or the hold is `0`: Revit shows the dialog.
   The task stays `waiting_for_user` until the person closes it, then
   resumes; the probe names the window meanwhile.

Destructive buttons (`Delete`, `Overwrite`, `Discard`, `Purge`, `Remove`,
`Destroy`) are decided by a person only: a rule or a declared answer that
names one falls through to the hold. The hold's answer endpoint is the
person's path in this unit; the decision registry that binds it to a grant
is the next unit.

Buttons. A common button is named by its caption and answers with its
Windows result code (`ok` 1, `cancel` 2, `abort` 3, `retry` 4, `ignore` 5,
`yes` 6, `no` 7, `close` 8, `help` 9, `try again` 10, `continue` 11). A
command link is `commandlink1` to `commandlink4`, which answer 1001 to 1004
in the order the dialog added them; `GET /api/host` lists the captions once
the window exists. Any code may also be written as a number.

`POST /api/task/{task_id}/answer` answers 200 with the task payload plus
`answered: true`, `button` and `code`; the bridge applies the code with
`OverrideResult` when the frame leaves, so the dialog never shows. 404 for
an unknown task, 409 `holds no dialog waiting for an answer` once the hold
ended or never opened, 409 when the hold already holds an answer, 400 for a
body without `button` or with an unknown button. A closed or cancelled
dialog is never an answer.

Every decision is a `dialog_ladder` log line with the action, the rung and
the task; an applied answer is a `task_answered` line.

## Request Model — `RevitCommandInput`

```json
{
  "task_id": "uuid-optional",
  "command": "get_elements",
  "parameters": { "category": "OST_Walls" },
  "timeout_seconds": 120,
  "async": false,
  "dry_run": false,
  "units": "project",
  "expected_document": "rac_basic"
}
```

| Field | Type | Required | Default | Description |
|------|------|:----:|---------|------|
| `task_id` | `string` | No | auto-generated | Task identifier |
| `command` | `string` | Yes | — | Command name |
| `parameters` | `object` | No | `{}` | Command-specific params |
| `timeout_seconds` | `int` | No | config value | Timeout for this request, enforced on the task in every mode, `async` included. A task that outlives it reports `status: "timeout"` and keeps running until the command returns. The report does not stop the command, so read `late_outcome` before you resend. A value of 0 or less answers 400 |
| `async` | `bool` | No | `false` | Return `task_id` immediately |
| `dry_run` | `bool` | No | `false` | Compile or validate without committing. A top-level key only: a `dry_run` key inside `parameters` answers 400 with "dry_run is a top-level request key. Move it out of parameters." |
| `units` | `object` or `"project"` | No | canonical | Per-kind unit map or `"project"`; see the units contract |
| `expected_document` | `string` | No | — | Title or path the request expects to act on; a mismatch refuses the command before it runs. With `require_expected_document` on, every write must carry it |
| `dialog_answers` | `object` | No | — | Answers for dialogs the command may raise: `{ "<dialog id or message text>": "<button>" }`, checked before the task is created. A button is a common caption (`ok`, `cancel`, `yes`, `no`, `close`, `retry`, `abort`, `ignore`, `help`, `try again`, `continue`), `commandlink1` to `commandlink4`, or a result code. An unknown button answers 400. The deny list wins over a declared answer, and a destructive button is never declared |
| `dialog_wait_seconds` | `int` | No | `dialog_wait_seconds` setting (15) | How long a dialog nobody answers is held for `POST /api/task/{id}/answer`. `0` holds nothing, so the dialog goes native at once. A negative value answers 400 |

The table above is the complete legal key list. Any other top-level key
fails the request with 400 and names the key, so a misspelling such as
`dryRun` cannot silently fall back to a real run.


## Response Model — `CommandResponse`

**Success**:
```json
{ "task_id": "abc-123", "status": "success", "message": "Retrieved 5 elements.",
  "data": { "count": 5, "elements": [] } }
```

**Error**:
```json
{ "task_id": "abc-123", "status": "error", "message": "Command failed: ...",
  "error_details": "System.Exception: ..." }
```

`message` and `error_details` are redacted: every local path (drive,
UNC, `file:///`, POSIX home) is reduced to its last segment, so a file
name stays readable while directories, user names, and shares drop out.
The unredacted text is kept in the bridge log under `command_failed`.

A success whose transaction had errors the failure preprocessor resolved
carries `resolved_failures`, the resolved descriptions, and a message suffix
`Revit auto-resolved N error(s), see resolved_failures.`:
```json
{ "task_id": "abc-123", "status": "success",
  "message": "Created. Revit auto-resolved 1 error(s), see resolved_failures.",
  "data": { "count": 1 }, "resolved_failures": ["Overlapping walls"] }
```
The field is present only when at least one error was resolved, so every
other success keeps its shape. The bridge log carries the same texts on the
`command_executed` line as `resolved_errors=N resolved_error_texts=…`, next
to `warnings=N warning_texts=…` for the warnings the preprocessor deleted.

Under `warning_policy: "rollback"` the preprocessor records every failure
instead of handling it, the transaction ends rolled back, and a success
response becomes an error, so the client exits 4:
```json
{ "task_id": "abc-123", "status": "error",
  "message": "Rolled back by warning_policy=rollback: 1 warning(s): Room is not in a properly enclosed region" }
```
A repeated text is listed once and counted once. The `command_executed` line
carries the texts as `rollback_failures=N rollback_texts=…`. A warning the
document already carried is not posted again when the command touches its
element (measured on Revit 2019), so only failures the command raises roll
it back. A handler that
noticed the rollback itself and answered an error keeps its own response.
`--dry-run` rolls back as before and never reaches the policy.

## Configuration — `cli_bridge_setting.json`

**Path**: `.config/cli_bridge_setting.json` (copied to build output).

```json
{
  "schema_version": "1",
  "enabled": true,
  "port": 5000,
  "auto_port": true,
  "default_timeout_seconds": 180,
  "max_command_queue_size": 100,
  "max_page_size_bytes": 4194304,
  "warning_policy": "suppress",
  "allow_raw_execution": true,
  "api_key": "",
  "allow_unsigned_plugins": false,
  "trusted_publishers": []
}
```

| Field | Type | Default | Description |
|------|------|---------|------|
| `schema_version` | `string?` | `"1"` | Schema version for migrations |
| `enabled` | `bool` | `true` | Auto-start on Revit launch |
| `port` | `int` | `5000` | Fallback TCP port |
| `auto_port` | `bool` | `true` | Allocate port by Revit version |
| `default_timeout_seconds` | `int` | `180` | Command timeout in seconds. A timed-out command reports `status: "timeout"` and keeps running until it returns |
| `hang_threshold_seconds` | `int` | `60` | Seconds of main-window silence behind a running task before `ui_state` reads `unresponsive`. Advisory only: no task is changed. A value of 0 or less falls back to the default at load |
| `dialog_wait_seconds` | `int` | `15` | How long a dialog nobody answers is held for `POST /api/task/{id}/answer`. A request's `dialog_wait_seconds` overrides it per command |
| `max_command_queue_size` | `int` | `100` | Max pending commands |
| `require_expected_document` | `bool` | `false` | Refuse every command that is not `read_only` in the schema unless the request names the active document in `expected_document`. `doc_open` is exempt. Restart required |
| `max_page_size_bytes` | `long` | `4194304` | Max weight of the rows in one page of a paged command. A heavier page is cut and answers `has_more: true`. A value of 0 or less falls back to the default at load |
| `warning_policy` | `string` | `"suppress"` | `suppress` deletes every warning and resolves every error a transaction posts, then commits. `rollback` rolls the transaction back and the command answers `Rolled back by warning_policy=rollback: N warning(s): <texts>` (exit 4). Case-insensitive. A null or empty value is the default; any other value falls back to `rollback` at load. Restart required |
| `allow_raw_execution` | `bool` | `true` | Allow `execute_raw` |
| `api_key` | `string?` | generated | API key. The bridge generates one at load when the file has none |
| `allow_unsigned_plugins` | `bool` | `false` | Load unsigned plugin DLLs (dev only) |
| `trusted_publishers` | `string[]?` | `[]` | Trusted cert subject CNs; empty = accept any valid signature |

`CliBridgeConfigLoader.Config` uses double-check locking. The bridge loader
normalizes four keys. A `max_page_size_bytes`, `max_request_body_size_bytes`
or `hang_threshold_seconds` of 0 or less falls back to its default, and a
`warning_policy` that is neither `suppress` nor `rollback` falls back to
`rollback` (a null or empty value is the default, `suppress`); each logs
`config_value_invalid` with the key and the replaced
value. Every other key is
deserialized into the class and kept as written. Invalid JSON or a wrong JSON
type is the only load failure. A key that the file omits keeps the default in
the table or in `CliBridgeConfig`.

The Go client keeps its own copy of this config for `configure`. That copy runs
`Validate` on load and only logs a warning (`client/internal/config/config.go`).

An out-of-range value is not refused at load time, so check these before you
start Revit (source-read):

- `max_command_queue_size` of 0 or less answers 429 to every command, because
  the queue count is always at least 0.
- A `timeout_seconds` of 0 or less on a request answers 400 with `Invalid
  request: 'timeout_seconds' must be greater than 0.` before any task is
  created, on the sync, SSE, and async paths. The SSE path sends no
  `accepted` frame, and the body's `task_id` answers 404 at
  `GET /api/task/{task_id}`.
- `default_timeout_seconds` of 0 in the config is not refused. Every request
  without its own `timeout_seconds` then times out at once.

## Example HTTP Calls

```bash
# Sync (default) — Revit 2022 on port 5041
curl -X POST http://localhost:5041/api/execute \
  -H "Content-Type: application/json" \
  -d '{"command":"get_elements","parameters":{"category":"OST_Walls"}}'

# Verify instance identity
curl http://localhost:5041/api/identity

# Read the host state (the dialog, the running task, the pump)
curl -H "Authorization: Bearer $REVIT_CLI_API_KEY" http://localhost:5041/api/host

# Async mode + poll
curl -X POST http://localhost:5041/api/execute \
  -H "Content-Type: application/json" \
  -d '{"command":"create_walls","async":true,"parameters":{}}'
curl http://localhost:5041/api/task/abc-123
```

→ Next: [commands.md](commands.md) for the command catalog.
