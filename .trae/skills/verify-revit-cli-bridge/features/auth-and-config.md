# Auth, raw-mode, and config

## Sub-features

- Auth reality — `EnsureApiKey` generates and persists a key whenever
  `api_key` is null/empty, so Bearer auth is effectively **always on**.
  Scope: every `/api/*` route except `/api/health`, `/api/identity`,
  `/api/auth/status`. The key is 43 chars (`[A-Za-z0-9_-]`, 32 random
  bytes URL-safe Base64). It is written BOTH to the instance registry
  file (how the client auto-discovers it) and to
  `<addins>\<year>\RevitCliBridge\.config\cli_bridge_setting.json`
  (atomic write). A wrong key → 401 + `WWW-Authenticate: Bearer`; the
  client prints key-sync guidance (`configure setup`) and exits 2 on
  execute paths; `status` and `task` answer the 401 with exit 1, while
  `health` is public and exits 0 even with a bad key (live 2026-12-06).
- Raw execution gate — `execute_raw` (aliases `raw_exec`, `eval`) is
  enabled by default (`allow_raw_execution: true` in code AND shipped
  config); `raw-mode --disable` / `--enable` toggles it in-memory for the
  session (resets on Revit restart). Refusal is a normal failed command
  (client exit 4, message "Raw execution is disabled. Set
  'allow_raw_execution: true' in cli_bridge_setting.json to enable.").
- Plugin trust — unsigned third-party DLLs in `CliBridgePlugins\` are
  rejected unless `allow_unsigned_plugins: true`; `trusted_publishers`
  restricts to known subjects when set.
- Config keys — `schema_version`, `enabled`, `port` (seed only under
  `auto_port`; the deployed base port is `5000+(year-2018)*10+1`),
  `auto_port`, `timeout_seconds` (180; overridable per request as
  `timeout_seconds`), `max_command_queue_size` (100 → 429),
  `task_retention_seconds` (900, completed tasks only; failed/timeout
  retention is fixed 3600 s), `allow_raw_execution`,
  `max_request_body_size_bytes` (10485760 → 413), `api_key`,
  `allow_unsigned_plugins`, `trusted_publishers`. There is no `host`
  key. The config is a singleton: edits need a Revit restart.
- Deploy key preservation — `build.ps1 -Deploy` (and `configure setup`)
  read the deployed `api_key` before overwriting the config and re-add
  it; **every other key resets to the template**. The template a build
  deploys is the per-version file `build.ps1` generates into `dist` —
  SIX keys (`enabled`, `port` = the base port, `auto_port`,
  `timeout_seconds`, `max_command_queue_size`, `allow_raw_execution`;
  `build.ps1:246-256`) with no `schema_version`; the repo copy under
  `bridge\RevitCliBridge\.config\` (eight keys incl. `schema_version`
  and `max_command_queue_size: 100`, live-checked 2026-12-08) is
  overwritten in `dist` by it. So a
  verification deploy loses custom `timeout_seconds`/`allow_raw_execution`
  edits: the live 2026-12-06 deployed file was exactly those six +
  `api_key`. A manual `robocopy /MIR /XF cli_bridge_setting.json` keeps
  the whole file (eight keys on 2026-12-03 — the set `configure setup`
  writes, incl. `max_request_body_size_bytes`; seven on 2026-12-06 after
  a template reset).
- HTTP shapes — `GET /api/auth/status` → `{auth_enabled,scheme:"Bearer",
  message}` (public); `GET /api/raw-mode` → `{allow_raw_execution}`
  (Bearer); `POST /api/raw-mode` with `{"enabled":bool}` → 200
  `{allow_raw_execution,message}` ("Raw execution disabled. execute_raw
  command is now blocked." / "Raw execution enabled. execute_raw
  command is now available.") and gates `execute_raw` exactly like the
  client toggle (live 2026-12-06: exit 4 refusal while false); any other
  body → 400: `{}` → "Request
  body must contain 'enabled' field.", `{"enabled":"maybe"}` → "'enabled'
  must be a boolean (true/false).", malformed JSON → "Invalid request:
  {parser message}". No body at all is http.sys 411, not a bridge answer.
- Read-only lock — a session flag (config key `read_only`, default
  false; runtime setter `SetReadOnly`; resets on Revit restart like
  raw-mode). While on, the router refuses EVERY command whose handler
  lacks the `IReadOnlyCommand` marker before any handler runs:
  `Command '<name>' is blocked: the bridge is in read-only mode.`
  (client exit 4, logged as a failure). 31 read handlers carry the
  marker (ping, document_info, doc_list, get_units, search_elements,
  check_sheet_bounds, check_viewport_overlaps, and the get_* list
  commands); `execute_raw`, `batch`, every create/modify/delete, the
  doc_* mutators, exports, and view-state commands (`set_active_view`,
  `zoom_to_fit`) have no marker and are blocked — even with raw-mode
  enabled and under `--dry-run`. Routes mirror raw-mode: `GET
  /api/read-only` → `{read_only}` (Bearer); `POST {"enabled":bool}` →
  `{read_only,message}` ("Read-only mode enabled. Write commands are now
  blocked." / "Read-only mode disabled. Write commands are now allowed.");
  `/api/health` carries `read_only`; every CommandDef publishes
  `read_only` (schema). Client: `read-only [--enable | --disable]`
  (builtin, GET when bare). The status window has a second toggle button
  (`Read-only: on/off`, UI\BridgeStatusWindow.cs — the SetReadOnly path
  is sync config, no ExternalEvent). The lock is advisory: any client
  that can run commands can POST it off; it stops a drifting read-only
  agent, not content-driven instruction (live 2026-12-12: enable →
  ping/get_levels exit 0, execute_raw exit 4 blocked, health
  read_only:true, batch exit 4 blocked; disable → execute_raw exit 0).
- Client `configure` sub-commands — only `setup`, `teardown`, `check`,
  `port` (there is no `configure set/get`; anything else → exit 1
  "Unknown configure sub-command"). `configure check` is read-only:
  running instances, installed add-ins per Revit version, a Connectivity
  block (health per instance — it says "(no document)" even with a model
  open; it does not read documents), the data/schema-cache/registry paths
  and a `Client binary` line (path + version, "stale, run 'revit-cli.exe
  skill update'" when the installed copy lags the build);
  `configure port [--json]` prints `5000+(year-2018)*10+1` per version
  with the live port/pid when one is running.
- Instance directory — C# (`Hosting\InstanceRegistry.cs:186-227`, the
  `ResolveInstancesDir` method at `:194-227`):
  `REVIT_CLI_DATA_DIR` → `%LOCALAPPDATA%\revit-cli\instances` →
  `%USERPROFILE%\.revit-cli\instances` → `%APPDATA%\revit-cli\instances`;
  the Go client (`client\internal\client\discovery\cache.go:192-224`)
  agrees on tiers 1-3 and ends at `<exe dir>\.revit-cli` (portable mode)
  instead of `%APPDATA%`.
- Client timeout — the Go client always sends `timeout_seconds`
  (default 120; `client\internal\client\sseclient.go:33,97`), so the
  config's 180 only reaches raw HTTP callers.

## How to get to it (user POV)

"What stops a random localhost process from driving my Revit?" — the
gates; "can I run ad-hoc C#?" — raw mode.

## Driving it with the revit-cli client + raw HTTP

```powershell
# auth probes (no header): see http-protocol.md — public trio 200, protected 401.
# wrong-key path (client side, live 2026-12-03): with REVIT_CLI_DATA_DIR set
# the client reads the key for a --url from <DATA_DIR>\servers\apikey_<host>_<port>.txt
# (127.0.0.1 is folded to "localhost"; NO extra "revit-cli" segment in the
# env-scoped layout — that segment only exists in the default
# %LOCALAPPDATA%\revit-cli\servers layout); plant a junk key in a scratch data dir:
$dd = "$SCRATCH\datadir"; New-Item -ItemType Directory -Force "$dd\servers" | Out-Null
'junk-key-0000000000000000000000000000000000000' | Set-Content "$dd\servers\apikey_localhost_$PORT.txt" -NoNewline
$env:REVIT_CLI_DATA_DIR = $dd
& $cli --url "http://127.0.0.1:$PORT" ping   # exit 2: "Unauthorized. Provide 'Authorization: Bearer <api_key>' header."
#                                            #       "The API key was rejected. Run 'revit-cli configure setup' ..."
# (with NO key file at all the same probe says "No API key is available ..."; the
#  junk key above must flip the message to "was rejected" — that is the proof the
#  path is the one the client reads)
Remove-Item Env:\REVIT_CLI_DATA_DIR         # else the next drives lose the registry discovery too

Run "raw-on" ($U + @("execute_raw","--code","return 6*7;"))
# exit 0, result "42" (always a string) — proves raw is enabled by default (needs a document open)
Run "stdin"  ('return 2+2;' | & $cli @($U + @("execute_raw","--stdin"))) | Out-Null   # result "4" (a string)
Run "mode-query" ($U + @("raw-mode"))                                 # {"allow_raw_execution":true}
Run "mode-off" ($U + @("raw-mode","--disable"))
Run "mode-query-off" ($U + @("raw-mode"))                             # {"allow_raw_execution":false}
Run "raw-refused" ($U + @("execute_raw","--code","return 6*7;"))   # exit 4, refusal message
Run "mode-on"  ($U + @("raw-mode","--enable"))                     # restore the session state
Run "raw-restored" ($U + @("execute_raw","--code","return doc.Title;"))   # exit 0, result = open doc title

# read-only lock cycle (live 2026-12-12):
Run "ro-on"      ($U + @("read-only","--enable"))                       # exit 0, "Read-only mode enabled..."
Run "ro-query"   ($U + @("read-only"))                                  # {"read_only": true}
Run "ro-ping"    ($U + @("ping"))                                       # exit 0 (marker)
Run "ro-levels"  ($U + @("get_levels"))                                 # exit 0 (marker)
Run "ro-raw"     ($U + @("execute_raw","--code","return doc.Title;"))   # exit 4 "...is blocked: the bridge is in read-only mode."
Run "ro-health"  — Invoke-RestMethod "$B/api/health"                    # read_only true
Run "ro-off"     ($U + @("read-only","--disable"))                      # exit 0, "Read-only mode disabled..."
Run "ro-raw2"    ($U + @("execute_raw","--code","return doc.Title;"))   # exit 0 again
& $cli @($U + @("read-only","--enable","--disable"))                    # exit 1, mutually exclusive (zero HTTP)

# read-only configure sub-commands (no --pid needed; they never write):
Run "configure-check" (@("configure","check"))        # instances + add-ins + Connectivity + data paths
Run "configure-port"  (@("configure","port","--json")) # [{version,base_port,port?,pid?}]
Run "configure-nope"  (@("configure","nope"))          # exit 1 "Unknown configure sub-command: nope"

# config reality (read-only; live 2026-11-26):
$cfg = Get-Content "$env:APPDATA\Autodesk\Revit\Addins\<YEAR>\RevitCliBridge\.config\cli_bridge_setting.json" -Raw | ConvertFrom-Json
$cfg.api_key -cmatch '^[A-Za-z0-9_-]{43}$'                                                  # True
(Get-Content "$env:LOCALAPPDATA\revit-cli\instances\revit-<YEAR>-<PID>.json" -Raw | ConvertFrom-Json).api_key -eq $cfg.api_key   # True
$cfg.PSObject.Properties.Name   # live 2026-12-06: allow_raw_execution,api_key,auto_port,enabled,max_command_queue_size,port,timeout_seconds (the six-key build template + api_key)
Invoke-RestMethod "$B/api/auth/status"                                                      # auth_enabled True, scheme Bearer
Invoke-RestMethod "$B/api/raw-mode" -Headers $hdr                                           # {allow_raw_execution}
'{"enabled":false}' | Set-Content "$env:TEMP\rm.json" -NoNewline
Invoke-RestMethod "$B/api/raw-mode" -Method Post -Headers $hdr -ContentType application/json -InFile "$env:TEMP\rm.json"   # allow_raw_execution false
'{}' | Set-Content "$env:TEMP\rm0.json" -NoNewline
& curl.exe -s -w " -> %{http_code}`n" -X POST -H "Authorization: Bearer $key" -H "Content-Type: application/json" --data-binary "@$env:TEMP\rm0.json" "$B/api/raw-mode"
# {"error":"Request body must contain 'enabled' field."} -> 400   ('{"enabled":"maybe"}' -> 400 boolean message)
```

## Gotchas

- `configure check` can print "not installed" for a Revit version whose
  bridge IS running (seen for 2019 and 2022 on 2026-12-02, with the DLL
  present under `%APPDATA%\Autodesk\Revit\Addins\<year>\RevitCliBridge\`)
  — its installed-addins test does not see the harness deploy. Trust the
  Connectivity block, and never "fix" it with `configure setup`.
- `execute_raw` needs an **active document** — a session without one
  fails with "Active document not found." (exit 4); that is not a raw-gate
  refusal.
- Toggling raw-mode mutates session state — every drive that disables it
  must re-enable (or accept the reset on Revit restart).
- Editing the deployed `cli_bridge_setting.json` touches the user's
  install — back it up and restore in cleanup, and prefer `raw-mode`
  over config edits for toggle journeys.
- The stored client key file can resist overwrite ("Access denied"
  until deleted first) — rotate by deleting the file and re-running
  `configure setup`.
- Unsigned-plugin rejection is only provable with an unsigned plugin
  DLL dropped into `CliBridgePlugins\` — the bridge log names the
  rejection; leaving one loaded would be a finding, not a pass.
