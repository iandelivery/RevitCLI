# HTTP route matrix

## Sub-features

- Public probes — `GET /api/health` answers 200 **without** a key but,
  since PR #367, liveness-only: `{status,timestamp,read_only}` (live
  2026-12-21: unkeyed health carried exactly those three keys). With a
  valid Bearer key the same route answers `{status,timestamp,read_only,
  host,pending_decisions,decision,journals}` (`HealthPayload.cs:19-38`,
  branch `CliHttpServer.cs:1094-1096`; live 2026-12-21: the keyed body
  carried the first six keys; since PR #442 a seventh `journals` key
  joins them — `{data_dir,log_dir,write_failures:{decisions,failures,
  operations,log}}`, live 2026-12-30) — the `read_only` key mirrors the
  session lock, and
  `host.dialog` carries title/hwnd/buttons plus `ui_state` (live
  2026-12-19).
  `GET /api/identity` `{version,pid,port,hostname,commands_count,
  bridge_instance_id}` (`CliHttpServer.cs:1152-1164`),
  `GET /api/auth/status` `{auth_enabled,scheme:"Bearer",message}`
  (handler `CliHttpServer.cs:1293-1303`) — both
  answer 200 **without** a Bearer header (live 2026-12-21).
- Protected surface — every other `/api/*` route (including
  `/api/health/` with a trailing slash) returns 401 +
  `WWW-Authenticate: Bearer` + `{error,auth_enabled}` without a valid key
  (live 2026-12-20: `GET /api/catalog` with no key → 401 +
  `WWW-Authenticate: Bearer` + `{"error":"Unauthorized. Provide
  'Authorization: Bearer <api_key>' header.","auth_enabled":true}`).
  The scheme prefix is optional and case-insensitive: `Bearer <key>`,
  `bearer <key>` and the bare key all pass; a case-flipped key is 401.
  One u5 carve-out: `POST /api/decisions/{id}/decide` also accepts a
  non-empty single-use decision token in place of the key, and since PR
  #367 that bearer must be token-SHAPED — `DecisionToken.IsShaped`
  (`DecisionToken.cs:46-55`, `AuthPolicy.cs:47-51`) admits only the
  43-char URL-safe shape, so any other bearer 401s at the gate before
  the decision registry is consulted (live 2026-12-21: a `Bearer short`
  on the decide path → 401 `Unauthorized. Provide 'Authorization:
  Bearer <api_key>' header.`, while the real key on `/api/status` →
  200); a missing header still 401s (`AuthPolicy.cs:36-46`);
  live 2026-12-19: `GET /api/host` and `GET /api/decisions` without a
  key answered 401 (they are NOT public).
  **Auth runs before routing**: an unknown `/api/*` path WITHOUT a key
  answers 401, not 404 (live 2026-11-26). Case note: the public trio
  matches case-insensitively (`AuthPolicy.cs:15-20`) while routes match
  case-sensitively (`CliHttpServer.cs:192-322`, exact string match), so
  `GET /API/health`
  without a key is 404 (live 2026-12-13).
- Schema + ETag — `GET /api/commands` and `/api/catalog` share one ETag
  (`"{bridgeVersion}:{count}:{hash}"`, so a commands ETag 304s the
  catalog); `/api/commands/{name}` carries `"{bridgeVersion}:{hash}"`.
  A matching `If-None-Match` gets 304 with an empty body (live
  2026-12-20: `GET /api/commands` with `If-None-Match:
  "2019.3.1:112:0-ypbDVF…"` → 304, the same `ETag` echoed, no body); a
  404 has no ETag. The hash covers command definitions only — a
  `raw-mode` flip of `features.execute_raw` leaves the ETag unchanged,
  so a 304-cached client never learns the gate moved.
- 404s — unknown `/api/task/{id}` (with retention hint), unknown
  `/api/commands/{name}` (live 2026-12-20: `GET /api/commands/nope` →
  404 `{"error":"Command 'nope' not found."}`), unknown path
  `{error:"Not found"}` (with a key, or any non-`/api` path; live
  2026-12-20: `GET /api/no-such-route` with a key → 404
  `{"error":"Not found"}`), and a method mismatch such as
  `POST /api/commands` (404 `{"error":"Not found"}`, never 405).
- 400 / 413 — `POST /api/execute` with `{}` → 400
  `{task_id:"unknown",status:"error",message:"Invalid request: missing
  'command' field."}`; a body over 10 MiB (`max_request_body_size_bytes`)
  → 413 `{error:"Request body too large."}` (drive it with a 10 MiB + 1
  byte file; no load needed); exactly 10 MiB passes the gate and fails
  the body parse instead — a NUL-filled body answers the same 400
  `Invalid request: missing 'command' field.` as `{}` (live 2026-12-06).
  Since PR #271 the body deserializes strictly: any other top-level key
  answers 400 `Invalid JSON: Could not find member '<key>' on object of
  type 'RevitCommandInput'.` (live 2026-12-13: `dryRun` and `foo`), and
  a `dry_run` key directly under `parameters` answers 400
  `dry_run is a top-level request key. Move it out of parameters.`
  (live 2026-12-13). Member binding is case-insensitive, so top-level
  `DRY_RUN` still means the dry-run flag (live 2026-12-13 on SSE: ping
  answers the does-not-support failure, which only a bound flag
  reaches), while the parameters-level check is exact-match. A
  `timeout_seconds` of 0 or less answers 400 `{task_id,status:"error",
  message:"Invalid request: 'timeout_seconds' must be greater than 0."}`
  on the sync and the SSE path alike (PR #332;
  `RevitCommandInput.cs:46-49`, checked at `CliHttpServer.cs:385-391`
  and `SseExecuteHandler.cs:73-79`; live 2026-12-18: no frames, and the
  body's `task_id` answered 404). Three u5 refusals join them: a
  `dialog_answers` map with an unknown button answers 400 (button table
  `DialogButtonTable.cs:77-90`; `CliHttpServer.cs:393-399`,
  `SseExecuteHandler.cs:81-87`), a MALFORMED `document_fingerprint`
  answers 400 `Invalid request: 'document_fingerprint' must be the
  sha256 of the document's title and path, 64 lowercase hex
  characters.` (message `RevitCommandInput.cs:113-116`;
  `CliHttpServer.cs:401-407`, `SseExecuteHandler.cs:89-95`; live
  2026-12-20: `ping` with `"document_fingerprint":"abc"` → status 400,
  body `{task_id:"86c43a56-…",status:"error",message:"Invalid request:
  'document_fingerprint' must be the sha256 of the document's title and
  path, 64 lowercase hex characters."}`) — a WELL-FORMED fingerprint
  that names another document than the active one is NOT a 400: the
  transport only checks the format, so a non-destructive command such as
  ping ignores it and answers 200 success (live 2026-12-20: `ping` with
  `"0d0364ac3f78b702f2ea1051686d95826bd25c0b3c294e754e9eb92def0ce45f"` →
  status 200, `{"task_id":"6399d167-…","status":"success",
  "message":"pong","data":{"revit_version":"2019","message":"pong"},
  "units":{"length":"mm","area":"m2","volume":"m3","angle":"deg"}}`), and
  only the destructive gate compares it, refusing as an ordinary failed
  task with `error_code:"document_mismatch"`, outcome `not_started`,
  message "Command '<name>' is destructive and its document_fingerprint
  names another document than the active one. Read document_info again;
  a grant is bound to the document it was given for.", before a person
  is asked (`CommandRouter.cs:340-343`, source-read 2026-12-22; the
  `expected_document` title/path check is the separate key at
  `:267-273`) — and while a decision is pending a
  non-read-only, non-dry-run execute answers 409 `RefusedWhileWaiting`
  (`CliHttpServer.cs:409-414`, the body built by `WaitingRefusal`
  `:639-647`; `SseExecuteHandler.cs:97-102`) with
  `outcome:"not_started"`, `error_code:"host_waiting_for_user"` and the
  message "A person is needed for decision '<id>' ..." (live
  2026-12-19: a no-wait doc_close submitted while another decision was
  pending answered exactly that, client exit 4). All six
  refusals run before dedup and before the SSE headers, so they are
  plain JSON with zero frames, no task, and a retry with the same
  `X-Request-Id` submits fresh (live 2026-12-13 and 2026-12-18).
- 409 / 503 — 409 is a skip of a task that is no longer pending (skip
  route below). 503 is the operation ledger's refusal: when the arrival
  line cannot be written, `TaskRegistry.CreateTask` throws
  `LedgerWriteException` (`TaskRegistry.cs:64-71`, the throw at `:70`)
  and the sync path
  answers 503 `CommandResponse.Error(taskId, "The operation ledger could
  not record the task. Nothing was run. Try again.")`
  (`CliHttpServer.cs:439-445`) — nothing was run, no task exists. The
  SSE execute path catches the same exception and writes the same JSON
  body with NO `StatusCode` set, so it is HTTP 200 `application/json`
  with zero SSE frames (`SseExecuteHandler.cs:125-130`);
  `bridge/docs/api-reference.md` states both sides since PR #370 — sync
  503, SSE HTTP 200 JSON with no frames. Produced live 2026-12-19 by
  renaming the ledger folder away and putting a FILE in its place.
- Paging outcome (PRs #254-#257 and #260) — 23 commands take `limit` (1 to
  5000) and `offset` (0 or more) and answer
  `{count,total_count,offset,limit,has_more,<items>}`. A value outside
  those ranges is a handler error, not a 400: the sync JSON path answers
  500 with the error JSON plus the `units` echo, SSE ends in `event:
  failed` on HTTP 200, `async:true` answers 200 pending and the task
  later reads `failed`, and the client exits 4 (live 2026-12-20 on the
  client's SSE pipe: `limit` 0 → `Parameter 'limit' must be an integer
  from 1 to 5000. Got '0'.` with `"units":{"area":"ft2",...}` echoed).
  A value of the wrong TYPE (PR #361) splits by caller: the typed client
  never sends it — `get_views --limit abc` prints `Error: --limit must
  be an integer` and `Usage: get_views [--type <string>] ...`, exit 1,
  no request (`dynamic.go:96-102`, after the required checks and before
  `send` at `:113`) — while raw
  `{"command":"get_views","parameters":{"limit":"abc"}}` is refused by
  the router pre-flight `ParamValidator.Validate` (PR #378 moved the
  gate from `BridgeCommandBase.Handle` into `CommandRouter.cs:244-251`;
  same texts — `must be an integer.`, `must be a
  number.` or `must be a boolean.` by declared type, plus enum and
  `minimum`/`maximum` checks): sync status
  error, HTTP 500, body
  `{"status":"error","outcome":"not_started","error_code":
  "invalid_parameter","message":"Parameter 'limit' must be an
  integer.", "units":{...}}`, SSE `failed`;
  the client (`raw -j`, the SSE pipe) exits 4
  with that message and the CANONICAL `units` echo even though the
  request carried `"units":{"area":"ft2"}` — the validator runs BEFORE
  units prepare, so the echo is mm/m2/m3/deg (live 2026-12-22;
  post-prepare errors keep the requested units, e.g. `--units area=ft2
  get_views --limit 0` echoes ft2). Issue #362 closed by PRs
  #377/#378 (the 2026-12-20 build answered with no units key). The
  refusal journals `refused`, and the client plans `fix_input` (exit 4)
  on `next --task`, not a resend. `/api/metrics`
  books it
  under `total_commands` AND `total_errors` (plus
  `by_command.<name>.errors`) since PR #290 (live 2026-12-22:
  `offset_viewport` showed count 4 / errors 3 — refusals count; the
  snapshot also carries `finalization_failures` and, since PR #427,
  `log_write_failures`, live 2026-12-29, and since PR #442
  `journal_write_failures` — decision/failure/operation journal WRITE
  failures, not command failures (live 2026-12-30:
  `{"decisions":0,"failures":0,"operations":0}`). A failed open, write or flush
  of the daily log drops the writer, counts the line in
  `log_write_failures` and opens the file again on the next call; the
  first failure after a written line also goes to `Trace` (PR #427,
  `CliLogger.cs:219-226`, source-read at main d7f947a, not driven
  live). A page whose rows weigh more than `max_page_size_bytes`
  (4 MiB) is cut and answers `has_more:true` (auth-and-config.md).
- Rollback outcome (PR #299) — under `warning_policy: "rollback"` a
  write Revit warned about answers `status:"error"` with
  `Rolled back by warning_policy=rollback: N warning(s): <texts>` and
  `outcome:"rolled_back"`; since PR #377 the finalizer rebuilds the success body IN PLACE
  (`ResponseFinalizer.cs:121-137`), so `data` and the `units` echo
  survive (the 2026-12-18 build dropped both), sync
  HTTP 500, client exit 4, booked as an error (auth-and-config.md). The
  refusals that stop a command before its handler ran — the read-only
  block (`CommandRouter.cs:288-290`), a view policy rejection
  (`Abstractions/CommandResponse.cs:118-126`) and a document mismatch
  (`Abstractions/CommandResponse.cs:135-145`) — carry `outcome:"not_started"` (PR
  #333; live 2026-12-18: exit 4 each, the task rows read the same
  outcome; since PRs #377/#378 every one also carries the units echo
  and journals `refused`). Every pre-flight refusal names its
  `error_code` (`unknown_command`, `invalid_parameter`,
  `unsupported_dry_run`, `invalid_units`, `no_document`,
  `document_mismatch`, `document_unconfirmed`, `read_only`,
  `view_rejected`), so an error that names none reads `unknown` on the
  task only for HANDLER failures that skip the code
  (sse-and-tasks.md).
- Read-only shapes — `/api/status`
  `{server_running,total_tasks,pending_tasks,running_tasks,queue_size}`,
  `/api/metrics` `{uptime_seconds,total_commands,total_errors,
  avg_duration_ms,active_tasks,finalization_failures,
  log_write_failures,journal_write_failures{decisions,failures,
  operations},by_command{<name>:{count,errors,
  avg_duration_ms}}}` (since PR #442 nine keys — live 2026-12-30 on a
  disposable Revit 2019: nine keys in that order, both failure
  counters at 0; the 2026-12-29 build read eight),
  `/api/documents`
  `{documents[{title,path,is_active}],active_path}` (live 2026-12-20:
  200, one `is_active:true` row, `active_path` set), `/api/llms.txt`
  plain text (Bearer, like every non-probe route; live 2026-12-20: 200
  `text/plain; charset=utf-8`, first line `# Revit CLI Bridge - API
  Reference`, the `## BuiltIn Categories` table filled), `/api/catalog`
  `{catalog_version,command_count,commands[]}`,
  `/api/commands` `{version:"2.0.0",server_info{bridge_version,port,
  features{dry_run,execute_raw}},commands[]}` — `version` here is the
  SCHEMA version, the bridge build is `server_info.bridge_version`.
  Every CommandDef in `/api/commands` and `/api/commands/{name}` carries
  `read_only` (always present; true for the 31 marker commands — live
  2026-12-12: `schema ping` shows `"read_only": true`). `active_tasks`
  in `/api/metrics` always reads 0 (live 2026-12-13; source-read at
  main d7f947a: `MetricsCollector.cs:20` declares the counter, the
  increment/decrement helpers at `:53-54` have no callers, and nothing
  else increments it), a product gap.
- Read-only routes — `GET /api/read-only` → `{read_only}` and
  `POST /api/read-only` `{"enabled":bool}` →
  `{read_only,message}` ("Read-only mode enabled. Write commands are now
  blocked." / "Read-only mode disabled. Write commands are now
  allowed."), both Bearer-gated like raw-mode (not in the public trio);
  bad body → 400 with the same two messages as raw-mode. The raw-mode
  sibling answers the same shapes keyed on the raw flag:
  `GET /api/raw-mode` → `{allow_raw_execution}` (default true) and
  `POST /api/raw-mode` `{"enabled":bool}` →
  `{allow_raw_execution,message}` ("Raw execution disabled. execute_raw
  command is now blocked." / "Raw execution enabled. execute_raw command
  is now available."); missing body → 400 `Request body must contain
  'enabled' field.` and a non-bool → 400 `'enabled' must be a boolean
  (true/false).` — the identical two messages on both toggles (live
  2026-12-15; source `CliHttpServer.cs:1173-1229,1234-1290`). Task surfaces:
  `GET /api/task` lists the newest 50 and `GET /api/task?request_id=`
  looks one task up — both Bearer-gated (shapes in sse-and-tasks.md);
  both payloads carry `outcome` once the task ends or times out, the
  list rows too (`CliHttpServer.cs:1030-1047`; live 2026-12-18), and
  a top-level `receipt` on a write (`BuildTaskStatusPayload`
  `CliHttpServer.cs:969-1022`, the key at `:982-983`) — on
  `GET /api/task/{id}`,
  `GET /api/task?request_id=`, the dedup replay and the skip's 200, not
  in the `/api/task` list rows (`:1030-1047`), never in the SSE terminal
  frame nor the sync `/api/execute` body. Since PR #438 the receipt
  adds `created_count`/`deleted_count`/`modified_count` and caps every
  id list at 200 entries (`WriteReceipt.cs` `MaxIdsPerList`; live
  2026-12-30: a 201-wall batch read `created_count:201` with a
  200-entry `created` list). Live shape after `create_wall`
  (2026-12-30): `receipt:{commit_status:"committed",
  created:[1093199,1093200], created_count:2, deleted:[],
  deleted_count:0, modified:[86962], modified_count:1,
  document_path:"<path>", document_title:"model", dry_run:false,
  transaction_name:"CLI Create Wall"}`; a dry run gives
  `commit_status:"rolled_back"`, `dry_run:true`,
  `transaction_name:"[DRY-RUN] CLI Create Wall"` and empty id lists
  (live 2026-12-30: `created_count:0`).
  Since PR #336 (commit 5f8bb0a) the queue-full check precedes the
  dedup lookup on BOTH execute paths: the 429 (`CliHttpServer.cs:419-425`,
  `SseExecuteHandler.cs:104-111`) runs before `TaskRegistry.Submit`, where
  the dedup now lives (`CliHttpServer.cs:430-436`;
  `TaskRegistry.cs:48-56`), so a same `X-Request-Id`
  retry during a queue-full window answers 429, not a replay of the
  original task (the 2026-12-15 source-read said the reverse and held
  before #336). Live 2026-12-19: `max_command_queue_size` hot-reloaded
  to 1 (`config_reloaded generation=1 ... changed=max_command_queue_size`),
  an 8 s `execute_raw` hold running, `X-Request-Id: q-1` → 200
  `{task_id, status:"pending", message:"Task submitted. Poll GET
  /api/task/{task_id} for status."}`, q-1 again → 429
  `{"task_id":"<new guid>","status":"error","message":"Command queue is
  full (1). Try again later."}`, q-2 → 429; after the hold
  `GET /api/task?request_id=q-1` read completed/applied. A pending
  task that times out releases its request id at once
  (`TaskStateMachine.cs:188`): `GET /api/task?request_id=<id>` answers
  404 right after the deadline and a resend runs as a new task, while a
  completed or failed task keeps its id (live 2026-12-18). Since PR
  #336 `TaskRegistry.FindByRequestId` (`TaskRegistry.cs:112-124`) falls
  back to the operation ledger through `OperationLedger.RebuildTask`
  (`OperationLedger.cs:126-140`); since PR #440, once the startup scan
  has run, an id the ledger never named answers 404 without reading a
  day file (`TaskRegistry.cs:120`): a kept id answers 200 with its
  recorded status after retention cleanup or a restart; an id whose
  newest ledger line is still open (pending, running,
  waiting_for_user — `OperationLine.cs:89-98`) answers 200
  `status:"lost"`, `outcome:"unknown"`, `result.message:"Revit
  restarted while the command was open. Its outcome is unknown."` (the
  `lost` transition, `TaskStateMachine.cs:199-211`); an id whose newest
  line is timeout/not_started (released) or an unknown id answers 404.
  Live 2026-12-19 after a relaunch with one planted open line: 200 lost.
  A resend carrying that id replays the lost snapshot instead of running
  (exit 0, the same payload), because only a not_started timeout
  releases the id. See auth-and-config.md for the gate the lock drives.
- Skip route — `POST /api/task/{id}/skip` (route `CliHttpServer.cs:213-218`,
  handler `:520-547` — 409 at `:536-542`, 200 at `:546`;
  `TaskRegistry.Skip` `TaskRegistry.cs:52-55`) ends a
  pending task through the same `SetTimeout` a pending deadline uses, so
  its 200 is the task payload `{task_id, command, status:"timeout",
  progress:0, outcome:"not_started", completed_at, result:{task_id,
  status:"error", message:"Skipped by the client before it started."}}`
  with NO `request_id` key (released). 409 = `{error:"Task '<id>' cannot
  be skipped: its status is '<status>'. Only a pending task can be
  skipped.", task:{...}}` (live 2026-12-21: `'completed'` and — PR #365 —
  `'running'`, "Only a pending task can be skipped."); 404 = `{error:"Task '<id>'
  not found.", hint:"Finished tasks are kept for 900 seconds; failed and
  timed-out tasks for 3600 seconds."}`. The method is part of the route:
  `GET /api/task/{id}/skip` falls into the GET-task branch (`:225-229`)
  and answers 404 `{"error":"Task 'zzz/skip' not found.", "hint":...}`,
  not "Not found" (live 2026-12-19: all four answers on a disposable
  Revit 2019).
- Answer / decisions / host state — `POST /api/task/{id}/answer`
  (route `CliHttpServer.cs:219-224`, handler `:549-604`) answers a held
  dialog: 200 is the task payload plus `answered`, `button`, `code`
  (`:585-589`); 400 unknown button, 409 when no hold is open or the
  task was already answered (`:593-603`); 404 (`:554-556`).
  `POST /api/decisions` (`:230-233`, handler `:692`) creates a decision
  record and answers 201 with a single-use token; `GET /api/decisions`
  (`:234-237`, handler `:811`); `POST /api/decisions/{id}/decide`
  (`:238-243`, handler `:753`) — the only route reachable with a
  decision token instead of the API key; `GET /api/decisions/{id}`
  (`:244-248`, handler `:877`). Host state: `GET /api/host`
  (`:265-268`, handler `:1109-1119`) serves the same snapshot as
  `/api/health` and answers 503 while the bridge is stopping;
  `GET /api/host/dialog.png` (`:269-272`, handler `:1120-1144`; line
  numbers source-read at main b1e0496) renders the held dialog — 404
  `No dialog is open.`, 504 `The window did not render in time. Try
  again.` when the single in-flight capture (3000 ms, PR #414) yields
  nothing, success `image/png` with `Cache-Control: no-store`. Live
  2026-12-29: no dialog → 404, no key → 401, during the golden-nugget
  hold → 200 `image/png` 121,482 bytes. Behavior in
  decisions-and-holds.md.
- Failure journal — `GET /api/failures[?since=<RFC 3339 with
  offset>&command=<name>&outcome=<committed|rolled_back|dry_run|failed|refused>
  &limit=<1-500>]` → 200 `{"failures":[...],"count":N}`, newest first,
  default limit 50 (`refused` added by PR #378 — live 2026-12-22:
  `?outcome=refused` listed the raw type-refusal and a declined
  decision). Three 400 cases, all `Invalid request: ...`: a
  `since` without a UTC offset, a `limit` outside 1-500, and an
  `outcome` outside the five names (`Transport\FailureQueryParser.cs:17-18`).
  401 + `WWW-Authenticate: Bearer` without a valid key, like every
  protected route (full map in failures-journal.md).

## How to get to it (user POV)

"Is the bridge there, what is it, what can it do?" — the probe/index
surface every client touches before executing anything.

## Driving it with the revit-cli client + raw HTTP

```powershell
# key for raw calls (client commands handle auth themselves):
$key = (Get-Content "$env:LOCALAPPDATA\revit-cli\instances\revit-2019-<PID>.json" -Raw | ConvertFrom-Json).api_key
$hdr = @{ Authorization = "Bearer $key" }
$B   = "http://127.0.0.1:$PORT"

# public trio, no auth:
Invoke-WebRequest "http://127.0.0.1:$PORT/api/health"        # 200 {"status":"ok"}
Invoke-WebRequest "http://127.0.0.1:$PORT/api/identity"      # 200 pid/port/commands_count=112 (live 2026-12-13, main 64d1f46; 111 on 2026-12-08)
Invoke-WebRequest "http://127.0.0.1:$PORT/api/auth/status"   # 200 auth_enabled:true

# protected without header -> 401 + WWW-Authenticate: Bearer:
try { Invoke-WebRequest "http://127.0.0.1:$PORT/api/commands" } catch { [int]$_.Exception.Response.StatusCode }   # 401

# ETag revalidation:
$r1 = Invoke-WebRequest "http://127.0.0.1:$PORT/api/commands" -Headers $hdr
$etag = $r1.Headers.ETag
Invoke-WebRequest "http://127.0.0.1:$PORT/api/commands" -Headers ($hdr + @{ 'If-None-Match' = $etag })   # 304
Invoke-WebRequest "http://127.0.0.1:$PORT/api/catalog"  -Headers ($hdr + @{ 'If-None-Match' = $etag })   # 304 too, the ETag is shared (live 2026-12-13)

# client-side index:
Run "commands" ($U + @("commands"))        # "Bridge version: 2.0.0" (the SCHEMA version) + 112 command lines since PR #275 (111 at the 2026-12-10 and 2026-12-13 passes); also served from the disk cache when the bridge is unreachable, at any age (live 2026-12-10 and 2026-12-13)
Run "catalog"  ($U + @("catalog"))         # "Bridge version: <bridgeVersion>" (catalog_version; 2019.3.0 live 2026-12-08, tag v3.0.0) + 112 lines (111 before PR #275; live 2026-12-13 names offset_viewport)
Run "schema404" ($U + @("schema","definitely_not_a_command"))   # exit 1
Run "llms"      ($U + @("llms"))           # exit 0, "# Revit CLI Bridge - API Reference"; the "## BuiltIn Categories" table appears only AFTER a command ran — a fresh bridge prints "# Note: Full reference requires at least one command execution." on line 3 instead (live 2026-12-10)
Run "documents" ($U + @("raw","-j",'{"command":"doc_list"}'))  # or GET /api/documents

# status-code matrix (curl.exe, one line each; the registry file carries the key):
$key = (Get-Content "$env:LOCALAPPDATA\revit-cli\instances\revit-2019-<PID>.json" -Raw | ConvertFrom-Json).api_key
$A = @("-H","Authorization: Bearer $key")
& curl.exe -s -o NUL -w "%{http_code}`n" "$B/api/nope"                  # 401 (no key, unknown path)
& curl.exe -s -o NUL -w "%{http_code}`n" @A "$B/api/nope"               # 404
& curl.exe -s -o NUL -w "%{http_code}`n" "$B/"                           # 404 (non-/api, no auth gate)
& curl.exe -s -o NUL -w "%{http_code}`n" -X POST @A -d '' "$B/api/commands"   # 404 (method mismatch; -d '' sends Content-Length: 0)
& curl.exe -s -X POST @A "$B/api/execute" -d '{}'                        # 400 task_id "unknown"
'{"command":"ping","timeout_seconds":0}' | Set-Content "$env:TEMP\t0.json" -NoNewline
& curl.exe -s -w " -> %{http_code}`n" -X POST @A -H "Content-Type: application/json" --data-binary "@$env:TEMP\t0.json" "$B/api/execute"   # 400 "Invalid request: 'timeout_seconds' must be greater than 0.", no task (live 2026-12-18)
[IO.File]::WriteAllBytes("$env:TEMP\big.bin",[byte[]]::new(10485761))
& curl.exe -s -o NUL -w "%{http_code}`n" -X POST @A -H "Content-Type: application/json" --data-binary "@$env:TEMP\big.bin" "$B/api/execute"   # 413
```

## Gotchas

- A `curl -X POST` with NO body (`-d` absent) gets **411 Length Required**
  from http.sys before any bridge route runs — that is a curl artifact,
  not a route answer. Always pass `-d ''` on method-mismatch probes.
- 429 (queue full) needs `max_command_queue_size` concurrent tasks —
  drive it only with a targeted script, else record as not-driven. All
  three paths return it: sync, `async:true`, and SSE (PR #218 added the
  SSE check; live 2026-12-12 the SSE probe answered 429 with the same
  `Command queue is full (100). Try again later.` body during a full
  queue).
- In a pwsh script, `\"` inside a `-d`/`-j` value reaches the exe as a
  literal backslash (400 "Invalid property identifier character"). Write
  the JSON to a file and pass `--data-binary "@$file"` / `(Get-Content
  $file -Raw)` as ONE token.
- `curl.exe -N` on the SSE route stays attached after the terminal frame
  — the bridge keeps the stream open, not http.sys: the SSE branch marks
  the response handled and the request epilogue skips `Response.Close`
  (`CliHttpServer.cs:194-201,338-344`) — so always add
  `--max-time 4` to raw SSE probes.
- `X-Request-Id` is echoed on every response (from header or minted) —
  useful to correlate client transcripts with the daily bridge log
  `%LOCALAPPDATA%\RevitCliBridge\Logs\cli_bridge_<yyyy-MM-dd>.log`
  (`CliLogger.cs:165` at main 2dcd7ae; `bridge-log.txt` is only the
  evidence copy name,
  live 2026-12-13).
- The listener binds BOTH `localhost` and `127.0.0.1` prefixes; either
  spelling works.
- Port ownership shows as PID 4 (http.sys) — identity is proven via
  `/api/identity` + client `list` reachable, not `Get-NetTCPConnection`.
- The client's disk schema cache
  (`%LOCALAPPDATA%\revit-cli\cache\servers\schema-cache_<host>_<port>.json`)
  is keyed by the HOST STRING. With the bridge stopped, `--url
  http://localhost:<port> commands` and `schema <name>` print from that
  cache at ANY age (exit 0, identical output; live 2026-12-13 with the
  file backdated two hours. The 30 min TTL only skips the network while
  the bridge is up, `fetcher.go:109-113`, `cache.go:63-70`; a failed
  fetch reads the stale file instead, `fetcher.go:129-131`,
  `cache.go:85-98`); the same calls through
  `http://127.0.0.1:<port>` miss that cache and exit 1 `Cannot fetch
  command schema from bridge.` (live 2026-12-10).
- A failed live fetch (a rejected key, a stopped bridge) takes the same
  fallback, so a stale cache can reject a flag it predates: with a junk
  key and a cache written before PR #231, `get_views --limit 1` exited
  1 `Error: unknown parameter '--limit' for 'get_views'` instead of
  exit 2 (live 2026-12-13; see auth-and-config.md).
- The 413 gate compares only `Content-Length` (`HttpIo.cs:62`), so a
  chunked body is never refused (source-read, not driven).
