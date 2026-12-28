# Decisions and holds (the human-in-the-loop surface)

## Sub-features

- The destructive decision gate — a handler implementing
  `IDestructiveCommand` whose `IsDestructive(queuedCommand)` is true,
  and whose request is NOT a dry run, is routed through
  `AuthorizeDestructive` before any handler code
  (`CommandRouter.cs:292-293`, the private `:327-367`): a fingerprint
  mismatch refuses `document_mismatch` first (`:338-343`), a dead
  decision service refuses `decision_service_down` (`:346-349`), the
  gate raises a decision and PARKS the task
  (`Hosting\DecisionHost.cs:90-105` — `SetWaitingForUser` at `:99`, resume at
  `:100`), and only an allow verdict runs the handler (`:352-354`) —
  after the wait the router re-checks the active document (`:356-359`)
  and `read_only` (`:360-363`; live 2026-12-28 on a pending `doc_sync
  --compact` decision: read-only flipped on, then allowed → the task
  fails `not_started` / `read_only` "the bridge entered read-only mode
  while the decision was pending" and the journal gains a `refused`
  record; first proven live 2026-12-22 on `delete_element`).
  Refusals carry `outcome:"not_started"` with `error_code`
  `declined_by_human` / `decision_expired` (`DecisionGate.cs:156-167`)
  and now journal `refused` with their text (PR #378; live 2026-12-22:
  the declined decision's task record read `outcome:"not_started"`,
  `error_code:"declined_by_human"`; live 2026-12-28 the same journey on
  `doc_sync --compact`: decline → task `outcome:"not_started"`,
  `error_code:"declined_by_human"`, a journal record with outcome
  `refused`, and nothing ran — a decline preserves the model).
  The implementors changed again in PR #407 (merged 0dae07e,
  2026-12-28): `doc_close` (unless `save=true`, `DocCloseHandler.cs:17`),
  `doc_save_as --overwrite true` (`DocSaveAsHandler.cs:17-18`) and
  `doc_sync` with `compact` or `relinquish` true (`DocSyncHandler.cs:16-18`
  — a plain sync stays ungated). `delete_element` LEFT the gate in the
  same PR: deletes run as sent and `undo` restores the ids
  (live 2026-12-28: `delete_element --element_id <W> --no-wait` answered
  `task_id:` at once, the task read `completed` / `applied` with a
  `deleted` receipt, `pending_decisions` stayed 0, and one `undo`
  brought the wall back). `execute_raw` left in PR #394 — raw runs are
  never gated. Every other command is never gated.
  Gate order: `ParamValidator.Validate` refuses an unconvertible
  parameter BEFORE the gate (`CommandRouter.cs:244-251` before
  `:292-293`) — PR #378 closed issue #363: a RAW destructive request
  with a bad value answers `invalid_parameter` / `not_started` and
  raises NO decision (`/api/decisions` stays empty; live 2026-12-22 on
  `delete_element`, re-proven live 2026-12-28 on the new gated command:
  raw `doc_sync` with `compact:"abc"` → exit 4 `Parameter 'compact'
  must be a boolean.` with the canonical units echo and zero
  decisions).
  The typed client still exits 1
  before any request, so no decision is raised either
  (`client\internal\client\discovery\dynamic.go:96-102`, source-read);
  only a valid id does — live 2026-12-20: typed `delete_element` on id
  198694 (`--no-wait`) parked on the pending decision `d_ec97a1f8…`
  with the same question, then declined (historical: delete_element
  left the gate in PR #407).
  A `allow_for_task` answer grants task+document and covers later
  calls in the same task (a batch binds its synthetic sub-commands to
  the running root, `Hosting\DecisionHost.cs:92`).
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
  (`RecordAnswer`, `Hosting\DecisionHost.cs:130`), the frame leaves with
  the button's code, the task resumes (`progress "Execution resumed"`)
  and completes normally.
- Refused writes while a person is owed — `RefusedWhileWaiting`
  (`CliHttpServer.cs:629-643`, both execute paths at
  `:409`/`SseExecuteHandler.cs:97`) answers a non-read-only,
  non-dry-run execute with **409** `outcome:"not_started"` and the
  "A person is needed for decision '<id>' ..." message while any
  decision is pending (live 2026-12-28: a typed `create_wall` under a
  pending decision exited 4 with `error_code:"host_waiting_for_user"`
  — the pending decision was `delete_element` on the morning build;
  since PR #407 the same pending decision comes from
  `doc_sync --compact`, and the 409 keys on ANY pending decision,
  `CliHttpServer.cs:629-643`, source-read).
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

# DESTRUCTIVE GATE (drive it on doc_sync --compact; raw left the gate in
# PR #394, delete_element in PR #407 — neither can park a task any more):
revit-cli --pid <PID> doc_sync --compact true --no-wait
#   task accepted -> parks waiting_for_user with the decision
#   "Command 'doc_sync' can destroy or overwrite work in 'model'. Allow it?"
#   GET /api/decisions (Bearer) shows it pending; keyed /api/health pending_decisions 1
#   (live 2026-12-28: decision d_5d962a58…, pending_decisions 1)
revit-cli --pid <PID> create_wall ...        # 409 refused-while-waiting -> exit 4
revit-cli --pid <PID> decide <decision_id> decline --note "verify pass"
# exit 0; the task then reads failed/declined: "was declined by a person."
#   with outcome "not_started", error_code declined_by_human; the journal
#   gains a "refused" record and nothing ran (live 2026-12-28: declined
#   d_5d962a58… -> outcome not_started / declined_by_human, refused record,
#   zero model change; on a non-workshared sample the handler would answer
#   "Document is not workshared" AFTER an allow — the gate precedes it)
revit-cli --pid <PID> next                   # names decide as the next action
revit-cli --pid <PID> wait --human --wait 3  # held for the pending decision

# allow_once -> the sync RUNS (on a workshared document it synchronizes;
# on a scratch rac copy the handler answers "Document is not workshared. …"
# with the task failed; live 2026-12-28 the plain doc_sync answered that
# immediately with NO decision — the gate fires only with compact/relinquish)

# delete_element needs NO decision any more (PR #407): it answers at once
# (live 2026-12-28: `delete_element --element_id <W> --no-wait` -> task_id line,
# task completed/applied with a deleted receipt, pending_decisions 0) and
# one `undo` restores the wall (steps_posted 1; live 2026-12-28).

# Historical, no longer reproducible (raw left the gate, PR #394): the
# 2026-12-20 journey drove these steps on execute_raw --no-wait (pending
# "Command 'execute_raw' can destroy or overwrite work in 'model'."
# decision; expiry -> decision_expired; decline -> declined_by_human;
# allow_once with raw-mode off -> the handler ran and answered the raw-mode
# refusal with outcome unknown). The expiry/decline/allow texts and the
# d_000… unknown_decision probe are command-independent:
revit-cli --pid <PID> decide d_00000000000000000000000000000000 allow_once -> exit 1
#   {"decision": null, "error": "No decision has the id 'd_00000000000000000000000000000000'.", "error_code": "decision_not_found", "outcome": "unknown_decision"}
revit-cli --pid <PID> task answer <ended task id> --button ok -> exit 5 "Task '<id>' holds no dialog waiting for an answer."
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
- `doc_close` (without `save`), `doc_save_as --overwrite` and
  `doc_sync --compact`/`--relinquish` are decision-gated — older recipes
  whose cleanup step was a bare `delete_element` or a raw write need NO
  decision answer any more: `delete_element` left the gate in PR #407
  (deletes run as sent, `undo` restores) and raw left it in PR #394
  (`--dry-run` still skips the gate where a handler supports it).
  Live 2026-12-28: `execute_raw`, `delete_element` and a plain
  `doc_sync` all completed with zero decisions and zero
  `destructive_gate` lines; only the two `doc_sync --compact` drives
  wrote gate lines all session.
- Gate order — a RAW destructive command with an unconvertible typed
  value is refused BEFORE any decision since PR #378 (issue #363
  closed): `ParamValidator.Validate` runs in the router pre-flight
  (`CommandRouter.cs:244-251`) ahead of the destructive gate
  (`:292-293`), answering `invalid_parameter` / `outcome:"not_started"`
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
