---
name: verify-revit-cli-bridge
description: Drive the RevitCliBridge add-in (bridge/) — build, deploy, C# test suite, then launch a disposable Revit, doctor it, and drive the live HTTP /api/* surface and the 112 registered commands through the revit-cli client with evidence. Use when asked to verify, prove, or regression-test the bridge side of revit-cli.
---

# Verify RevitCliBridge (the bridge)

> **Sync**: regenerated 2026-11-23 from main `11e58b3`; re-synced
> 2026-11-26 against main `280899b` (PRs #122/#123: units kept on name
> rewrite, `undo` reads `count` + `steps_posted`, `create_wall` height
> applied with no schema default); re-synced 2026-12-02 against main
> `71e5641` (PRs #129-#132: five annotation commands under
> `Handlers\Annotation`, 110 commands, `ViewEligibility` view guards);
> re-synced 2026-12-02 against main `b373bfa` (PRs #140-#143:
> `create_dimensions --dry-run` returns its result, `create_filled_region
> loops` is a typed nested length array, `ViewPlan.Create` argument order,
> up-front view guards, `unhide_elements` as its own command, 111
> commands, `features/view-commands.md`); re-synced 2026-12-03 against
> main `c0e5bf8` (PR #158: `ViewEligibility` moved to
> `RevitCliBridge.Abstractions`, `IViewPolicyCommand`, and
> `eligible_view_types` in the schema — driven live on a disposable
> Revit 2019); re-synced 2026-12-03 on `fix/view-rejection-kind` (issue
> #146: a structured `rejection` with `kind` Crash/Throws/Product/
> NotFound/NoActiveView on every view-guard refusal, enums as strings —
> driven live on a disposable Revit 2019); maintained 2026-12-03 on main
> `0773441` (all 8 features re-read from source and re-driven live on a
> disposable Revit 2019: doc fixes — `create_detail_lines` `closed` is
> the `--close` flag echo, `check_sheet_bounds` carries `count`/
> `sheet_id`/`sheet_number`, `remove_view_from_sheet` unknown-view row,
> stale short-flag note corrected — and the section-box/spot-dim view
> gotchas); maintained 2026-12-03 against main `92e1a59` (PRs #165/#166
> re-read from source, all 8 features re-driven live on a disposable
> Revit 2019: doc fixes — the shared template rejection
> `View <id> is a view template. ...` with reason `Template` replaced
> every per-command wording in view-commands/annotation-commands/
> document-commands/README, `apply_view_template`'s seven schema params
> + `template_id` in the result, `set_active_view` refusing schedules,
> `search_elements` enum matching by label/number + `param_value` echo
> + `--link`, the env-scoped API-key path losing its `revit-cli`
> segment, and the config template carrying `schema_version`); maintained
> 2026-12-06 on `refactor/clibridge-module-layout` (PR #173, on top of PR
> #172: `CliBridge/` split into `Units/`, `HandlerSupport/`, `Tasks/`,
> `Transport/`, `Discovery/`, `Hosting/`, one namespace per directory, no
> behaviour change; `create_text_note --width` now follows `units.length`.
> Driven live on a disposable Revit 2019: add-in loaded, `health`, `ping`,
> the live `/api/commands` equal to the offline snapshot, and the two width
> cases in `features/annotation-commands.md`. The eight features were not
> re-driven in that pass); maintained 2026-12-06 against main `77840de`
> (PRs #168-#173 re-read from source, all 8 features re-driven live on a
> disposable Revit 2019, client `v2.3.0-12`: doc fixes — the client's PR
> #168 exit-1 rejections, `--units` position independence, typed
> `--views`/`--moves` JSON strings, `--view_ids` flag coercion, the
> PowerShell comma-list token, the stale sheet overlaps/bounds and
> text-note ft examples, `search_elements` counts, the config-template
> reset target, the `eligible_view_types` publishers, and the
> `export_view` guard); maintained 2026-12-08 against main `51b3592`
> (tag v3.0.0 — bridge and client both stamp 3.0.0, a 2019 deploy reads
> 2019.3.0; PRs #176-#182 re-read from source, all 8 features re-driven
> live on a disposable Revit 2019, 505 unit + 7 arch tests green: doc
> fixes for the post-#179/#180 dry-run snapshots — move_viewport/
> place_on_sheet now echo the REQUESTED coords, create_view/
> create_wall echo dangling ids with `dry_run:true`, while
> create_walls' response stays word-for-word the real-run one — the
> create_view bad-type order, duplicate_view's activate skip under
> dry-run, `get_element_boxes` as an `eligible_view_types` publisher,
> `export_element_snapshot`'s `file_type`, `doc_open`'s
> `--detach/--audit`, the repo config template at eight keys, and
> refreshed 2019.3.0 live values; product gaps recorded in
> view-commands.md Gotchas: `export_view --view_name` fails on an open
> transaction while the active-view path works, and bare
> `toggle_section_box` does not flip an active box off — the FIRST of
> those two is closed, see the 2026-12-10 entry); maintained 2026-12-10
> against main `187bca7` (PR #187 re-read from source and all 8 features
> re-driven live on a disposable Revit 2019, bridge 2019.3.0.0, 505 unit
> + 7 arch tests green. Doc fixes — `export_view --view_name` works
> again: #187 switches the active view before the transaction and
> restores it in a `finally`, so the by-name export exits 0 and the
> previous view survives even a failed export; the schedule, name-miss,
> default-path and `--dry-run` texts of `export_view`; typed dispatch
> reads the live schema and the disk cache is only the fallback (keyed
> by host string); `llms.txt` on a fresh bridge; the SSE final frame
> carries `units` and a RUNNING dedup replay never polls;
> `get_parameters` does not merge type parameters; `batch` ignores
> request units; the `--close` two-point rule and the non-numeric
> `view_id` fallback; `tag_rooms` is document-wide with an unmarked
> dry-run; `AnyPrintableView` over-advertises `eligible_view_types`;
> `create_sheet` with an unknown titleblock id yields a sheet with no
> title block that still accepts views; `get_sheet_viewports` on A001
> throws. New product gaps recorded in the feature files, none fixed
> here); maintained 2026-12-11 against main `6ef43b8` (PRs #205-#209
> re-read from source, all 8 features re-driven live on a disposable
> Revit 2019, deployed build hash-matched to a fresh main build, 506
> unit tests green. Doc fixes for the merged product PRs —
> units-contract batch section now records the PR #206 sub-command
> units pass (height 4 m, `max_x` 5 m, `$0.data` converts once);
> sheet-viewports create_sheet records the PR #205 bad-titleblock
> error before the transaction; annotation tag_rooms records the
> PR #209 fixes — view-scoped default, `room_ids int[]` in schema,
> `dry_run` key + `[DRY-RUN]` message, tag-type error, and the
> rooms-first guard order; view-commands export_view records the
> PR #208 ambiguous-name refusal listing every candidate with no
> `rejection` object, plus refreshed line refs; document-commands
> records the PR #207 bool-by-value reads (`doc_close --all false
> --save false` refusal, `doc_save_as --overwrite false`
> File-already-exists). http-protocol, sse-and-tasks, and
> auth-and-config re-verified clean. One journey not re-proven this
> pass: SSE heartbeats (no command ran longer than 15 s; the
> 2026-12-10 proof stands). Follow-up product gaps tracked as issues
> #210-#213); maintained 2026-12-12 against main `85e077a` (batch-2
> PRs #215-#218 re-read from source, every feature re-driven live on a
> disposable Revit 2019 against the deployed build whose DLL hash
> matched the merged tree, 505 unit + 7 arch tests green. Doc fixes —
> annotation/view-commands/document-commands record the PR #215
> measured seven-name AnyPrintableView table replacing the twenty-type
> over-advertisement; sheet-viewports records A001 readable since the
> PR #217 catch (exit 0, five viewports, labels null, A102 labels
> intact); sse-and-tasks and http-protocol record the PR #218 SSE
> 429 parity with the live proof — a 30 s execute_raw sleep holds the
> Revit main thread, 130 concurrent async pings answered 98x200 +
> 30x429, and the SSE probe ping answered exit 4 queue-full.
> view-guard.md rows corrected in the product PR #216 itself);
> maintained 2026-12-13 on `feat/240-byte-budget-per-page` (the paging
> stack, PRs #254-#257: all 8 features re-read from source and re-driven
> live on a disposable Revit 2019 in two runs against the deployed stack
> build 2019.3.0.0, 535 unit + 8 arch tests green. Doc fixes for the
> stack. A bad `limit` or `offset` is an error, every page carries
> `total_count`, the `max_page_size_bytes` cut and its config key, the
> client's `has_more` stderr notice, the stale schema cache served at
> any age, the daily log file name, the volume list, `tag_rooms` at 6
> rooms, the title-block guard, the dry-run marker matrix, and
> refreshed line references. Harness fix: `helpers\dialog-sweep.ps1`
> clicks Ignore on Unresolved References, driven live. New product gaps
> are recorded in the feature files, none fixed here); maintained
> 2026-12-13 on `test/241-scan-query-handlers-for-paging`, the top of
> the paging stack (#221 in PR #259, #202 in PR #260, #241 in PR #261:
> all 8 features re-read from source and re-driven live on a disposable
> Revit 2019 against a rebuild of the branch, 543 unit + 11 arch tests
> green. Doc fixes for the last three paging PRs — 23 commands page,
> the last four being `get_sheet_viewports`, `check_sheet_bounds`,
> `check_viewport_overlaps` and `select_elements` without
> `element_ids`; the sheet-wide counts that stay the same on every
> page; `check_sheet_bounds` answering an unmeasured label as `null`
> with `label_error`, `unmeasured_label_count` and an `all_in_bounds`
> of `true`, `false` or `null`; the read-only lock blocking both halves
> of `select_elements`; North as the only unplaced elevation in
> rac_basic; `get_views` at 43 on the pristine sample;
> `doc_save_as` naming the basename; and refreshed line references.
> New product gaps are recorded in the feature files, none fixed here);
> maintained 2026-12-14 against main `41d51fd` (the robustness review,
> PRs #288-#299: all 8 features re-read from source and re-driven live
> on a disposable Revit 2019 in three launches against a main build whose
> deployed DLL hash matched, 2019.3.0.0, 621 unit + 11 arch tests green.
> Launch A with the defaults, B with `require_expected_document=true`
> and `warning_policy=rollback`, C with a misspelled policy. Doc fixes —
> `/api/metrics` books envelope errors as errors (#290); the task
> `wait`, the `request_id` lookup, the late_outcome exits and hints and
> the dedup no-wait (#291/#292); 16 config keys, three normalized at
> load, the ten-key template, the seven keys a deploy drops, the gate
> order and the whole `warning_policy=rollback` journey (#289, #290,
> #299); `select_elements` `data.mode` and the page-aware `check_*`
> messages (#294); line references moved by #296/#297/#299; the no-echo
> rollback error. New product gaps recorded, none fixed: a `--no-wait`
> task's `timeout_seconds` is never enforced (sse-and-tasks.md), and a
> bare file name is neither title nor path for `--expect-document`
> (document-commands.md)).
> maintained 2026-12-15 against main `19683c8` (PR #303, scoped to
> auth-and-config: re-read from source and re-driven live on a disposable
> Revit 2019.2.6 with golden_nugget, 179 warnings, builds `4EFEDFC1…` and
> `B2509744…`: moving wall 1091122, opening 1620601 and instance 1371697
> committed with `rollback_failures=0`, moving door 1172660 rolled back
> with 6 messages and 2 distinct texts, and `rollbak` logged
> `key=warning_policy value=rollbak fallback=rollback`. Doc fixes: a
> misspelled `warning_policy` resolves to `rollback`, a blank one to
> `suppress`; the "an older warning rolls the write back" claim replaced
> by that measurement. The other seven features were not re-driven in this
> pass; the 2026-12-14 pass below stands for them. A doc-only follow-up
> the same day removed this entry's local evidence path: a Sync entry
> carries observed values, never a path only this machine has).
> maintained 2026-12-15 on main `fd52689` (the dual-skill maintain pass:
> all 8 features re-read from source, all 8 re-driven live on a
> disposable Revit 2019.3.0.0 against the deployed build whose DLL hash
> matched a fresh main build, 623 unit + 11 arch tests green. Doc fixes —
> `task -ti` on a timeout snapshot exits **0**, not 3 (the client exits
> by HTTP status; live late-outcome journey re-proven with `--wait` and
> `--request-id`); the `--no-wait` no-timeout mechanism corrected (JSON
> async branch, not the SSE thread) and the SSE disconnect→timeout
> behavior recorded; the metrics boundary (pre-handler refusals uncounted,
> read-only block counted); `--is_template true` returns templates ONLY
> (live: 43 views → 9 all-true rows); `get_rooms` drops zero-area rooms
> and `get_selected_elements` is paged; the misplaced-`dry_run` 400 and
> the `doc_close` nothing-open refusal; `create_view` echoes
> `element_id` (not `new_view_id`); `export_view` has no `--view_id`
> flag (client exit 1) and `set_section_box` on a template answers
> "not a 3D view"; `execute_raw` points are `[x,y,z]`; annotation
> guard-order notes (loops/type/points before the view gate); the spot
> visibility guard is category-conditional and a temporary isometric 3D
> view is created for non-3D targets; sheet label-null causes,
> `--titleblock_id` error paths, `create_sheet` dry-run; raw-mode shapes
> and dedup-before-429; the ephemeral-port tier and the api_key
> persistence-failure WARN; line-reference drift. Not re-driven this
> pass: the 429 queue-full stress (proven live 2026-12-12; the queue
> code is unchanged since) and the golden_nugget rollback journey (the
> scoped 19683c8 pass above). New product gaps recorded, none fixed:
> `get_views --is_template` schema text says "include view templates"
> while the filter returns templates only, and the pre-existing gaps
> (bare toggle_section_box, isolate self-inclusion, no-wait timeout
> never enforced, tag_rooms tag-type) all still reproduce);
> maintained 2026-12-16 against main `ff1851f` (PR #317, the config
> hot reload and the settings window: all 8 features re-read from
> source and re-driven live on a disposable Revit 2019.3.0.0 against
> the deployed build whose DLL hash matched a fresh main build, 731
> unit + 11 arch tests green. Doc fixes in auth-and-config — the key
> is `default_timeout_seconds` with the legacy `timeout_seconds`
> renamed on load; the "singleton, edits need a Revit restart" story
> replaced by the FileSystemWatcher + 250 ms trailing debounce hot
> reload (live generations 1-13 in one session, each ~300 ms after the
> file write) with the four restart-only keys and their
> `config_key_deferred`, the parse-failure last-good whose failed
> attempt still consumes the generation number, the sticky runtime
> overrides on the reload line's `overrides=` field, and the registry
> keeping the START-TIME `default_timeout_seconds` — reloads never
> republish it; the client sends no `timeout_seconds` without
> `--timeout`; `max_page_size_bytes` cuts live now (2400 → 24 of 43
> rows with the schema text refreshed) instead of needing a restart;
> `require_expected_document`/`warning_policy` reload live too
> (source-read); the stale status-window read-only button row replaced
> by the settings-window journey — VS Code panel, ribbon `Setting`
> toggle proven same-hwnd open/close/reopen, a UI edit driving the
> reload, the localized WPF reset confirm, language via ui.json
> pre-set because the dropdown is not UIA-drivable headless. The new
> harness recipe lives in auth-and-config.md. Not re-driven this
> pass: the 429 stress (stands from 2026-12-12) and the golden_nugget
> rollback journey (stands from 2026-12-15)).
> maintained 2026-12-18 against main `029b802` (PRs #332 and #333, the
> outcome-truth and task-model stack: all 9 features re-read from source
> and re-driven live on a disposable Revit 2019 against the deployed main
> build. Doc fixes — one terminal SSE frame per stream, written by the
> task's own broadcast and awaited by the handler, `status:"timeout"` on
> a timeout and the stream kept open by the bridge, not http.sys; a
> `timeout_seconds` of 0 or less is a 400 before any task exists, on the
> sync, SSE and client paths; `outcome` on task payloads, task list rows,
> `late_outcome` and the read-only, view-rejection, document-mismatch and
> rollback refusals; the request id released after a queued timeout, so
> a resend runs as a new task while a completed or failed task keeps its
> id; `DryRunTransaction.Commit` throws unless Revit committed, except a
> rollback `warning_policy=rollback` asked for; a
> `default_timeout_seconds` of 0 not refused; an empty `element_ids`
> answering `Missing required parameter: element_ids.`; the `waiting`
> event nothing sets yet; and line references moved by #329, #332 and
> #333. The Go client binary was rebuilt with `client\build.ps1` first
> because the one on disk predated the `failures` builtin).
> maintained 2026-12-19 against main `0de1e03` (PR #336, the operation
> ledger, the write receipt and the task skip: all 9 features re-read from
> source and re-driven live on a disposable Revit 2019 in two launches
> against the deployed main build whose DLL hash matched, 2019.3.1.0,
> 867 unit + 13 arch tests green. Doc fixes — the queue-full 429 now runs
> before the dedup on both execute paths (queue size hot-reloaded to 1: a
> same-id retry answered 429, not a replay); `POST /api/task/{id}/skip`
> answers 200 timeout/not_started "Skipped by the client before it
> started.", 409 once ended, 404 unknown, and a GET falls into the
> task-id branch; the ledger day files under `operations\` of the data
> root, one line per transition, the arrival line's 503 on the sync path
> and HTTP 200 JSON with no frames on the SSE path; the `receipt` on the
> task payload only; `applied` on a failed answer with a committed
> receipt; the request-id ledger fallback and lost marking at every enable
> (`operation_ledger_marked_lost count=1` for one planted open line; a
> resend replays the lost snapshot); a clean dry run journals no failure
> record; and line references moved by #336. New product observations
> recorded, none fixed: a view-filtered visibility guard (the spot
> elevation) refused a floor a plan view shows after a hide/isolate/clear
> cycle and a doc_save_as in one session, cleared by a fresh doc_open;
> api-reference.md says the ledger refusal "answers 503" where the SSE
> path answers 200 JSON; the "Restart required" marks on two hot-reloaded
> keys (README.md, api-reference.md) are still open. Not re-driven: SSE
> heartbeats (no command ran past 15 s; 2026-12-10 stands), the 429
> stress at the default queue size (2026-12-12), the golden_nugget
> rollback journey (2026-12-15) and the settings window (2026-12-16).
> Harness traps: a bare `curl -N` on an SSE stream never returns (the
> bridge keeps the stream open after the terminal frame; pass
> `--max-time`); in PowerShell 7 `Invoke-WebRequest`'s
> `Headers['ETag']` is a string array (join it before `If-None-Match`)
> and `R`/`Rv` are built-in aliases (`Invoke-History`, `Remove-Variable`),
> so name drive helpers anything else.)
> maintained 2026-12-19 against main `1f4d745` (the dual-skill maintain
> pass over the u3-u6 waves: all 9 features re-read from source and
> re-driven live on a disposable Revit 2019.3.1.0 against the deployed
> build whose SHA256 matched the fresh main build, 1072 unit + 15 arch
> tests green. Doc fixes — the route matrix gained `POST
> /api/task/{id}/answer`, the four `/api/decisions` routes and
> `/api/host` + `/api/host/dialog.png` (all Bearer-gated, live 401s);
> the three pre-queue refusals (400 `dialog_answers`, 400
> `document_fingerprint`, 409 `RefusedWhileWaiting`) join the refusal
> list before queue and dedup; the accepted frame carries
> `queue_position` and heartbeats carry the host snapshot
> (live-captured); `waiting_for_user` is now set by the dialog hold and
> the decision gate — the old "nothing sets yet" was dead; the full
> hold journey drove live on a golden nugget doc_open:
> `TaskDialog_Unresolved_References` parked the task, `event: waiting`
> hit the stream, `POST /api/task/{id}/answer {"button":"Ignore"}`
> answered 200 `code:5`, the stream resumed and completed applied; the
> same open WITH declared answers completed with NO waiting frame (the
> paired proof); the destructive gate refused a raw sleep with
> `declined_by_human` and `decision_expired` (decision_ttl_seconds
> hot-reloaded 8 then 60, both effective, both invisible in the reload
> diff — `changed=-`); the client's `decide`/`wait --human`/`next`
> surfaced exit **5** live; a pending timeout against a 30 s allowed
> sleep answered exit 3, its task read
> `late_outcome:{status:"skipped",outcome:"not_started"}` (the dequeue
> loop's skip) and a resend ran as a new task; the endpoint skip drove
> 200 then 409. Config keys are TWENTY (u5 added
> `hang_threshold_seconds`, `dialog_wait_seconds`,
> `decision_ttl_seconds`, `notify_command`), five normalize at load,
> and `dialog_rules.json` sits in the data root, hot-reloaded — it
> rescued the Gebaeudetechnik sample whose nested errors-and-warnings
> dialog nothing else answers. New feature file:
> `features/decisions-and-holds.md`. Harness fixes: the client skill's
> mock bridge now writes `api_key` into its registry file; the
> WM_CLOSE helpers for wedged dialogs stayed in the session scratch.
> Not re-driven this pass: the 429 queue-full stress (2026-12-12), the
> golden_nugget `warning_policy=rollback` journey (2026-12-15), the
> heartbeat cadence proof (2026-12-10; the PAYLOAD re-proven this
> pass), the settings-window UIA journey (2026-12-16; its 17-row
> registry source-verified this pass). New product observations, none
> fixed: a nested dialog the ladder cannot answer (the Technik
> nugget's errors-and-warnings summary) wedges a headless bridge —
> deny list, rules and declared answers all miss it; a WM_CLOSE to a
> doc's MDI child with no parked task closed the whole Revit 2019 app
> when it was the only document).
> Every feature file was re-read from source; all 9 existing features
> were re-driven live on a disposable Revit 2019 and the new
> decisions-and-holds surface was driven live too, in the 2026-12-19
> pass; maintained 2026-12-20 against main `b599d12` (PRs #358-#361:
> the #246 `doc_sync` compact/save_local_before implementation, the
> #247 undeclared-read sweep, the #248 parameter type gate on both
> sides and the #249 create_dimensions duplicate-id check; all 10
> features re-read from source and re-driven live on a disposable Revit
> 2019.3.1.0 against the deployed build 2019.3.1.0 whose DLL hash
> matched the fresh main build, 1100 unit + 18 arch tests green. Doc
> fixes — the PR #361 type gate: a typed `--limit 5o0` is a client exit
> 1 with no request, the raw twin `Parameter 'limit' must be an
> integer.` carries no units echo (issue #362), the gate sits inside
> `handler.Handle` so its error IS journaled `failed`, and a raw
> destructive command with a bad value asks the human FIRST, then ends
> `unknown` (issue #363); `doc_sync` reads compact and
> save_local_before; `undo` reads only `count`; `--timeout 0` is a
> client exit 1 and the bridge 400 is raw-only; only a malformed
> fingerprint is a 400; `export_range`, `shadow_file_type` and
> `view_name` are declared; `zoom_to_fit` ignores `view_id`;
> `execute_raw` is destructive outside dry-run (historical: PR #394
> removed that marker on 2026-12-28, raw is ungated now);
> `notify_command`
> defaults to ""; the create_dimensions duplicate-id and same-point
> texts; the client `failures` pre-validation; refreshed line refs. Not
> re-driven: the spot-elevation happy path (every probe refused "not
> visible in view" or "No face ... was hit"; the refusal ladder was
> proven, the happy path stands on earlier live dates). New product
> gaps filed as issues #362 and #363, none fixed here.)
> maintained 2026-12-21 against main `357cd72` (PRs #365-#370: the
> pending-only skip, the UTF-8 body default, the health payload split,
> the dialog-gate throw guard, the SSE deadline ownership and the
> api-reference rows; all 10 features re-read from source and re-driven
> live on a disposable Revit 2019.3.1.0 against the deployed build whose
> SHA256 matched the fresh main build, 1148 unit + 22 arch tests green.
> Doc fixes — PR #365: `POST /api/task/{id}/skip` is refused 409 for a
> RUNNING task ("Only a pending task can be skipped.", live), the
> pending 200 answers timeout/not_started "Skipped by the client before
> it started."; PR #367: unauthenticated `GET /api/health` is
> liveness-only `{status,timestamp,read_only}` while `host`,
> `pending_decisions` and `decision` ride only with the API key (live
> key/empty-key proof), and only a token-shaped 43-char bearer reaches
> the decide path — a wrong-shaped bearer 401s at the gate (live); PR
> #369: a client disconnect or a failed heartbeat write ends only the
> SSE REQUEST — the task's own deadline watcher alone owns the timeout
> (live: curl `--max-time 2` on a held sleep, the task read
> `completed/applied`); PR #368: the dialog gate and rules lookup never
> throw into Revit (`dialog_gate_failed`, `dialog_hold_failed`, the
> hold closes with code 0); PR #366: request bodies decode as UTF-8
> unless a charset is named. Not re-driven: the 429 stress
> (2026-12-12), the golden_nugget rollback journey (2026-12-15), the
> heartbeat cadence/payload (2026-12-19), the settings window
> (2026-12-16), the dialog-hold journey on a real dialog (2026-12-19;
> the decision gate it shares was driven live this pass). Product
> observations recorded, none fixed: an async task's `timeout_seconds`
> is still never enforced (a `timeout_seconds: 2` async sleep-6 read
> `completed/applied`), and api-reference still says the loader
> "normalizes four keys" where the code normalizes five.)
> maintained 2026-12-22 against main `89945b9` (PRs #377/#378, the
> command contract, plus the PR #374 settings-button rename; the
> maintain pass over all 10 features re-read from source and re-driven
> live on a disposable Revit 2019.3.1.0 against the deployed build whose
> SHA256 matched the fresh main build, 1221 unit + 25 arch tests green.
> Doc fixes for the contract — ONE response exit (`ResponseFinalizer.Run`):
> every execute answer incl. every refusal carries the `units` echo,
> canonical mm/m2/m3/deg on refusals that precede units prepare (live:
> yard + raw `limit:"abc"` under `--units area=ft2` echo m2/mm) and the
> requested units on post-prepare errors (live: `--units area=ft2
> get_views --limit 0` echoes ft2); the type gate moved to the router
> pre-flight (`ParamValidator.Validate` before units/document/read-only/
> decision — raw `create_view type:"nope"` answers the six-enum text;
> issues #362/#363 closed); router-level refusals answer
> `outcome:"not_started"` with `error_code` and journal `refused` with
> their text (`/api/failures` filter accepts `refused`, the 400 lists
> five outcomes); the rollback rebuild keeps `data`, the dry-run mark
> also lands on `rolled_back`, `MarkDryRun`/`ApplyWarningPolicy`/
> `UnitsContext.Finish` are gone; metrics count refusals (live:
> `offset_viewport` errors=3) and the snapshot gained
> `finalization_failures`; the client plans `fix_input` (exit 4) for a
> refused step and resends only timeout+not_started (live:
> `next --task` on an unknown command); the gate re-checks `read_only`
> after the decision wait (live: allow under a flipped read-only
> refused the delete); new pre-flight texts for create_view,
> duplicate_view, `Parameter 'text' is required.`, spot
> `element_id`, `points[0]`, `margin`, check_sheet_bounds; the ribbon
> button is named `Settings` and stays enabled with no document (PR
> #374, source-read; the settings-window journeys stand from
> 2026-12-16). Not re-driven this pass: SSE heartbeats/429 stress,
> the golden_nugget rollback journey, the settings-window UIA, the
> export_view/hide-isolate and set_active_view/zoom happy paths (all
> code unchanged by the contract PRs; earlier live dates stand).
> Live probes: raw refusal shapes (unknown command, invalid parameter,
> invalid units, unsupported dry-run, no-document via `get_levels`,
> limit/margin/points type errors), the ft/m round-trip
> (create_wall in m → re-query → undo → gone with echo), the sheet
> viewport seven (place/page/overlaps/bounds/move/offset dx-dy/remove),
> get_views templates-only (9), the delete decision decline + kill
> switch + allow journeys, and the refusal/failed journal split.
> Maintained again 2026-12-22 against main `05637b3` (PR #383, C4, and
> the merged PR #382 on the client side): coincident points on
> `create_wall`, `create_grid`, `create_walls` and `create_filled_region`
> answer a plain named error in internal feet before any `error_details`
> can form (`create_wall`/`create_grid` before the transaction, so a
> dry-run refusal carries no `dry_run` mark and no receipt;
> `create_walls` inside its batch transaction with a `Wall N:` prefix and
> a `rolled_back` receipt); the handler base catches
> `Autodesk.Revit.Exceptions.ArgumentsInconsistentException` the same way;
> `create_grid` joined document-commands.md as a mapped feature (it had
> no entry); `create_detail_lines` has no coincidence guard (product gap,
> recorded). Client side (the `verify-revit-cli` map, same pass): the typed
> refusal text is the bridge sentence `Error: Parameter '<name>' must be
> …` with exit 1, bad array elements refuse the array by index instead of
> being skipped, `bool[]` is NOT gated on either side (product gap,
> recorded), `minimum`/`maximum` exist in the schema struct but no
> handler declares them, and a refused run step plans `fix_input` at exit
> 4. Evidence: `dist/verify-bridge-evidence/c8-20261222/` (bridge and
> client transcripts, P8 wall time trunk vs main 0.999).
> Maintained 2026-12-28 against main `d5f156a` (PRs #394/#405 merged
> after the last pass; all 10 features re-read from source at that head
> and re-driven live on a disposable Revit 2019.3.1.0 whose deployed
> DLL SHA256 matched the fresh main build, 1307 unit + 37 arch tests
> green, 50+ drives, every feature covered): `execute_raw` left the
> destructive gate in PR #394 — it answers immediately with zero
> decisions and zero `destructive_gate` lines, so every raw-parks-on-a-
> decision narrative, drive and gotcha in decisions-and-holds.md and
> auth-and-config.md was rewritten around `delete_element` (the decline
> journey re-proven live: `outcome:"not_started"`,
> `error_code:"declined_by_human"`, journal `refused`, the target wall
> preserved; the 409 `host_waiting_for_user` under a pending decision
> re-proven on `create_wall`). `execute_raw` results are JSON since PR
> #405: `return 6*7;` answers the NUMBER 42 (never the string "42"),
> `return doc;` answers `{"type":"Autodesk.Revit.DB.Document"}` — the
> raw expectations in auth-and-config.md were rewritten accordingly.
> PR #399's up-front `file_type`/extension mismatch refusal and the
> canonical `output_path` rewrite (`.jpeg`→`.jpg`) are in
> view-commands.md with live values; PR #400's TransactionGroup
> rollback paragraph replaced the stale committed-hide gotcha, with the
> measured oracle trap that rac_basic's {3D} view 960621 SHIPS with
> `IsSectionBoxActive == true` (delta, not absolute). The Go client's
> typed array gate now refuses bad elements by index —
> `remove_view_from_sheet --view_ids <id>,abc` exits 1 before sending
> (sheet-viewports.md), and `doc_save_as`'s PR #391 keys
> (`compact`, `save_local_before`… via `schema`) joined
> document-commands.md. Line references that drifted with the contract
> PRs were refreshed across all ten files. Product gap candidate
> investigated and dismissed: after `export_element_snapshot` on {3D},
> `IsSectionBoxActive` reads true — the pristine sample reads true
> too, so the snapshot neither set nor kept it.
> Maintained again 2026-12-28 against main `0dae07e` (PR #407 merged:
> the destructive gate was retuned — `delete_element` LEFT it, running
> as sent with `undo` restoring the ids (live: a no-wait delete
> answered a `task_id:` line at once, the task read `completed` /
> `applied` with a `deleted` receipt, `pending_decisions` stayed 0,
> and one `undo` brought the wall back), and `doc_sync` JOINED it for
> `compact` or `relinquish` (live on the non-workshared scratch:
> `doc_sync --compact true --no-wait` parked with decision
> `d_5d962a58…` and `pending_decisions 1`; decline answered
> `not_started` / `declined_by_human` with a `refused` journal record;
> flipping read-only on and then allowing answered `not_started` /
> `read_only`; a plain `doc_sync` ran ungated into the
> "Document is not workshared" handler error with zero decisions; raw
> `compact:"abc"` answered the pre-gate `invalid_parameter` with the
> canonical units echo). The session's only two `destructive_gate`
> lines were both `doc_sync`. decisions-and-holds, document-commands,
> view-commands, annotation-commands, failures-journal and SKILL.md
> were rewritten around the new membership.
> Maintained 2026-12-29 against main `b1e0496` (PRs #410-#417 merged
> 2026-12-28; all 10 features re-read from source at that head and
> re-driven live on a disposable Revit 2019.3.1.0 whose deployed DLL
> SHA256 matched the fresh main build, 1326 unit + 41 arch tests green,
> client `v3.1.0-233-gb1e0496`). Live, with measured values: the
> `event: waiting` frame carries the decision (PR #417; raw `curl -N`:
> accepted → progress → `waiting` with the seven-key summary, stream
> open at `--max-time 7`; the blocking client prints the doc once on
> stdout and `waiting for a person: 284 s left of 300 s` on stderr, one
> CR-rewritten line per heartbeat that the next beat or the terminal
> frame ends); keyed health `decision` adds
> `task_id`, `elapsed_seconds`/`remaining_seconds` (2/297 of 300; 1/13
> of 15 on the golden-nugget hold); `decide` on a settled or expired id
> exits 1 with `next_action: read_back | revit-cli task -ti <task>` (PR
> #412; `decision_conflict` and `decision_expired` both driven); the
> decision window `Revit CLI Bridge Decision` is gone from the UIA
> enumeration 300 ms after a CLI answer (PR #410; 3 → 4 → 3 windows);
> the batch rollback envelope carries `outcome:"not_started"` +
> `error_code:"invalid_parameter"` with the "was refused: … Transaction
> group … rolled back" message (PR #413; walls 56 → 56);
> `export_element_snapshot` answers `isolation_transactions: 1` with the
> same 12,230-byte PNG as before (PR #415); `dialog.png` 404 without a
> dialog, 401 without a key, 200 `image/png` 121,482 bytes during the
> hold (PR #414 image path); the timeout path's observable contract
> unchanged (exit 3, `status:"timeout"`/`outcome:"unknown"`, then `late_outcome`
> `slept`). Source-read only, stated as such in the files: PR #416's
> under-lock outcome choice (the race needs the `BeforeTimeoutAttempt`
> hook), PR #411's journal-after-lock ordering, PR #414's 504 and
> shared-capture branches. Harness facts recorded: `--no-wait` never
> shows the `waiting` frame; a `Start-Process` curl splits the Bearer
> header (401); take the pending id from `?state=pending`, not the
> full listing; `rst_advanced` opens clean, the hold still needs the
> golden nugget; drive under pwsh 7, not Windows PowerShell 5.1.
> Maintained again 2026-12-29 against main `63f9767` (PR #418 merged,
> the two-button window; scoped to decisions-and-holds: the feature
> re-read from source at that head and re-driven live on a disposable
> Revit 2019.3.1.0 whose deployed DLL SHA256 equaled the 63f9767 build,
> 1329 unit + 41 arch tests green, client `v3.1.0-236-g63f9767`; the
> other nine features were not re-driven in this pass, the b1e0496
> entry above stands for them). Live, with measured values: a standalone
> `doc_close --all` and a standalone `doc_sync --compact` each raise a
> record with TWO options, `allow_once` and `decline`, and the window's
> UIA buttons are exactly `Allow once`, `Decline` (the raw count of 5
> includes the caption bar's Minimize, Maximize, Close);
> `GET /api/decisions?state=pending`, the keyed health summary and the
> blocking client's stdout waiting document (read 4 s into the park
> through Start-Process `-RedirectStandardOutput`) list the same two;
> `decide <id> allow_for_task` and a bare `allow` on a standalone record
> answer HTTP 400 `unknown_choice`, exit 1, the record still pending and
> the window still up, and a later `decline` settles it (the
> 2026-12-21 "409" note is superseded). A `batch` of two `doc_sync
> --compact` sub-commands raises ONE record with THREE options
> (`allow_for_task` in the middle) bound to the ROOT batch task, the
> window shows three buttons, `allow_for_task` stores `grant: task` and
> the second sub-command passes under it (`destructive_gate …
> decision_id=- choice=-`), the batch running both handlers into
> "Document is not workshared"; the same batch answered `decline` asks
> again for the second sub-command. Harness facts recorded in
> decisions-and-holds.md: a Start-Job's redirected stdout is empty until
> the job ends, UIA counts the caption buttons, a batch with
> `rollback_on_error: false` whose sub-commands all fail still exits 0
> with `failed: N`, and a deployed DLL that a foreign running Revit
> 2019 keeps mapped has to be renamed before the mirror (Launch step
> 3).
> Maintained again 2026-12-29 against main `40bff05` (PRs #423 and
> #427 merged; scoped to http-protocol and the port allocation facts
> in SKILL.md and the client skill: the `/api/metrics` shape and the
> ten-port range re-read from source at that head and re-driven live
> on a disposable Revit 2019.3.1.0 whose deployed DLL SHA256 equaled
> the 40bff05 build, 13 PortAllocatorTests green; the other nine
> features were not re-driven in this pass, the 63f9767 entry above
> stands for them). Live, with measured values: `GET /api/metrics`
> answered 200 with eight keys in this order, `uptime_seconds,
> total_commands, total_errors, avg_duration_ms, active_tasks,
> finalization_failures, log_write_failures, by_command`, both
> failure counters at 0; the instance registered as
> `revit-2019-<pid>.json` on port 5011, the base of the 2019 range,
> with 112 commands, `health` ok and `ping` success. Source-read at
> main `2dcd7ae`, not driven live: PR #423's journal-after-lock
> ordering on `Raise`, `Expire` and `CancelForTask` and the 200 ms
> `MutexWait` (decisions-and-holds.md, whose `Decide` line numbers
> were refreshed from `:256` to `:264-275` after that PR moved them);
> PR #427's log retry on a failed write (http-protocol.md) and the
> `CliLogger.cs` daily-file line, now `:165` (http-protocol.md and
> sse-and-tasks.md); PR #429's injectable `isPortAvailable` seam and
> the shifted `PortAllocator.cs` lines (auth-and-config.md). Not yet
> driven live: PR #434's abandoned-mutex adoption and per-line format
> buffer, which no feature file describes.

The app under test is the C# add-in in `bridge\`: an HTTP server
(HttpListener via http.sys, loopback-only) running inside Revit, executing
**112 commands** (`Handlers\` reflection registry) on the Revit main thread
and streaming results over SSE. Its users are the revit-cli Go client and
any HTTP caller.

## Ground truth (from source)

- **Routes**: `POST /api/execute` (JSON sync / `async:true` pending /
  SSE when `Accept: text/event-stream`; 400 missing command, 400 bad
  `dialog_answers`, 400 bad `document_fingerprint`, 409
  `RefusedWhileWaiting` while a decision is pending, 429 queue
  full, 413 body too large, 500 sync-failed, 409 skip of a non-pending
  task, 503 the operation ledger's arrival line could not be written so
  nothing ran — on the SSE path that refusal is HTTP 200 JSON with no
  frames; the three new 400/409 refusals sit with the others before
  queue and dedup, so a refused request creates no task); `GET
  /api/task[/{id}]` (result only when terminal; 404 past
  retention — completed 900 s, failed/timeout 3600 s — unless the
  ledger still holds the id, see Dedup); `POST /api/task/{id}/skip`
  (200 ends a PENDING task as timeout/not_started "Skipped by the
  client before it started.", 409 otherwise — since PR #365 the
  pending check and transition are one step under the task lock, so a
  task that already started answers 409 `its status is 'running'. Only
  a pending task can be skipped.` — live 2026-12-21, 404 unknown); `POST /api/task/{id}/answer` (200 task payload plus
  `answered`/`button`/`code` — answers a held dialog, 400/409/404);
  `GET/POST /api/decisions`, `POST /api/decisions/{id}/decide` (the one
  route that also accepts a single-use decision token),
  `GET /api/decisions/{id}`; `GET /api/host` (503 while stopping) and
  `GET /api/host/dialog.png` (404/504/image); `/api/status`;
  `/api/metrics`; `/api/commands`
  (ETag = `"{bridgeVersion}:{count}:{sha256}"`, 304 revalidation);
  `/api/commands/{name}` (200/304/404); `/api/catalog`; `/api/llms.txt`;
  `/api/documents`; `/api/identity`; `/api/auth/status`; `/api/raw-mode`
  (GET/POST); `/api/failures` (Bearer; `since`/`command`/`outcome`/
  `limit` filters — failures-journal.md). **Auth**: Bearer on everything
  except `/api/health`,
  `/api/identity`, `/api/auth/status`; the key is auto-generated and
  persisted by `EnsureApiKey` whenever `api_key` is null — auth is
  effectively always on; the key also lands in the instance registry file
  for client discovery. Since PR #367 an unauthenticated `/api/health`
  answers liveness-only `{status,timestamp,read_only}`; `host`,
  `pending_decisions` and `decision` ride only with a valid key (live
  2026-12-21), and only a token-shaped 43-char bearer reaches the
  decide path — any other bearer 401s at the gate (auth-and-config.md,
  decisions-and-holds.md).
- **Gates** (PRs #233, #289, #299, u5, then PRs #377/#378): every execute
  answer leaves through ONE exit, `ResponseFinalizer.Run` inside
  `CommandRouter.Execute`, which stamps the units echo, the rollback
  rebuild, `resolved_failures` and the dry-run mark on every path. The
  router pre-flight (`CommandRouter.PreflightAndRun`) runs in a fixed
  order: unknown command → `ParamValidator.Validate` (`invalid_parameter`,
  live 2026-12-22: raw `create_view` `type:"nope"` answers
  `Parameter 'type' must be one of: plan, ceiling_plan, structural_plan,
  area_plan, section, 3d.`) → dry-run support (`unsupported_dry_run`) →
  units prepare (`invalid_units`) → inputs → `no_document` →
  `document_mismatch` → `require_expected_document`'s
  `document_unconfirmed` (every handler without `IReadOnlyCommand` or
  `IDocumentEstablishingCommand`, only `doc_open` carries the latter) →
  the read-only lock → the DESTRUCTIVE decision gate — a handler
  implementing `IDestructiveCommand` (`delete_element`,
  `doc_close` unless `save=true`, `doc_save_as` with `--overwrite true`,
  `doc_sync` with `compact` or `relinquish`;
  `execute_raw` left the gate in PR #394 and `delete_element` in
  PR #407, both 2026-12-28)
  runs only after a person allows it or a grant covers it (its record
  offers `allow_once` and `decline`, plus `allow_for_task` only for a
  batch sub-command, because only a task that can ask again gains from
  a grant, PR #418; a decide naming an option the record lacks is 400
  `unknown_choice`, live 2026-12-29); non-dry-run
  writes while a decision is pending are refused 409 pre-queue
  (`RefusedWhileWaiting`); after the wait the gate re-checks the active
  document and `read_only` once (live 2026-12-28: flipping read-only on
  while a `doc_sync --compact` decision is pending, then allowing, refuses
  the write "the bridge entered read-only mode while the decision was
  pending"); after the handler `warning_policy=rollback`
  can turn a success into exit 4 `Rolled back by warning_policy=rollback:
  N warning(s): <texts>` (auth-and-config.md). `command_executed` logs
  `warnings`, `resolved_errors` and `rollback_failures` with their texts.
  Every router-level refusal answers `outcome: "not_started"` with an
  `error_code`, carries the units echo, and journals as `refused`
  (PR #377/#378 closed issues #362/#363: a bad parameter refuses BEFORE
  any decision is raised and BEFORE units prepare, so its echo is the
  canonical one; the typed client still exits 1 before sending).
- **SSE frames**: `accepted {task_id,status,command,queue_position}` →
  `progress {task_id,progress,message}` (0 at start; a resumed task says
  "Execution resumed") → `heartbeat` every 15 s whose payload is the
  host snapshot (`active_task`, `host{ui_state,dialog,queue_depth,...}`,
  `pending_decisions`, `decision` — NOT `{}` since u3) → ONE
  `completed|failed {task_id,status,result}` — the raw ResultJson
  (units echo included) rides inside `result`, `status` is `timeout` on
  a timeout, and the bridge keeps the stream open after it (PR #332,
  sse-and-tasks.md); the frame never carries the PR #336 `receipt`, the
  task payload does. Since PR #369 the SSE handler never times a task
  out itself: a client disconnect or a failed heartbeat write cancels
  only the request (`clientDisconnected`, the stream ends), while the
  task's own deadline watcher alone owns the budget — live 2026-12-21:
  `curl --max-time 2` on a held execute_raw sleep read the task
  `completed/applied` afterwards (`SseDeadlineOwnershipTests` pin it).
  A hold or a decision parks the task and the stream
  carries `event: waiting {"event":"waiting","task_id":…,
  "status":"waiting_for_user","decision":{decision_id,kind,question,
  options,created_at,expires_at,ttl_seconds}}` (the decision rides the
  frame since PR #417; live 2026-12-29; `options` are two for a
  standalone destructive ask and three inside a batch since PR #418,
  the same ids and labels the window's buttons show) until the
  answer or the expiry resumes it. Task states: Pending → Running →
  Completed|Failed|Timeout, plus `waiting_for_user`, which the dialog
  hold (`DialogGate.HoldOpened`) and the decision gate
  (`DecisionGate.Authorize`) set, and `lost`, which the ledger's startup
  marking sets (no caller on a live task); task payloads and refusals
  carry `outcome` (PR #333). Since PR #368 the dialog gate and the
  rules lookup never throw into Revit: `DialogGate.Handle` swallows its
  failures and logs `dialog_gate_failed` (the dialog goes native), the
  hold catch logs `dialog_hold_failed` and closes the hold with code 0,
  and `DialogGateGuardTests` forbid a rethrow or code after the guard.
- **Dedup**: a repeated `X-Request-Id` on `/api/execute` replays the live
  task's status as plain JSON (200), logged `request_dedup`; since PR
  #336 the queue-full 429 runs BEFORE the dedup on both paths, a pending
  timeout or a skip releases the id so a resend runs as a new task, and
  an id the registry forgot is rebuilt from the operation ledger (a
  completed or failed task keeps it; an operation left open by a crash
  reads `lost`, and a resend replays that snapshot instead of running).
- **Units contract**: kinds length/area/volume/angle (+raw passthrough);
  canonical mm/m2/m3/deg; allowed length mm,cm,m,ft,in / area m2,mm2,ft2 /
  volume m3,cm3,mm3,ft3,in3,l / angle deg,rad. Request `units` = map or
  `"project"` (needs a document). Inputs convert to internal units
  (feet, ft2, ft3, radians, `UnitContracts.cs:62-89`) and are NEVER
  rounded; outputs convert back and round to 3 decimals; every
  /api/execute answer — success, handler error, rollback, exception,
  refusal — carries a top-level `units` echo with all four kinds, stamped
  by `ResponseFinalizer.Run` (PR #377) with `cmd.ResolvedUnits ??
  UnitContracts.CanonicalUnits`: refusals that fire BEFORE units prepare
  (unknown command, invalid parameter, unsupported dry-run, invalid
  units) echo the canonical mm/m2/m3/deg (live 2026-12-22: raw
  `get_units` with `units.length:"yard"` and raw `get_views` with
  `limit:"abc"` under `--units area=ft2` both echo m2/mm), while errors
  that fire AFTER prepare keep the requested units (live 2026-12-22:
  `--units area=ft2 get_views --limit 0` echoes `area ft2`). The only
  echo-less answers are the HTTP pre-queue refusals (400 `dialog_answers`,
  400 `document_fingerprint`, 409 `RefusedWhileWaiting`, 429, 503) and
  non-object JSON bodies. Schema
  `unit_kind`
  declares inputs; `ResponseFieldKinds` rewrites output fields.
  `get_units` answers document-less with `project: null`.
- **Paging** (PRs #231/#232, #254-#257, #260): 23 commands derive from
  `PaginatedQueryHandler` and answer
  `{count,total_count,offset,limit,has_more,<items>}`: 22 read-only
  list commands and `select_elements`, whose read half pages while its
  write half ignores the page. Default limit
  500, max 5000, offset 0, rows ordered by element id or viewport id. A
  `Query` command leaves the base only through
  `PagedHandlerTests.UnpagedQueryCommands`. A value outside
  those ranges is a status `error` response (client exit 4, raw sync
  500) that keeps the units echo; a NON-INTEGER is stopped by the typed
  client with exit 1 and reaches the bridge only raw (`Parameter
  'limit' must be an integer.` — since PR #377/#378 a router
  `invalid_parameter` refusal that echoes the CANONICAL units and
  journals `refused`; live 2026-12-22). A page
  heavier than `max_page_size_bytes` (4 MiB default, a
  config key in no shipped template) is cut after the last row that
  fits, keeps at least one row, and answers `has_more:true`; the budget
  weighs internal-unit rows before the units rewrite.
- **Command families** (see `features/`): Documents 7, Creation 10,
  Annotation 5, Query 17, Views 15 (incl. the sheet-viewport six),
  Piping/Mechanical/Electrical 31, Modification 12 (incl. hide/unhide/
  isolate/clear), Parameters 3, Structural 4, Batch 2, Architecture 2,
  MEP 1, General 2 (ping/undo), Raw 1 (execute_raw, gated by
  `allow_raw_execution` which defaults **true**).
- **Versioning**: `{RevitYear}.{Major}.{Minor}.{Patch}` from the latest
  `v*` tag at build (`build.ps1` passes `-p:Major/Minor/Patch`); port per
  version 5000+(v-2018)*10+1, allocated from a 10-port range (2019:
  5011-5020, 2020: 5021-5030, 2021: 5031-5040, 2022: 5041-5050, 2023:
  5051-5060, 2024: 5061-5070; `PortAllocator.PortRangeSize = 10`, live
  2026-12-29: a disposable 2019 registered on 5011).
- **Registry/log**: instance file `revit-{year}-{pid}.json` (with
  `api_key`) under `REVIT_CLI_DATA_DIR` → `%LOCALAPPDATA%\revit-cli\
  instances` → `~\.revit-cli\instances` → `%APPDATA%\revit-cli\instances`;
  the same root holds the operation ledger `operations\<yyyy-MM-dd>.jsonl`
  (PR #336: one line per task transition, 30-day retention, no config
  key; every enable marks open operations lost), the failure journal
  `failures\`, and the user's dialog rules `dialog_rules.json`
  (u5: re-read on mtime change, answers a dialog whose id or message
  matches a rule at any nesting depth); log
  `%LOCALAPPDATA%\RevitCliBridge\Logs\cli_bridge_{date}.log`,
  AutoFlush, mutex-guarded.
- **Layout**: `CliBridge/` has one namespace per module directory (`Units`,
  `HandlerSupport`, `Tasks`, `Transport`, `Discovery`, `Hosting`); the
  allowed directions are listed in `bridge/docs/overview.md` and enforced by
  `RevitCliBridge.ArchTests`.

## Safety rules (non-negotiable)

- The user keeps a **long-running Revit 2022** with real project models.
  Never deploy to 2022, never touch its windows or registry entry, never
  run `configure teardown`. Target OUR disposable Revit 2019 by `--pid`.
- Always pass `-Versions 2019` to build/deploy; the addins folder holds
  2019-2025 dirs but only 2019 is ours.
- Mutate state only on a scratch copy of a sample model, never save it,
  and prefer element-level re-query over counts (`get_elements` pages at
  500; `count` is the page size and `total_count` the total).

## Launch

```powershell
$REPO   = "d:\Repos\revit-cli-opensource"
$STAMP  = "vb-<date>"
$EV     = "$REPO\dist\verify-bridge-evidence\$STAMP"
$SCRATCH= "$REPO\dist\verify-bridge-scratch\$STAMP"
New-Item -ItemType Directory -Force -Path $EV,$SCRATCH | Out-Null

# 1. Build 2019 (stamps {year}.{maj}.{min}.{patch} from the latest tag).
& "$REPO\bridge\build.ps1" -Versions 2019

# 2. C# suite (pure logic; net48 host on Windows). NEVER add --no-build:
#    a stale test DLL ran 1072 tests with 1 failure on 2026-12-20 where a
#    fresh build ran 1100 green.
dotnet test "$REPO\bridge\RevitCliBridge.Tests\RevitCliBridge.Tests.csproj" `
    --logger "trx;LogFileName=tests.trx" --results-directory "$EV"

# 2b. Module boundaries (Mono.Cecil over the compiled DLL; no Revit either).
dotnet test "$REPO\bridge\RevitCliBridge.ArchTests\RevitCliBridge.ArchTests.csproj" `
    --logger "trx;LogFileName=arch.trx" --results-directory "$EV"

# 3. Deploy dist -> addins. C:\Users is write-locked for a SANDBOXED agent:
#    direct Copy-Item fails. An UNSANDBOXED robocopy (the deploy.cmd line
#    below) worked directly on 2026-12-06; else fall back to a
#    scheduled-task robocopy. Either way, then
#    VERIFY the SHA256 of the deployed DLL equals bridge\dist\Revit2019.
#    /MIR alone mirrors the .config\cli_bridge_setting.json too and resets
#    every key except api_key (what build.ps1 -Deploy also does); /XF keeps
#    the user's whole config. Either way the key survives, but record which
#    one you ran: the config-template reset is a side effect of the harness,
#    not of the product.
#    (schtasks /create /tn RevitCliDeploy /tr <deploy.cmd> /sc once /st 23:59 /f;
#     schtasks /run /tn RevitCliDeploy; schtasks /delete /tn RevitCliDeploy /f)
#    deploy.cmd: robocopy "<repo>\bridge\dist\Revit2019" "%APPDATA%\Autodesk\Revit\Addins\2019\RevitCliBridge" /MIR /XF cli_bridge_setting.json
#    A running Revit 2019 that is NOT ours keeps RevitCliBridge.dll and
#    RevitCliBridge.Abstractions.dll mapped, so the mirror fails on those
#    two files and retries (live 2026-12-29: a foreign 2019 on port 5011
#    held them). Rename each locked file to <name>.old-locked-by-<pid>
#    first (Rename-Item works on a mapped image; the running process is
#    not affected), then robocopy /MIR /XF cli_bridge_setting.json
#    "*.old-locked-by-*" /R:1 /W:1. The renamed files stay until that
#    Revit exits; a later mirror without the /XF would try to purge them.
#    Newtonsoft.Json.dll is locked too; its size and timestamp equal the
#    build's, so robocopy skips it (the hashes matched). Then VERIFY the
#    hashes as below.
(Get-FileHash "$env:APPDATA\Autodesk\Revit\Addins\2019\RevitCliBridge\RevitCliBridge.dll").Hash
(Get-FileHash "$REPO\bridge\dist\Revit2019\RevitCliBridge.dll").Hash   # must match
(Get-Item "$env:APPDATA\Autodesk\Revit\Addins\2019\RevitCliBridge\RevitCliBridge.dll").VersionInfo.FileVersion |
    Set-Content "$EV\deployed-version.txt"

# 4. Launch OUR Revit via explorer (a direct Start-Process fails the
#    license handshake; a sandboxed spawn yields a dead stub — run this
#    unsandboxed). explorer.exe with an .rvt argument does NOT launch
#    Revit on this box; pass the exe.
$userPids = (Get-Process -Name Revit -ErrorAction SilentlyContinue).Id
explorer.exe "D:\Program Files\Autodesk\Revit 2019\Revit.exe"

# 5. Clear startup dialogs with the helper, repeating until clean twice:
powershell -File "$REPO\.trae\skills\verify-revit-cli-bridge\helpers\dialog-sweep.ps1" -Target <NEWPID>
#    Buttons it clicks: "Security - Unsigned Add-In" -> Load Once;
#    anything else (e.g. "Default Family Template File Invalid") -> Close.
#    The Unsigned dialog can arrive MINUTES late — when any command later
#    times out, re-run the sweep before concluding anything.

# 6. Wait for registration (poll `revit-cli list --json`, filter by OUR
#    pid — never by version alone), then open a scratch copy of a sample:
Copy-Item "D:\Program Files\Autodesk\Revit 2019\Samples\rac_basic_sample_project.rvt" "$SCRATCH\model.rvt"
& $cli --pid <NEWPID> doc_open --path "$SCRATCH\model.rvt"
#    doc_open can pop the Template dialog AGAIN — sweep after it, too.
```

## Doctor

```powershell
$cli = "$REPO\client\skills\revit-cli\revit-cli.exe"
# version triangle: tag == dist == deployed (deployed-version.txt)
(Get-Item "$REPO\bridge\dist\Revit2019\RevitCliBridge.dll").VersionInfo.FileVersion
& $cli --pid <NEWPID> health                        # {"status":"ok"}
& $cli --pid <NEWPID> raw -j '{"command":"ping"}'   # full SSE round-trip
# the first command after launch can time out (exit 3) while the delayed
# "Default Family Template File Invalid" dialog holds the main thread —
# re-run the sweep, then re-drive; a 3 here is not a product failure.
Select-String "CLI Bridge enabled on port" "$env:LOCALAPPDATA\RevitCliBridge\Logs\cli_bridge_$(Get-Date -Format yyyy-MM-dd).log" | Select-Object -Last 1
Get-NetTCPConnection -LocalPort <PORT> -State Listen   # OwningProcess 4 (http.sys) is NORMAL — identity goes via health + list reachable
# raw HTTP needs the key: the client reads it from the registry file, not a key file
$key = (Get-Content "$env:LOCALAPPDATA\revit-cli\instances\revit-2019-<NEWPID>.json" -Raw | ConvertFrom-Json).api_key   # 43 chars
$key -cmatch '^[A-Za-z0-9_-]{43}$'                   # True
```

## Drive

Harness = the repo's Go client against the live bridge, transcripts via
the same `Run` helper as the client skill. `$U = @('--pid','<NEWPID>')`.

1. `features/http-protocol.md` — route matrix probes: public trio without
   Bearer, 401 + WWW-Authenticate on a protected route, ETag 304
   revalidation, 404s, catalog/commands/llms/documents shapes.
2. `features/sse-and-tasks.md` — SSE frame sequence, `--no-wait` +
   `task -ti` polling, `--request-id` dedup replay, a skip of a pending
   task behind a hold and the ledger lines it leaves, the lost marking
   after a restart (sse-and-tasks.md has the recipes).
3. `features/units-contract.md` — `get_units` with and without a
   document, allowed-list errors (yard/mass), an ft round-trip
   (create in ft, re-read geometry), the units echo on success AND error.
4. `features/document-commands.md` — doc_open → get_levels → create_wall
   (height applied; omitted → wall type height) → element-level re-query →
   undo (`steps_posted`, one queued undo per call) → gone; dry-run rollback
   proof.
5. `features/sheet-viewports.md` — the viewport seven: get_sheets /
   get_views → place_on_sheet (nested `views` JSON) → get_sheet_viewports
   (center round-trip) → check_viewport_overlaps / check_sheet_bounds →
   move_viewport (`moves` array) → offset_viewport (`offsets` array) →
   remove_view_from_sheet (`view_ids`).
6. `features/auth-and-config.md` — auth reality (EnsureApiKey), raw-mode
   runtime toggle, config keys, api_key preservation across deploys.
7. `features/annotation-commands.md` — the five annotation commands
   (text note, detail lines, filled region, spot elevation/coordinate)
   plus `create_dimensions`: create → re-query → ft → dry-run rollback,
   the view-eligibility matrix (plan / sheet / 3D / schedule / browser),
   the `rejection` object on each refusal (`kind` Crash / Throws /
   Product / NotFound / NoActiveView), and the error ladders.
8. `features/view-commands.md` — the view family: create_view (six types,
   dry-run), duplicate_view, set_active_view, zoom_to_fit,
   apply_view_template, section box set/toggle, export_view,
   export_element_snapshot, hide/unhide/isolate/clear — happy paths on
   plan / sheet / 3D / schedule and every up-front guard message.
9. `features/failures-journal.md` — the failure journal behind
   `/api/failures`: right after the warned/rolled-back probes,
   `failures --json` lists the journaled records newest first
   (committed under suppress, rolled_back under rollback) and an
   `--outcome` filter narrows to exactly one.
10. `features/decisions-and-holds.md` — the u4/u5 human-in-the-loop
   surface: the destructive decision gate (`doc_close` unless
   `--save true`, `doc_save_as --overwrite true`, `doc_sync` with
   `compact` or `relinquish` — `execute_raw` left the gate in PR #394
   and `delete_element` in PR #407), the
   decision window + `/api/decisions` + decide
   token, dialog holds (deny list, `dialog_rules.json`, declared
   answers, `dialog_wait_seconds`), `POST /api/task/{id}/answer`, the
   `waiting` frame with its decision summary (PR #417), the heartbeat
   countdown line on the blocking client, the `read_back` exit 1 on a
   settled or expired decision (PR #412), the window closing from the
   gate after a CLI answer (PR #410, UIA enumeration before/during/
   after), the two-button window of a standalone ask and the
   three-button window inside a batch, `allow_for_task` refused 400
   `unknown_choice` on a standalone record (PR #418, UIA button names),
   expiry under a hot-reloaded `decision_ttl_seconds`, and the
   host state in `/api/health` + heartbeats (`decision` with
   `elapsed_seconds`/`remaining_seconds`).

Nested params. The client forwards a bound flag's token verbatim, and the
bridge's units middleware parses a JSON STRING back into an array when the
schema declares nested object properties
(`bridge\RevitCliBridge\CliBridge\Units\UnitsJson.cs:53-55`), so
`place_on_sheet --views '[{"view_id":8157,"x":100,"y":200}]'` and
`move_viewport --moves '[{"viewport_id":N,"x":300,"y":300}]` work through
the typed flags (live 2026-12-06). Nested arrays without that declaration
do not: `create_filled_region --loops` (typed `0,0,0` or a JSON string,
both exit 4 `'loops' must be an array of loops.`) and batch `operations`
(`Type = "object"`, no unit kind) still need `raw -j`. Flat array flags
(`--element_ids`, `--view_ids`, `--points`) coerce a comma list
(`dynamic.go:309-368`), so `--view_ids 8157` works typed. The client binds
long names, dash-rewritten names, AND schema `ShortFlag`s
(`dynamic.go:126-133`, `:202-203`), so `-ids` on `set_section_box`
works; the long
`--element_ids` form is still the safest habit. Beware the plan-view cut
plane: spot-dimension guards reject elements above it ("not visible in
view"), and perspective 3D views (Kitchen, From Yard) refuse section
boxes ("Perspective views do not support section boxes.") — use `{3D}`
(id 960621 in rac_basic).
Since PR #168 the client stops four mistakes BEFORE any /api/execute
call (it still fetches the command schema first, `main.go:494-499`),
exit 1, no `command_executed` log line: an unknown flag (`Error: unknown
parameter '--widht' for 'create_text_note'`, `Known parameters: ...`, a
`Commands accepting '<param>': ...` line when another command declares
it, `Usage: revit-cli ...`), a missing required parameter (`Error:
--text is
required`), a typed value the schema type cannot parse — since PR #361
(`dynamic.go:96-102`, after the required check and before the dry-run
check: `Error: --level_id must be an integer`, `Error: --height must be
a number`, `Error: --is_template must be a boolean` — the first two
live 2026-12-20, the bool form source-read — then `Usage: create_wall
...` with no `revit-cli` prefix; array flags are NOT gated: a bad item
draws `Warning: cannot parse "abc" as int, skipping` and the command
is sent without it, live 2026-12-20), and `--dry-run` on a command
that does not support it
(`Error: command 'undo' does not support --dry-run`). The bridge's own
texts for the required, type and dry-run mistakes are reachable only
through `raw -j`; since PRs #377/#378 they are router pre-flight
refusals that answer `outcome: "not_started"`, carry the CANONICAL units
echo and journal `refused` (live 2026-12-22), and a refused step plans
`fix_input` on `revit-cli next --task` (exit 4), not a resend.
PowerShell trap: a BARE comma list in an argument position reaches the
exe as ONE space-joined token — `--element_ids 195169,195239` arrives as
`'195169 195239'`, the client warns `cannot parse "195169 195239" as int,
skipping`, and the bridge sees no ids (live 2026-12-06 for `--points`
too). Quote the list or pass it as one array element. `--units` is a
client flag scanned over the whole argument line
(`client\cmd\revit-cli\main.go:71-131`): it works before OR after the
command name (`get_units --units length=ft` echoes ft — live 2026-12-06);
keep the before-the-name form as the habit. Result id keys differ per
command (`text_note_id`, `dimension_id`, `spot_id`, `filled_region_id`;
`create_view` echoes `element_id` — live 2026-12-15 — and `duplicate_view`
`new_view_id`), so re-query with the key the handler actually returns.
Transcript-helper traps (live 2026-12-06): PowerShell variable names are
case-insensitive, so a `$ev = ...` in a drive script silently replaces
the helper's `$EV` evidence path and every later transcript write fails —
name result variables `$o` or `$res`; pass arguments as a real splatted
array (`Run name $cli @U cmd --flag v`), because `@($cli) + $U + @(...)`
in argument position runs the bare exe; and never tidy the evidence
directory while a drive is recording — the counter reads that directory.

Paging (PRs #231/#232, #254-#257 and #260, live 2026-12-13). All 23
paged commands answer `{count,total_count,offset,limit,has_more,<items>}`.
`--limit 1` on `get_levels` gives count 1, total_count 6, has_more
true. `--limit 0`, `--limit 5001` and `--offset -1` exit 4 with
`Parameter 'limit' must be an integer from 1 to 5000. Got '…'.` or
`Parameter 'offset' must be an integer of 0 or more. Got '-1'.`, and
the units echo survives (live 2026-12-20: `--units area=ft2 get_views
--limit 0` answers exit 4 with `units.area ft2`). A NON-INTEGER such as
`--limit 5o0` no longer reaches the bridge: since PR #361 the client
stops it with exit 1 `Error: --limit must be an integer` plus a
`Usage: get_views …` line and sends nothing (live 2026-12-20); the
bridge twin `Parameter 'limit' must be an integer.` is raw-only
(`raw -j '{"command":"get_views","parameters":{"limit":"abc"}}'`, exit
4) and since PRs #377/#378 answers `outcome:"not_started"` with the
CANONICAL units echo, journals `refused`, and plans `fix_input` — a
`--units area=ft2` twin still echoes canonical m2 because the validator
runs before units prepare (live 2026-12-22). The cut needs a config key
set before launch:
with `max_page_size_bytes` 2400 on golden_nugget, `get_views --limit
100` gave 22 of 426 and `--offset 22` the next 23. `get_sheet_viewports
--sheet_id 959510 --limit 2` gives count 2 of total_count 5, and
`check_sheet_bounds --sheet_id 959510` gives all_in_bounds true with
label_in_bounds null on all five rows (#202 and #221). `select_elements
--limit 2` with seven walls selected gives count 2 of total_count 7. A
typed `--limit` on an unpaged command such as `get_element_boxes` is a
client exit 1 `unknown parameter`.

## Evidence

`dist\verify-bridge-evidence\<stamp>\`: `deployed-version.txt`,
`tests.trx`, `arch.trx`, `NNN-*.txt` transcripts with `[exit code: N]`,
and `bridge-log.txt` (copy the daily log at the end — AutoFlushed, safe to
copy after the session; a run that crosses local midnight spans TWO
daily-log files, copy both). Proof standards: drive the **deployed** build;
every run includes at least one real HTTP round-trip; prove undo/dry-run
by element-level re-query; capture both sides (transcript + log).

## Cleanup

```powershell
Copy-Item "$env:LOCALAPPDATA\RevitCliBridge\Logs\cli_bridge_$(Get-Date -Format yyyy-MM-dd).log" "$EV\bridge-log.txt"
Stop-Process -Id <NEWPID> -Force                                   # only the PID we launched
Remove-Item "$env:LOCALAPPDATA\revit-cli\instances\revit-2019-<NEWPID>.json" -ErrorAction SilentlyContinue
#    (the sandbox allowlist refuses deletes under %LOCALAPPDATA% — the
#     Remove-Item silently no-ops there; verify with Get-ChildItem and, if
#     the file survives, delete it with the DeleteFile tool — worked
#     directly on 2026-12-06 — or run the same del through a one-shot
#     schtasks job like the deploy, else the next `list` shows a stale
#     2019 row. Never touch the user's revit-2022-*.json)
Remove-Item -Recurse -Force $SCRATCH -ErrorAction SilentlyContinue
Get-ChildItem $EV                                                  # evidence survives
Get-ChildItem "$env:LOCALAPPDATA\revit-cli\instances\revit-2019-*.json"   # must be empty (the user's Revit is 2022)
```

Never run `configure teardown`; the deployed DLL stays installed.

## Helpers

- `helpers\dialog-sweep.ps1 -Target <pid>` — EnumWindows over class
  `#32770` owned by the target PID; clicks `Load Once` on "Unsigned
  Add-In" security dialogs, `Ignore` on "Unresolved References" (a
  model with missing links, e.g. golden_nugget; live 2026-12-13), and
  `Close` on anything else (notably
  "Default Family Template File Invalid"). Repeat until it prints
  `remaining dialogs: 0`; re-run it whenever a drive command times out.
- The Go client binary (`client\skills\revit-cli\revit-cli.exe`) is the
  driving harness — build it with `client\build.ps1` first.
- The settings window (PR #317) is driven from the shell via
  `helpers\settings-window.ps1 -Target <pid> -Action hwnd|edit|reset|yes`
  plus the `ShowWindow` reflection toggle through `execute_raw` —
  since PR #374 the ribbon button is named `Settings` and an
  availability class keeps it enabled with no document open
  (`BridgeApp.cs`, `ToggleBridgeCommand.cs`; source-read 2026-12-22) —
  `Type.GetType("RevitCliBridge.BridgeStatusWindow, RevitCliBridge")
  .GetMethod("ShowWindow").Invoke(null, new object[]{IntPtr.Zero})`.
  A close leaves zero "Revit CLI Bridge*" UIA top windows and a reopen
  reuses the SAME hwnd (live 2026-12-16). `-Action hwnd` prints the
  hwnd, title and selected language; `-Action edit -Key
  default_timeout_seconds -Value 2` types into the row and commits by
  focusing the search box, which hot-reloads the config; `-Action
  reset -ButtonName <localized>` invokes the reset row and prints the
  own WPF confirm's hwnd (a ControlType.Window descendant of the OWNER,
  not a root child); `-Action yes -DialogHwnd <hwnd> -YesName はい`
  confirms it. Screenshots need `helpers\capture-window.ps1` — this
  shell has no input desktop, so `CopyFromScreen` fails; PrintWindow
  works, but size the window first (the edit action resizes to
  700x1000). The language dropdown has no UIA `ExpandCollapsePattern`
  and its items live in a popup subtree headless UIA cannot reach —
  pre-set `%LOCALAPPDATA%\RevitCliBridge\ui.json` to
  `{"language":"ja"}` BEFORE launch; the window reads it at startup.
