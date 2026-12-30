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
  (`Hosting\DecisionHost.cs:93-116` — `SetWaitingForUser` in the park
  callback at `:103`, resume in the resume callback, the `ForceClose` of
  the decision window at `:110` once the gate returns; line numbers
  source-read at main b1e0496 after PR #410), and only an allow verdict
  runs the handler (`:352-354`) —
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
  The options a destructive record offers depend on whether the task can
  ask again (PR #418, merged 2026-12-29; source-read at main 63f9767).
  `DecisionGate.DestructiveOptions(language, canAskAgain)`
  (`DecisionGate.cs:49-56`) always lists `allow_once` then `decline`, and
  inserts `allow_for_task` between them only when `canAskAgain` is true.
  `DecisionHost.AuthorizeDestructive` passes `canAskAgain: root != taskId`
  (`Hosting\DecisionHost.cs:97-103`): a standalone command's task id IS
  the root, so its record offers TWO options; a batch runs its
  sub-commands under synthetic ids `<root>_<i>` the task registry does
  not know (`Handlers\Batch\BatchHandler.cs:79-88`), so the root is the
  batch task and every destructive sub-command's record offers THREE.
  The window builds one button per option (`DecisionWindow.cs:80-92`,
  labels `UiText.cs:128-130`), so the standalone window shows exactly
  **Allow once** and **Decline**, the batch window **Allow once**,
  **Allow for this task** and **Decline**. An `allow_for_task` answer
  stores a grant for task+document (`DecisionRegistry.cs:335-336`,
  `TaskGrantLifetime` 300 s at `:47`) that the gate checks before the
  next raise (`DecisionGate.cs:138`, `HasGrant(root, fingerprint)`), so a
  batch's later destructive sub-commands run without a second question.
  A standalone record never offers it, and `decide <id> allow_for_task`
  on it is refused 400 `unknown_choice` (the routes bullet below).
  Live 2026-12-29 on a disposable Revit 2019.3.1.0 whose deployed DLL
  SHA256 equaled the 63f9767 build, client `v3.1.0-236-g63f9767`:
  (1) a standalone `doc_close --all --no-wait` with two documents open
  raised `d_0ed33f79…` asking "Command 'doc_close' will close 1 other
  open document: 'model'. Allow it?" with `options` `[allow_once (Allow
  once, destructive true), decline (Decline, false)]`; the UIA
  enumeration during the park showed 4 top-level windows and a
  `Revit CLI Bridge Decision` window whose headline read "A destructive
  command of task 5478bd07-… needs your permission" and whose content
  buttons were exactly `Allow once`, `Decline` (the raw BUTTON COUNT 5
  includes the caption bar's Minimize, Maximize and Close); keyed
  health carried the same two options with `pending_decisions 1`.
  (2) The same shape on a standalone `doc_sync --compact true` park:
  the blocking client's stdout waiting document, read 4 s after launch
  with the process still alive, listed `ids=[allow_once, decline]
  labels=[Allow once, Decline]`, the window's buttons and the pending
  listing the same two.
  (3) `decide <id> allow_for_task` on both standalone records (client
  exit 1; the raw `POST /api/decisions/{id}/decide` twin on the
  `doc_close` record answered status 400) and a bare `decide <id>
  allow` on a third standalone `doc_sync --compact` park (exit 1, raw
  400) printed stdout
  `{"decision":{…"state":"pending"…}, "error":"The choice is not one of
  the decision's options; nothing changed.","error_code":"unknown_choice",
  "outcome":"unknown_choice"}` and NO `next_action:` line (400 maps to
  exit 1 without a hint); the record stayed `state: "pending"`,
  `choice: null` in `GET /api/decisions?state=pending` and
  `GET /api/decisions/{id}`, the window stayed up, the log gained
  `decision_decide … outcome=unknownchoice choice=- decided_by=-
  channel=- grant=none`, and a later `decline` on the same id settled
  it (exit 0, task `not_started` / `declined_by_human`).
  (4) A `batch` of two `doc_sync --compact` sub-commands
  (`rollback_on_error: false`, both on the non-workshared scratch copy)
  raised ONE question with `options` `[allow_once, allow_for_task (Allow
  for this task, destructive true), decline]`, window buttons
  `Allow once | Allow for this task | Decline`, and a record whose
  `task_id` and window headline named the ROOT batch task `a63f921f-…`,
  never `<root>_0`; `decide d_49fcba2c… allow_for_task` answered exit 0
  with `grant: "task"`, both sub-commands then ran the handler
  ("Document is not workshared. Synchronize with central requires a
  workshared document." twice), the log wrote two `destructive_gate`
  lines for that root, `verdict=allowed decision_id=d_49fcba2c…
  choice=allow_for_task` then `verdict=allowed decision_id=- choice=-`,
  the decisions listing held exactly one record for the batch task, and
  the batch ended `status: "success"`, `failed: 2`, client exit 0.
  (5) The same batch answered `decline` twice asked AGAIN: a second
  three-option record `d_6afd8d44…` for the same root, both
  sub-results "Command 'doc_sync' was declined by a person. Decision
  d_…", two waiting documents on the client's stdout (one per decision
  id), batch `status: "success"`, `failed: 2`.
  (6) `decide d_074b7d81… allow_once` on a standalone `doc_sync
  --compact` record answered exit 0, the handler ran into "Document is
  not workshared…", the client exited 4 with `next_action: fix_input |
  revit-cli failures`, and the window was gone 300 ms after the answer.
  The decision window closes from the GATE, not from the window: since
  PR #410 `AuthorizeDestructive` calls `window.ForceClose()`
  (`DecisionWindow.cs:168`) on the record's window as soon as the wait
  returns, so an answer that arrives from the CLI or HTTP closes the
  window before the handler runs, and the "answered elsewhere" label
  the window used to show is gone (`decision.answeredElsewhere` is no
  longer a `UiText` key; `DecisionGateGuardTests` forbid the window
  from closing itself). Live 2026-12-29 on build 2019.3.1.0: a
  `doc_sync --compact true --no-wait` park showed a top-level window
  titled `Revit CLI Bridge Decision` among the instance's UIA windows
  (3 windows before, 4 during), and 300 ms after `decide <id> decline`
  (exit 0) the enumeration was back to 3 with `ui_state: idle` — the
  window left without a click.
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
  decide choice must be the id of one of THE RECORD's options: the
  option lookup runs before the state check (`DecisionRegistry.cs:302-304`),
  so `allow_once` or `decline` on any destructive record, `allow_for_task`
  only on a batch's (PR #418, the gate bullet above). A choice the record
  does not list, a bare `allow` or `allow_for_task` on a standalone
  record, answers **400** `unknown_choice` with the unchanged record,
  `outcome: "unknown_choice"` and "The choice is not one of the
  decision's options; nothing changed." (`DecisionHttp.cs:145,161`,
  message `CliHttpServer.cs:910`; live 2026-12-29 on both forms,
  client exit 1 with no `next_action:` line, the record still pending
  and a later `decline` settling it. The 2026-12-21 note that read 409
  is superseded: the mapping has been 400 since the route landed in
  9ae8c58).
  A second answer on a settled record answers 409 with the outcome and
  `error_code` of the first answer (`DecisionHttp.ErrorCodeOf`,
  `DecisionHttp.cs:155-165`: `conflict` → `decision_conflict`,
  `expired` → `decision_expired`, `cancelled` → `decision_cancelled`)
  and the record as it stands. Since PR #412 the client reads that
  `error_code` BEFORE the status (`decideExit`, `decisions.go:132-154`):
  those three codes exit **1** with the stderr line
  `next_action: read_back | revit-cli task -ti <task_id>` (the run part
  is empty for a decision without a task), because no person can change
  that answer; 403 and every other 409 keep exit 5 for a person still
  owed. Live 2026-12-29: after `decide d_99f8… decline` (exit 0) the
  same id with `allow_once` printed the decided record with
  `"error_code":"decision_conflict","outcome":"conflict"` and stderr
  `next_action: read_back | revit-cli task -ti 6b86e985-…`, exit 1;
  `decide <expired id> allow_once` printed `"error_code":
  "decision_expired","outcome":"expired"`, exit 1, same hint. The
  read-back task is `GET /api/task/{id}` (exit 0 by HTTP status).
  Registry order, source-read at main d7f947a (PR #411; line
  numbers refreshed after PRs #423/#452): `Decide`
  folds the answer under the registry lock
  (`DecisionRegistry.cs:274-291`, the fold call at `:281`, `Fold`
  `:293`) and appends the journal line only AFTER the lock is
  released (`:283`, the append at `:481`), so two racing answers fold
  in lock order but journal in APPEND order — a line that misses the
  journal mutex within its wait lands after a later line; the lock
  timing is not observable from a
  drive. PR #423 (source-read at the same head, not driven live):
  `Raise` builds its `raised` line under the lock, appends it, and only
  then releases the long poll (`:132-139`), and `Expire` and
  `CancelForTask` collect their lines under the lock and append them
  after it (`:368-382`, `:390-404`). `DecisionJournal.Append` waits at
  most 200 ms for the named mutex (`MutexWait`, `JournalFile.cs:26`,
  `WaitOne` at `:288`; the append path at `DecisionJournal.cs:124`
  calls `JournalFile.Append`); a line it cannot write in time is
  logged as `decision_journal_write_failed` and returns null, so it
  never blocks a reader. Each journal line starts
  `{"version":"1",...}` (live 2026-12-30 day file). Restart rule
  (PR #452): `DecisionRegistry.MarkLostOnStartup`
  (`DecisionRegistry.cs:224-247`, wired at
  `CliBridgeStateManager.cs:287-302`) cancels only records whose
  newest journal line is NOT terminal — a `decided`/`expired` record
  survives a restart untouched, a `pending` one gains exactly one
  `cancelled` line — and the startup log carries
  `decisions_marked_lost count=N` (when N > 0) next to
  `operation_ledger_marked_lost`. Live 2026-12-30: decision A
  declined before a force-kill kept `raised,decided` with no
  `cancelled`; pending B gained exactly one `cancelled`; the log read
  `decisions_marked_lost count=1`.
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
  unkeyed → three keys, keyed → six of that era; since PR #442 the
  keyed body carries a seventh `journals` key — live 2026-12-30).
  `GET /api/host` serves the same snapshot (503 while
  stopping) and `GET /api/host/dialog.png` renders the held dialog
  (404 `No dialog is open.`, 504 `The window did not render in time.
  Try again.`, handler `CliHttpServer.cs:1120-1144`, route `:269-272`;
  live 2026-12-29: no dialog → 404 `{"error":"No dialog is open."}`,
  no key → 401, and during the golden-nugget hold → 200 `image/png`,
  121,482 bytes, a capture of the instance's MAIN window while the
  event-held dialog was pending — the dialog itself had `hwnd: 0`
  and `source: "event"`, so it is not in the picture). Since PR #414
  one capture runs at a time: `DialogScreenshot.Current.CapturePngAsync`
  (`Host\DialogScreenshot.cs:49`) keeps a single in-flight task per
  bridge, waits at most 3000 ms for it and answers 504 on a null
  render; a second caller while the UI thread is busy shares the first
  capture instead of queueing another render. The 504 and the sharing
  are source-read at main b1e0496 only: producing them needs a UI
  thread stuck for seconds, which a disposable drive cannot do safely.
  The keyed health `decision` block is the summary of
  `DecisionHttp.SummaryAt` (`DecisionHttp.cs:191-213`): the seven keys
  of the `waiting` frame's `decision` plus `task_id`,
  `elapsed_seconds` and `remaining_seconds`, both clamped at 0 (live
  2026-12-29: `elapsed_seconds: 2, remaining_seconds: 297` two seconds
  into a 300 s park, `13/286` eleven seconds later, and `1/13` on a
  15 s dialog hold).

## How to get to it (user POV)

A destructive command, or a Revit dialog a command cannot answer alone,
stops the task and raises a decision; a person answers from the client
(`decide`, `task answer`) or HTTP, and the task resumes. A destructive
command run on its own offers two choices, Allow once and Decline; a
destructive sub-command inside a batch offers a third, Allow for this
task, whose grant covers the batch's later asks (PR #418). The window,
`GET /api/decisions`, the keyed health summary and the blocking client's
waiting document list the same options.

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
#   -> event: waiting {"event":"waiting","task_id":"<id>","status":"waiting_for_user",
#      "decision":{decision_id, kind:"dialog", question, options[9], created_at,
#                  expires_at, ttl_seconds:15}}      (7 keys; no task_id inside
#                                                  decision, no elapsed/remaining —
#                                                  those are keyed-health only)
#   Since PR #417 (live 2026-12-29 on the destructive park below): the
#   frame's decision rides the raw stream; the blocking client prints it
#   ONCE on stdout as one JSON doc {event, task_id, status, decision}
#   and then, on every heartbeat that carries a decision, rewrites one
#   stderr line `\rwaiting for a person: <remaining> s left of <ttl> s`
#   with NO newline of its own (each beat starts with CR and overwrites;
#   first beat at 15 s: `284 s left of 300 s`; a 15 s dialog hold
#   printed `12 s left of 15 s`). The line is ended by the next
#   heartbeat WITHOUT a decision (a bare newline) or by the terminal
#   frame, whose result JSON starts with `\n` — in the redirected file
#   that read as `waiting for a person: 284 s left of 300 s` + CRLF +
#   the declined result. Values come from the heartbeat's `decision`,
#   i.e. DecisionHttp.SummaryAt (`elapsed_seconds`/`remaining_seconds`).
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
#   options: allow_once, decline (TWO since PR #418; allow_for_task is offered
#   only inside a batch, see TWO OR THREE OPTIONS below)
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
revit-cli --pid <PID> decide <decision_id> allow_once    # same id again
# exit 1 (PR #412): {"decision":{…state:"decided", choice:"decline"…},
#   "error":"Decision '<id>' was already answered with 'decline'. The first
#   answer stands.","error_code":"decision_conflict","outcome":"conflict"}
#   stderr: next_action: read_back | revit-cli task -ti <task_id>
#   (live 2026-12-29; an EXPIRED id answers exit 1 the same way with
#   error_code decision_expired, outcome "expired", message "…expired before
#   the answer arrived.")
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

# THE WINDOW CLOSES FROM THE GATE (PR #410; live 2026-12-29). UIA over the
# instance's top-level windows, before / during / after the park:
#   before : 3 windows (main "Autodesk Revit 2019.2.6 - [model.rvt …]", a
#            WinForms "…Monitor" helper, an "Family" Afx window)
#   during : 4 windows — a new "Revit CLI Bridge Decision" Window appears
#            (`DecisionWindow.TitleText`, DecisionWindow.cs:23)
#   after  : `decide <id> decline` -> exit 0; 300 ms later 3 windows again,
#            keyed health ui_state idle, pending_decisions 0
#   No click was sent to the window: AuthorizeDestructive's ForceClose did it.
# Enumeration: [System.Windows.Automation.AutomationElement]::RootElement
#   .FindAll(Children, PropertyCondition(ProcessIdProperty, <PID>)) — run
#   it unsandboxed, pwsh 7, UIAutomationClient + UIAutomationTypes loaded.

# TWO OR THREE OPTIONS (PR #418; live 2026-12-29 on build 2019.3.1.0 of
# main 63f9767). Park a STANDALONE command and enumerate the window:
revit-cli --pid <PID> doc_open --path "$SCRATCH\model-second.rvt"    # two documents
revit-cli --pid <PID> doc_close --all --no-wait                      # parks at once
$did = ((curl.exe -s -H "Authorization: Bearer $key" "$base/api/decisions?state=pending") | ConvertFrom-Json).decisions[0].decision_id
#   .options -> allow_once (Allow once, destructive true), decline (Decline, false): TWO
# UIA, unsandboxed, pwsh 7, UIAutomationClient + UIAutomationTypes loaded:
$tops = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children',
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, <PID>)))
$w = $tops | Where-Object { $_.Current.Name -eq 'Revit CLI Bridge Decision' }
$w.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) |
    Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' } | ForEach-Object { $_.Current.Name }
#   Minimize, Maximize, Close, Allow once, Decline  (the first three are the caption bar,
#   so the raw count is 5; a standalone doc_sync --compact park read the same two)
#   The Edit descendant (TextBox) carries the question; a TextBlock reads "A destructive
#   command of task <root task id> needs your permission"; another reads "N s left".
#   helpers\capture-window.ps1 -Hwnd <NativeWindowHandle> -OutPng <png> works (540x221).
revit-cli --pid <PID> decide $did allow_for_task
# exit 1: error_code unknown_choice, outcome unknown_choice, the record still pending,
#   the window still up; `decide $did decline` then settles it (exit 0, task
#   not_started / declined_by_human, window gone 300 ms later)
# THE BATCH WINDOW HAS THREE BUTTONS: the blocking client in a background job, raw -j:
#   {"command":"batch","parameters":{"name":"two-gated","rollback_on_error":false,
#    "operations":[{"command":"doc_sync","parameters":{"compact":true}},
#                  {"command":"doc_sync","parameters":{"compact":true}}]}}
#   stdout: ONE waiting document whose decision.options has allow_once, allow_for_task,
#   decline and whose task_id is the ROOT batch task; UIA buttons: Allow once, Allow for
#   this task, Decline; `decide <id> allow_for_task` -> exit 0, grant task; the batch
#   then runs both handlers ("Document is not workshared" x2 on a scratch copy, status
#   success, failed 2, exit 0) and the log writes `destructive_gate ... verdict=allowed
#   decision_id=<id> choice=allow_for_task` then `destructive_gate ... verdict=allowed
#   decision_id=- choice=-` for the same root. Answered `decline` instead, the second
#   sub-command asks AGAIN (a second three-option record, same root task id) and the
#   client prints a second waiting document.
# THE WAITING DOCUMENT WHILE PARKED: a Start-Job's `1> $out` redirect shows the
#   stdout only after the job ends. For a command whose args need no quoting use
#   Start-Process -FilePath $cli -ArgumentList @('--pid',"$NEWPID",'doc_sync','--compact','true') `
#     -PassThru -RedirectStandardOutput out.txt -RedirectStandardError err.txt
#   ($PID is PowerShell's own process id; keep the Revit pid in $NEWPID) and
#   read out.txt 4 s later: the waiting document with options [allow_once, decline],
#   the same ids and labels as the window's buttons and the pending listing.

# EXPIRY (live 2026-12-29): hot-reload `decision_ttl_seconds` to 8 in the
# deployed .config\cli_bridge_setting.json (the log prints
# `config_reloaded generation=N`; `changed=-` as ever — the key is not in
# the diff). Park with the BLOCKING client (`doc_sync --compact true`, no
# --no-wait) in a background job; keyed health at t+3 s reads
# `ttl_seconds: 8, elapsed_seconds: 1, remaining_seconds: 6`; the park
# ends by itself at t+8 s with the client exit 4, stderr
# `error_code decision_expired … outcome not_started` and
# `next_action: fix_input | revit-cli failures`; the record reads
# `state: "expired"`; a later `decide <id> allow_once` is exit 1
# `decision_expired` with the read_back hint. With a TTL under 15 s no
# heartbeat fires, so no countdown line appears. Restore the file after
# (generation N+1); never print it — it carries the api_key.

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

# RESTART RULE (PR #452; live 2026-12-30 on a disposable Revit 2019): park decision A
#   (doc_sync --compact true --no-wait), `decide <A> decline` (exit 0,
#   task not_started / declined_by_human, journal `raised,decided`),
#   park decision B and leave it pending, then stop ONLY our Revit and
#   relaunch. The day journal
#   (`%LOCALAPPDATA%\revit-cli\decisions\<yyyy-MM-dd>.jsonl`) shows A
#   unchanged (raised, decided — NO cancelled appended) and B gaining
#   exactly one `cancelled` line; the startup log reads
#   `decisions_marked_lost count=1` next to
#   `operation_ledger_marked_lost count=1`, both before "CLI Bridge
#   enabled on port". The failure-journal count is unchanged across
#   the restart (50 -> 50 live); the journal files persist by design.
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
- Harness traps met on 2026-12-29 while capturing the frames: (1) a raw
  SSE capture must be a DIRECT `curl.exe -s -N -H "Authorization: Bearer
  <key>" … --data-binary "@<body file>" <base>/api/execute` call; a
  `Start-Process -ArgumentList` with the same header split it at the
  space and the bridge answered 401 (the stream file held the Unauthorized
  JSON, nothing else). Give the call `--max-time 7`; curl then exits 28
  while the bridge still holds the stream, which is the proof the park
  kept the connection open. (2) `--no-wait` prints ONLY the `task_id:`
  line, so it can never show the `waiting` frame; park with the
  blocking client in a `Start-Job` (stdout and stderr to files) or use
  the raw stream. (3) To settle a parked decision, take the id from
  `GET /api/decisions?state=pending`, never from the unfiltered listing:
  the listing is newest-first but a greedy `d_[0-9a-f]{32}` match over
  the whole transcript picks the OLDEST settled record and the cleanup
  `decide` then answers `decision_conflict` (exit 1) while the real
  decision stays pending. (4) `rst_advanced_sample_project.rvt` opens
  clean — no `TaskDialog_Unresolved_References`, no hold (live
  2026-12-29); the hold journey still needs the golden nugget
  Architektur sample (128 MB, ~30 s to open). (5) Windows PowerShell 5.1
  strips the inner quotes of `raw -j '{"command":"ping"}'` and wraps
  stderr as `NativeCommandError` records under `2>&1`; run the drive
  scripts under pwsh 7 and route stderr through a temp file.
- Harness traps met on 2026-12-29 while enumerating the window: (1) UIA
  counts the caption bar. The decision window's Button descendants are
  Minimize, Maximize and Close plus one per option (live: 5 for a
  standalone ask, 6 inside a batch), so read the names or drop the
  three caption names, never the count alone. (2) Inside a
  double-quoted string `$Target:` is a parser error in pwsh 7 ("':'
  was not followed by a valid variable name character"); write
  `${Target}:`. (3) A background job's redirected stdout is not
  observable while the job runs: `Start-Job { & $cli @a 1> $out 2> $err }`
  left `$out` empty 4 s into a park and complete only after the job
  ended. `Start-Process` with `-RedirectStandardOutput` writes the
  child's bytes straight to the file, so the waiting document is
  readable while the client is parked; it joins `-ArgumentList` with
  spaces without quoting, so it is safe only for args without spaces
  or quotes (the `raw -j` batch body still needs the job).
- A batch with `rollback_on_error: false` whose sub-commands all fail
  before their transaction opens (two declined `doc_sync` asks, or two
  "Document is not workshared" refusals) still answers `status:
  "success"` with `failed: N` and the client exits 0 (live 2026-12-29:
  "Batch 'two-gated-decline' completed: 0/2 succeeded."). Judge a batch
  by `data.failed` and the per-operation rows, not by the exit code.
