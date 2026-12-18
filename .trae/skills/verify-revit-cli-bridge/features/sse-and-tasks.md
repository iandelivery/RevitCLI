# SSE execution and task lifecycle

## Sub-features

- SSE frames on `POST /api/execute` with `Accept: text/event-stream`, in
  order: `accepted {task_id,status:"pending",command}` → `progress
  {task_id,progress,message}` (0 at start, message "Execution started",
  then handler-reported percent+message; the key is `message`, not
  `progress_message`) → `heartbeat {}` every 15 s on long runs → ONE
  terminal frame `completed|failed {task_id,status,result}` and nothing
  after it (PR #332): the task's own broadcast writes the frame and the
  handler awaits that write before it returns
  (`SseExecuteHandler.cs:124-128,190`). There is no second "final" frame;
  the raw `CommandResponse` (`task_id,status,message,data,units` — the
  units echo, live 2026-12-10) rides inside `result`. A completed stream
  is accepted, progress, one `completed` (live 2026-12-18 against main
  `029b802`). A timeout ends with ONE `failed` frame whose `status` is
  `"timeout"` and whose `result` is the error CommandResponse with
  message "Revit API execution timed out." (`TaskStateMachine.cs:155-166`).
  The stream stays OPEN after the terminal frame: the bridge skips
  `Response.Close` for SSE (`CliHttpServer.cs:187-192,290-296`), so a
  raw probe needs `--max-time`.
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
  returns `{task_id,command,status,progress,outcome?,request_id?,
  progress_message?,started_at?,completed_at?,result?,late_outcome?}`
  (`progress_message` only when a handler set one, e.g. `batch`; `result`
  ONLY when terminal; `outcome` only once the task ends or times out —
  `applied` on a completion, `rolled_back`/`not_started`/`unknown` on a
  failure, `not_started` or `unknown` on a timeout; `request_id` only
  while the task still holds it; `late_outcome` only when a timed-out
  task later recorded an outcome — see below and the Timeout semantics
  bullet; `CliHttpServer.cs:507-557`), 404 after
  retention (completed 900 s = `task_retention_seconds`, failed/timeout
  3600 s fixed); `revit-cli task -ti <unknown>` exits 1 with the 404 body.
  Since PR #291 the endpoint takes `?wait=N` (client `--wait`, 0 to 60,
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
  (`outcome` is `null` until the task ends, `CliHttpServer.cs:569`; live
  2026-12-18: `applied`, `not_started` and `unknown` rows side by side).
  Cleanup
  runs at the end of the next command execution, so a 404 needs a later
  command to trigger it.
- `--request-id` dedup — a repeated `X-Request-Id` replays the retained
  task's status (terminal included) as plain JSON (200,
  `application/json`, no frames) without re-executing; the bridge logs
  `request_dedup request_id=<id> task_id=<tid>`. Only ACCEPTED requests
  store the id: since PR #245 a queue-full answer on the JSON path
  (`POST /api/execute`, 429 `Command queue is full (N). Try again
  later.`) creates no task and stores no request id, so the 429 body's
  `task_id` answers 404 at `GET /api/task/{id}` (live 2026-12-12 at the
  default cap 100: hold + 100 pings → the 101st answers 429, its
  task_id 404s, `/api/status` shows no extra task), and a retry with the
  same `X-Request-Id` submits fresh instead of replaying a snapshot.
  Before #245 the JSON path created the task before the cap check, so
  the 429's task_id answered 200 `pending` forever and the retry
  replayed it. A replay of a LIVE task never waits (the dedup paths do
  not read `wait`); `task --request-id <id> --wait 30` is the way to
  wait for it. The client prints the replayed body (the same task_id as
  the first run) and exits by its status (live 2026-12-14 for `ping`).
  Since PR #332 a PENDING task that times out releases its request id at
  once (`TaskStateMachine.cs:164`): `GET /api/task?request_id=<id>`
  answers 404 right after the deadline and a resend with the same
  `X-Request-Id` runs as a NEW task, while a completed or failed task
  keeps its id and the resend reads its snapshot (live 2026-12-18: a
  `ping` with `timeout_seconds:1` queued behind a 9 s `execute_raw`
  looked up as 404 `No task holds request_id '…'.`, its resend streamed
  accepted, progress, completed under a new task_id, and a completed
  ping's resend answered the plain-JSON snapshot with
  `outcome:"applied"` and the same `request_id`).
- Validation failures ride the same pipe (PRs #254-#257) — a handler
  refusal such as a paging range error (`limit` 0) is an ordinary failed
  task: SSE `failed`, sync JSON HTTP 500 with the `units` echo, async
  200 pending then `failed` at `GET /api/task/{id}` with the text in
  `result.message`. The task reads `outcome:"unknown"` for a handler
  refusal that names none (`TaskStatus.cs:58-63`; live 2026-12-18). The
  client prints the result JSON to stderr and
  exits 4. `--no-wait` still exits 0 with the task_id receipt, so poll
  before trusting it (a bare `task -ti <id>` right after the receipt can
  still read `running`, live 2026-12-14; pass `--wait 10`). `/api/metrics`
  counts these under `total_commands` and `total_errors` since PR #290
  (live 2026-12-14) — handler-executed refusals only: a refusal that
  returns before the stopwatch is NOT counted (unknown command
  `CommandRouter.cs:144`, document mismatch `:152-154`, missing
  `expected_document` `:163-165`), while the read-only block IS counted
  (`:179-185` reaches `:213`).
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
  (`TaskInfo.cs:183-193`); on the SSE path the handler's own
  `Task.Delay` is a second enforcer that calls the same `SetTimeout`
  (`SseExecuteHandler.cs:178-186`), and a terminal transition wins once
  (`TaskStateMachine.cs:38-51`), so the stream still carries ONE
  `failed` frame. Live 2026-12-18: a 6 s raw sleep with
  `timeout_seconds:2` answered accepted, progress, one `failed` with
  `status:"timeout"`; the task then read `outcome:"unknown"` and, once
  Revit finished, `late_outcome:{status:"completed",outcome:"applied",
  result:{…}}`. A `timeout_seconds` of 0 or less never starts a task:
  sync, SSE and the typed client all answer 400
  `{task_id,status:"error",message:"Invalid request: 'timeout_seconds'
  must be greater than 0."}` as plain JSON before dedup and before the
  SSE headers, zero frames, and the body's `task_id` answers 404
  (`RevitCommandInput.cs:46-49`, `CliHttpServer.cs:337-343`,
  `SseExecuteHandler.cs:69-75`; live 2026-12-18, the client printing the
  body and exiting 4 for `--timeout 0`). The client's own
  polling limit is a backstop,
  not the enforcement point; on a failed command the client prints the
  whole result object (no `event:` lines) to stderr — `task_id:` line,
  then the result JSON — and exits by status. When the Revit thread
  LATER finishes a timed-out task, the terminal event is recorded as
  `late_outcome` on the retained TaskInfo and the task status STAYS
  `timeout` (first-terminal-wins): `GET /api/task/{id}` then answers
  `status:"timeout"` with `outcome:"unknown"` plus
  `late_outcome:{status:"completed",outcome:"applied",result:{…}}`
  (`TaskStateMachine.cs:108-122,216-222`; live 2026-12-18, and live
  2026-12-12: 12 s `execute_raw` sleep with top-level
  `timeout_seconds:2` — the timeout must be the TOP-LEVEL field, not a
  parameter; `request_id` is likewise a HEADER (`X-Request-Id`), not a
  body field — a body `request_id` is a 400 strict-input refusal, live
  2026-12-15). Reading it since PR #291/#292 (live 2026-12-15): while a
  timed-out task has no late outcome, `task -ti <id>` or `task
  --request-id <id>` answers `status:"timeout"` with the
  stderr hint `No outcome yet. Do not resend until the model is read
  back. Run again with --wait 30.` and exits **0** — the client exits
  purely by HTTP status and the snapshot is a 200 (`system.go:44,50-55,167-174`;
  the map's earlier "exits 3" was wrong; live 2026-12-15 exit 0);
  `--wait N` holds the request for the late outcome and answers
  `still_waiting:true` with exit 0; once the
  late outcome exists the status STAYS `timeout`, the client still exits
  0 (any 2xx), and prints `Revit finished
  after the timeout. The response is in late_outcome.result.` A queued
  command the deadline doomed while still PENDING never runs: it reads
  `outcome:"not_started"` at once and releases its request id
  (`TaskStateMachine.cs:158-164`), its stream carries accepted then ONE
  `failed` frame with `status:"timeout"` and no progress, and once the
  dequeue loop drops it the task holds
  `late_outcome:{status:"skipped",outcome:"not_started",message:"skipped,
  never started"}` (`CliCommandHandler.cs:17-24`,
  `TaskStateMachine.cs:193-198`; live 2026-12-18 for the queued ping
  above). A `waiting` event `{task_id,status:"waiting_for_user"}` exists
  for a task parked on a person (`TaskStateMachine.cs:79-84`) and
  nothing sets it yet; the deadline never ends a waiting task
  (`TaskStateMachine.cs:43,47-48`).
  Related log field: `command_executed` lines carry
  `warnings=N warning_texts=…` (the failure preprocessor's captured
  warnings, deduplicated — see annotation-commands.md) and, since PR
  #293/#299, `resolved_errors=N resolved_error_texts=…` and
  `rollback_failures=N rollback_texts=…`.
- `--no-wait` IS timed out (the map's earlier "never times out" gap
  claim is replaced) — a `--no-wait` request never enters
  `SseExecuteHandler`: the client omits the SSE Accept header when
  NoWait (`sseclient.go:111-112,139-140`) and sets `async:true`, so
  the bridge routes it to the JSON handler's async branch
  (`CliHttpServer.cs:390-399`), which arms the SAME task deadline
  (`CliHttpServer.cs:369`) before returning the receipt; the
  task-owned watcher (`TaskInfo.cs:183-193`) ends the task at the
  budget even with no waiter attached. On the SSE path a client
  DISCONNECT surfaces as a throwing frame write, which cancels the
  handler's linked token and with it its timeout delay; the handler
  treats that canceled delay as budget expiry: the
  still-running task is marked `timeout` ("Revit API execution timed
  out."; `SseExecuteHandler.cs:130-141,178-186`).
  Live 2026-12-17: a `--no-wait`
  12 s `execute_raw` sleep sent with `--timeout 2` ended
  `status:"timeout"` with `result.message` "Revit API execution timed
  out.", and once Revit finished the real outcome was preserved under
  `late_outcome.result` — the client printed the stderr hint "Revit
  finished after the timeout. The response is in late_outcome.result."
  Poll a `--no-wait` task with `--wait` and never assume it is still
  running past the budget.

## How to get to it (user POV)

Every command the client runs goes through this pipe; `--no-wait` +
polling is how long batch jobs are submitted; `--request-id` is the safe
retry key.

## Driving it with the revit-cli client

```powershell
# frame sequence, visible in the raw stream (no client). JSON from a file,
# bounded with --max-time (the bridge leaves the stream open after the terminal frame):
'{"command":"ping"}' | Set-Content "$env:TEMP\ping.json" -NoNewline
curl.exe -s -N --max-time 4 -D "$EV\sse-headers.txt" -X POST "$B/api/execute" `
  -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\ping.json" | Set-Content "$EV\raw-sse.txt"
# raw-sse.txt: event: accepted / progress / completed — ONE completed frame; result holds the raw CommandResponse incl. units
# sse-headers.txt: 200, Content-Type: text/event-stream, Cache-Control: no-cache

# heartbeat + timeout (raw, needs an open document for execute_raw). JSON from a file:
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(16000); return 1;"}}' | Set-Content "$env:TEMP\slow.json" -NoNewline
curl.exe -s -N --max-time 20 -X POST "$B/api/execute" -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\slow.json" | Set-Content "$EV\heartbeat.txt"
# events: accepted, progress, heartbeat (data: {}), completed — exactly ONE heartbeat at 15 s and ONE completed frame
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(6000); return 1;"},"timeout_seconds":2}' | Set-Content "$env:TEMP\to.json" -NoNewline
curl.exe -s -N --max-time 10 -X POST "$B/api/execute" -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\to.json" | Set-Content "$EV\timeout.txt"
# events: accepted, progress, failed {"task_id":…,"status":"timeout","result":{"task_id":…,"status":"error","message":"Revit API execution timed out."}} — ONE failed frame

# timeout_seconds 0 (live 2026-12-18): 400 before any task, on the client too
Run "timeout0" ($U + @("--timeout","0","create_wall"))       # exit 4; body {"task_id":…,"status":"error","message":"Invalid request: 'timeout_seconds' must be greater than 0."}
Run "timeout0-404" ($U + @("task","-ti","<BODY_TASK_ID>"))  # 404 "Task '<id>' not found." — the 400 created no task
# a queued timeout (live 2026-12-18): hold the Revit thread with a 9 s execute_raw, then raw-post
#   {"command":"ping","timeout_seconds":1} with X-Request-Id: verify-queued → accepted, ONE failed {"status":"timeout"}, no progress
#   GET /api/task?request_id=verify-queued → 404 right after the deadline; the task itself reads outcome "not_started"
#   once the hold ends: late_outcome {"status":"skipped","outcome":"not_started",...}; a resend runs as a NEW task_id

# no-wait + poll:
Run "nowait" ($U + @("--no-wait","create_wall","--start-x","0","--start-y","0",
                     "--end-x","3000","--end-y","0","--level-id","<LEVEL_ID>"))
# exit 0; "task_id: <GUID>" on STDOUT (the --no-wait receipt); the SSE
# accepted task_id on a normal run goes to stderr
Run "poll"  ($U + @("task","-ti","<GUID>"))          # single GET: status completed + result
# body keys: command, completed_at, outcome, progress, request_id, result, started_at, status, task_id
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

## Gotchas

- A stream carries exactly ONE terminal frame — the task's own broadcast
  `{task_id,status,result}`, with the raw CommandResponse (units echo
  included) inside `result` and `status` `completed`, `failed` or
  `timeout`; there is no second "final" frame (PR #332; live
  2026-12-18). Assert on the frame count, not on a "last frame".
- Sync, async, AND the SSE path return 429 when the queue is at
  `max_command_queue_size` (PR #218 added the SSE check after dedup,
  before the headers, so a refused request leaves no task). Live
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
  `%LOCALAPPDATA%\RevitCliBridge\Logs` (`CliLogger.cs:146`).
  `bridge-log.txt` in this skill is only the evidence copy (live
  2026-12-13: the `request_dedup request_id=maint1-dedup` line sat in
  `cli_bridge_2026-12-13.log`).
