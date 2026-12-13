# SSE execution and task lifecycle

## Sub-features

- SSE frames on `POST /api/execute` with `Accept: text/event-stream`, in
  order: `accepted {task_id,status:"pending",command}` → `progress
  {task_id,progress,message}` (0 at start, message "Execution started",
  then handler-reported percent+message; the key is `message`, not
  `progress_message`) → `heartbeat {}` every 15 s on long runs → terminal
  `completed|failed {task_id,status,result}` (the broadcast frame)
  followed by the **final frame**: the raw `CommandResponse`
  (`task_id,status,message,data,units` — the units echo rides on this
  frame too, live 2026-12-10) with no `result` envelope, same event
  name. A completed command therefore appears twice. A timeout ends with
  TWO `failed` events: the broadcast frame carries `status:"timeout"`
  with the error `result`, the final frame is the bare CommandResponse
  with `status:"error"` and message "Revit API execution timed out."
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
  returns `{task_id,command,status,progress,progress_message?,request_id,
  started_at,completed_at,result,late_outcome?}` (`progress_message` only
  when a handler set one, e.g. `batch`; `result` ONLY when terminal;
  `late_outcome` only when a timed-out task later completed — see below
  and the Timeout semantics bullet), 404 after
  retention (completed 900 s = `task_retention_seconds`, failed/timeout
  3600 s fixed); `revit-cli task -ti <unknown>` exits 1 with the 404 body.
  `GET /api/task` (client `task` with no `-ti`; a `--json` flag is
  silently ignored by the BUILTIN `task` — on a schema command such as
  `get_views --json` it is a client exit 1 since PR #168) lists the
  newest 50 top-level as
  `{count,tasks[{task_id,command,status,progress,created_at}]}`. Cleanup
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
  replayed it.
- Validation failures ride the same pipe (PRs #254-#257) — a handler
  refusal such as a paging range error (`limit` 0) is an ordinary failed
  task: SSE `failed`, sync JSON HTTP 500 with the `units` echo, async
  200 pending then `failed` at `GET /api/task/{id}` with the text in
  `result.message`. The client prints the result JSON to stderr and
  exits 4. `--no-wait` still exits 0 with the task_id receipt, so poll
  before trusting it. `/api/metrics` counts these under
  `total_commands` with `errors` 0 (live 2026-12-13).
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
  BRIDGE: its HTTP thread ends the task when the budget expires even
  while the handler is still running on the Revit thread (a 6 s raw
  sleep with `timeout_seconds:2` produced both `failed` frames inside
  a 4 s capture window). The client's own polling limit is a backstop,
  not the enforcement point; on a failed command the client prints the
  whole result object (no `event:` lines) to stderr — `task_id:` line,
  then the result JSON — and exits by status. When the Revit thread
  LATER finishes a timed-out task, the terminal event is recorded as
  `late_outcome` on the retained TaskInfo and the task status STAYS
  `timeout` (first-terminal-wins): `GET /api/task/{id}` then answers
  `status:"timeout"` plus `late_outcome:{status:"completed",result:{…}}`
  (live 2026-12-12: 12 s `execute_raw` sleep with top-level
  `timeout_seconds:2` — the timeout must be the TOP-LEVEL field, not a
  parameter; the client's timeout stderr also carries the hint line
  `Run 'revit-cli task -ti <id>' later to read the outcome Revit
  reports.`). The same late_outcome path records
  `{status:"skipped",message:"skipped, never started"}` for queued
  commands the timeout already doomed (`TaskStateMachine.cs:125`,
  source-read).
  Related log field: `command_executed` lines carry
  `warnings=N warning_texts=…` (the failure preprocessor's captured
  warnings, deduplicated — see annotation-commands.md).

## How to get to it (user POV)

Every command the client runs goes through this pipe; `--no-wait` +
polling is how long batch jobs are submitted; `--request-id` is the safe
retry key.

## Driving it with the revit-cli client

```powershell
# frame sequence, visible in the raw stream (no client). JSON from a file,
# bounded with --max-time (curl stays attached after the final frame):
'{"command":"ping"}' | Set-Content "$env:TEMP\ping.json" -NoNewline
curl.exe -s -N --max-time 4 -D "$EV\sse-headers.txt" -X POST "$B/api/execute" `
  -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\ping.json" | Set-Content "$EV\raw-sse.txt"
# raw-sse.txt: event: accepted / progress / completed / completed (last = raw CommandResponse)
# sse-headers.txt: 200, Content-Type: text/event-stream, Cache-Control: no-cache

# heartbeat + timeout (raw, needs an open document for execute_raw). JSON from a file:
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(16000); return 1;"}}' | Set-Content "$env:TEMP\slow.json" -NoNewline
curl.exe -s -N --max-time 20 -X POST "$B/api/execute" -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\slow.json" | Set-Content "$EV\heartbeat.txt"
# events: accepted, progress, heartbeat (data: {}), completed, completed — exactly ONE heartbeat at 15 s
'{"command":"execute_raw","parameters":{"code":"System.Threading.Thread.Sleep(6000); return 1;"},"timeout_seconds":2}' | Set-Content "$env:TEMP\to.json" -NoNewline
curl.exe -s -N --max-time 10 -X POST "$B/api/execute" -H "Content-Type: application/json" -H "Accept: text/event-stream" `
  -H "Authorization: Bearer $key" --data-binary "@$env:TEMP\to.json" | Set-Content "$EV\timeout.txt"
# events: accepted, progress, failed {"status":"timeout","result":{...}}, failed {"status":"error","message":"Revit API execution timed out."}

# no-wait + poll:
Run "nowait" ($U + @("--no-wait","create_wall","--start-x","0","--start-y","0",
                     "--end-x","3000","--end-y","0","--level-id","<LEVEL_ID>"))
# exit 0; "task_id: <GUID>" on STDOUT (the --no-wait receipt); the SSE
# accepted task_id on a normal run goes to stderr
Run "poll"  ($U + @("task","-ti","<GUID>"))          # single GET: status completed + result
# body keys: command, completed_at, progress, request_id, result, started_at, status, task_id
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

- The final SSE frame re-sends the raw ResultJson — a completed command
  appears in the stream data twice (broadcast + final); assert on the
  last frame. The broadcast frame carries `{task_id,status,result}`; the
  final frame is the bare CommandResponse.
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
  `sseclient.go:211-226`) — after such a print, poll `task -ti <id>`
  yourself before trusting the result.
- Retention means "poll much later" journeys fail with 404 — that is the
  contract, record it as such.
- The live log is the daily file `cli_bridge_<yyyy-MM-dd>.log` under
  `%LOCALAPPDATA%\RevitCliBridge\Logs` (`CliLogger.cs:138`).
  `bridge-log.txt` in this skill is only the evidence copy (live
  2026-12-13: the `request_dedup request_id=maint1-dedup` line sat in
  `cli_bridge_2026-12-13.log`).
