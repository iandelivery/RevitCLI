# SSE execution and task lifecycle

## Sub-features

- SSE frames on `POST /api/execute` with `Accept: text/event-stream`, in
  order: `accepted
  {task_id,status:"pending",command,queue_position}` (`queue_position`
  is written at `SseExecuteHandler.cs:146` from
  `TaskRegistry.PositionBehind`, `TaskRegistry.cs:139-148`; live
  2026-12-19: `"queue_position":0`) → `progress
  {task_id,progress,message}` (0 at start, message "Execution started",
  then handler-reported percent+message; the key is `message`, not
  `progress_message`) → `heartbeat` every 15 s on long runs — no longer
  `{}`: every beat carries `active_task`, `host{...}`,
  `pending_decisions` and `decision` (`HeartbeatPayload`,
  `SseExecuteHandler.cs:242-249`, mirroring `/api/health`
  `CliHttpServer.cs:1091-1098`; live 2026-12-19: the beats carried the
  full host payload) → ONE
  terminal frame `completed|failed {task_id,status,result}` and nothing
  after it (PR #332): the task's own broadcast writes the frame and the
  handler awaits that write before it returns
  (`SseExecuteHandler.cs:165-169,228`). There is no second "final" frame;
  the raw `CommandResponse` (`task_id,status,message,data,units` — the
  units echo, live 2026-12-10) rides inside `result`. A completed stream
  is accepted, progress, one `completed` (live 2026-12-18 against main
  `029b802`, and live 2026-12-20 against main b599d12: `queue_position`
  0, progress 0 "Execution started", the connection still open after
  `completed` — the raw probe returned only on `--max-time`). A timeout
  ends with ONE `failed` frame whose `status` is
  `"timeout"` and whose `result` is the error CommandResponse with
  message "Revit API execution timed out." (`TaskStateMachine.cs:156-161,177-178`).
  The stream stays OPEN after the terminal frame: the bridge skips
  `Response.Close` for SSE (`CliHttpServer.cs:194-201,338-344`), so a
  raw probe needs `--max-time` (a bare `curl -N` never returns).
  A parked task adds a `waiting` frame between progress and the
  terminal frame (`event: waiting
  {"event":"waiting","task_id":…,"status":"waiting_for_user",
  "decision":{…}}`, written by `TaskStateMachine.SetWaitingForUser`
  `:82` with `DecisionHttp.Summary(record)` `DecisionHttp.cs:191-205`
  — seven keys: `decision_id`, `kind`, `question`, `options`,
  `created_at`, `expires_at`, `ttl_seconds`; no `state`, no token).
  Live 2026-12-29 against main b1e0496, raw `curl -N` on an async
  `doc_sync --compact` with nothing else pending: `accepted` →
  `progress 0 "Execution started"` → `waiting` with the destructive
  decision, and the stream still open at `--max-time 7` (curl exit 28).
  The SAME `waiting` frame is printed by the client as ONE stdout JSON
  doc (PR #417; live 2026-12-29 on the blocking client:
  `{"decision":{…7 keys…},"event":"waiting","status":"waiting_for_user",
  "task_id":…}`), once per `decision_id`. While parked, every
  heartbeat that carries a decision rewrites ONE stderr line
  `waiting for a person: <remaining> s left of <ttl> s` (a leading CR
  and no newline, `sseclient.go:456-467`; first beat at
  15 s: `284 s left of 300 s`; the countdown values come from the
  heartbeat's `decision`, which is `DecisionHttp.SummaryAt` `:207-213`
  with `elapsed_seconds`/`remaining_seconds`); the next heartbeat
  without a decision, or the terminal frame's leading `\n`, ends the
  line. A second SSE
  execute while a decision is pending never gets headers: plain JSON
  409 `host_waiting_for_user` (live 2026-12-29).
- Sync JSON mode (no SSE Accept) — response body is the `CommandResponse`
  itself; a `Failed` task answers HTTP 500 with the error JSON; a sync
  **timeout** answers HTTP **200** with `{status:"error",message:"Revit
  API execution timed out."}`.
- Async mode (`async:true`) — immediate `{task_id,status:"pending",
  message:"Task submitted. Poll GET /api/task/{task_id} for status."}`
  receipt — only WITHOUT `Accept: text/event-stream`: `SseExecuteHandler`
  never reads `async`, so an SSE request carrying `async:true` streams
  normally (live 2026-12-06); poll `GET /api/task/{id}` until terminal;
  the task endpoint
  returns `{task_id,command,status,progress,outcome?,receipt?,request_id?,
  progress_message?,started_at?,completed_at?,result?,late_outcome?}`
  (`progress_message` only when a handler set one, e.g. `batch`; `result`
  ONLY when terminal; `outcome` only once the task ends or times out —
  `applied` on a completion, `rolled_back`/`not_started`/`unknown` on a
  failure, and `applied` on a FAILURE too when the write receipt
  committed a non-empty change (`CliCommandHandler.cs:46-48` →
  `OutcomeOf(...).RefinedByReceipt(...)`, `TaskStatus.cs:72-77`:
  committed and not empty → Applied; live 2026-12-19), `not_started` or
  `unknown` on a timeout, `unknown` on `lost` — the status a request id
  reads after a restart while its task was open
  (`TaskStateMachine.cs:199-211`; see the ledger section below);
  `receipt` only on a write whose transaction ended (the Write receipt
  bullet); `request_id` only while the task still holds it;
  `late_outcome` only when a timed-out
  task later recorded an outcome — see below and the Timeout semantics
  bullet; `CliHttpServer.cs:975-1028`), 404 after
  retention (completed 900 s = `task_retention_seconds`, failed/timeout
  3600 s fixed); `revit-cli task -ti <unknown>` exits 1 with the 404 body.
  Since PR #291 the endpoint takes `?wait=N` (`CliHttpServer.cs:936-968`;
  client `--wait`, 0 to 60,
  no default): it holds the response up to N s for a terminal state, or
  for the late outcome of a timed-out task, and then answers
  `still_waiting:true` with `waited_seconds` (`waited_seconds` also rides
  a wait that ended early); `GET /api/task?request_id=<id>` looks one
  task up by its request id, 404 `No task holds request_id '<id>'.`
  (client `task --request-id <id>`; `--wait` without `-ti` or
  `--request-id` is a client exit 1). Live 2026-12-14: `task -ti <id>
  --wait 10` on a just-submitted wall read `completed` in 382 ms;
  `task --request-id <timed-out> --wait 3` held 3.4 s and answered
  `status:"timeout"`, `still_waiting:true`, `waited_seconds:3`.
  `GET /api/task` with neither (client `task` bare; a `--json` flag is
  silently ignored by the BUILTIN `task` — on a schema command such as
  `get_views --json` it is a client exit 1 since PR #168) lists the
  newest 50 top-level as
  `{count,tasks[{task_id,command,status,outcome,progress,created_at}]}`
  (`outcome` is `null` until the task ends, `CliHttpServer.cs:1030-1047`; live
  2026-12-18: `applied`, `not_started` and `unknown` rows side by side).
  Cleanup
  runs at the end of the next command execution, so a 404 needs a later
  command to trigger it (`CleanupOldTasks`, `TaskRegistry.cs:296-313`;
  a `lost` task rides the COMPLETED cutoff — only failed and timed-out
  tasks get the 3600 s one, `TaskRegistry.cs:305-307`).
- `--request-id` dedup — a repeated `X-Request-Id` replays the retained
  task's status (terminal included) as plain JSON (200,
  `application/json`, no frames) without re-executing; the bridge logs
  `request_dedup request_id=<id> task_id=<tid>`. Reserving the id and
  creating the task is ONE step under the lock `SubmitLock`
  (`TaskRegistry.Submit`, `TaskRegistry.cs:39,48-56`), so two same-id
  requests that arrive together run once. Only ACCEPTED requests
  store the id: since PR #245 a queue-full answer on the JSON path
  (`POST /api/execute`, 429 `Command queue is full (N). Try again
  later.`) creates no task and stores no request id, so the 429 body's
  `task_id` answers 404 at `GET /api/task/{id}` (live 2026-12-12 at the
  default cap 100: hold + 100 pings → the 101st answers 429, its
  task_id 404s, `/api/status` shows no extra task), and a retry with the
  same `X-Request-Id` submits fresh instead of replaying a snapshot.
  Since PR #336 the cap check runs BEFORE `Submit`/dedup on BOTH paths
  (`CliHttpServer.cs:418-425` then `:430`; `SseExecuteHandler.cs:104-111`
  then `:116`), so a same-id resend while the queue is full answers 429,
  not a replay (live 2026-12-19: `max_command_queue_size` hot-reloaded
  to 1 while an 8 s `execute_raw` hold ran — `X-Request-Id: q-1` → 200
  pending, `q-1` again → 429 `Command queue is full (1). Try again
  later.`, `q-2` → 429).
  Before #245 the JSON path created the task before the cap check, so
  the 429's task_id answered 200 `pending` forever and the retry
  replayed it. An arrival line the ledger cannot write creates no task
  (`TaskRegistry.cs:66`, `LedgerWriteException`, the throw at
  `:70`): the SSE path
  answers HTTP 200 `application/json` `{task_id,status:"error",
  message:"The operation ledger could not record the task. Nothing was
  run. Try again."}` with zero frames (`SseExecuteHandler.cs:125-130`, no
  StatusCode set), the JSON path 503 (`CliHttpServer.cs:439-445`). A
  lookup the registry cannot serve — the task was cleaned up by
  retention or the bridge restarted — falls back to the operation
  ledger (`FindByRequestId`, `TaskRegistry.cs:112-124` →
  `OperationLedger.RebuildTask`, `OperationLedger.cs:126-140`; since
  PR #440, once the startup scan has run, an id the ledger never named
  answers 404 without reading a day file, `TaskRegistry.cs:120`): a kept
  id answers 200 with the recorded status, an id whose newest line is
  still open answers 200 `status:"lost"`, `outcome:"unknown"`, result
  message "Revit restarted while the command was open. Its outcome is
  unknown.", and a pending-timeout/not_started line or an unknown id
  answers 404; a resend carrying a lost id replays that lost snapshot
  instead of running (live 2026-12-19, exit 0). A replay of a LIVE
  task never waits (the dedup paths do
  not read `wait`); `task --request-id <id> --wait 30` is the way to
  wait for it. The client prints the replayed body (the same task_id as
  the first run) and exits by its status (live 2026-12-14 for `ping`;
  live 2026-12-20: the same `--request-id` sent twice → the same task_id
  `515987f5-…`, the first run streaming accepted/progress/completed and
  the resend printing the plain-JSON snapshot, exit 0 both). Since PR
  #332 a PENDING task that times out releases its request id at
  once (`TaskStateMachine.cs:188`): `GET /api/task?request_id=<id>`
  answers 404 right after the deadline and a resend with the same
  `X-Request-Id` runs as a NEW task, while a completed or failed task
  keeps its id and the resend reads its snapshot (live 2026-12-18: a
  `ping` with `timeout_seconds:1` queued behind a 9 s `execute_raw`
  looked up as 404 `No task holds request_id '…'.`, its resend streamed
  accepted, progress, completed under a new task_id, and a completed
  ping's resend answered the plain-JSON snapshot with
  `outcome:"applied"` and the same `request_id`).
- Write receipt (PR #336, live 2026-12-19) — a write's `receipt` reaches
  ONLY the task payload (`GET /api/task/{id}`, `?request_id=`, the dedup
  replay, the skip 200) and the terminal ledger line — never the SSE
  terminal frame nor the sync body. Shape
  `{commit_status,transaction_name,dry_run,document_title?,document_path?,
  created[],deleted[],modified[],created_count,deleted_count,
  modified_count}` (`WriteReceipt.cs`; since PR #438 the counts join
  and every id list is capped at 200 entries — `MaxIdsPerList`
  `WriteReceipt.cs:23`, the counts at `:54-67`; live 2026-12-30: a
  201-wall batch read `created_count:201` with a 200-entry `created`
  list), captured
  by `DryRunTransaction.cs:54-84` and `WriteReceiptCapture.cs:20-62`
  from DocumentChanged (`BridgeApp.cs:111-120`) and attached to the task
  at `CommandRouter.cs:190-192` only when a transaction ended. Live: a
  committed wall → `commit_status:"committed"`,
  `transaction_name:"CLI Create Wall"`, `created:[1093199,1093200]`,
  `created_count:2`, `modified:[86962]`, `modified_count:1` (live
  2026-12-30); a dry run → `commit_status:"rolled_back"`,
  `dry_run:true`, `transaction_name:"[DRY-RUN] CLI Create Wall"`, empty
  lists, outcome `applied`; a wall rolled back by
  `warning_policy=rollback` → task `status:"failed"`,
  `outcome:"rolled_back"`, receipt `commit_status:"rolled_back"`.
- Validation failures ride the same pipe (PRs #254-#257) — a handler
  refusal such as a paging range error (`limit` 0) is an ordinary failed
  task: SSE `failed`, sync JSON HTTP 500 with the `units` echo, async
  200 pending then `failed` at `GET /api/task/{id}` with the text in
  `result.message`. Since PR #378 every ROUTER pre-flight refusal
  (unknown_command, invalid_parameter, unsupported_dry_run,
  invalid_units, no_document, document_mismatch,
  document_unconfirmed, read_only) names its `error_code` and sets
  `outcome:"not_started"` on the body AND the task record
  (`CommandRouter.cs:304-310`; live 2026-12-22: an unknown command read
  `status:"failed"`, `outcome:"not_started"`,
  `error_code:"unknown_command"`), journals `refused`, and the client
  plans `fix_input` (exit 4) on `next --task` — only a
  timeout+`not_started` plans a resend (`journal.go:312-319`). A HANDLER
  failure that names no outcome still reads `outcome:"unknown"` on the
  task (`TaskStatus.cs:58-63`; live 2026-12-18). The
  client prints the result JSON to stderr and
  exits 4. Since PR #361 the split comes earlier for an UNCONVERTIBLE
  TYPED flag: `get_views --limit abc` is a CLIENT exit 1, unsent —
  `Error: --limit must be an integer` plus a `Usage: get_views ...` line
  (`dynamic.go:96-102`; live 2026-12-20) — so the bridge's twin is
  reachable only through raw: `{"limit":"abc"}` → exit 4 `Parameter
  'limit' must be an integer.` and create_wall `level_id "abc"` → exit
  4 `Parameter 'level_id' must be an integer.` — since PRs #377/#378
  router refusals whose results carry the CANONICAL `units` key
  (issue #362 closed; the 2026-12-20 build had no echo; live
  2026-12-22). `--no-wait` still exits 0 with the
  task_id receipt, so poll
  before trusting it (a bare `task -ti <id>` right after the receipt can
  still read `running`, live 2026-12-14; pass `--wait 10`). `/api/metrics`
  counts these under `total_commands` and `total_errors` since PR #290
  (live 2026-12-14) — and since PR #378 the stopwatch starts BEFORE
  pre-flight, so EVERY refusal is counted, unknown command and document
  mismatch included (live 2026-12-22: `no_such_cmd` appeared in
  `by_command` with errors=1); the snapshot carries
  `finalization_failures` (PR #377 review).
- Pre-queue refusals (PRs #269-#271) — an unknown top-level key
  (`dryRun`, `bogus`, anything unlisted) and a `dry_run` key directly
  under `parameters` are refused before dedup and before the SSE
  headers: plain `application/json` 400 with
  `Invalid JSON: Could not find member '<key>' ...` or
  `dry_run is a top-level request key. Move it out of parameters.`,
  zero `event:` lines, no task (the body's task_id 404s), and the
  client prints the body and exits 4 (live 2026-12-13). Top-level
  `DRY_RUN` binds case-insensitively and rides the normal frames
  (live 2026-12-13: ping answers its usual frames ending in the
  does-not-support failure, which only a bound flag reaches). The
  typed `execute_raw --dry-run` forwards the flag and the bridge now
  compiles the code without running it: a compile failure is an
  ordinary failed task whose message starts
  `C# compilation failed:`, no document answers
  `Active document not found.`, and success data is
  `{dry_run:true,language,code_length,message:"[DRY-RUN] Code
  compiled without errors. Nothing was executed."}` with no `result`
  key (live 2026-12-13; the same throwing code without the flag
  answers `C# execution error: executed`).
- Timeout semantics — a command exceeding its budget terminates as
  `failed` with `"Revit API execution timed out."` (client exit 3).
  `--timeout` travels as `timeout_seconds` and is enforced by the
  BRIDGE: the task-owned watcher ends it when the budget expires even
  while the handler is still running on the Revit thread
  (`TaskInfo.cs:238-248`); since PR #369 the SSE handler arms that
  deadline and never times a task out itself
  (`ArchTests\SseDeadlineOwnershipTests` forbid `SetTimeout` in the
  handler), and a terminal transition wins once
  (`TaskStateMachine.cs:38-51`), so the stream still carries ONE
  terminal frame. Live 2026-12-18: a 6 s raw sleep with
  `timeout_seconds:2` answered accepted, progress, one `failed` with
  `status:"timeout"`; the task then read `outcome:"unknown"` and, once
  Revit finished, `late_outcome:{status:"completed",outcome:"applied",
  result:{…}}`. A `timeout_seconds` of 0 or less never starts a task,
  and the two layers refuse it differently (live 2026-12-20): the typed
  client's `--timeout 0` is a CLIENT exit 1 before any request —
  `Invalid --timeout value: 0 (expected a positive number of seconds)`
  (`client\cmd\revit-cli\main.go:131-136`, `Atoi` then `< 1`, so a
  negative or non-numeric value refuses the same way) — so the typed
  flag never produces the bridge's 400 (the 2026-12-18 note "the client
  printing the body and exiting 4 for `--timeout 0`" does not hold for
  the typed flag; only a raw post reaches the 400). The bridge refusal
  is raw-only: sync and SSE answer 400
  `{task_id,status:"error",message:"Invalid request: 'timeout_seconds'
  must be greater than 0."}` as plain JSON before dedup and before the
  SSE headers, zero frames, and the body's `task_id` answers 404
  (`RevitCommandInput.cs:46-49`, `CliHttpServer.cs:385-391`,
  `SseExecuteHandler.cs:73-79`; live 2026-12-18, and live 2026-12-20: a
  raw `{"command":"ping","timeout_seconds":0}` → exit 4 with that
  body). The client's own
  polling limit is a backstop,
  not the enforcement point; on a failed command the client prints the
  whole result object (no `event:` lines) to stderr — `task_id:` line,
  then the result JSON — and exits by status. When the Revit thread
  LATER finishes a timed-out task, the terminal event is recorded as
  `late_outcome` on the retained TaskInfo and the task status STAYS
  `timeout` (first-terminal-wins): `GET /api/task/{id}` then answers
  `status:"timeout"` with `outcome:"unknown"` plus
  `late_outcome:{status:"completed",outcome:"applied",result:{…}}`
  (`TaskStateMachine.cs:108-123,227-233`; live 2026-12-18, and live
  2026-12-12: 12 s `execute_raw` sleep with top-level
  `timeout_seconds:2` — the timeout must be the TOP-LEVEL field, not a
  parameter; `request_id` is likewise a HEADER (`X-Request-Id`), not a
  body field — a body `request_id` is a 400 strict-input refusal, live
  2026-12-15; re-driven live 2026-12-29 on main b1e0496 with a 6 s
  raw sleep and `timeout_seconds: 2`: client exit 3 with
  `next_action: wait_for_task | revit-cli task <id> --wait 60`, the task
  `status:"timeout"` / `outcome:"unknown"`, then `late_outcome` with
  `output: "slept"` while the status stayed `timeout`). Which outcome a
  timed-out task carries is chosen UNDER THE LOCK since PR #416
  (`TaskInfo.TrySetTimeout` `:89`, called from `TaskStateMachine.SetTimeout`
  `:161` / `EndAsTimeout` `:179`): the first attempt picks `not_started`
  when the task never left the queue, and every later attempt picks
  `unknown`, so a task that STARTS between the deadline firing and the
  attempt still ends `timeout` / `unknown` (the two cannot interleave).
  Source-read only: the race is covered by the `BeforeTimeoutAttempt`
  test hook in the unit suite (1326 green on 2026-12-29), and a drive
  cannot hold a task between those two points. Reading it since PR #291/#292 (live 2026-12-15): while a
  timed-out task has no late outcome, `task -ti <id>` or `task
  --request-id <id>` answers `status:"timeout"` with the
  stderr hint `No outcome yet. Do not resend until the model is read
  back. Run again with --wait 30.` and exits **0** — the client exits
  purely by HTTP status and the snapshot is a 200 (`system.go:45,48,51-56,164-181`;
  the map's earlier "exits 3" was wrong; live 2026-12-15 exit 0);
  `--wait N` holds the request for the late outcome and answers
  `still_waiting:true` with exit 0; once the
  late outcome exists the status STAYS `timeout`, the client still exits
  0 (any 2xx), and prints `Revit finished
  after the timeout. The response is in late_outcome.result.` Live
  2026-12-19 (client): `revit-cli --timeout 2 raw -j
  '{"command":"execute_raw","parameters":{"code":"System.Threading.
  Thread.Sleep(6000); return 1;"}}'` exits 3 with
  `{"message":"Revit API execution timed out.","status":"error",
  "task_id":…}` and the stderr hint "Run 'revit-cli task -ti <id>'
  later to read the outcome Revit reports."; `task -ti <id>` then
  answers `status:"timeout"`, `outcome:"unknown"`, the request_id kept,
  exit 0 and "No outcome yet. Do not resend until the model is read
  back. Run again with --wait 30."; after the sleep the payload carries
  `late_outcome:{status:"completed",outcome:"applied",result:{…}}` and
  the client prints "Revit finished after the timeout. The response is
  in late_outcome.result." A queued
  command the deadline doomed while still PENDING never runs: it reads
  `outcome:"not_started"` at once and releases its request id
  (`TaskStateMachine.cs:156-161,182`), its stream carries accepted then ONE
  `failed` frame with `status:"timeout"` and no progress, and once the
  dequeue loop drops it the task holds
  `late_outcome:{status:"skipped",outcome:"not_started",message:"skipped,
  never started"}` (`CliCommandHandler.cs:17-24`,
  `TaskStateMachine.cs:212-217`; live 2026-12-18 for the queued ping
  above). A `waiting` event `{task_id,status:"waiting_for_user"}` exists
  for a task parked on a person (`TaskStateMachine.cs:79-84`); since u5
  it IS set — by the dialog hold (`DialogGate.HoldOpened`,
  `CliBridgeStateManager.cs:228`) and the decision gate
  (`DecisionGate.Authorize` via `DecisionHost.cs:96`) — and resumed by
  `HoldClosed` (`CliBridgeStateManager.cs:236-240`), `ResumeWaiting`
  (`TaskRegistry.cs:177-181`; `DecisionHost.cs:97`) and `OnDialogGone`
  (`:351-355`); a resumed task emits a progress frame
  "Execution resumed" (`TaskStateMachine.cs:63-66`). The deadline never
  ends a waiting task
  (`TaskStateMachine.cs:43,47-48`).
  Related log field: `command_executed` lines carry
  `warnings=N warning_texts=…` (the failure preprocessor's captured
  warnings, deduplicated — see annotation-commands.md) and, since PR
  #293/#299, `resolved_errors=N resolved_error_texts=…` and
  `rollback_failures=N rollback_texts=…`.
- `--no-wait` and the deadline — a `--no-wait` request never enters
  `SseExecuteHandler`: the client omits the SSE Accept header when
  NoWait (`sseclient.go:200-202,228-230`) and sets `async:true`, so
  the bridge routes it to the JSON handler's async branch
  (`CliHttpServer.cs:416,472-481`), which arms the SAME task deadline
  (`CliHttpServer.cs:447-449`) before returning the receipt; the
  task-owned watcher (`TaskInfo.cs:238-248`) owns the budget. The
  2026-12-18 live proof (a 12 s `--no-wait` sleep with `--timeout 2`
  ended `status:"timeout"`, `late_outcome` preserved, stderr "Revit
  finished after the timeout.") stands for a task that starts running
  promptly. RESOLVED BY SOURCE (2026-12-28; the 2026-12-21 observation
  was an async `execute_raw` sleep-6 with `timeout_seconds:2` that sat
  in `waiting_for_user` behind a destructive decision for ~75 s and read
  `completed/applied` after the allow): the state machine admits
  `Timeout` only from Pending/Running (`TaskStateMachine.cs:47-48`), so
  a deadline firing during `waiting_for_user` is refused, and the
  watcher (`TaskInfo.cs:238-248`) never re-arms after firing once — the
  resumed task runs to completion. Still treat an
  async task's `timeout_seconds` as advisory until the task is
  observed to start; re-poll rather than assuming a timeout.
  (Note: the raw decision this observation parked behind no longer
  exists — execute_raw left the destructive gate in PR #394.)
  On the SSE path a client DISCONNECT does NOT end the task (PR #369,
  replacing the map's earlier "disconnect marks the task timeout"):
  a failed frame write or heartbeat write failure sets
  `clientDisconnected`, cancels the handler's token and ends only the
  REQUEST (`SseExecuteHandler.cs:171-182,213-224`); the handler never
  calls `SetTimeout` (`ArchTests\SseDeadlineOwnershipTests.cs:29-31`
  forbid it) and the task's own watcher alone owns the budget.
  Live 2026-12-21: `curl --max-time 2` on a held `execute_raw`
  sleep-4 (deadline 30 s) died mid-decision-wait; after the decision
  was allowed the task read `status:"completed"`,
  `outcome:"applied"` — no timeout, no loss.
- `batch` rollback envelope (PR #413, live 2026-12-29) — a batch runs
  its operations inside one transaction group
  (`Handlers\Batch\BatchHandler.cs`); with `rollback_on_error` (default
  true) the first sub-operation that answers `status:"error"` makes the
  handler roll the group back and return `BatchEnvelope.RolledBack`
  (`HandlerSupport\BatchEnvelope.cs`). The envelope is the task's error
  `CommandResponse`: `message` `Operation <i> ('<cmd>') was refused:
  <sub message>. Transaction group '<name>' rolled back. All <i>
  previously committed operations have been undone.` when the failing
  sub-operation was a router REFUSAL (`outcome not_started` plus an
  `error_code`), otherwise `Operation <i> ('<cmd>') failed.` with the
  same tail; `error_details` is the JSON report `{name, rollback:true,
  failed_at_index, failed_command, failed_message, rolled_back_count,
  results[]}` with every sub-result. Since PR #413 the refusal form
  carries the sub-operation's `outcome` and `error_code` on the
  envelope itself, so the caller sees `not_started` / the code without
  reading the task back; any other failure keeps the envelope without
  them. Live 2026-12-29 through `raw -j` on main b1e0496: two
  `create_wall` operations then `get_views` with `limit:"abc"` → client
  exit 4, envelope `error_code:"invalid_parameter"`,
  `outcome:"not_started"`, message `Operation 2 ('get_views') was
  refused: Parameter 'limit' must be an integer. Transaction group
  'verify-rollback' rolled back. All 2 previously committed operations
  have been undone.`, `failed_at_index: 2`, `rolled_back_count: 2`,
  `results` showing both walls `success` (ids 1093199, 1093201) and the
  refusal; the wall count read 56 before and 56 after (`get_elements
  --category OST_Walls`, the rollback proof), and the journal holds
  BOTH a `refused` record for the sub-operation (`task_id
  <batch id>_2`) and one for the batch. The sub-operation refusal
  is a normal pre-flight `ParamValidator` refusal, so a batch that
  mixes a typed flag mistake into `operations` ends the whole group,
  not just that step.

## How to get to it (user POV)

Every command the client runs goes through this pipe; `--no-wait` +
polling is how long batch jobs are submitted; `--request-id` is the safe
retry key.

## Driving it with the revit-cli client

```powershell
# frame sequence, visible in the raw stream (no client). JSON from a file,
# bounded with --max-time (the bridge leaves the stream open after the terminal frame; a bare curl -N never returns):
'{"command":"ping"}' | Set-Content "$env:TEMP\ping.json" -NoNewline
curl.exe -s -N --max-time 4 -D "$EV\sse-headers.txt" -X POST "$B/api/execute" `
  -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\ping.json" | Set-Content "$EV\raw-sse.txt"
# raw-sse.txt (live 2026-12-19): event: accepted data:{"task_id","status":"pending","command":"ping","queue_position":0} → event: progress
#   data:{"task_id","progress":0,"message":"Execution started"} → event: completed data:{"task_id","status":"completed","result":{…}}
#   ONE completed frame; result holds the raw CommandResponse incl. units
# sse-headers.txt: 200, Content-Type: text/event-stream, Cache-Control: no-cache

# heartbeat + timeout (raw, needs an open document for execute_raw). JSON from a file:
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(16000); return 1;"}}' | Set-Content "$env:TEMP\slow.json" -NoNewline
curl.exe -s -N --max-time 20 -X POST "$B/api/execute" -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\slow.json" | Set-Content "$EV\heartbeat.txt"
# events: accepted, progress, heartbeat (the full host payload since u5: active_task,
#   host{ui_state,active_task,queue_depth,dialog,pending_decisions,decision}), completed — exactly ONE heartbeat at 15 s and ONE completed frame
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(6000); return 1;"},"timeout_seconds":2}' | Set-Content "$env:TEMP\to.json" -NoNewline
curl.exe -s -N --max-time 10 -X POST "$B/api/execute" -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\to.json" | Set-Content "$EV\timeout.txt"
# events: accepted, progress, failed {"task_id":…,"status":"timeout","result":{"task_id":…,"status":"error","message":"Revit API execution timed out."}} — ONE failed frame

# timeout_seconds 0, two layers (live 2026-12-20):
Run "timeout0" ($U + @("--timeout","0","create_wall"))       # CLIENT exit 1, nothing sent: "Invalid --timeout value: 0 (expected a positive number of seconds)" (client\cmd\revit-cli\main.go:131-136)
Run "timeout0-raw" ($U + @("raw","-j",'{"command":"ping","timeout_seconds":0}'))   # exit 4; body {"task_id":…,"status":"error","message":"Invalid request: 'timeout_seconds' must be greater than 0."} — the bridge 400 is raw-only
Run "timeout0-404" ($U + @("task","-ti","<BODY_TASK_ID>"))  # 404 "Task '<id>' not found." — the 400 created no task
# a queued timeout (live 2026-12-18): hold the Revit thread with a 9 s execute_raw, then raw-post
#   {"command":"ping","timeout_seconds":1} with X-Request-Id: verify-queued → accepted, ONE failed {"status":"timeout"}, no progress
#   GET /api/task?request_id=verify-queued → 404 right after the deadline; the task itself reads outcome "not_started"
#   once the hold ends: late_outcome {"status":"skipped","outcome":"not_started",...}; a resend runs as a NEW task_id

# dialog hold + answer (live 2026-12-19, paired proof; re-driven 2026-12-29): a golden-nugget doc_open pops
#   TaskDialog_Unresolved_References mid-command; the stream parks at
#   event: waiting {"event":"waiting","task_id":…,"status":"waiting_for_user",
#                   "decision":{…7 keys, kind "dialog", ttl_seconds 15…}}
#   after accepted/progress/heartbeats (the frame carries the decision since PR #417)
'{"button":"Ignore"}' | Set-Content "$env:TEMP\ans.json" -NoNewline
curl.exe -s --max-time 6 -X POST -H "Authorization: Bearer $key" -H "Content-Type: application/json" --data-binary "@$env:TEMP\ans.json" "$B/api/task/<TASK_ID>/answer"
# 200 task payload plus {"answered":true,"button":"Ignore","code":5}; the stream then
#   carries progress "Execution resumed" and ONE completed (outcome applied)
# the SAME doc_open WITH top-level dialog_answers {"TaskDialog_Unresolved_References":"Ignore"}
#   completes with NO waiting frame at all
# a write submitted while a decision is pending answers the pre-queue 409 (client exit 4)
# during the hold (live 2026-12-29): keyed /api/health decision.elapsed_seconds 1 /
#   remaining_seconds 13 of ttl 15; GET /api/host/dialog.png → 200 image/png 121,482 bytes
#   (the MAIN window's capture; the event-held dialog had hwnd 0); the blocking client
#   printed the waiting doc on stdout and `waiting for a person: 12 s left of 15 s` on stderr

# raw SSE capture of a destructive park (live 2026-12-29): a DIRECT
#   curl.exe -s -N -H "Authorization: Bearer $key" -H "Accept: text/event-stream" \
#     -H "Content-Type: application/json" --max-time 7 --data-binary "@<async doc_sync body>" "$B/api/execute"
#   prints accepted, progress 0 "Execution started", event: waiting with the
#   destructive decision (7 keys), then exits 28 with the stream still open; the
#   same POST while another decision is pending prints the plain-JSON 409
#   host_waiting_for_user and no frames. Never Start-Process curl with the
#   Bearer header: the ArgumentList split at the space answered 401.

# batch rollback envelope (live 2026-12-29): raw -j a batch whose third
#   operation is a refused get_views (limit "abc") after two create_wall
#   → exit 4; envelope outcome "not_started", error_code "invalid_parameter",
#   message "Operation 2 ('get_views') was refused: Parameter 'limit' must be
#   an integer. Transaction group 'verify-rollback' rolled back. All 2
#   previously committed operations have been undone."; error_details with
#   failed_at_index 2, rolled_back_count 2, results[3]; walls 56 → 56.

# skip (live 2026-12-19): hold the Revit thread with a long execute_raw, then submit a ping (X-Request-Id: skip-1)
curl.exe -s -X POST "$B/api/task/<PING_TASK_ID>/skip" -H "Authorization: Bearer $key" | Set-Content "$EV\skip.txt"
# skip.txt: 200 {task_id,command,status:"timeout",progress:0,outcome:"not_started",completed_at,result:{…,"message":"Skipped by the client before it started."}} — no request_id
#   task -ti <PING_TASK_ID> → "No outcome yet. Do not resend until the model is read back. Run again with --wait 30." exit 0;
#   after the hold: late_outcome {"status":"skipped","outcome":"not_started",...}; a second skip → 409; GET .../skip → 404 "Task '<id>/skip' not found."
#   resend with --request-id skip-1 ping → NEW task_id; GET /api/task?request_id=skip-1 answers the new completed task
# operations ledger: <data root>\operations\<yyyy-MM-dd>.jsonl gains pending then timeout/not_started lines for skip-1 (both request_id:"skip-1")

# no-wait + poll:
Run "nowait" ($U + @("--no-wait","create_wall","--start-x","0","--start-y","0",
                     "--end-x","3000","--end-y","0","--level-id","<LEVEL_ID>"))
# exit 0; "task_id: <GUID>" on STDOUT (the --no-wait receipt); the SSE
# accepted task_id on a normal run goes to stderr (live 2026-12-20: a --no-wait
#   ping printed the receipt, exit 0, and task -ti read completed/applied, exit 0)
Run "poll"  ($U + @("task","-ti","<GUID>"))          # single GET: status completed + result
# body keys (live 2026-12-20, a ping): command, completed_at, outcome, progress, request_id, result, started_at, status, task_id
#   a committed create_wall also carries receipt (BuildTaskStatusPayload CliHttpServer.cs:982-983, attached to
#   the task at CommandRouter.cs:190-192; live 2026-12-30 with created_count/deleted_count/modified_count)
Run "undo"  ($U + @("undo"))                          # clean up the wall

# dedup: same X-Request-Id twice (raw, so the Content-Type switch is visible)
1..2 | ForEach-Object {
  curl.exe -s -i --max-time 4 -X POST "$B/api/execute" -H "Content-Type: application/json" `
    -H "Accept: text/event-stream" -H "X-Request-Id: verify-dedup" `
    -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\ping.json" | Set-Content "$EV\dedup-$_.txt" }
# dedup-1: text/event-stream + frames; dedup-2: application/json, 0 frames, snapshot with result
# bridge-log.txt: exactly ONE "request_dedup request_id=verify-dedup" line

# task list + 404:
Run "tasks" ($U + @("task"))                          # {tasks[<=50 newest first],count}
Run "task-404" ($U + @("task","-ti","00000000-0000-0000-0000-000000000000"))   # 404 body, client exit 1
# body: {error:"Task '<id>' not found.", hint:"Finished tasks are kept for 900 seconds; failed and timed-out tasks for 3600 seconds."}

# a typo'd flag never reaches the pipe (PR #168): CLIENT exit 1, no task, no log line
Run "typo" ($U + @("create_wall","--bogus","1"))   # "Error: unknown parameter '--bogus' for 'create_wall'" + "Known parameters: start_x, ..."
```

## Task skip and the operation ledger (PR #336, live 2026-12-19)

- `POST /api/task/{id}/skip` (route `CliHttpServer.cs:213-218`, handler
  `:520-547`; since PR #365 the pending check and transition are one
  step under the task lock — `TaskStateMachine.cs:47` admits
  Timeout/NotStarted only from Pending, `TaskInfo.cs:68-79`) on a PENDING
  task queued behind a running one answers 200
  `{task_id,command,status:"timeout",progress:0,outcome:"not_started",
  completed_at,result:{task_id,status:"error",message:"Skipped by the
  client before it started."}}` with NO `request_id` (released,
  `TaskStateMachine.cs:188`; live 2026-12-21: the 200 captured while the
  hold ran); `revit-cli task -ti <id>` right after
  prints "No outcome yet. Do not resend until the model is read back.
  Run again with --wait 30." and exits 0; once the main thread dequeues
  it the payload gains `late_outcome:{status:"skipped",
  outcome:"not_started",message:"skipped, never started"}` and the
  client prints "Never started. The request can be sent again." A
  second skip answers 409 `{error:"Task '<id>' cannot be skipped: its
  status is 'timeout'. Only a pending task can be skipped.",
  task:{…}}`; since PR #365 a RUNNING task is likewise refused 409
  `its status is 'running'. Only a pending task can be skipped.`
  (live 2026-12-21, the map's earlier "a skip can end a started task"
  is dead); an unknown id answers 404 `{error:"Task '<id>' not
  found.", hint:"Finished tasks are kept for 900 seconds; failed and
  timed-out tasks for 3600 seconds."}`; `GET /api/task/zzz/skip`
  falls through to the status route and answers 404 `Task 'zzz/skip'
  not found.`; a resend with the same `--request-id skip-1 ping` runs
  as a NEW task and `GET /api/task?request_id=skip-1` answers the new
  completed task. The SSE handler uses the same `TaskRegistry.Skip`
  when its `accepted` frame write throws (`SseExecuteHandler.cs:149-155`,
  tag `sse_client_gone_before_enqueue`),
  so the not-yet-enqueued task never runs.
- The ledger — append-only JSONL day files
  `<data root>\operations\<yyyy-MM-dd>.jsonl` (`OperationLedger.cs:28-29`,
  `:172-173`; data root = `REVIT_CLI_DATA_DIR` else
  `%LOCALAPPDATA%\revit-cli`, `CliDataDirectory.cs:23-35` — an env var,
  no config key; day files older than 30 days are purged), one line per
  transition (`OperationLine.cs:15-46`: version, timestamp, seq,
  task_id, request_id, command, status, outcome, dry_run,
  document_title, receipt — nulls omitted). A transition line is
  written inside `TaskInfo.TrySetStatus` under the task lock BEFORE
  the frame (`TaskInfo.cs:73`), the arrival line before the task exists
  (`TaskRegistry.cs:66`; a failure there throws `LedgerWriteException`,
  the throw at `:70`, so nothing runs unrecorded); a transition line that cannot
  be written is logged and the task still reports
  (`OperationLedger.cs:89-101`). Live lines: the skipped task =
  `pending` then `timeout`/`not_started` (seq 1144-1145, both
  `request_id:"skip-1"`); a 2 s timeout on a 6 s sleep = `pending`,
  `running` (adds `document_title`), `timeout`/`unknown`, then the
  late `completed`/`applied` line (seq 1162-1165); a write's terminal
  line carries the `receipt`.
- Startup — every bridge enable appends a `lost`/`unknown` line per
  open operation and logs `[WARN] operation_ledger_marked_lost count=N`
  BEFORE "CLI Bridge enabled on port" (`TaskRegistry.MarkLostOnStartup`
  `TaskRegistry.cs:245`, called from `CliBridgeStateManager.cs:374`,
  then `PurgeOldDays`); a failure there logs
  WARN `operation_ledger_startup_failed` and the listener still
  starts. Live: count=1 for one planted open line.

## Gotchas

- A stream carries exactly ONE terminal frame — the task's own broadcast
  `{task_id,status,result}`, with the raw CommandResponse (units echo
  included) inside `result` and `status` `completed`, `failed` or
  `timeout`; there is no second "final" frame (PR #332; live
  2026-12-18). Assert on the frame count, not on a "last frame".
- Sync, async, AND the SSE path return 429 when the queue is at
  `max_command_queue_size` (PR #218 added the SSE check after dedup;
  since PR #336 BOTH paths check before `TaskRegistry.Submit`/dedup,
  still before the headers, so a refused request leaves no task, no
  request id, and a same-id retry answers 429 rather than a replay —
  live 2026-12-19, see the dedup bullet). Live
  2026-12-12: a 30 s `execute_raw` sleep DOES hold the Revit main thread
  (pings queue behind it); 130 concurrent async pings during the hold
  answered 98×200 + 30×429, and the SSE probe ping answered exit 4
  `Command queue is full (100). Try again later.`
- Heartbeats are 15 s apart — a 16 s `execute_raw` sleep yields exactly
  one; a 6 s one yields none. Do not fake them with a short command.
- Dedup replay arrives as plain JSON on the SSE path; the client's
  Content-Type dispatch handles it (prints snapshot, exits by embedded
  status). A replay whose task is still RUNNING prints the `running`
  snapshot and exits 0 WITHOUT polling for the outcome (live 2026-12-10;
  `sseclient.go:214-215`) — after such a print, `task --request-id <id>
  --wait 30` waits for the outcome. The `has_more: true. Run again with
  --offset <count> for the next page.` notice (PR #252) is printed on
  the SSE `completed` frame, the legacy JSON path, the polling fallback
  and by `task` itself when the stored result is a cut page
  (`sseclient.go:323,193,413`, `system.go:211`).
- Retention means "poll much later" journeys fail with 404 — that is the
  contract, record it as such.
- The live log is the daily file `cli_bridge_<yyyy-MM-dd>.log` under
  `%LOCALAPPDATA%\RevitCliBridge\Logs` (`CliLogger.cs:165` at main 2dcd7ae).
  `bridge-log.txt` in this skill is only the evidence copy (live
  2026-12-13: the `request_dedup request_id=maint1-dedup` line sat in
  `cli_bridge_2026-12-13.log`).
