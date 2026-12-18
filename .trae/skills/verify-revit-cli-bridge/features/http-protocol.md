# HTTP route matrix

## Sub-features

- Public probes — `GET /api/health`
  `{"status":"ok","timestamp","read_only"}` (the `read_only` key mirrors
  the session lock, live 2026-12-12),
  `GET /api/identity` `{version,pid,port,hostname,commands_count}`,
  `GET /api/auth/status` `{auth_enabled,scheme:"Bearer",message}` — all
  answer 200 **without** a Bearer header.
- Protected surface — every other `/api/*` route (including
  `/api/health/` with a trailing slash) returns 401 +
  `WWW-Authenticate: Bearer` + `{error,auth_enabled}` without a valid key.
  The scheme prefix is optional and case-insensitive: `Bearer <key>`,
  `bearer <key>` and the bare key all pass; a case-flipped key is 401.
  **Auth runs before routing**: an unknown `/api/*` path WITHOUT a key
  answers 401, not 404 (live 2026-11-26). Case note: the public trio
  matches case-insensitively (`AuthPolicy.cs:14-19`) while routes match
  case-sensitively (`CliHttpServer.cs:221`), so `GET /API/health`
  without a key is 404 (live 2026-12-13).
- Schema + ETag — `GET /api/commands` and `/api/catalog` share one ETag
  (`"{bridgeVersion}:{count}:{hash}"`, so a commands ETag 304s the
  catalog); `/api/commands/{name}` carries `"{bridgeVersion}:{hash}"`.
  A matching `If-None-Match` gets 304 with an empty body; a 404 has no
  ETag. The hash covers command definitions only — a `raw-mode` flip of
  `features.execute_raw` leaves the ETag unchanged, so a 304-cached
  client never learns the gate moved.
- 404s — unknown `/api/task/{id}` (with retention hint), unknown
  `/api/commands/{name}`, unknown path `{error:"Not found"}` (with a key,
  or any non-`/api` path), and a method mismatch such as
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
  `RevitCommandInput.cs:46-49`, checked at `CliHttpServer.cs:337-343`
  and `SseExecuteHandler.cs:69-75`; live 2026-12-18: no frames, and the
  body's `task_id` answered 404). All three
  refusals run before dedup and before the SSE headers, so they are
  plain JSON with zero frames, no task, and a retry with the same
  `X-Request-Id` submits fresh (live 2026-12-13 and 2026-12-18).
- Paging outcome (PRs #254-#257 and #260) — 23 commands take `limit` (1 to
  5000) and `offset` (0 or more) and answer
  `{count,total_count,offset,limit,has_more,<items>}`. A value outside
  those ranges is a handler error, not a 400: the sync JSON path answers
  500 with the error JSON plus the `units` echo, SSE ends in `event:
  failed` on HTTP 200, `async:true` answers 200 pending and the task
  later reads `failed`, and the client exits 4. `/api/metrics` books it
  under `total_commands` AND `total_errors` (plus
  `by_command.<name>.errors`) since PR #290 (live 2026-12-14: two range
  errors moved total_errors 1 to 3 and get_views.errors to 2; before
  #290 it counted a success). A page
  whose rows weigh more than `max_page_size_bytes` (4 MiB) is cut and
  answers `has_more:true` (auth-and-config.md).
- Rollback outcome (PR #299) — under `warning_policy: "rollback"` a
  write Revit warned about answers `status:"error"` with
  `Rolled back by warning_policy=rollback: N warning(s): <texts>` and
  `outcome:"rolled_back"` (`CommandResponse.cs:124-131`), no
  `data`, no `units` echo (the router builds it after the handler), sync
  HTTP 500, client exit 4, booked as an error (auth-and-config.md). The
  refusals that stop a command before its handler ran — the read-only
  block (`CommandRouter.cs:179-185`), a view policy rejection
  (`CommandResponse.cs:170-177`) and a document mismatch
  (`CommandResponse.cs:186-195`) — carry `outcome:"not_started"` (PR
  #333; live 2026-12-18: exit 4 each, the task rows read the same
  outcome). An error that names none reads `unknown` on the task
  (sse-and-tasks.md).
- Read-only shapes — `/api/status`
  `{server_running,total_tasks,pending_tasks,running_tasks,queue_size}`,
  `/api/metrics` `{uptime_seconds,total_commands,total_errors,
  avg_duration_ms,active_tasks,by_command{<name>:{count,errors,
  avg_duration_ms}}}`, `/api/documents`
  `{documents[{title,path,is_active}],active_path}`, `/api/llms.txt`
  plain text (Bearer, like every non-probe route), `/api/catalog`
  `{catalog_version,command_count,commands[]}`,
  `/api/commands` `{version:"2.0.0",server_info{bridge_version,port,
  features{dry_run,execute_raw}},commands[]}` — `version` here is the
  SCHEMA version, the bridge build is `server_info.bridge_version`.
  Every CommandDef in `/api/commands` and `/api/commands/{name}` carries
  `read_only` (always present; true for the 31 marker commands — live
  2026-12-12: `schema ping` shows `"read_only": true`). `active_tasks`
  in `/api/metrics` always reads 0 (live 2026-12-13; source-read:
  `MetricsCollector.cs:50-51` declares the counter and nothing
  increments it), a product gap.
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
  2026-12-15; source `CliHttpServer.cs:645-701,706-762`). Task surfaces:
  `GET /api/task` lists the newest 50 and `GET /api/task?request_id=`
  looks one task up — both Bearer-gated (shapes in sse-and-tasks.md);
  both payloads carry `outcome` once the task ends or times out, the
  list rows too (`CliHttpServer.cs:517-518,569`; live 2026-12-18).
  The dedup lookup precedes the queue-full check on BOTH execute paths
  (`CliHttpServer.cs:345/357`, `SseExecuteHandler.cs:77/87`), so a same
  `X-Request-Id` retry during a queue-full window replays the original
  task instead of answering 429 (source-read 2026-12-15). A pending
  task that times out releases its request id at once
  (`TaskStateMachine.cs:164`): `GET /api/task?request_id=<id>` answers
  404 right after the deadline and a resend runs as a new task, while a
  completed or failed task keeps its id (live 2026-12-18). See
  auth-and-config.md for the gate the lock drives.
- Failure journal — `GET /api/failures[?since=<RFC 3339 with
  offset>&command=<name>&outcome=<committed|rolled_back|dry_run|failed>
  &limit=<1-500>]` → 200 `{"failures":[...],"count":N}`, newest first,
  default limit 50. Three 400 cases, all `Invalid request: ...`: a
  `since` without a UTC offset, a `limit` outside 1-500, and an
  `outcome` outside the four names (`Transport\FailureQueryParser.cs`).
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
  (`CliHttpServer.cs:187-192,290-296`) — so always add
  `--max-time 4` to raw SSE probes.
- `X-Request-Id` is echoed on every response (from header or minted) —
  useful to correlate client transcripts with the daily bridge log
  `%LOCALAPPDATA%\RevitCliBridge\Logs\cli_bridge_<yyyy-MM-dd>.log`
  (`CliLogger.cs:146`; `bridge-log.txt` is only the evidence copy name,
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
  the bridge is up, `fetcher.go:129-131`, `cache.go:85-98`); the same calls through
  `http://127.0.0.1:<port>` miss that cache and exit 1 `Cannot fetch
  command schema from bridge.` (live 2026-12-10).
- A failed live fetch (a rejected key, a stopped bridge) takes the same
  fallback, so a stale cache can reject a flag it predates: with a junk
  key and a cache written before PR #231, `get_views --limit 1` exited
  1 `Error: unknown parameter '--limit' for 'get_views'` instead of
  exit 2 (live 2026-12-13; see auth-and-config.md).
- The 413 gate compares only `Content-Length` (`HttpIo.cs:62`), so a
  chunked body is never refused (source-read, not driven).
