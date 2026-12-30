# Auth, raw-mode, and config

## Sub-features

- Auth reality — `EnsureApiKey` generates and persists a key whenever
  `api_key` is null/empty, so Bearer auth is effectively **always on**.
  Scope: every `/api/*` route except `/api/health`, `/api/identity`,
  `/api/auth/status`. One u5 carve-out: `POST
  /api/decisions/{id}/decide` accepts a single-use decision token in
  place of the key, and since PR #367 that bearer must be TOKEN-SHAPED
  (`DecisionToken.IsShaped` `DecisionToken.cs:46-55`,
  `AuthPolicy.AcceptsDecisionToken` `AuthPolicy.cs:47-51`, wired
  at `CliHttpServer.cs:173-190`): only the 43-char URL-safe shape
  reaches the decision registry — any other bearer 401s at the gate
  without burning the failure count; a wrong-shaped key still 401s
  (`AuthPolicy.cs:36-46`). Live 2026-12-21: `Bearer short` on the
  decide path → 401, the real key on `/api/status` → 200. Since PR #367
  `/api/health` answers liveness-only `{status,timestamp,read_only}`
  without the key; `host`, `pending_decisions`, `decision` and, since
  PR #442, `journals` ride
  only with a valid key (`HealthPayload.cs:19-38`,
  `CliHttpServer.cs:1094-1096`; live 2026-12-21 split; live
  2026-12-30: seven keys, `journals` =
  `{data_dir,log_dir,write_failures:{decisions,failures,operations,
  log}}`). Request bodies
  decode as UTF-8 unless a Content-Type charset names another encoding
  (PR #366, `BodyEncoding.cs:19-28` wired at `HttpIo.cs:69`).
  Live 2026-12-19: `/api/host` and
  `/api/decisions` answered 401 without a key (not public). The key is
  43 chars (`[A-Za-z0-9_-]`, 32 random
  bytes URL-safe Base64). It is written BOTH to the instance registry
  file (how the client auto-discovers it) and to
  `<addins>\<year>\RevitCliBridge\.config\cli_bridge_setting.json`
  (atomic write); when that persistence FAILS the key is still used for
  the session only, with a WARN (`CliBridgeConfig.cs:469-485`, the WARN
  at `:482-484`). A reload that reads an empty `api_key` logs
  `config_api_key_carried_over` and keeps the session key
  (`CliBridgeConfig.cs:347-351`, the event at `:349`). A wrong
  key → 401 + `WWW-Authenticate: Bearer`; the
  client prints key-sync guidance (`configure setup`) and exits 2 on
  execute paths; `status` and `task` answer the 401 with exit 1, while
  `health` is public and exits 0 even with a bad key (live 2026-12-06;
  since PR #367 a bad key on `health` means a liveness-only body — the
  keyed host state needs the RIGHT key).
  `task answer` is the exception: its 401 (and a 503) exits 2
  (`client\internal\client\builtin\system.go:208-209`, `ExitConnect = 2`
  at `sseclient.go:26`; source-read, not driven live this pass).
  Client key precedence (`client\internal\client\auth\auth.go:98-126`):
  the disk file
  `%LOCALAPPDATA%\revit-cli\servers\apikey_<host>_<port>.txt` first
  (127.0.0.1 folds to localhost), then the registry `api_key` of the
  alive instance, else the client sends no header. Live 2026-12-13,
  with junk in that file: `ping` exits 2 with "Unauthorized. Provide
  'Authorization: Bearer <api_key>' header. The API key was rejected.
  Run 'revit-cli configure setup' to re-sync keys, or restart Revit if
  you just updated the bridge add-in."; `health` exits 0.
- Raw execution gate — `execute_raw` (aliases `raw_exec`, `eval`) is
  enabled by default (`allow_raw_execution: true` in code AND shipped
  config); `raw-mode --disable` / `--enable` toggles it in-memory for the
  session (resets on Revit restart). Refusal is a normal failed command
  (client exit 4, message "Raw execution is disabled. Set
  'allow_raw_execution: true' in cli_bridge_setting.json to enable.").
  A NON-dry-run `execute_raw` is NOT destructive any more: PR #394
  (merged cf8741b, 2026-12-28) removed the handler's
  `IDestructiveCommand` marker, so the class is `BridgeCommandBase`
  only (`Handlers\Raw\ExecuteRawHandler.cs:20-26` at d5f156a) and the
  router's gate (`CommandRouter.cs:292-293`) never sees it — a raw run
  answers immediately, with no decision, no `waiting_for_user` and no
  `destructive_gate` line (live 2026-12-28: `return 6*7;` answered
  exit 0 in one round trip while `GET /api/decisions` stayed empty and
  the log gained zero `destructive_gate` lines; the destructive
  journeys now live on `delete_element`, `doc_close` and
  `doc_save_as`, see decisions-and-holds.md). Historical, no longer
  reproducible: on 2026-12-20 an unanswered raw decision ended the
  task `not_started` with exit 4 "Command 'execute_raw' was not
  allowed in time: the decision expired unanswered. Decision d_…."
  (`error_code decision_expired`). `--dry-run` still compiles only:
  exit 0, `data.dry_run true`, message "[DRY-RUN] Code compiled
  without errors. Nothing was executed." (live 2026-12-20 and
  2026-12-28).
- Plugin trust — unsigned third-party DLLs in `CliBridgePlugins\` are
  rejected unless `allow_unsigned_plugins: true`; `trusted_publishers`
  restricts to known subjects when set. The rejection is a WARN
  `plugin_rejected_unsigned dll=<file> reason="unsigned and
  allow_unsigned_plugins is false"` logged before "CLI Bridge enabled
  on port", and the bridge still starts (live 2026-12-30: an empty
  `csc /target:library` class dropped into the plugins folder read
  exactly that line after a relaunch). Revit itself pops a
  "Security - Unsigned Add-In" dialog for the unsigned bridge add-in
  on every fresh launch — the dialog sweep answers "Load Once"
  (SKILL.md launch section).
- Config keys — 20 keys at this head
  (`bridge\RevitCliBridge\CliBridge\Models\CliBridgeConfig.cs:55-227`;
  PR #336 added no key (no ledger location or retention key); u5 added
  four: `hang_threshold_seconds` (`:98-99`, default 60),
  `dialog_wait_seconds` (`:108-109`, default 15),
  `decision_ttl_seconds` (`:117-118`, default 300) and `notify_command`
  (`:126-127`, default `""` — `DefaultNotifyCommand` at `:49`, applied
  at `:242`); a `RollbackOnFailures` property stays
  `[JsonIgnore]`), with
  defaults: `schema_version` (string, null; declared at lines
  55-56, unread by handlers — the reload coordinator READS and DIFFS
  it, `ConfigReloadCoordinator.cs:248,315`, which is how it lands in
  the restart-only set below), `enabled` true, `port` 5000, `auto_port`
  true,
  `default_timeout_seconds` 180 (`CliBridgeConfig.cs:236`; a request may
  override it per command with its `timeout_seconds` field, and a value
  of 0 or less answers 400 `Invalid request: 'timeout_seconds' must be
  greater than 0.` before any task exists, `RevitCommandInput.cs:46-49`;
  a `default_timeout_seconds` of 0 in the config is NOT refused: every
  request without its own field then times out at once — live
  2026-12-18, a sync `ping` answered HTTP 200 `{status:"error",
  message:"Revit API execution timed out."}` and its request id was
  released, `CliHttpServer.cs:494-500`, `TaskStateMachine.cs:159-165`,
  `RequestId = null` at `:165`),
  `max_command_queue_size` 100 (→ 429), `task_retention_seconds` 900
  (completed tasks only; failed/timeout retention is fixed 3600 s),
  `allow_raw_execution` true, `read_only` false,
  `require_expected_document` false (PR #289), `warning_policy`
  `"suppress"` (PR #299; see "Write gates and the warning policy"),
  `max_request_body_size_bytes` 10485760 (→ 413), `max_page_size_bytes`
  4194304 (see "Paging budget"), `api_key` null, `allow_unsigned_plugins`
  false, `trusted_publishers` null, `hang_threshold_seconds` 60,
  `dialog_wait_seconds` 15, `decision_ttl_seconds` 300,
  `notify_command` `""` — an empty string, not null (`:49`, `:241`;
  null or empty both turn the hook off, `:120-125`). There is no
  `host` key. `port` is
  the listener port when `auto_port` is false or the version is unknown,
  and the fallback when all ten range ports are busy, and if that port
  is busy too the listener binds a random EPHEMERAL port
  (`PortAllocator.cs:60-68`) — the final tier of the chain. The deployed
  base port is `5000+(year-2018)*10+1`
  (`bridge\RevitCliBridge\CliBridge\Hosting\CliBridgeStateManager.cs:179-181`,
  formula at `PortAllocator.cs:25-28`, range scan
  `PortAllocator.cs:38-58` at main 2dcd7ae; since PR #429 the scan
  probes through an injectable `isPortAvailable` that defaults to the
  loopback bind, source-read, not driven live). The config
  HOT-RELOADS: a FileSystemWatcher
  detector with a 250 ms trailing debounce
  (`ConfigReloadCoordinator.cs:85-89`, the default at `:21`;
  `config_watch_started detector=fsw
  debounce_ms=250`) re-reads the file into an immutable snapshot off the
  Revit thread, so every live key takes effect without a restart — each
  reload logs `config_reloaded generation=N thread=T revit_thread=False
  changed=<keys> overrides=<keys>` (live 2026-12-16: generations 1-13 in
  one session, every reload ~300 ms after the file write). Four
  restart-only keys keep their startup values and log
  `config_key_deferred key=<key> reason=restart_required`
  (`bridge\RevitCliBridge\CliBridge\Hosting\ConfigReload\ConfigReloadCoordinator.cs:248-251`):
  `schema_version`, `enabled`, `api_key`, `allow_unsigned_plugins`. A
  parse failure logs
  `config_reload_failed generation=N reason=parse_failed` and the last
  good snapshot keeps answering — live 2026-12-16: `ping` exit 0 while
  the file held broken JSON — and the failed attempt still consumes the
  generation number. Deleting the file falls back to the defaults. The
  legacy `timeout_seconds` key renames on load with a WARN
  (`CliBridgeConfig.cs:372-382`, the WARN at `:378`; live `config_key_renamed key=timeout_seconds
  use=default_timeout_seconds`). Live 2026-12-19, one session: the
  legacy `"timeout_seconds": 100` → `config_reloaded generation=3 …
  changed=-` (renamed with that WARN; 100 was already the live value —
  the diff is before/after, `ConfigReloadCoordinator.cs:301`);
  `"enabled": false` → `config_key_deferred key=enabled
  reason=restart_required` then `config_reloaded generation=4 …
  changed=-`; `"warning_policy": "rollback"` → `config_reloaded
  generation=5 … changed=warning_policy`; `max_command_queue_size`
  reloads live as well (`changed=max_command_queue_size`, and a 429
  followed in the same session); after the read-only and raw-mode
  toggles every line carried `overrides=read_only,allow_raw_execution`;
  the byte-identical restore → generation 6. Runtime overrides
  (`read_only`, `allow_raw_execution`) survive reloads — live
  2026-12-16: the read-only
  lock stayed on across a reload, visible as
  `overrides=allow_raw_execution,read_only` on every reload line until
  the settings window's Reset-to-default cleared the list. The instance
  registry keeps the START-TIME `default_timeout_seconds`
  (`CliBridgeStateManager.cs:262`): reloads do not republish it, so a
  client started later still waits per the value from bridge start
  (live 2026-12-16: registry stayed 180 across 100 and 150 reloads). No
  environment variable overrides any bridge key: the bridge reads only
  `REVIT_CLI_DATA_DIR`, `LOCALAPPDATA` and `USERPROFILE`, and only to
  resolve the shared data root (`CliBridge\CliDataDirectory.cs:23-56`,
  the `Resolve` cascade) — which since PR #336 holds three folders, not
  one: `instances\` (reached from `InstanceRegistry.cs:193-194`),
  `operations\` (the append-only operation ledger, one
  `<yyyy-MM-dd>.jsonl` day file per local day,
  `Operations\OperationLedger.cs:28-29` and `:172-173`, 30-day
  retention at `:21`, no config key) and `failures\` (the failure
  journal, `FailureJournal.cs:30`). A scratch `REVIT_CLI_DATA_DIR`
  captures all three.
- Startup ledger pass (PR #336) — every bridge enable (`StartBridge`,
  from Initialize at `CliBridgeStateManager.cs:105` and from the Toggle
  re-enable at `:146-152`) marks each ledger operation that was still open
  as lost and appends its `lost`/`unknown` line
  (`TaskRegistry.MarkLostOnStartup`, `Tasks\TaskRegistry.cs:221-239`,
  called at `CliBridgeStateManager.cs:206` and `:369-382`), logs WARN
  `operation_ledger_marked_lost count=N` (when N > 0) BEFORE "CLI
  Bridge enabled on port", then purges day files older than 30
  days; any failure there logs WARN
  `operation_ledger_startup_failed` and the listener still starts. Live
  2026-12-19: `count=1` for one open line planted before a relaunch.
  `TaskRegistry.Ledger` defaults to `OperationLedger.Default`
  (`TaskRegistry.cs:23`). The ledger itself starts in `StartBridge`,
  not in `BridgeApp`: PR #336's +25 lines there are
  `DocumentChanged += OnDocumentChanged` →
  `WriteReceiptCapture.RecordChange` (`BridgeApp.cs:38`, `:111-124`;
  detached at `:90`), which feeds the write receipt's
  created/deleted/modified ids.
- Config validation. Three keys are normalized at load
  (`ValidateSizeLimits` `CliBridgeConfig.cs:402-421` and
  `ValidateWarningPolicy` `:431-448`, both reached from `LoadFromFile`
  `:340-353`; PRs #290 and #299), each
  with a WARN line
  `config_value_invalid key=<key> value=<value> fallback=<default>`:
  `max_page_size_bytes` or `max_request_body_size_bytes` of 0 or less
  falls back to 4194304 or 10485760, and a `warning_policy` that is
  neither `suppress` nor `rollback` (case-insensitive) resolves to
  `rollback` (PR #303; live 2026-12-15: `rollbak` logged
  `key=warning_policy value=rollbak fallback=rollback` and the session
  behaved as rollback). A null, empty or whitespace `warning_policy` is
  the default, `suppress`, set silently (the 2026-12-14 build resolved a
  misspelling to `suppress`).
  Seven integer settings carry a minimum and are REFUSED, not
  replaced: `port`, `default_timeout_seconds`, `max_command_queue_size`,
  `task_retention_seconds`, `hang_threshold_seconds` and
  `decision_ttl_seconds` at 1 or greater, `dialog_wait_seconds` at 0 or
  greater (0 legally holds nothing). A value below the minimum throws
  `ArgumentException` naming the key, the minimum and the value: the
  first load fails with it, and a reload answers
  `config_reload_failed generation=N reason=parse_failed error="Setting
  'dialog_wait_seconds' must be 0 or greater. Got '-1'."` while the
  last good file stays live (live 2026-12-22 on build 98B5930F; the
  hang-threshold and decision-ttl fallback validators are deleted —
  `ValidateHangThreshold`/`ValidateDecisionTtl` no longer exist, the
  minimums replaced them; the minimums live in
  `CliBridgeConfig.cs:281-290` with `RefuseBelowMinimum` `:299-309`).
  Every other key is deserialized as written. Source-read:
  `max_command_queue_size` of 0 or less always answers 429.
  The refusals are a wrong JSON type, invalid
  JSON, or an integer setting below its minimum: the exception escapes
  Initialize and `BridgeApp.cs:81-85` shows
  "Failed to start: " with no listener.
- Paging budget. `max_page_size_bytes` (long, 4194304) is in no shipped
  template. The repo copy
  `bridge\RevitCliBridge\.config\cli_bridge_setting.json` has 10 keys
  (adding `require_expected_document` and `warning_policy`),
  `build.ps1:141-149` writes 6, and the client's `configure setup`
  writes 8 (`client\internal\client\builtin\configure.go:517-526`). It
  is documented in `bridge\README.md:59,78`,
  `bridge\docs\api-reference.md:685,707`, `bridge\docs\commands.md:65`
  and `bridge\docs\testing.md:44`. Live 2026-12-13: after the
  feat/240-byte-budget-per-page stack build the deployed file held eight
  keys (`allow_raw_execution`, `api_key`, `auto_port`, `enabled`,
  `max_command_queue_size`, `max_request_body_size_bytes`, `port`,
  `timeout_seconds`). The key was added by hand before launch as 2400,
  and `schema get_views` then printed "Maximum number of results in one
  page. Default 500, maximum 5000. A page larger than 2400 bytes of JSON
  is cut and answers has_more true." The key hot-reloads like every live
  key (live 2026-12-16: writing 2400 into the deployed file reloaded
  within ~300 ms, `schema get_views` printed the 2400 text immediately —
  the schema cache is invalidated on every reload — and `get_views
  --limit 100` answered 24 of 43 rows with has_more true; removing the
  key restored the full page, 43 of 43).
- Deploy key preservation — `build.ps1 -Deploy` (and `configure setup`)
  read the deployed `api_key` before overwriting the config and re-add
  it; **every other key resets to the template**. The template a build
  deploys is the per-version file `build.ps1` generates into `dist` —
  SIX keys (`enabled`, `port` = the base port, `auto_port`,
  `default_timeout_seconds`, `max_command_queue_size`,
  `allow_raw_execution`; `build.ps1:141-149`) with no `schema_version`;
  the repo copy under `bridge\RevitCliBridge\.config\` (ten keys incl.
  `schema_version`, `require_expected_document` and `warning_policy`)
  is overwritten in `dist` by it. So a
  verification deploy loses custom `default_timeout_seconds`/`allow_raw_execution`
  edits and also drops `max_page_size_bytes`, `read_only`,
  `task_retention_seconds`, `allow_unsigned_plugins`,
  `trusted_publishers`, `require_expected_document` and `warning_policy`
  (source-read: none of the seven is in the six-key template): the live 2026-12-06 deployed file was exactly those six +
  `api_key`; live 2026-12-20 the deployed file held eight keys — the
  six template keys + `max_request_body_size_bytes` + `api_key` (43
  chars, preserved by the deploy), the set `configure setup` writes
  (`configure.go:517-526`). A manual `robocopy /MIR /XF cli_bridge_setting.json` keeps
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
  {parser message}" (through `ErrorSanitizer` since PR #288: a path in
  the parser message collapses to its basename). No body at all is http.sys 411, not a bridge answer.
- Read-only lock — a session flag (config key `read_only`, default
  false; runtime setter `SetReadOnly`; resets on Revit restart like
  raw-mode). While on, the router refuses EVERY command whose handler
  lacks the `IReadOnlyCommand` marker before any handler runs:
  `Command '<name>' is blocked: the bridge is in read-only mode.`
  with top-level `outcome:"not_started"` (PR #333; live 2026-12-18 for
  `execute_raw` and `zoom_to_fit`: exit 4, the task row reading the
  same outcome; live 2026-12-20 for `create_wall`: exit 4, the same
  message, `outcome "not_started"`; since PRs #377/#378 the refusal
  carries `error_code:"read_only"`, the CANONICAL units echo, and
  journals outcome `refused` in the failure journal with the refusal
  text (no-units + "journals nothing" live 2026-12-17/20; issue #362
  adjacent behavior closed; live 2026-12-22 for `create_wall` under the
  lock: exit 4 with echo + a `refused` record, while
  `get_levels --limit 1` passed under the lock with its units echo);
  client exit 4 — but the task keeps its `accepted`
  ledger line and ends `pending` → `failed` with outcome `not_started`
  in `operations\*.jsonl` (the arrival written at
  `TaskRegistry.cs:66`). A handler-RETURNED error IS journaled in the
  failure journal: the raw-mode refusal "Raw execution is disabled. Set
  'allow_raw_execution: true' in cli_bridge_setting.json to enable."
  (exit 4, units echo present) landed as a `failed` record under
  `suppress` (live 2026-12-19, seq 102). It is the FOURTH gate, after
  `ParamValidator.Validate`, `document_mismatch` and
  `require_expected_document`'s
  `document_unconfirmed` (`CommandRouter.cs:228-236`, `:251-257`,
  `:259-270`, `:272-274`): with both keys
  on, an unpinned write answers the expected_document refusal, and the
  same write pinned with `--expect-document` meets the lock (live
  2026-12-14). Since PR #378 the gate ALSO re-reads `read_only` once
  after a decision wait: flip the lock on while a destructive decision
  is pending, allow, and the approved write is refused "the bridge
  entered read-only mode while the decision was pending"
  (`CommandRouter.cs:360-363`; live 2026-12-22 on `delete_element`).
  31 read handlers carry the
  marker (ping, document_info, doc_list, get_units, search_elements,
  check_sheet_bounds, check_viewport_overlaps, and the get_* list
  commands); `execute_raw`, `batch`, every create/modify/delete, the
  doc_* mutators, exports, view-state commands (`set_active_view`,
  `zoom_to_fit`) and `select_elements` have no marker and are blocked —
  even with raw-mode enabled and under `--dry-run`. `select_elements`
  is the one paged command without the marker, so the lock blocks its
  read half too: `select_elements --limit 1` and `select_elements
  --element_ids 198694` both exit 4 under the lock (live 2026-12-13).
  Routes mirror raw-mode: `GET
  /api/read-only` → `{read_only}` (Bearer); `POST {"enabled":bool}` →
  `{read_only,message}` ("Read-only mode enabled. Write commands are now
  blocked." / "Read-only mode disabled. Write commands are now allowed.");
  `/api/health` carries `read_only`; every CommandDef publishes
  `read_only` (schema). Client: `read-only [--enable | --disable]`
  (builtin, GET when bare). The settings window (the VS Code-style panel
  the ribbon button — named `Setting` at launch (PR #317), renamed
  `Settings` and kept enabled with no document by PR #374,
  `BridgeApp.cs` / `ToggleBridgeCommand.cs` — toggles,
  `BridgeStatusWindow.cs`) exposes
  read-only as a checkbox row — the SetReadOnly path is sync config, no
  ExternalEvent — and the runtime override survives config reloads
  (sticky; live 2026-12-16). The lock is advisory: any client
  that can run commands can POST it off; it stops a drifting read-only
  agent, not content-driven instruction (live 2026-12-12: enable →
  ping/get_levels exit 0, execute_raw exit 4 blocked, health
  read_only:true, batch exit 4 blocked; disable → execute_raw exit 0 —
  raw is ungated since PR #394, so that exit 0 is immediate (live
  2026-12-28: with the lock on, `execute_raw` answered exit 4
  `error_code read_only`, `outcome not_started` while `get_levels`
  still exited 0; with the lock off it exited 0 with no decision
  involved);
  live 2026-12-20 the lock cycle re-proved `read-only --enable` →
  `{"read_only": true, "message": "Read-only mode enabled. Write
  commands are now blocked."}` and `--disable` → `{"read_only": false,
  "message": "Read-only mode disabled. Write commands are now
  allowed."}`).
- Write gates and the warning policy (PRs #289 and #299; neither key
  has a runtime setter, and both RELOAD LIVE — they are in the reload
  diff, `ConfigReloadCoordinator.cs:308-309`; source-read, the live
  reload journey covered `default_timeout_seconds`/`max_page_size_bytes`
  instead) —
  `require_expected_document: true` refuses, BEFORE any handler, every
  command whose handler is neither `IReadOnlyCommand` nor
  `IDocumentEstablishingCommand` (only `doc_open` carries the latter)
  when the request names no `expected_document`: exit 4 `Command
  '<name>' modifies the document but the request named no
  expected_document. Pass --expect-document <title or path> from
  document_info, or set require_expected_document to false.` plus a
  WARN `document_unconfirmed` line; a set expectation that misses answers
  the `document_mismatch` refusal first, also with
  `outcome:"not_started"` (`Abstractions/CommandResponse.cs:194-203`; live
  2026-12-18: exit 4, `document_mismatch{expected,actual_title,
  actual_path}` and the outcome on one error). Live 2026-12-14 on a
  scratch rac copy titled `model`: no-flag `create_wall`, `select_elements
  --limit 1` (its read half has no marker), `doc_close` and
  `execute_raw` were refused (5 `document_unconfirmed` lines with the
  read-only case below), `--expect-document nope.rvt` answered the
  mismatch, `doc_open` and `get_levels` passed, `--expect-document
  model` passed. `warning_policy: "rollback"` makes the failure
  preprocessor record every failure and roll the transaction back
  instead of deleting the warning: the command answers exit 4 `Rolled
  back by warning_policy=rollback: N warning(s): <texts>` (distinct
  texts joined with ` | `, an Error-severity text prefixed `Error:`)
  with top-level `outcome:"rolled_back"`
  (`Abstractions/CommandResponse.cs:132-139`;
  live 2026-12-18),
  with no `data`, no `units` echo, HTTP 500 on the sync path, and a
  `command_executed` line with `status=error warnings=0 …
  rollback_failures=N rollback_texts=…`. Live 2026-12-14: `create_wall`
  0,0→1000,0 on Level 1 (it overlaps an existing wall) answered in
  768 ms with `Highlighted walls overlap. …` and the wall count stayed
  56; a clean wall committed (exit 0, units echo intact); the same
  overlapping wall with `--dry-run` answered a dry-run success; an
  `execute_raw` that posts `RoomNotEnclosed` through
  `t.ConfigureFailureHandling()` was rolled back too. The options set
  `SetClearAfterRollback(true)` under this policy: without it Revit
  2019 blocks `Commit()` on a modal warning dialog (the #284 probe
  waited 521 s for a Cancel). Default `suppress` keeps today's
  behavior. Only failures the command raises roll a write back: Revit
  did not post an existing warning pair again when the command touched
  its element (live 2026-12-15 on golden_nugget with 179 warnings:
  moving wall 1091122 (overlap), opening 1620601 (cuts its host) and
  instance 1371697 (identical in place) committed with
  `rollback_failures=0`; moving door 1172660 raised two NEW warnings and
  rolled back with 6 messages, 2 distinct texts; a parameter write on a
  warned analytical element committed). Other Revit versions were not
  measured. An rvt-mcp style baseline (definition guid + element-id
  subset from `Document.GetWarnings()`) was prototyped on this build
  family and fired in none of these cases, so the bridge ships none.
- Client `configure` sub-commands — only `setup`, `teardown`, `check`,
  `port` (there is no `configure set/get`; anything else → exit 1
  "Unknown configure sub-command"). `configure check` is read-only:
  running instances, installed add-ins per Revit version, a Connectivity
  block (health per instance — it says "(no document)" even with a model
  open; it does not read documents), the data/schema-cache/registry
  paths, a `Log directory:` line (since PR #443, fed from the keyed
  health's `journals.log_dir`, printed only when the bridge reports
  one) plus a `journal write failures: decisions N failures N
  operations N log N` line only when any counter is positive
  (`configure.go:236-261`; live 2026-12-30: the `Log directory:` line
  present and no failures line while every counter is 0), and a
  `Client binary` line (path + version, "stale, run 'revit-cli.exe
  skill update'" when the installed copy lags the build);
  `configure port [--json]` prints `5000+(year-2018)*10+1` per version
  with the live port/pid when one is running.
- Instance directory — C# (`CliBridge\CliDataDirectory.cs:23-56`, the
  `Resolve` method, reached from `Hosting\InstanceRegistry.cs:193-194`
  which appends `instances`):
  `REVIT_CLI_DATA_DIR` → `%LOCALAPPDATA%\revit-cli\instances` →
  `%USERPROFILE%\.revit-cli\instances` → `%APPDATA%\revit-cli\instances`;
  the Go client (`client\internal\client\discovery\cache.go:196-202`
  for the tier comment, `:203-229` for `DataDir`) agrees on tiers 1-3
  and ends at `<exe dir>\.revit-cli` (portable mode) instead of
  `%APPDATA%`.
- Request id (PR #336) — a repeated `X-Request-Id` answers the kept
  task instead of running again (`request_dedup`,
  `Transport\CliHttpServer.cs:430-436`, the SSE twin
  `SseExecuteHandler.cs:119`). After a restart
  `GET /api/task?request_id=<id>` rebuilds from the ledger
  (`Tasks\TaskRegistry.cs:93-102` →
  `Operations\OperationLedger.cs:126-140`) → 200 `status:"lost"`,
  `outcome:"unknown"`, result message "Revit restarted while the
  command was open. Its outcome is unknown."; a resend with that id
  replays the snapshot (exit 0) instead of running.
  `POST /api/task/{id}/skip` (`TaskRegistry.cs:52-55`) is covered in
  sse-and-tasks.md.
- Client timeout — the Go client sends no `timeout_seconds` field unless
  `--timeout` is passed (`client\internal\client\sseclient.go:47-52`, the
  payload line at `:197-198`) and
  otherwise waits for the registry's `default_timeout_seconds`, falling
  back to 120 s when the field is absent (`InstanceRegistry.cs:55`,
  fallback `sseclient.go:34`; old bridges publish no such field). The
  registry value is the START-TIME one — a config reload never
  republishes it.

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
# key precedence (client\internal\client\auth\auth.go:98-126): disk key file first, then the
# registry api_key of the alive instance, else no header. Live 2026-12-13, default layout: back up
# the real key file, plant junk, restore byte for byte (never leave junk in the user's file):
$kf = "$env:LOCALAPPDATA\revit-cli\servers\apikey_localhost_$PORT.txt"; $bk = [IO.File]::ReadAllBytes($kf)
try {
  [IO.File]::WriteAllText($kf, 'junk-key-0000000000000000000000000000000000000')   # Set-Content is refused there by the agent harness
  Run "junkkey-ping"   ($U + @("ping"))    # exit 2 "Unauthorized. Provide 'Authorization: Bearer <api_key>' header. The API key was rejected. Run 'revit-cli configure setup' to re-sync keys, or restart Revit if you just updated the bridge add-in."
  Run "junkkey-health" ($U + @("health"))  # exit 0
} finally { [IO.File]::WriteAllBytes($kf, $bk) }
# the 401 text depends on the path (client\cmd\revit-cli\main.go:369-370; live 2026-12-13): a
# dynamic command with NO cache file -> exit 2 "The bridge at http://localhost:5011 rejected the
# API key (401). Run 'revit-cli configure setup' to re-sync keys, or restart Revit if you just
# updated the bridge add-in."; `schema get_views` -> exit 1 "Cannot fetch command schema from bridge."

Run "raw-on" ($U + @("execute_raw","--code","return 6*7;"))
# exit 0, data.result is the JSON NUMBER 42 (PR #405, merged d5f156a: the result is serialized
# to JSON — strings stay strings, null stays null, numbers stay numbers, an ElementId is its
# integer value, an Element is { id, name, category }, any other Revit object is
# { "type": "<full name>" } and is never walked; live 2026-12-28: `return 6*7;` -> 42,
# `return doc;` -> {"type":"Autodesk.Revit.DB.Document"}); needs a document open
# execute_raw is NOT destructive any more (PR #394 merged cf8741b; ExecuteRawHandler is
# BridgeCommandBase only): it answers IMMEDIATELY with no decision and no destructive_gate
# line (live 2026-12-28: zero decisions raised, zero gate lines). Historical, gone: the task
# used to park on a decision and read exit 0 only after `decide <id> allow_once`; unanswered
# -> exit 4 "Command 'execute_raw' was not allowed in time: the decision expired unanswered. Decision d_…"
# (live 2026-12-20); `execute_raw --dry-run --code ...` still compiles only -> exit 0, data.dry_run true,
# "[DRY-RUN] Code compiled without errors. Nothing was executed." (live 2026-12-20 and 2026-12-28)
Run "stdin"  ('return 2+2;' | & $cli @($U + @("execute_raw","--stdin"))) | Out-Null   # result 4 (a number)
Run "mode-query" ($U + @("raw-mode"))                                 # {"allow_raw_execution":true}
# raw-mode texts live 2026-12-13, re-proven live 2026-12-20 (bare `raw-mode` answers
# {"allow_raw_execution": true} / {"allow_raw_execution": false}; --enable adds
# "message": "Raw execution enabled. execute_raw command is now available."; --disable adds
# "message": "Raw execution disabled. execute_raw command is now blocked."):
Run "mode-off" ($U + @("raw-mode","--disable"))                    # {"allow_raw_execution": false, "message": "Raw execution disabled. execute_raw command is now blocked."}
Run "mode-query-off" ($U + @("raw-mode"))                             # {"allow_raw_execution":false}
Run "raw-refused" ($U + @("execute_raw","--code","return 6*7;"))   # exit 4 "Raw execution is disabled. Set 'allow_raw_execution: true' in cli_bridge_setting.json to enable."
#   (live 2026-12-28: the refusal is IMMEDIATE — no decision, no gate wait)
Run "mode-on"  ($U + @("raw-mode","--enable"))                     # "Raw execution enabled. execute_raw command is now available."
Run "raw-restored" ($U + @("execute_raw","--code","return 6*7;"))  # exit 0, data.result 42 (number) immediately; needs an open document (exit 4 without one)

# read-only lock cycle (live 2026-12-12):
Run "ro-on"      ($U + @("read-only","--enable"))                       # exit 0, "Read-only mode enabled..."
Run "ro-query"   ($U + @("read-only"))                                  # {"read_only": true}
Run "ro-ping"    ($U + @("ping"))                                       # exit 0 (marker)
Run "ro-levels"  ($U + @("get_levels"))                                 # exit 0 (marker)
Run "ro-raw"     ($U + @("execute_raw","--code","return doc.Title;"))   # exit 4 "...is blocked: the bridge is in read-only mode."
Run "ro-wall"    ($U + @("create_wall","--start-x","0","--start-y","0","--end-x","5000","--end-y","0","--level-id","<LEVEL_ID>"))   # exit 4 "Command 'create_wall' is blocked: the bridge is in read-only mode."; since PRs #377/#378 the body carries "outcome": "not_started", "error_code": "read_only" and the CANONICAL units echo, and the journal gains a "refused" record (no units key live 2026-12-13; live 2026-12-22; every blocked command, `CommandRouter.cs:288-290` then `:304-310`)
Run "ro-health"  — Invoke-RestMethod "$B/api/health"                    # read_only true
Run "ro-off"     ($U + @("read-only","--disable"))                      # exit 0, "Read-only mode disabled..."
Run "ro-raw2"    ($U + @("execute_raw","--code","return doc.Title;"))   # exit 0 again, immediately (raw is ungated since PR #394)
& $cli @($U + @("read-only","--enable","--disable"))                    # exit 1, mutually exclusive (zero HTTP)
# read-only over raw HTTP (live 2026-12-13): the body field is 'enabled', not 'read_only'
'{"read_only":true}' | Set-Content "$env:TEMP\ro0.json" -NoNewline
& curl.exe -s -w " -> %{http_code}`n" -X POST -H "Authorization: Bearer $key" -H "Content-Type: application/json" --data-binary "@$env:TEMP\ro0.json" "$B/api/read-only"
# {"error":"Request body must contain 'enabled' field."} -> 400
'{"enabled":true}' | Set-Content "$env:TEMP\ro1.json" -NoNewline
Invoke-RestMethod "$B/api/read-only" -Method Post -Headers $hdr -ContentType application/json -InFile "$env:TEMP\ro1.json"   # {"read_only": true, "message": "Read-only mode enabled. Write commands are now blocked."}
Invoke-RestMethod "$B/api/health"                                                                     # read_only true
Run "ro-off-http" ($U + @("read-only","--disable"))                                                   # restore: writes allowed again

# read-only configure sub-commands (no --pid needed; they never write):
Run "configure-check" (@("configure","check"))        # instances + add-ins + Connectivity + data paths
Run "configure-port"  (@("configure","port","--json")) # [{version,base_port,port?,pid?}] live 2026-12-13: 2019 = base_port 5011 + live port/pid; 2020 to 2024 = base_port-only rows
Run "configure-nope"  (@("configure","nope"))          # exit 1 "Unknown configure sub-command: nope"

# config reality (read-only; live 2026-11-26):
$cfg = Get-Content "$env:APPDATA\Autodesk\Revit\Addins\<YEAR>\RevitCliBridge\.config\cli_bridge_setting.json" -Raw | ConvertFrom-Json
$cfg.api_key -cmatch '^[A-Za-z0-9_-]{43}$'                                                  # True
(Get-Content "$env:LOCALAPPDATA\revit-cli\instances\revit-<YEAR>-<PID>.json" -Raw | ConvertFrom-Json).api_key -eq $cfg.api_key   # True
$cfg.PSObject.Properties.Name   # live 2026-12-06: allow_raw_execution,api_key,auto_port,enabled,max_command_queue_size,port,timeout_seconds (the six-key build template + api_key); live 2026-12-13 after the paging stack build: eight keys, adding max_request_body_size_bytes; live 2026-12-20: eight keys — allow_raw_execution, auto_port, default_timeout_seconds, enabled, max_command_queue_size, max_request_body_size_bytes, port + api_key (43 chars, preserved by the deploy)
Invoke-RestMethod "$B/api/auth/status"                                                      # auth_enabled True, scheme Bearer
Invoke-RestMethod "$B/api/raw-mode" -Headers $hdr                                           # {allow_raw_execution}
'{"enabled":false}' | Set-Content "$env:TEMP\rm.json" -NoNewline
Invoke-RestMethod "$B/api/raw-mode" -Method Post -Headers $hdr -ContentType application/json -InFile "$env:TEMP\rm.json"   # allow_raw_execution false
'{}' | Set-Content "$env:TEMP\rm0.json" -NoNewline
& curl.exe -s -w " -> %{http_code}`n" -X POST -H "Authorization: Bearer $key" -H "Content-Type: application/json" --data-binary "@$env:TEMP\rm0.json" "$B/api/raw-mode"
# {"error":"Request body must contain 'enabled' field."} -> 400   ('{"enabled":"maybe"}' -> 400 boolean message)

# config hot reload (live 2026-12-16): edit the deployed file, poll the daily log.
# Back the file up first and restore it AFTER stopping Revit (the restore itself
# is a reload trigger while the watcher runs).
$cfgPath = "$env:APPDATA\Autodesk\Revit\Addins\<YEAR>\RevitCliBridge\.config\cli_bridge_setting.json"
$log = "$env:LOCALAPPDATA\RevitCliBridge\Logs\cli_bridge_$(Get-Date -Format yyyy-MM-dd).log"
$cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
$cfg.timeout_seconds = 100                                   # the LEGACY name still renames on load
$cfg | ConvertTo-Json -Depth 10 | Set-Content $cfgPath -NoNewline
# within ~300 ms: "config_reloaded generation=N thread=T revit_thread=False changed=default_timeout_seconds overrides=..."
#   the instance registry does NOT change — it keeps the start-time value.
$cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json; $cfg.enabled = $false
$cfg | ConvertTo-Json -Depth 10 | Set-Content $cfgPath -NoNewline
# "config_key_deferred key=enabled reason=restart_required" and the bridge keeps serving (health ok).
'{"broken json"' | Set-Content $cfgPath -NoNewline
# "config_reload_failed generation=N reason=parse_failed ..." and commands still answer
# from the last good snapshot (ping exit 0); the failed attempt consumed generation N.
# A live value journey: write max_page_size_bytes 2400 -> schema get_views prints the
# 2400 text and get_views --limit 100 answers a cut page (24 of 43, has_more true);
# removing the key restores 43 of 43.
# Sticky override: POST /api/read-only {"enabled":true}, then edit any other key ->
#   the reload line lists overrides=read_only and GET /api/read-only still answers true.

# settings window (PR #317; live 2026-12-16; button renamed "Settings" + no-document enablement in PR #374, source-read 2026-12-22): the ribbon button toggles ONE
# window. The window exposes 17 rows including the four u5 keys
#   (SettingDefinition.cs:84,88,92,113); Save logs config_ui_set (:427).
# From the shell, drive the same static ShowWindow through execute_raw reflection:
& $cli @($U + @('execute_raw','--code','var t = Type.GetType("RevitCliBridge.BridgeStatusWindow, RevitCliBridge"); var m = t.GetMethod("ShowWindow"); m.Invoke(null, new object[]{IntPtr.Zero}); return "toggled";'))
# open -> close (UIA: zero "Revit CLI Bridge*" top windows) -> open again = the SAME hwnd.
# Rows carry AutomationIds setting:<key> (setting:language, setting:default_timeout_seconds,
# setting:search). Typing into a value box and moving focus commits and hot-reloads the
# config (config_reloaded changed=default_timeout_seconds, file value updated).
# Reset-to-default: invoke the localized button (ja "既定値に戻す"), the own WPF confirm
# pops as a ControlType.Window child of the OWNER (not of the root) named like the button,
# click the localized Yes ("はい"), and the bridge answers
# "config_ui_reset keys=..." + config_reloaded with overrides cleared; api_key stays.
# The language dropdown is NOT UIA-drivable headless (no ExpandCollapse pattern; items live
# in a popup subtree UIA cannot reach) — pre-set %LOCALAPPDATA%\RevitCliBridge\ui.json
# {"language":"ja"} BEFORE launch instead; the window reads it at startup.
```

## Gotchas

- `configure check` can print "not installed" for a Revit version whose
  bridge IS running (seen for 2019 and 2022 on 2026-12-02, with the DLL
  present under `%APPDATA%\Autodesk\Revit\Addins\<year>\RevitCliBridge\`)
  — its installed-addins test does not see the harness deploy. Trust the
  Connectivity block, and never "fix" it with `configure setup`.
  Source-read: `configure.go:92-94` repairs an empty AddinsDir in setup
  only; `check` (205-210) and `teardown` (162) do not, so a version found
  in the registry always prints "not installed".
- `execute_raw` needs an **active document** — a session without one
  fails with "Active document not found." (exit 4); that is not a raw-gate
  refusal.
- Toggling raw-mode mutates session state — every drive that disables it
  must re-enable (or accept the reset on Revit restart).
- Editing the deployed `cli_bridge_setting.json` touches the user's
  install — back it up and restore in cleanup. With the hot reload the
  edit itself is the trigger now: every write reloads within ~300 ms,
  so restore the backup AFTER stopping our Revit, or the restore fires
  one more reload (harmless on a stopped bridge, but it re-logs the
  legacy-key rename on the next start). Config edits remain the only
  way to reach the reload path — `raw-mode`/`read-only` toggles do not
  write the file.
- The stored client key file can resist overwrite ("Access denied"
  until deleted first) — rotate by deleting the file and re-running
  `configure setup`.
- Unsigned-plugin rejection is only provable with an unsigned plugin
  DLL dropped into `CliBridgePlugins\` — the bridge log names the
  rejection; leaving one loaded would be a finding, not a pass.
- Stale schema cache hides a 401. A failed live schema fetch (401, or
  the bridge down) falls back to the disk schema cache at any age
  (`client\internal\client\discovery\fetcher.go:129-131`,
  `cache.go:85-98`). Live 2026-12-13: with a junk key and a cache
  written on 2026-12-12 before PR #231, `get_views --limit 1` exited 1
  "Error: unknown parameter '--limit' for 'get_views'" instead of exit
  2, because the stale cache has no limit on get_views. Check
  `%LOCALAPPDATA%\revit-cli\cache\servers\schema-cache_<host>_<port>.json`
  before blaming the flag.
- The bundled client binary can lag bridge head: the
  `client\skills\revit-cli\revit-cli.exe` copy at v3.1.0-209 predating
  PR #443 printed no `Log directory:` line in `configure check` while
  the head source and a fresh build did (live 2026-12-30). For a
  verification pass, build the client to a scratch path — from
  `client\`, `go build -trimpath` with `-ldflags=-X
  main.Version=$(git describe --tags --always --dirty)` to a scratch
  `-o .\revit-cli.exe ./cmd/revit-cli` — rather than running
  `client\build.ps1`, which would overwrite the repo's skill copy.
- Product doc gaps (outside this skill), both closed by 2026-12-14:
  `bridge\README.md:81` now says a null or empty `api_key` never
  disables auth, and `bridge\docs\api-reference.md:714-723` describes
  the normalized keys instead of a range check (PRs #265, #290,
  #299). Both tables list `warning_policy`. Still open (source-read
  2026-12-30): `api-reference.md:715` says the loader "normalizes four
  keys" where the code normalizes THREE (the two size limits and
  `warning_policy`, `CliBridgeConfig.cs:402-448`; the
  hang-threshold/decision-ttl fallback validators are deleted), and
  the `notify_command` row (~`:704`) says default `null` while the
  code and this file say `""`.
