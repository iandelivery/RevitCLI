# Decisions and holds (the human-in-the-loop surface)

## Sub-features

- The destructive decision gate — a handler implementing
  `IDestructiveCommand` whose `IsDestructive(queuedCommand)` is true,
  and whose request is NOT a dry run, is routed through
  `AuthorizeDestructive` before any handler code
  (`CommandRouter.cs:276-277`, the private `:309-348`): a fingerprint
  mismatch refuses `document_mismatch` first (`:322-325`), a dead
  decision service refuses `decision_service_down` (`:328-331`), the
  gate raises a decision and PARKS the task
  (`DecisionHost.cs:88-104` — `SetWaitingForUser` at `:96`, resume at
  `:97`), and only an allow verdict runs the handler (`:334-347`) —
  after the wait the router re-checks the active document (`:336-340`)
  and `read_only` (`:341-344`; live 2026-12-22: read-only flipped on
  during a pending `delete_element` decision, then allowed → the task
  fails `not_started` / `read_only` "the bridge entered read-only mode
  while the decision was pending" and the journal gains a `refused`
  record).
  Refusals carry `outcome:"not_started"` with `error_code`
  `declined_by_human` / `decision_expired` (`DecisionGate.cs:136-147`)
  and now journal `refused` with their text (PR #378; live 2026-12-22:
  the declined decision's task record read `outcome:"not_started"`,
  `error_code:"declined_by_human"`).
  The implementors are exactly four: `execute_raw` (always),
  `delete_element`, `doc_close` (unless `save=true`) and
  `doc_save_as --overwrite true` — every other command is never gated.
  Gate order: `ParamValidator.Validate` refuses an unconvertible
  parameter BEFORE the gate (`CommandRouter.cs:228-236` before
  `:276-277`) — PR #378 closed issue #363: a RAW destructive request
  with a bad value answers `invalid_parameter` / `not_started` and
  raises NO decision (`/api/decisions` stays empty; live 2026-12-22).
  The typed client still exits 1
  before any request, so no decision is raised either
  (`client\internal\client\discovery\dynamic.go:96-102`, source-read);
  only a valid id does — live 2026-12-20: typed `delete_element` on id
  198694 (`--no-wait`) parked on the pending decision `d_ec97a1f8…`
  with the same question, then declined.
  A `allow_for_task` answer grants task+document and covers later
  calls in the same task (a batch binds its synthetic sub-commands to
  the running root, `DecisionHost.cs:90`).
- The decision window and routes — `POST /api/decisions` (201, record
  plus a single-use token shown once), `GET /api/decisions`,
  `POST /api/decisions/{id}/decide` (the ONLY route that authenticates
  with a decision token instead of the API key — since PR #367 that
  bearer must be token-shaped: `DecisionToken.IsShaped`
  (`DecisionToken.cs:46-55`), `AuthPolicy.AcceptsDecisionToken`
  `AuthPolicy.cs:47-51`, gate `CliHttpServer.cs:173-190`; live
  2026-12-21: a `Bearer short` on the decide path 401s at the gate),
  `GET /api/decisions/{id}` (`CliHttpServer.cs:244-248`). Unanswered
  decisions expire after `decision_ttl_seconds` (default 300) — a
  command waiting on one answers `decision_expired`. The client's
  decide choice is the OPTION id verbatim: `allow_once`,
  `allow_for_task` or `decline` (`decisions.go:66-69`); a bare
  `allow` answers 409 `unknown_choice` "The choice is not one of the
  decision's options; nothing changed." (live 2026-12-21).
- Dialog holds — a Revit dialog raised inside a command goes through
  the ladder (`DialogLadder.Resolve`): the deny list first
  (`DialogDenyList`: DataFile/Data_File/Save/Discard/Overwrite —
  file-lifecycle dialogs are never held), then the user rules file
  `<data root>\dialog_rules.json` (re-read on mtime change,
  `CliBridgeStateManager.cs:330-349`), then the request's DECLARED
  answers (`dialog_answers`, first dialog only — nested dialogs see
  deny+rules only, `DialogLadder.cs:82-90`), then a HOLD for
  `dialog_wait_seconds` (default 15, per-request `dialog_wait_seconds`
  overrides). A hold parks the task (`waiting_for_user`, the `waiting`
  SSE frame), raises a `Dialog`-kind decision, and closes by an
  endpoint answer, a rule, or expiry. Since PR #368 nothing in the
  gate throws into Revit: `DialogGate.Handle` catches its own
  failures and logs `dialog_gate_failed` (the dialog goes native
  unheld), the hold catch logs `dialog_hold_failed` and closes the
  hold with code 0, `Override` swallows its own failures
  (`DialogGate.cs:51-106`), and `DialogGateGuardTests` forbid a
  rethrow or code after the guard.
- `POST /api/task/{id}/answer` — body `{"button": ...}`; 200 is the
  task payload plus `answered:true`, `button`, `code`
  (`CliHttpServer.cs:549-604`); 400 unknown button, 409 no hold or
  already answered — client `task answer` maps 400/404 to exit 1 and
  409 to exit 5 (`client\internal\client\builtin\system.go:204-207`;
  live 2026-12-20: on a task that holds no dialog (one already ended
  `failed` by a decline) it prints "Task '<id>' holds no dialog
  waiting for an answer." and exits 5; live 2026-12-21: `task answer`
  on the ended destructive task exited 5 too). The answer folds into the
  pending dialog decision
  (`RecordAnswer`, `DecisionHost.cs:127-137`), the frame leaves with
  the button's code, the task resumes (`progress "Execution resumed"`)
  and completes normally.
- Refused writes while a person is owed — `RefusedWhileWaiting`
  (`CliHttpServer.cs:639-647`, both execute paths at
  `:409-414`/`SseExecuteHandler.cs:97-102`) answers a non-read-only,
  non-dry-run execute with **409** `outcome:"not_started"` and the
  "A person is needed for decision '<id>' ..." message while any
  decision is pending (live 2026-12-20: `execute_raw --no-wait` while a
  destructive decision was pending → `{"status":"error","message":"A
  person is needed for decision 'd_5bebaf4f…' (destructive) before
  another write runs. Answer it with POST /api/decisions/{id}/decide or
  wait for it.","outcome":"not_started","error_code":"host_waiting_for_user"}`,
  client exit 4; live 2026-12-21: a typed `create_wall` under a pending
  decision exited 4).
- Host-state visibility — every SSE heartbeat carries
  `host` (`ui_state`, `active_task`, `queue_depth`, `dialog` with
  `source` event/probe, `dialog_id`, `text`, `in_command`,
  `last_pump_ms`, `bridge_instance_id`), `pending_decisions` and
  `decision`. Since PR #367 `/api/health` carries that host block only
  for a caller the API key let through: unauthenticated health is
  liveness-only `{status,timestamp,read_only}` (`HealthPayload.cs:19-24`,
  branch `CliHttpServer.cs:1094-1096`) — the drive recipes below need
  `Authorization: Bearer <key>` on the health probe (live 2026-12-21:
  unkeyed → three keys, keyed → six).
  `GET /api/host` serves the same snapshot (503 while
  stopping) and `GET /api/host/dialog.png` renders the held dialog
  (404 `No dialog is open.`, 504 render timeout,
  `CliHttpServer.cs:1109-1119,1126-1150`).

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
# GET /api/health (WITH the API key since PR #367) during the hold: ui_state=waiting_for_user,
#   host.dialog.source="event", dialog_id="TaskDialog_Unresolved_References",
#   text="Revit could not find or read 1 references...", in_command=<task>
#   pending_decisions=1; WITHOUT the key the same route answers liveness-only
#   {status,timestamp,read_only} (live split 2026-12-21)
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

# Re-proven live 2026-12-20 at the shipped 300 s ttl (raw-mode OFF, so an
# allowed execute_raw answers the raw-gate refusal instead of running):
#   execute_raw --no-wait -> task accepted; GET /api/decisions shows the pending
#   "destructive" decision "Command 'execute_raw' can destroy or overwrite work in 'model'. Allow it?"
#   expiry (300 s unanswered) -> task: status failed, outcome not_started,
#   error_code decision_expired, "Command 'execute_raw' was not allowed in time: the decision expired unanswered. Decision d_5bebaf4f…."
#   decide <id> decline --note "verify pass" -> {"outcome": "decided"}; task: status failed,
#   outcome not_started, error_code declined_by_human,
#   "Command 'execute_raw' was declined by a person. Decision d_8a64727…."
#   decide <id> allow_once -> {"outcome": "decided"}; the handler RAN: task status failed,
#   outcome unknown, "Raw execution is disabled. Set 'allow_raw_execution: true' in cli_bridge_setting.json to enable."
#   while a decision is pending: execute_raw --no-wait -> exit 4 (the 409 RefusedWhileWaiting, text under Sub-features)
#   decide d_00000000000000000000000000000000 allow_once -> exit 1
#   {"decision": null, "error": "No decision has the id 'd_00000000000000000000000000000000'.", "error_code": "decision_not_found", "outcome": "unknown_decision"}
#   task answer <ended task id> --button ok -> exit 5 "Task '<id>' holds no dialog waiting for an answer."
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
- Buttons must be table-known (`DialogButtonTable.Common`,
  `DialogButtonTable.cs:14-33`, source-read: ok, cancel, abort, retry,
  ignore, yes, no, close, help, tryagain — also spelled `try again` —
  continue, commandlink1-4, matched case-insensitively, or a positive
  numeric result code, `TryCode` at `:46-56`); the 400 validation
  rejects anything else before the task exists.
- `decision_ttl_seconds` and `notify_command` are live at raise time
  but absent from the reload diff line (`changed=-`) — do not read the
  diff as "did not reload" (live 2026-12-19).
- `delete_element` and every `raw -j` write are decision-gated since
  u5 — older recipes whose cleanup step was a bare `delete_element` now
  need a decision answer (or `--dry-run`, which skips the gate).
- Gate order — a RAW destructive command with an unconvertible typed
  value is refused BEFORE any decision since PR #378 (issue #363
  closed): `ParamValidator.Validate` runs in the router pre-flight
  (`CommandRouter.cs:228-236`) ahead of the destructive gate
  (`:276-277`), answering `invalid_parameter` / `outcome:"not_started"`
  with the canonical units echo and a `refused` journal record.
  Live 2026-12-22: raw `delete_element` with
  `element_id "abc"` `--no-wait` → exit 4 `Parameter 'element_id' must
  be an integer.` and `GET /api/decisions?state=pending` →
  `{"decisions":[],"count":0}`. (The 2026-12-20 build asked FIRST and
  failed after the allow with outcome `unknown` — that ordering is
  gone.) A valid id still parks the decision "Command 'delete_element'
  can destroy or overwrite work in 'model'. Allow it?" — the question
  names the ACTIVE document; `decide … allow_once` runs the handler,
  `decline` fails the task `not_started` / `declined_by_human` and
  journals `refused`. The typed client exits 1 before sending and never
  raises that decision. `doc_close --all` is the one destructive
  command whose QUESTION is built per call: the handler lists the
  non-active, non-linked documents it will close and the gate asks,
  with one modified second document open, `Command 'doc_close' will
  close 1 other open document: 'maint-second' (modified; its unsaved
  changes will be discarded). Allow it?` — modified documents carry the
  discarded-changes note (live 2026-12-22 on the merged build; the
  decision left unanswered expired at the ttl with the task
  `not_started`).
