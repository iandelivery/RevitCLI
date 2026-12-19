# Decisions and holds (the human-in-the-loop surface)

## Sub-features

- The destructive decision gate — a handler implementing
  `IDestructiveCommand` whose `IsDestructive(queuedCommand)` is true,
  and whose request is NOT a dry run, is routed through
  `AuthorizeDestructive` before any handler code
  (`CommandRouter.cs:189-192`, the private `:254-289`): a fingerprint
  mismatch refuses `document_mismatch` first (`:267-270`), a dead
  decision service refuses `decision_service_down` (`:273-276`), the
  gate raises a decision and PARKS the task
  (`DecisionHost.cs:88-104` — `SetWaitingForUser` at `:96`, resume at
  `:97`), and only an allow verdict runs the handler (`:287-288`).
  Refusals carry `outcome:"not_started"` with `error_code`
  `declined_by_human` / `decision_expired` (`DecisionGate.cs:136-147`).
  The implementors are exactly four: `execute_raw` (always),
  `delete_element`, `doc_close` (unless `save=true`) and
  `doc_save_as --overwrite true` — every other command is never gated.
  A `allow_for_task` answer grants task+document and covers later
  calls in the same task (a batch binds its synthetic sub-commands to
  the running root, `DecisionHost.cs:90`).
- The decision window and routes — `POST /api/decisions` (201, record
  plus a single-use token shown once), `GET /api/decisions`,
  `POST /api/decisions/{id}/decide` (the ONLY route that authenticates
  with a decision token instead of the API key —
  `AuthPolicy.cs:41-44`, gate `CliHttpServer.cs:173-190`),
  `GET /api/decisions/{id}` (`CliHttpServer.cs:231-249`). Unanswered
  decisions expire after `decision_ttl_seconds` (default 300) — a
  command waiting on one answers `decision_expired`.
- Dialog holds — a Revit dialog raised inside a command goes through
  the ladder (`DialogLadder.Resolve`): the deny list first
  (`DialogDenyList`: DataFile/Data_File/Save/Discard/Overwrite —
  file-lifecycle dialogs are never held), then the user rules file
  `<data root>\dialog_rules.json` (re-read on mtime change,
  `CliBridgeStateManager.cs:327-335`), then the request's DECLARED
  answers (`dialog_answers`, first dialog only — nested dialogs see
  deny+rules only, `DialogLadder.cs:82-90`), then a HOLD for
  `dialog_wait_seconds` (default 15, per-request `dialog_wait_seconds`
  overrides). A hold parks the task (`waiting_for_user`, the `waiting`
  SSE frame), raises a `Dialog`-kind decision, and closes by an
  endpoint answer, a rule, or expiry.
- `POST /api/task/{id}/answer` — body `{"button": ...}`; 200 is the
  task payload plus `answered:true`, `button`, `code`
  (`CliHttpServer.cs:550-605`); 400 unknown button, 409 no hold or
  already answered. The answer folds into the pending dialog decision
  (`RecordAnswer`, `DecisionHost.cs:127-137`), the frame leaves with
  the button's code, the task resumes (`progress "Execution resumed"`)
  and completes normally.
- Refused writes while a person is owed — `RefusedWhileWaiting`
  (`CliHttpServer.cs:630-648`, both execute paths at
  `:410-415`/`SseExecuteHandler.cs:95-100`) answers a non-read-only,
  non-dry-run execute with **409** `outcome:"not_started"` and the
  "A person is needed for decision '<id>' ..." message while any
  decision is pending.
- Host-state visibility — `/api/health` and every SSE heartbeat carry
  `host` (`ui_state`, `active_task`, `queue_depth`, `dialog` with
  `source` event/probe, `dialog_id`, `text`, `in_command`,
  `last_pump_ms`, `bridge_instance_id`), `pending_decisions` and
  `decision`; `GET /api/host` serves the same snapshot (503 while
  stopping) and `GET /api/host/dialog.png` renders the held dialog
  (404 `No dialog is open.`, 504 render timeout,
  `CliHttpServer.cs:1115-1156`).

## How to get to it (user POV)

A destructive command, or a Revit dialog a command cannot answer alone,
stops the task and raises a decision; a person answers from the client
(`decide`, `task answer`) or HTTP, and the task resumes.

## Driving it with the terminal + client

Live 2026-12-19 on a disposable Revit 2019.3.1.0 with
`decision_ttl_seconds` hot-reloaded to 8 (proving the reload is live
and fast; the shipped default is 300 — set it back for any drive that
answers by hand slowly). The golden nugget samples pop
`TaskDialog_Unresolved_References` mid-`doc_open`, which makes the
journeys deterministic:

```powershell
# HOLD: the same doc_open WITHOUT declared answers parks the task
# (stream captured with curl -N, Accept: text/event-stream):
#   accepted (queue_position:0) -> progress 0 -> heartbeat(s with host payload)
#   -> event: waiting {"status":"waiting_for_user"}
# GET /api/health during the hold: ui_state=waiting_for_user,
#   host.dialog.source="event", dialog_id="TaskDialog_Unresolved_References",
#   text="Revit could not find or read 1 references...", in_command=<task>
#   pending_decisions=1
'{"button":"Ignore"}' -> POST /api/task/<id>/answer
# 200: {..., "answered":true, "button":"Ignore", "code":5}
# stream then carries progress "Execution resumed" -> ONE completed (outcome applied)

# DECLARED ANSWERS: the same doc_open with top-level
#   dialog_answers {"TaskDialog_Unresolved_References":"Ignore"}
# auto-answers the dialog: the stream goes accepted -> progress -> completed,
# NO waiting frame ever (live pair 2026-12-19).

# DESTRUCTIVE GATE: submit a raw sleep async, answer via the client
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(30000); return 1;"},"async":true}'
#   POST /api/execute -> task runs -> parks waiting_for_user with a decision
revit-cli --pid <PID> decide <decision_id> decline --note "verify pass"
# exit 0; the task then reads failed/declined: "was declined by a person."
#   with outcome "not_started", error_code declined_by_human
revit-cli --pid <PID> create_wall ...        # 409 refused-while-waiting -> exit 4
revit-cli --pid <PID> next                   # names decide as the next action
revit-cli --pid <PID> wait --human --wait 3  # held for the pending decision

# allow_once instead -> the sleep RUNS for 30 s (main thread held),
# the task completes outcome applied; pings queue behind it
```

## Gotchas

- The deny list wins over everything: a Save/Overwrite-family dialog is
  never held and never rule-answered — it goes native and a headless
  session wedges until a human or the sweep clicks it.
- Declared answers apply to the FIRST dialog only. The golden nugget's
  Gebaeudetechnik sample pops the errors-and-warnings summary AFTER the
  first dialog; with no rule for it the open wedges (live 2026-12-19,
  twice). The escape hatch is the user rules file —
  `[{"dialog":"Warning","button":"OK"}]` in `dialog_rules.json` answers
  it at any nesting depth, hot (no restart).
- Rule/declared keys match the dialog's `dialog_id` EXACTLY or the
  message as a fragment — `Unresolved` matches neither for
  `TaskDialog_Unresolved_References` (its message says "could not find
  or read"); use the full id or a message fragment like
  `could not find or read`.
- Buttons must be table-known (`DialogButtonTable.Common`: ok, cancel,
  ignore, yes, no, close, commandlink1-4, or a numeric code); the 400
  validation rejects anything else before the task exists.
- `decision_ttl_seconds` and `notify_command` are live at raise time
  but absent from the reload diff line (`changed=-`) — do not read the
  diff as "did not reload" (live 2026-12-19).
- `delete_element` and every `raw -j` write are decision-gated since
  u5 — older recipes whose cleanup step was a bare `delete_element` now
  need a decision answer (or `--dry-run`, which skips the gate).
