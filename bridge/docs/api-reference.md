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
| POST | `/api/task/{task_id}/answer` | ✓ | Answer the dialog a task is holding, with `{"button": "close"}`. 409 when the task holds no dialog, 400 for an unknown button. The answer is recorded on the hold's decision |
| POST | `/api/decisions` | ✓ | Raise a decision: `{"kind", "question", "options", "task_id", "run_id", "ttl_seconds", "document_fingerprint"}`. 201 with the record and its single-use token |
| GET  | `/api/decisions` | ✓ | The newest decisions, `?state=` and `?limit=`. With `?wait=N` (0 to 60), the long poll that answers the oldest pending decision or `still_waiting: true` |
| GET  | `/api/decisions/{decision_id}` | ✓ | One decision record. 404 unknown |
| POST | `/api/decisions/{decision_id}/decide` | ✓ | Answer a decision with `{"choice", "note", "grant", "by", "channel", "token"}`. The API key or the decision's single-use token authenticates; a bearer with any other shape is refused at the gate and never counts against the token. 409 for a decided, expired or cancelled decision |
| GET  | `/api/failures` | ✓ | Journaled commands that warned, rolled back, ran dry or failed, newest first. Filters: `since`, `command`, `outcome`, `limit` |
| GET  | `/api/status` | ✓ | Server status |
| GET  | `/api/metrics` | ✓ | Aggregate command metrics (count, errors, avg duration) |
| GET  | `/api/health` | — | Liveness for anyone: `status`, `timestamp`, `read_only`. With the API key it also carries the `host` state, `pending_decisions`, the oldest pending `decision` and the `journals` folders with their write-failure counters |
| GET  | `/api/host` | ✓ | The host state: `ui_state`, `active_task`, `queue_depth`, `dialog`, `last_pump_ms`, `bridge_instance_id`, `since` |
| GET  | `/api/host/dialog.png` | ✓ | The open dialog as a PNG. 404 when none is open |
| GET  | `/api/identity` | — | Instance identity: version, PID, port, `hostname` (`"localhost"`), `bridge_instance_id`, `commands_count` (public) |
| GET  | `/api/auth/status` | — | Whether API key auth is active (public) |
| GET  | `/api/commands` | ✓ | Full command schema (ETag support) |
| GET  | `/api/commands/{name}` | ✓ | Single command schema (ETag support) |
| GET  | `/api/catalog` | ✓ | Lightweight command index (~3–5 KB vs ~50–150 KB). ETag support, the same ETag as `/api/commands` |
| GET  | `/api/llms.txt` | ✓ | Revit API reference for AI agents |
| GET  | `/api/documents` | ✓ | Every open document, read live from the Revit application: `{documents: [{title, path, is_active}], active_path}` |
| GET  | `/api/raw-mode` | ✓ | Whether `execute_raw` is currently enabled |
| POST | `/api/raw-mode` | ✓ | Enable/disable raw execution: `{"enabled": bool}` |
| GET  | `/api/read-only` | ✓ | Whether the read-only lock is currently on: `{read_only}` |
| POST | `/api/read-only` | ✓ | Turn the read-only lock on or off: `{"enabled": bool}` → `{read_only, message}`. While on, every command whose handler is not read-only is refused `read_only` |

**Authentication**: All `/api/*` endpoints **except** `/api/health`,
`/api/identity`, `/api/auth/status` require
`Authorization: Bearer <api_key>`. Comparison is constant-time. The bridge
generates a key at load when the config has none, so no config value disables
auth. The public `GET /api/health` answers liveness only (`status`,
`timestamp`, `read_only`); the host state with the open dialog, the pending
decision count, the oldest decision id and the journal folders with their
write-failure counters are added only when the request's
bearer is the API key. `POST /api/decisions/{id}/decide` also admits a bearer
shaped like a decision's single-use token (43 URL-safe base64 characters), so
the handler can compare it with the decision; a bearer of any other shape
answers 401 here like on every other path and is never counted against the
token. Server listens on `localhost` only.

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
flushed before the bridge reports the transition. The line carries `version`
(`"1"`), `seq`, `timestamp`, `task_id`, `request_id`, `command`, `status`,
`outcome`, `dry_run`, `document_title` and, for a write, `receipt`. A request whose
arrival line cannot be written answers 503 and nothing runs on
`POST /api/execute`; the same request with `Accept: text/event-stream`
answers HTTP 200 with the error as `application/json` and no frames,
because the stream has not started, so a client reads the Content-Type
there, not the status. A transition
line that cannot be written is logged and the task still reports. Day files
older than 30 days are purged at startup, when every task the previous
session left open is also written as `lost`.

**SSE mode**: With `Accept: text/event-stream`, `POST /api/execute` answers
200 and streams an `accepted` frame, `progress` frames, a `heartbeat`
frame every 15 s, a `waiting` frame when the task parks on a person, and
one terminal `completed` or `failed` frame.
`accepted` is `{"task_id", "status": "pending", "command", "queue_position"}`,
where `queue_position` is how many tasks are ahead: the running one plus
every other pending one. `waiting` is
`{"event": "waiting", "task_id", "status": "waiting_for_user", "decision"}`,
where `decision` is the decision the task waits for in the summary form
under [Decisions](#decisions--what-a-person-owes). Every `heartbeat`
carries `active_task`, the `host` state of `GET /api/host`, the
`pending_decisions` count and the oldest pending `decision` as the same
summary with its task and clock, so a parked or queued caller reads what it
waits behind and whether a person is needed without another request. The
terminal frame is
`{"task_id", "status", "result"}`, with `status: "timeout"` when the task
timed out. The bridge keeps the stream open after that frame. The Go client
closes it at the first terminal frame, and writes each `waiting` decision
to stdout as one JSON document before the result. A request the bridge
refuses before any task exists never starts the stream: it answers the
error as `application/json` with no frames, so a client reads the
Content-Type there. Only the unwritable-ledger refusal keeps status 200;
a missing `command`, a `dry_run` inside `parameters`, a bad
`timeout_seconds`, `dialog_answers` or `document_fingerprint` answer 400,
the pile-up of a pending decision answers 409 and a full queue answers 429,
the same statuses as on the sync path. Once the stream has started, the
task's own watcher is
the only deadline on this path: a client that goes away ends the request,
not the task, which keeps running under its budget and ends on its own.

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
  "finalization_failures": 0,
  "log_write_failures": 0,
  "journal_write_failures": { "decisions": 0, "failures": 0, "operations": 0 },
  "by_command": {
    "get_elements": { "count": 450, "errors": 2, "avg_duration_ms": 180 },
    "create_wall":  { "count": 120, "errors": 5, "avg_duration_ms": 890 }
  }
}
```

A command counts under `total_errors` and `by_command.<name>.errors`
when its response has `status: "error"`. That is the rule that marks a task
`failed`, so an envelope error such as `limit=999999` is an error in both.

`active_tasks` is the number of tasks whose status is `running`, the same
number as `running_tasks` in `GET /api/status`. A task parked on a person is
`waiting_for_user` and is not counted. `GET /api/health` reports those as
`pending_decisions`.

## Failure Journal — `GET /api/failures`

Every command that produced Revit warnings, resolved failures, a policy
rollback, an exception or an error response leaves one record in a local
journal, kept for 30 days. The endpoint returns the records newest first.

| Filter | Meaning |
|------|------|
| `since` | RFC 3339 timestamp **with** a UTC offset (`Z` or `±hh:mm`), inclusive. Percent-encode `+` as `%2B` |
| `command` | Exact command name |
| `outcome` | `committed`, `rolled_back`, `dry_run`, `failed` or `refused` |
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

`error` is kept for a `failed` or `refused` record and absent otherwise;
`request_id` is omitted when the command has none. Each text is sanitized
and cut to 500 characters, with at most 20 texts per list. A `since` without
a UTC offset, a `limit` outside 1 to 500 or an unknown `outcome` answers 400
with `{"error": "..."}`.

| Key | Meaning |
|------|------|
| `version` | `"1"`, the record format version |
| `timestamp` | RFC 3339 with milliseconds and the local UTC offset |
| `seq` | Position of the record in its day file, from 1 |
| `outcome` | `committed`, `rolled_back`, `dry_run`, `failed` or `refused` |
| `task_id` | The task the command ran under |
| `request_id` | The `X-Request-Id` the execute request carried |
| `command` | The command name after name resolution, so `elements.create_wall` is stored as `create_wall` |
| `policy` | The `warning_policy` in force: `suppress` or `rollback` |
| `document_title` | Title of the active document, `null` when none was open |
| `error` | The exception type and message of a command that threw, or else the `message` the handler answered or the refusal text. Present only when `outcome` is `failed` or `refused` |
| `warnings` | Warning texts Revit posted. A `rolled_back` record holds the failures that rolled the transaction back, and a dry run adds the ones it recorded |
| `resolved_failures` | Errors the failure preprocessor resolved. Empty unless `outcome` is `committed` or `failed` |

The keys appear in this order. The outcome is the first of these rules that
holds. A command that threw is `failed`. A command that is not a dry run
and whose transaction the `rollback` policy rolled back is `rolled_back`. A
command whose handler answered with an error is `failed`, which is how a
script that throws inside `execute_raw` is journaled. A command refused
before the handler ran, one that answers `outcome: not_started`, is
`refused`: an invalid parameter, a units error, a document mismatch, a
read-only block, a declined or expired destructive decision and a view
refusal all journal `refused`. A dry run is `dry_run`. Every other
journaled command is `committed`. A rollback therefore outranks a handler's
own error, an error outranks a dry run, and a refusal journals before any
of them. A command that produced no error, warning, resolved failure or
rollback leaves no record.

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
execute request carried. A missing task answers 404. Every payload carries `progress` (0 to
100), and, once the handler has reported one, `progress_message`.
`started_at` appears once the command is running.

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
because nothing in the bridge can stop a running call. The pending check
and the transition are one step under the task lock, so a task that
starts while the request is in flight answers 409 as well.

A write carries a `receipt` once the task ends:

```json
"receipt": {
  "commit_status": "committed",
  "transaction_name": "Create Wall",
  "dry_run": false,
  "document_title": "rac_basic_sample_project.rvt",
  "document_path": "C:\\Models\\rac_basic_sample_project.rvt",
  "created": [123456],
  "deleted": [],
  "modified": [311],
  "created_count": 1,
  "deleted_count": 0,
  "modified_count": 1
}
```

`commit_status` describes the command's last transaction. `created`,
`deleted` and `modified` keep the first 200 element ids of each kind.
`created_count`, `deleted_count` and `modified_count` carry the full
numbers, so the ledger line of a bulk write stays under 64 KB. A rolled
back commit clears the id lists and the counts, because a rollback also
raises `DocumentChanged` for the reverted elements. `document_path` is the
document's full path, left out when the document has none. `modified` holds
the elements Revit reported as changed in the transaction. A read, a refusal
before the handler ran, or a command without a transaction carries no
`receipt`.

## Host state — `GET /api/host`

What the Revit UI is doing, as far as the bridge can tell from the outside.
The same payload is the `host` object of a keyed `GET /api/health` and of
every SSE `heartbeat`. All three are served on HTTP threads and read the last
published snapshot; none touches a Revit object.

A keyed `GET /api/health` answers the liveness keys, the `host` object
below, `pending_decisions`, the oldest pending `decision` and a `journals`
object. `journals` names the two folders an operator looks in — the
revit-cli data directory the journals live under and the bridge log
folder — and counts the lines each writer could not persist behind a held
or unwritable mutex: one counter per journal (`decisions`, `failures`,
`operations`) and one for the log, the same numbers
`journal_write_failures` and `log_write_failures` show on `GET /api/metrics`.

```json
{
  "status": "ok",
  "timestamp": "2026-12-30T10:15:00.1234567+08:00",
  "read_only": false,
  "host": { "ui_state": "idle", "active_task": null, "queue_depth": 0, "dialog": null, "last_pump_ms": 12 },
  "pending_decisions": 0,
  "decision": null,
  "journals": {
    "data_dir": "C:\\Users\\ada\\AppData\\Local\\revit-cli",
    "log_dir": "C:\\Users\\ada\\AppData\\Local\\RevitCliBridge\\Logs",
    "write_failures": { "decisions": 0, "failures": 2, "operations": 0, "log": 0 }
  }
}
```

| Key | Meaning |
|---|---|
| `journals.data_dir` | The revit-cli data directory the journals write under, absolute |
| `journals.log_dir` | The bridge log folder, absolute |
| `journals.write_failures.decisions` | Decision lines lost, same as `journal_write_failures.decisions` on `GET /api/metrics` |
| `journals.write_failures.failures` | Failure-journal lines lost |
| `journals.write_failures.operations` | Ledger lines lost, arrival lines included |
| `journals.write_failures.log` | Log lines dropped |

The public answer carries none of this.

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
| `active_task` | The task the main thread is on, running or parked on a person, or `null` |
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
  main thread, or because a task is parked on a person with no dialog to
  show for it, as a destructive decision is.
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
  Progress windows, tooltips, the bridge's settings window and its decision
  window (caption `Revit CLI Bridge Decision`) are never the dialog.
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
   `dialog_rule_dropped` log line. A file that cannot be read, or a data
   directory that cannot be resolved, logs `dialog_rules_unreadable` and
   the ladder runs on without rules.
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

The gate never throws into Revit. Whatever fails while it decides is logged
as `dialog_gate_failed` and the dialog goes native; a hold that fails logs
`dialog_hold_failed`, ends with code 0 like a hold that ran out, and the
dialog goes native too, so the host state never stays `waiting_for_user`
for a hold that is not open.

Destructive buttons (`Delete`, `Overwrite`, `Discard`, `Purge`, `Remove`,
`Destroy`) are decided by a person only: a rule or a declared answer that
names one falls through to the hold. Every hold also raises a `dialog`
decision, so the same answer reaches it from the decision window, from
`POST /api/decisions/{id}/decide` or from a tunnel with the token; see
[Decisions](#decisions--what-a-person-owes).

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

## Decisions — what a person owes

Four reasons need a person: a dialog the ladder holds, a destructive
command, an unknown outcome, a change to review. Each is one record, kept
in one registry and journaled under
`%LOCALAPPDATA%\revit-cli\decisions\<date>.jsonl` with a 30-day retention:

```json
{
  "decision_id": "d_3f9c1d2e5b7a4c6d8e0f1a2b3c4d5e6f",
  "task_id": "abc-123",
  "run_id": null,
  "kind": "destructive",
  "question": "Command 'doc_close' can destroy or overwrite work in 'Project1'. Allow it?",
  "options": [
    { "id": "allow_once", "label": "Allow once", "destructive": true },
    { "id": "decline", "label": "Decline", "destructive": false }
  ],
  "state": "pending",
  "choice": null,
  "note": null,
  "decided_by": null,
  "channel": null,
  "grant": "none",
  "document_fingerprint": "9a8e0a7c7a4d1e7f8ff1d0f6c6d3a5e3c3e4c9a5a4b8e2a7f1b3d6e0c5a9e2b4a",
  "token_burned": false,
  "follow_up": null,
  "created_at": "2026-12-19T01:02:03.0000000+08:00",
  "expires_at": "2026-12-19T01:07:03.0000000+08:00",
  "decided_at": null
}
```

| Key | Meaning |
|---|---|
| `kind` | `dialog`, `destructive`, `unknown_outcome` or `review` |
| `state` | `pending` is the only state a person can still answer; `decided`, `expired` and `cancelled` are final |
| `options` | The answers a person may choose; a refusal is an option like any other. `destructive` marks the options a rule may not choose without a live task grant. A destructive command run on its own lists `allow_once` and `decline`; a destructive sub-command inside a batch, which can be followed by another ask, adds `allow_for_task` |
| `decided_by`, `channel` | Who answered, `human` or `rule`, and where it came from, `revit` (the window), `cli` or `remote` (a tunnel) |
| `grant` | `none`, `once`, or `task`: a task grant lets a rule answer a destructive decision of the same task and the same document for five minutes. Nothing lasts longer |
| `document_fingerprint` | The lowercase hex SHA-256 of `title|path` of the document the decision is about; a grant is bound to it |
| `token_burned` | The single-use token was used, or burned by five failures |

The token hash and the failure count stay in the registry; no client
reads them.

**Raised by the bridge.** A hold raises a `dialog` decision for its task:
the message is the question, the buttons the bridge can apply are the
options, and the hold's length is the time to live. A destructive command
raises a `destructive` decision and parks its task on `waiting_for_user`
for `decision_ttl_seconds` (300). A command is destructive when its
handler carries `IDestructiveCommand` and says so for the request:
`doc_save_as` with `overwrite`, `doc_close` without `save`, `doc_sync`
with `compact` or `relinquish`. A dry run never meets the gate, and a
live grant lets the command through without a decision. A batch routes every
sub-command through the router, so a destructive sub-command asks inside
the batch, under the batch's own task, and a grant given there covers
the batch's other destructive sub-commands. That is why only a batch's
ask lists `allow_for_task`: a command run on its own cannot ask again,
so its record offers `allow_once` and `decline`, and a `decide` that
names `allow_for_task` for it is refused `400 unknown_choice`. The
decision window opens on the Revit thread for every decision the bridge
raises, with the question, the choices and the time left. Closing it is
not an answer: the close is refused while the decision is pending, and
the window closes by itself once the decision is answered or expires.
While a task is parked, the closing guard refuses closing its document,
so a hold cannot lose it.

**Named on the wire while a person is waited for.** The parked task's
`waiting` frame and the `decision` of every heartbeat and of a keyed
`GET /api/health` carry the decision without its state and its token:

```json
{
  "decision_id": "d_3f9c1d2e5b7a4c6d8e0f1a2b3c4d5e6f",
  "kind": "destructive",
  "question": "Command 'doc_close' will close 2 other open documents: 'Level 1.rvt' (modified; its unsaved changes will be discarded), 'Site.rvt'. Allow it?",
  "options": [
    { "id": "allow_once", "label": "Allow once", "destructive": true },
    { "id": "decline", "label": "Decline", "destructive": false }
  ],
  "created_at": "2026-12-28T10:00:00.0000000+08:00",
  "expires_at": "2026-12-28T10:05:00.0000000+08:00",
  "ttl_seconds": 300
}
```

`ttl_seconds` is `expires_at` minus `created_at`, stated so no reader
derives it. The heartbeat and the health read add `task_id`,
`elapsed_seconds` and `remaining_seconds`: whole seconds on the bridge's
clock, never below zero, because the bridge's clock decides the expiry.
A decision that is answered or expires leaves the next heartbeat's
`decision` null.

**Answered.** `POST /api/decisions/{id}/decide`:

```json
{ "choice": "allow_once", "note": "Looked at the diff", "grant": "once" }
```

`choice` is the id of one of the options. `grant` is optional and
defaults to what the chosen option gives: `task` for allow for this
task, `once` for allow once, none otherwise. `"by": "rule"` marks an
answer a rule gave (the default is `human`), and `"channel": "remote"`
one that traveled through a tunnel (the default is `cli`). The caller
needs the API key or the decision's single-use token, as the bearer of
the request or in the body as `token`; the token answers that one
decision once and nothing else. A bearer that is neither the key nor
shaped like a token is refused at the auth gate and never reaches the
registry, so it cannot count as one of the five failures that burn the
token. The first answer wins.

| Status | `outcome` | `error_code` | When |
|---|---|---|---|
| 200 | `decided` | — | The answer was recorded |
| 409 | `conflict` | `decision_conflict` | Already decided; the record carries the first choice |
| 409 | `expired` | `decision_expired` | The time to live passed before the answer |
| 409 | `cancelled` | `decision_cancelled` | The decision's task was lost |
| 401 | `token_rejected` | `token_rejected` | The token does not match; the fifth failure burns it |
| 409 | `token_burned` | `token_burned` | The token was used or burned |
| 400 | `unknown_choice` | `unknown_choice` | The choice names no option; nothing changed and no token was spent |
| 403 | `destructive_needs_human` | `destructive_needs_human` | A rule chose a destructive option without a live task grant |
| 404 | `unknown_decision` | `decision_not_found` | No decision has the id |

A person may always decide a destructive option. A refusal is a choice
like any other: `decline` ends the task `failed` with
`outcome: "not_started"` and `error_code: "declined_by_human"`; a
decision that expires ends it with `error_code: "decision_expired"`. A
settled dialog decision is applied to its hold at once, so the frame
leaves and Revit gets the button's code. `POST /api/task/{id}/answer`
does the same and also records the answer on the hold's decision.

**Listed and waited for.** `GET /api/decisions` lists the newest records
with `?state=` and `?limit=` (50 by default, 500 at most) and a
`pending` count. `GET /api/decisions?wait=N` (0 to 60) holds the request
until a decision is pending and answers the oldest one as `decision` with
`waited_seconds`, or `decision: null` with `still_waiting: true` after
the wait: the long poll behind `revit-cli wait --human`.
`GET /api/decisions/{id}` answers one record.

**Raised by a client.** `POST /api/decisions`:

```json
{ "kind": "review", "question": "The three new walls are placed. Accept?",
  "options": [ { "id": "accept", "label": "Accept" }, { "id": "reject", "label": "Reject" } ],
  "task_id": "abc-123", "run_id": "run-7", "ttl_seconds": 300 }
```

`task_id`, `run_id`, `ttl_seconds` (1 to 3600, 300 by default) and
`document_fingerprint` are optional; `kind`, `question` and at least one
option with distinct non-blank ids and labels are not. An unknown key
answers 400. The answer is 201 with the record and the `token`, which is
shown here and nowhere else. The window opens for a client-raised decision
too, and the notify hook runs.

**Pile-up.** While a decision is pending, `POST /api/execute` refuses a
write with 409, `error_code: "host_waiting_for_user"` and the decision
id; reads and dry runs still pass.

**Fingerprint.** `document_fingerprint` is the lowercase hex SHA-256 of
`title|path`, as `document_info` reports them. A grant is bound to the
task and the fingerprint, so a grant given for one document never covers
another, and a Save As changes it, so the grants die with the old name. A
request may carry `document_fingerprint` to name the document it
believes it acts on. The gate refuses a destructive command whose
fingerprint is not the active document's before a person is asked, and
one whose document changed while its decision was pending after.

**Notify.** `notify_command` runs once for every raised decision, through
`cmd.exe /c`, with the record (no token hash) on stdin and
`REVIT_CLI_DECISION_ID`, `REVIT_CLI_DECISION_KIND` and
`REVIT_CLI_DECISION_STATE` in its environment. It is killed after ten
seconds and never retried: the window and the long poll are the primary
channels, so a failed hook costs a notification and nothing else. A hook
that must not act twice dedupes on the id.

**After a restart.** The registry is in memory and the tasks are gone, so
a decision whose last journal line is `raised` or `token_burned` gets a
`cancelled` line when the bridge starts again.

A `GET /api/health` that presents the API key carries `pending_decisions`
and the oldest pending `decision` in the summary form above with its task
and clock, and so does every heartbeat; the public answer carries neither
the count nor the id. Every event is a `decision_raised`, `decision_decide`,
`decision_applied` or `destructive_gate` log line.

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
| `document_fingerprint` | `string` | No | the active document's | The sha256 of `title|path` of the document the request believes it acts on, 64 lowercase hex characters from `document_info`. A destructive grant given for it covers the request; a grant for another fingerprint does not. A destructive command whose fingerprint is not the active document's is refused before a person is asked. Any other shape answers 400 |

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

A refusal the bridge made before the handler ran carries `outcome:
"not_started"` and, when a client needs to tell refusals apart, an
`error_code`. The pre-flight phases answer `unknown_command`,
`invalid_parameter`, `unsupported_dry_run`, `invalid_units`, `no_document`,
`document_unconfirmed` and `read_only`; the destructive gate answers
`declined_by_human` when a person declined the command's
destructive decision, `decision_expired` when nobody answered in time,
`document_mismatch` when the document changed under a grant or the
request's `document_fingerprint` named another document, and
`host_waiting_for_user` for the 409 of a write sent while a person is
needed, and `decision_service_down` when a destructive command meets a
bridge whose decision service is not running. A document mismatch report
and a view refusal carry
`document_mismatch` and `view_rejected`. The task's `result` carries the
same fields.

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
| `port` | `int` | `5000` | Fallback TCP port. Minimum 1; a lower value refuses the load with a named error |
| `auto_port` | `bool` | `true` | Allocate port by Revit version |
| `default_timeout_seconds` | `int` | `180` | Command timeout in seconds. A timed-out command reports `status: "timeout"` and keeps running until it returns. Minimum 1 |
| `hang_threshold_seconds` | `int` | `60` | Seconds of main-window silence behind a running task before `ui_state` reads `unresponsive`. Advisory only: no task is changed. Minimum 1; a lower value refuses the load with a named error |
| `dialog_wait_seconds` | `int` | `15` | How long a dialog nobody answers is held for `POST /api/task/{id}/answer`. A request's `dialog_wait_seconds` overrides it per command. Minimum 0 (0 holds nothing); a lower value refuses the load with a named error |
| `decision_ttl_seconds` | `int` | `300` | How long a raised decision waits for an answer when its caller names none; a destructive command parks on a person for this long before it fails `not_started`. Minimum 1; a lower value refuses the load with a named error |
| `task_retention_seconds` | `int` | `900` | How long a finished task's payload stays queryable; failed and timed-out tasks are kept for an hour regardless, and the task 404 response explains the window. Minimum 1; a lower value refuses the load with a named error |
| `notify_command` | `string?` | `""` | A command run once for every raised decision with the record on stdin and `REVIT_CLI_DECISION_ID` in its environment; killed after 10 s, never retried. Null or empty turns it off |
| `max_command_queue_size` | `int` | `100` | Max pending commands. Minimum 1; a lower value refuses the load with a named error |
| `max_request_body_size_bytes` | `long` | `10485760` | Max weight of one request body; a heavier body answers 413. A value of 0 or less falls back to the default at load |
| `require_expected_document` | `bool` | `false` | Refuse every command that is not `read_only` in the schema unless the request names the active document in `expected_document`. `doc_open` is exempt |
| `read_only` | `bool` | `false` | Session read-only lock. While on, the router refuses every command whose handler does not carry `IReadOnlyCommand` with `read_only`. Set per instance through `POST /api/read-only` or the settings window's Instance tab; `GET /api/health` reports it |
| `max_page_size_bytes` | `long` | `4194304` | Max weight of the rows in one page of a paged command. A heavier page is cut and answers `has_more: true`. A value of 0 or less falls back to the default at load |
| `warning_policy` | `string` | `"suppress"` | `suppress` deletes every warning and resolves every error a transaction posts, then commits. `rollback` rolls the transaction back and the command answers `Rolled back by warning_policy=rollback: N warning(s): <texts>` (exit 4). Case-insensitive. A null or empty value is the default; any other value falls back to `rollback` at load |
| `allow_raw_execution` | `bool` | `true` | Allow `execute_raw` |
| `api_key` | `string?` | generated | API key. The bridge generates one at load when the file has none |
| `allow_unsigned_plugins` | `bool` | `false` | Load unsigned plugin DLLs (dev only) |
| `trusted_publishers` | `string[]?` | `[]` | Trusted cert subject CNs; empty = accept any valid signature |

`CliBridgeConfigLoader.Config` uses double-check locking. The bridge loader
normalizes three keys. A `max_page_size_bytes` or
`max_request_body_size_bytes` of 0 or less falls back to its default, and
a `warning_policy` that is neither `suppress` nor `rollback` falls back
to `rollback` (a null or empty value is the default, `suppress`); each
logs `config_value_invalid` with the key and the replaced
value. The seven integer settings (`port`, `default_timeout_seconds`,
`hang_threshold_seconds`, `dialog_wait_seconds`, `decision_ttl_seconds`,
`task_retention_seconds`, `max_command_queue_size`) each carry a minimum:
a value below it refuses the load with a named
`ArgumentException` — startup fails naming the key, the minimum and the
value, and a reload keeps the last good file. Every other key is
deserialized into the class and kept as written. Invalid JSON or a wrong JSON
type is the only other load failure. A key that the file omits keeps the default in
the table or in `CliBridgeConfig`.

The bridge watches the file and applies a change live, with a
`config_reloaded` log line naming the generation and the changed keys;
`warning_policy` and `require_expected_document` apply to the next command.
Only `schema_version`, `enabled`, `api_key` and `allow_unsigned_plugins`
keep the value Revit started with until it restarts; a change to one of
those logs `config_key_deferred` with `reason=restart_required`.

### Two levels: plugin defaults and instance values

Every key has a level. `trusted_publishers` and `allow_unsigned_plugins`
are plugin-level: the installed add-in reads them from the file and no
instance sets them. The other 14 keys are instance-level. The file's value
is the default a Revit instance starts from, and a running instance can
hold its own value in memory.

An instance value comes from the settings window's **Instance** tab or from
the `raw-mode` and `read-only` toggles. It applies at once, or at the next
bridge start for `port` and `auto_port`. Every reload keeps it on top of
the file, the `config_reloaded` line lists its key after `overrides=`, and
it is gone when Revit exits. Nothing is written to the file. Editing the
same key on the **Plugin** tab drops this instance's value for it, so the
new file value governs.

The settings window (the ribbon button **Settings**) has two tabs.
**Plugin** shows the file's 16 rows and writes the file; its reset button
returns the file to its defaults and drops every instance value.
**Instance** shows 13 instance-level rows (`auto_port` is chosen in the
file only) with this instance's live values, marks a key that carries an
instance value, and its reset button returns every instance value to the
value it has on the Plugin tab without touching the file. Rows carry the
UI Automation ids `setting:<key>` on the Plugin tab
and `instance:<key>` on the Instance tab; the tabs carry
`setting:tab.plugin` and `setting:tab.instance`.

The Go client keeps its own copy of this config for `configure`. That copy runs
`Validate` on load and only logs a warning (`client/internal/config/config.go`).

The seven integer keys are refused below their minimum when the file
loads and on every reload, as above, so a `max_command_queue_size` of 0 or
a `default_timeout_seconds` of 0 never reaches a running bridge. One range
is still checked per request:

- A `timeout_seconds` of 0 or less on a request answers 400 with `Invalid
  request: 'timeout_seconds' must be greater than 0.` before any task is
  created, on the sync, SSE, and async paths. The SSE path sends no
  `accepted` frame, and the body's `task_id` answers 404 at
  `GET /api/task/{task_id}`.

## Example HTTP Calls

Every JSON body is read as UTF-8 unless its Content-Type names a
`charset`. A path or a name outside ASCII arrives intact with the plain
`application/json` header; add `charset=gbk` to send a body in another
encoding.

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
