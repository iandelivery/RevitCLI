# Document commands (open, read, mutate, undo, dry-run)

## Sub-features

- Document lifecycle — `doc_open --path [--detach --audit]` (validates
  existence and the
  `.rvt/.rte/.rfa` extension: `File not found: <path>`, `Unsupported
  file type: <ext>. Expected .rvt, .rte, or .rfa.` — since issue #204
  (PR #226) the
  `CommandResponse.Error` sanitizer strips paths in error text, so the
  live 2026-12-12 wording is `File not found: nope.rvt` (basename only,
  no directory); the structured data of a SUCCESS response still carries
  full paths; answers `{title,path,is_family,is_modified,is_readonly,
  is_workshared}`; `--detach` opens detached from the central model
  (worksets preserved), `--audit` runs the audit path —
  `DocOpenHandler.cs:19-20,55-67`; live 2026-12-10 drove both flag
  paths: each opens AND activates the document, and a non-workshared
  copy reports `is_detached:false` either way). Bool flags are read by
  VALUE, not by key presence, since PR #207 (`DocOpenHandler.cs:44-45`
  via `HandlerUtilities.GetBoolOrNull`): `--detach false --audit false`
  is a plain open, a bare flag is true. The "Cannot open document while the active document
  has uncommitted transactions" branch never fired in six live drives
  (2026-12-02) nor in the 2026-12-10 drives, which re-opened over a
  document reporting `is_modified:true`: it tests
  `activeDoc.IsModifiable` — an OPEN transaction
  (`DocOpenHandler.cs:47-49`), not a merely modified document — and
  opening an already-open path just re-activates
  it — treat `doc_open` as never refused outside an open
  transaction. `doc_list` →
  `{documents[{title,path,is_active,is_modified,is_readonly,
  is_readonly_file,is_detached,is_family,is_linked,is_workshared,
  file_size,last_write_time}],active_count,total_count,modified_count}`;
  `document_info` answers the keys of a `doc_list` row except
  `is_active`, plus `is_modifiable,application_version,document_type`
  (live 2026-12-13);
  `doc_close` bare → exit 4 "Cannot close the active document via API.
  Use 'doc_close --all' to close other documents, or close the active
  document manually in Revit."; `doc_close --all` closes only NON-active
  documents (and skips linked ones — `DocCloseHandler.cs:36`; `--save`
  saves before closing) → `{closed_count,closed_documents[],failed_count,
  skipped_active:true}` ("No documents were closed." when the active one
  is the only one; `skipped_active` is `activeDoc is not null`,
  `DocCloseHandler.cs:110`). With NO document open the command never
  reaches the handler — since PR #378 the ROUTER's `no_document` phase
  answers `No active document.` first (`CommandRouter.cs:263-265`,
  before the read-only lock and BEFORE the destructive decision gate,
  so no decision is raised; the refusal carries `outcome:"not_started"`,
  the units echo and journal outcome `refused`; live 2026-12-22 via
  `get_levels`), so the handler's own branch is
  reachable only with a document open (live 2026-12-17: `closed_count
  0, skipped_active true`). Bool flags read by value since PR #207
  (`DocCloseHandler.cs:53-54`): `doc_close --all false --save false`
  answers the SAME "Cannot close the active document via API." refusal
  as a bare `doc_close` (pre-#207 an explicit false was read as true and
  closed-and-saved the other documents; live 2026-12-11 with two
  documents open, `doc_list` still showed both afterwards). Live
  2026-12-19 on the only open document: `doc_close --save false` → exit 4
  with that same "Cannot close the active document via API. …" refusal
  (the error JSON still carries the units echo), and `doc_close --all
  true --save false` → exit 0 `data:{closed_count:0, closed_documents:[],
  failed_count:0, skipped_active:true}` "No documents were closed." — so
  `doc_close` never empties the session: the document-less state is
  reachable only right after a launch, before the first `doc_open`
  (units-contract.md covers `get_units` there) or through a UI close
  (Gotchas).
- Decision gate (u5) — `doc_close` is destructive unless `--save true`
  (`DocCloseHandler.cs:11,17`: `IsDestructive` is `save != true`)
  and `doc_save_as --overwrite true` is destructive
  (`DocSaveAsHandler.cs:11,17-18`); the gate sits in
  `CommandRouter.Execute` (`:292-293` → `AuthorizeDestructive`
  `:327-367`) BEFORE any handler code. So bare `doc_close`,
  `doc_close --all`, `--all false --save false` and the `--save false`
  journey now raise a decision and park the task FIRST; a decline or an
  expiry answers "was declined by a person." / "was not allowed in
  time…" with `outcome:"not_started"` and `error_code`
  `declined_by_human` / `decision_expired` (`DecisionGate.cs:156-167`).
  Live 2026-12-19: `doc_save_as --overwrite true` submitted `--no-wait`
  and declined via the client `decide` command — the task read
  `failed`/`not_started` with `declined_by_human`; a bare `doc_close`
  submitted while a decision was pending answered the pre-queue 409
  (client exit 4) without reaching the gate. `doc_close --all true
  --save true` still answers with NO decision (`IsDestructive` false).
  The `doc_close --all` QUESTION is built per call since the
  named-documents change: the handler lists every non-active,
  non-linked document it will close and the gate asks, with one
  modified second document open, `Command 'doc_close' will close 1
  other open document: 'maint-second' (modified; its unsaved changes
  will be discarded). Allow it?` — modified documents carry the
  discarded-changes note, unmodified ones are named without it, and
  with no other document open the question stays about the active
  document. Live 2026-12-22 on the merged build (two documents, the
  second modified by a create_wall): the question named exactly that
  document; the decision left unanswered expired at the ttl with the
  task `not_started`, and `doc_close --all --save true` closed the
  second document without a gate.
  `doc_save_as --overwrite false` onto an existing path exits 4
  `File already exists: exists.rvt. Use --overwrite to replace.`
  with the BASENAME only (`DocSaveAsHandler.cs:53-54`). The 2026-12-11
  drive showed the full path, before the sanitizer of issue #204
  landed; live 2026-12-13 typed and through `raw -j`. Since PR #391
  the schema declares three more keys the handler honours — `compact`,
  `save_as_central` and `preview_view_id` (`DocSaveAsHandler.cs:24-26`)
  — and the written-artifact check applies here too (`:74-75`): a
  Revit success with no non-empty file answers `Revit reported success
  but no file was written at '<path>'.` (live 2026-12-28: `schema
  doc_save_as` lists all three keys).
- Read — `get_levels` (id/name/elevation; `elevation` is RAW internal
  feet — no `ResponseFieldKinds` — so "Ceiling" reads 8.858 under a mm
  echo whatever `--units` says; since PR #231 the command is PAGED like
  `get_elements`: count is the page size and the envelope gains
  offset/limit/has_more/total_count, default limit 500, rows ordered by
  id — live 2026-12-12: 6 levels flagless, `has_more:false`; live
  2026-12-13: `--limit 1` gives count 1, total_count 6, has_more true,
  and `--limit 0` exits 4),
  `get_elements --category` (paginated:
  count/total_count/limit/offset/has_more, default limit 500, maximum
  5000; a limit outside 1 to 5000 or a negative offset is exit 4, not a
  clamp, and a page over `max_page_size_bytes` (4 MiB default,
  `CliBridgeConfig.cs:24`) is cut, PRs #254 and
  #257; an unknown category silently returns every element),
  `get_selected_elements` (also PAGED — it derives from
  `PaginatedQueryHandler` like the list commands, so `--limit`/`--offset`
  carry the envelope; live 2026-12-15),
  `get_rooms` (PAGED, and it silently DROPS zero-area rooms — rows pass
  an `Area > 0` filter, `GetRoomsHandler.cs:46`, so a placed room with no
  boundary never appears; live 2026-12-15: 14 rooms on the fresh rac
  copy),
  `get_element_by_id --element_id`, `get_element_boxes --element-ids`
  (`data{count,elements[],space,view_id}`; per id
  `{found:true,id,min_x,min_y,min_z,max_x,max_y,max_z}` in request
  length units or `{found:false,id}`; a template `view_id` is refused
  with the shared `View <id> is a view template. Pass a view that is not
  a template.` + `rejection` {kind:"Product",reason:"Template",
  policy:"AnyPrintableView",view_id,view_type,eligible_view_types[7]}
  (PR #215: the list is the seven-name measured AnyPrintableView table)
  — live 2026-12-03, the extra keys 2026-12-10; the old "has no bounding
  box space" text is gone),
  `search_elements --category --param_name [--param_value
  --param_operator eq|neq|contains|gt|lt|empty|notempty --limit
  --offset --link]` → `{category,param_name,param_value,param_operator,
  count,total_count,has_more,limit,offset,elements[]}` — the envelope echoes
  `param_value` (live 2026-12-03), and `--link` queries a linked
  document (RevitLinkInstance id or exact name, see `get_links`).
  `param_value` is required for every
  operator except `empty` (exit 4 "Missing 'param_value' parameter."),
  and an unknown operator is refused: `param_operator` is a schema enum,
  so the typed client exits 1 before sending and a raw request answers
  the router pre-flight `Parameter 'param_operator' must be one of: eq,
  neq, contains, gt, lt, empty, notempty.` (live 2026-12-22, merged
  build CB4D7E1D). The old silent-eq behavior — `greater_than` with
  `Base Offset` 0 returned the same 31 walls as `eq` (2026-12-03) — is
  gone; the handler's fallback arm throws the same sentence if the
  validator is ever bypassed.
- Mutate — `create_wall` (`start_x/start_y/end_x/end_y/level_id`, optional
  `height`, unit-converted and applied to `WALL_USER_HEIGHT_PARAM` inside
  the transaction). Omitted `height` → the wall type height (4000 in the
  rac sample, not 3000: the schema carries no default). The response
  echoes the height read back from the wall, in request units. A
  `height` of 0 or less is silently ignored and leaves the type height
  (`CreateWallHandler.cs:82`; live 2026-12-06: `--height 0` echoes 4000).
  Since PR #293 a success whose commit resolved a Revit error carries
  `resolved_failures` and the suffix `Revit auto-resolved N error(s), see
  resolved_failures.`. Under `warning_policy=rollback` (PR #299) a wall
  Revit warns about answers exit 4 instead: live 2026-12-14, `create_wall`
  0,0→1000,0 on Level 1 overlaps an existing wall and answered `Rolled
  back by warning_policy=rollback: 1 warning(s): Highlighted walls
  overlap. …` in 768 ms with no `element_id` and the wall count
  unchanged; a clean wall committed; the same wall with `--dry-run`
  answered the dry-run success (rollback precedes warning posting —
  `DryRunTransaction.cs:56-61` — an ordering fact; since PR #377 the
  dry-run mark and the rollback rebuild are stamped by
  `ResponseFinalizer.ApplyDryRun`/`ApplyRollback`, which keeps `data`).
  The rollback
  error also carries top-level `outcome:"rolled_back"`
  (the constant at `Abstractions/CommandResponse.cs:36`, stamped at
  `ResponseFinalizer.cs:129-131`; live 2026-12-18: exit 4, the wall count
  unchanged, and `failures --outcome rolled_back --json` lists the
  record). Since PR #383 (issue #356) two coincident points are refused
  BEFORE the transaction with a plain error that names them in the
  handler's internal feet: `The two points coincide at ((3.28084,
  3.28084)). Give two different points.` for 1000 mm in each corner
  (`GeometryPointGuard.CoincidentError`, called after `TryBind` at
  `CreateWallHandler.cs:50-51`, ahead of the `using` at `:57`); no
  `error_details`, no `outcome`, no `error_code`, the units echo present,
  and under `--dry-run` the same text with NO `dry_run` mark and no
  receipt on the task (`ResponseFinalizer.cs:154-155` stamps only
  success/rolled_back bodies; live 2026-12-22). A pair Revit refuses
  inside its own short-curve tolerance still throws from
  `Line.CreateBound` and is answered by the typed catch at `:65-74` with
  Revit's message, no stack. A `level_id` that names no level is
  resolved before the transaction and refused with a plain error that
  names the parameter and the id: `Parameter 'level_id' names no level
  in this document: 999999. Read get_levels for the ids.`
  (live 2026-12-22 on the merged build: typed `--level-id 999999` and
  raw `level_id 123456789` both answer it; no `error_details`).
- `create_walls --walls '[{start_x,start_y,end_x,end_y,level_id,height?},…]'`
  (batch in ONE transaction; `height` optional per entry, same rule as
  `create_wall` — live 2026-12-08: entry `height 2000` → `max_z 2000`,
  no-height entry → type height) → `[element_id, level_id]` pairs
  (`[[id,level],…]`, `CreateWallsHandler.cs:131,136`) with message
  `Created N walls.` and per-wall progress events. `--dry-run` supported
  (pinned in `DryRunCommitTests.cs:28`): the message and the pairs look
  IDENTICAL to a real run — no `dry_run` field, no `[DRY-RUN]` marker —
  so prove the rollback by re-querying a paired id (its `t` is a
  `DryRunTransaction`, `CreateWallsHandler.cs:85`, but the handler calls
  the parameterless `t.Commit()` at `:134` and builds the result before
  it (`:131`, `:136`), so the ids are dangling; live 2026-12-08:
  re-query → `Element with ID N not found.`). A coincident entry is
  refused INSIDE the batch transaction, per entry with a `Wall N: ` prefix
  (`CreateWallsHandler.cs:100-101`, the guard sits in the loop after the
  `using`): live 2026-12-22, two entries with the second coincident →
  progress `Creating wall 2/2`, exit 4 `Wall 2: The two points coincide
  at ((0, 0)). Give two different points.`, the first wall rolled back by
  `Dispose()`, and the task carries a receipt with
  `commit_status:"rolled_back"` and outcome `unknown` — unlike
  `create_wall`, this refusal is NOT pre-transaction.
- `create_grid` (`start_x/start_y/end_x/end_y` doubles with unit kind
  length, `name` string; all required; `CreateGridHandler.cs:22-35`,
  `SupportsDryRun` and `RequiresDocument` true) → `data{element_id, name,
  start_x, start_y, end_x, end_y}` with the four coordinates rewritten to
  request units and the message `Grid created successfully.`
  (`:81-94`; live 2026-12-22: `--start-x 0 --start-y -5000 --end-x 0
  --end-y 20000 --name Z-C8` → exit 0, `element_id` 1093199, `name`
  "Z-C8"). Refusals, all plain pre-transaction errors (`:52-60`):
  `Missing required parameters: start_x, start_y, end_x, end_y.`, a blank
  `name` → `Missing required parameter: name.`, and the same coincident
  text as `create_wall` (`:59-60` before the `using`; live 2026-12-22:
  5000/5000 twice → `((16.404199, 16.404199))`). `grid.Name = name` at
  `:82` leaves a duplicate name to Revit (not driven). Under `--dry-run`
  only `data.dry_run:true` is stamped — the handler builds no
  `[DRY-RUN]` message variant, so the echoed `element_id` dangles.
- `undo` — posts Revit's Undo command; reports
  `{steps_requested, steps_posted}`. Revit accepts ONE queued undo per
  call (the loop stops when `CanPostCommand` turns false or the post
  throws — `UndoHandler.cs:35-49`; source cannot say which fires), so
  `undo --count 2` posts 1 and says so in the message; repeat the
  command to undo more. Only `count` is read (`UndoHandler.cs:16`,
  `:28`): a raw `steps` key is ignored and the default count 1 posts —
  live 2026-12-20, `steps:2` → "Undo posted: 1 of 1 step(s). Revit
  accepts one queued undo at a time; repeat the command to undo more
  steps." Since PR #361 an unconvertible value is stopped twice: typed
  `undo --count abc` exits 1 at the client (`Error: Parameter 'count'
  must be an integer.` + `Usage: undo [--count <int>]`, nothing sent —
  the `Error: --count must be an integer` form until PR #382; source-read
  2026-12-22), raw
  `count "abc"` exits 4 `Parameter 'count' must be an integer.` —
  since PRs #377/#378 a router `invalid_parameter` refusal:
  `outcome:"not_started"`, the CANONICAL units echo, journal `refused`
  (no echo + `failed` record live 2026-12-20; issue #362 closed).
  Note the schema tolerance: an UNKNOWN key is ignored, so the same
  raw key on a command that does not declare it (e.g. `get_levels`
  `count:"abc"`) answers success (live 2026-12-22: all six levels).
- `--dry-run` — `DryRunTransaction` executes then rolls back; on
  `create_wall` the response says dry-run (`dry_run:true`, a
  `[DRY-RUN] … rolled back.` message and a dangling id echo —
  PR #179/#180 build the result before the rollback) and the element
  must NOT exist afterwards. `create_walls` is the exception: its
  response is word-for-word the real-run one (see its bullet).
  `DryRunTransaction.Commit()` throws unless `Transaction.Commit()` left
  the status Committed (`DryRunTransaction.cs:63-79`), except a RolledBack
  status that `warning_policy=rollback` asked for — the preprocessor
  recorded its failures and the router reports them (`:71-76`). The
  router wraps the throw as exit 4 `Command '<cmd>' failed: Revit
  reports transaction '<name>' as <status> after Commit, so nothing was
  committed.` (the Execute catch, `CommandRouter.cs:171-183`;
  source-read since PR #332 —
  no drive reproduced a non-Committed status). `Dispose()` rolls back
  only a started, open transaction and logs a throwing `RollBack()` as
  `dry_run_transaction_rollback_failed` (`DryRunTransaction.cs:156-174`;
  since PR #336 the rollback is also recorded in the receipt, `:163`).
  On a
  command that does not support it the client exits 1 first (`Error:
  command 'undo' does not support --dry-run`, PR #168); the bridge's own
  refusal is reachable only through `raw -j` and since PR #378 is a
  pre-flight refusal: `error_code:"unsupported_dry_run"`, message
  `Command 'undo' does not support --dry-run` (no trailing period),
  `outcome:"not_started"`, units echo, journal `refused` (live
  2026-12-22). The dry-run mark (`data.dry_run:true`) is stamped by
  `ResponseFinalizer.ApplyDryRun` (`ResponseFinalizer.cs:150-167`) —
  `CommandResponse.MarkDryRun` is deleted — and lands on success AND
  `rolled_back` bodies (live 2026-12-22: `create_wall --dry-run` in m
  kept `data.dry_run:true` with the m echo).

## How to get to it (user POV)

The core value loop: open a model, read it, modify it, undo mistakes —
proven by element-level state, not counts.

## Driving it with the revit-cli client

```powershell
Run "doc-open" ($U + @("doc_open","--path","$SCRATCH\model.rvt"))
# doc_open can pop the "Default Family Template File Invalid" dialog ->
# run the dialog sweep right after, before concluding a timeout.
# first open of the rac sample: ~9 s; re-opening the same path ~1 s (exit 0 both)
Run "doc-open-nopath" ($U + @("doc_open"))   # CLIENT exit 1 "Error: --path is required" (the bridge's "Missing 'path' parameter." needs raw -j)

Run "levels" ($U + @("get_levels"))                 # e.g. Level 1 -> 311
Run "levels-ft" ($U + @("--units","length=ft","get_levels"))   # SAME numbers (8.858 for Ceiling) — elevation is raw feet

# paging on this family (live 2026-12-13, PRs #231/#232 and #254-#257):
Run "levels-paged" ($U + @("get_levels","--limit","1"))        # count 1, total_count 6, limit 1, offset 0, has_more true; stderr also prints "has_more: true. Run again with --offset 1 for the next page." (live 2026-12-13)
Run "levels-bad"   ($U + @("get_levels","--offset","-1"))      # exit 4 "Parameter 'offset' must be an integer of 0 or more. Got '-1'."
Run "rooms-paged"  ($U + @("get_rooms","--limit","1"))         # count 1, total_count 14, has_more true (rac sample)
Run "rooms-tail"   ($U + @("get_rooms","--offset","100000"))   # count 0, total_count 14, has_more false
# with rme_advanced active: get_pipes --limit 1 -> count 1, total_count 488, has_more true
# search_elements --category OST_Walls --param_name Structural --param_value No --limit 1
#   -> count 1, total_count 45 on the pristine sample, has_more true, param_value echoed
Run "wall" ($U + @("create_wall","--start-x","0","--start-y","0",
                   "--end-x","5000","--end-y","0","--level-id","<LEVEL_ID>"))
# exit 0; capture element_id from the result
Run "element" ($U + @("get_element_by_id","--element_id","<WALL_ID>"))    # exit 0, Walls data
Run "undo"   ($U + @("undo"))                       # "steps_posted": 1
Run "element-gone" ($U + @("get_element_by_id","--element-id","<WALL_ID>"))
# exit 4 + "Element with ID <id> not found." — AND the error JSON still carries the units echo

Run "dry-wall" ($U + @("create_wall",...,"--dry-run"))   # success, dry_run:true
Run "dry-requery" ($U + @("get_element_by_id","--element_id","<DRY_WALL_ID>"))
# exit 4 not found — the rollback is real

# height applied (live 2026-11-26):
Run "wall-h2000" ($U + @("create_wall",...,"--height","2000"))
Run "box-h2000"  ($U + @("get_element_boxes","--element_ids","<ID>"))     # max_z 2000
Run "wall-noh"   ($U + @("create_wall",...))                               # no --height
Run "box-noh"    ($U + @("get_element_boxes","--element_ids","<ID>"))     # max_z 4000 (wall type)
Run "wall-h0"    ($U + @("create_wall",...,"--height","0"))               # ignored silently -> height 4000 (live 2026-12-06)
# PR #383 (issue #356), live 2026-12-22 on the rac copy (Level 1 = 311):
Run "wall-coincident" ($U + @("create_wall","--start-x","1000","--start-y","1000","--end-x","1000","--end-y","1000","--level-id","311"))   # exit 4 "The two points coincide at ((3.28084, 3.28084)). Give two different points." — 1000 mm shown in internal FEET, no error_details/outcome/error_code, units echo present
Run "wall-coincident-dry" ($U + @("create_wall","--start-x","0","--start-y","0","--end-x","0","--end-y","0","--level-id","311","--dry-run"))   # same shape BEFORE the transaction: no dry_run mark; `task -ti <id>` carries NO receipt key
Run "walls-coincident" ($U + @("create_walls","--walls",'[{"start_x":0,"start_y":0,"end_x":5000,"end_y":0,"level_id":311},{"start_x":0,"start_y":0,"end_x":0,"end_y":0,"level_id":311}]'))   # progress "Creating wall 2/2", exit 4 "Wall 2: The two points coincide at ((0, 0)). …"; the guard sits INSIDE the batch transaction, so `task -ti <id>` shows receipt commit_status "rolled_back" (outcome unknown)
Run "grid" ($U + @("create_grid","--start-x","0","--start-y","-5000","--end-x","0","--end-y","20000","--name","Z-C8"))   # exit 0, data{element_id 1093199, name "Z-C8", start/end echoed in request units}, "Grid created successfully."
Run "grid-coincident" ($U + @("create_grid","--start-x","5000","--start-y","5000","--end-x","5000","--end-y","5000","--name","Z-C8-BAD"))   # exit 4 "The two points coincide at ((16.404199, 16.404199)). Give two different points." (pre-transaction)
# live 2026-12-19 (Level 1 = 311 on the rac copy): get_levels --limit 1 -> count 1,
# total_count 6, has_more true + the "has_more: true. Run again with --offset 1 for
# the next page." stderr notice; create_wall 0,3000 -> 5000,3000 --level-id 311
# --height 2000 -> element_id 1093204, height 2000; get_element_boxes
# --element_ids 1093204 -> max_z 2000 (the omitted height still gives 4000);
# undo, then ~2 s later get_element_by_id --element_id 1093204 -> exit 4
# "Element with ID 1093204 not found."
# live 2026-12-20 (same copy): create_wall 0,0 -> 6000,0 --level-id 311 --height 2500
# -> element_id 1093201, height 2500; get_element_boxes --element_ids 1093201 ->
# max_x 6000, max_z 2500; undo -> "Undo posted: 1 of 1 step(s). …"; get_element_boxes
# --element_ids 1093201 -> found:false. A --dry-run wall 0,1000 -> 6000,1000
# (no height) echoed element_id 1093203, height 4000, dry_run:true,
# "[DRY-RUN] Wall validated and rolled back."; 1093203 re-queried -> found:false.

# undo --count 2 over two fresh walls (live 2026-11-26):
Run "undo-2" ($U + @("undo","--count","2"))
# exit 0; data {steps_posted: 1, steps_requested: 2}; message
# "Undo posted: 1 of 2 step(s). Revit accepts one queued undo at a time; repeat the command to undo more steps."
Start-Sleep 2
Run "gone-2nd" ($U + @("get_element_by_id","--element_id","<SECOND_WALL>"))   # exit 4
Run "undo" ($U + @("undo"))                                                    # steps_posted 1 of 1
Start-Sleep 2
Run "gone-1st" ($U + @("get_element_by_id","--element_id","<FIRST_WALL>"))    # exit 4
Run "undo-0"  ($U + @("undo","--count","0"))    # exit 4 "Steps must be between 1 and 20."
Run "undo-21" ($U + @("undo","--count","21"))   # exit 4, same message
Run "undo-steps" ($U + @("undo","--steps","1")) # CLIENT exit 1 "Error: unknown parameter '--steps' for 'undo'" (raw -j with "steps":2 exits 0 but posts 1, the default count — live 2026-12-20)
Run "undo-count-abc" ($U + @("undo","--count","abc"))   # CLIENT exit 1 "Error: Parameter 'count' must be an integer." + "Usage: undo [--count <int>]" (the "Error: --count must be an integer" form live 2026-12-20, PR #361; wire form since PR #382, source-read 2026-12-22; raw count "abc" -> exit 4 "Parameter 'count' must be an integer.", invalid_parameter refusal with canonical units echo + journal "refused" since PRs #377/#378)
Run "undo-dry"   ($U + @("undo","--dry-run"))   # CLIENT exit 1 "command 'undo' does not support --dry-run"

# doc_open over a dirty active document + doc_close shapes (live 2026-12-02, after the wall/undo drives):
Run "doc-open-again" ($U + @("doc_open","--path","$SCRATCH\model.rvt"))   # exit 0 even with is_modified:true on the active doc
Run "doc-close"      ($U + @("doc_close"))                                # exit 4 "Cannot close the active document via API. ..." (under require_expected_document=true the gate text answers instead, live 2026-12-14)
Run "doc-close-all"  ($U + @("doc_close","--all"))                        # exit 0 {closed_count:0, skipped_active:true} "No documents were closed."
Run "doc-open-second" ($U + @("doc_open","--path","$SCRATCH\rme.rvt"))    # exit 0; doc_list -> total_count 2, active = rme
Run "doc-list-2"     ($U + @("doc_list"))
Run "doc-open-back"  ($U + @("doc_open","--path","$SCRATCH\model.rvt"))   # re-activate the rac sample for the next feature
```

## The write receipt (PR #336, live 2026-12-19)

- Every write handler that runs inside `DryRunTransaction` records a
  `WriteReceipt` from the transaction's ending: `Commit()` records
  `committed` or `rolled_back` (`DryRunTransaction.cs:54-84`) and
  `Dispose()` records `rolled_back` for a transaction the handler left
  open (`:156-174`, the record at `:163`).
  `WriteReceiptCapture.RecordCommit` (`WriteReceiptCapture.cs:25-39`)
  keeps the commit fields and CLEARS the id lists on a rollback — a
  rollback raises `DocumentChanged` for the reverted elements too, and a
  receipt must never claim a change that did not stick; `RecordChange`
  (`WriteReceiptCapture.cs:53-61`) is fed by `OnDocumentChanged`
  (`BridgeApp.cs:111-120`). `CommandRouter.Execute` copies the receipt to
  the task when any commit was recorded (`CommandRouter.cs:190-192`).
- It surfaces ONLY on the task payload — `revit-cli task -ti <id>`,
  `GET /api/task/{id}`, `?request_id=`, the dedup replay and the skip's
  200 all share `BuildTaskStatusPayload` (`CliHttpServer.cs:969`)
  — and on the terminal ledger line; never in the SSE terminal frame nor
  the sync `/api/execute` body (`TaskInfo.Receipt` is `[JsonIgnore]`,
  `TaskInfo.cs:49-50`). Shape
  `{commit_status, transaction_name, dry_run, document_title?,
  document_path?, created[], deleted[], modified[], created_count,
  deleted_count, modified_count}`
  (`WriteReceipt.cs`; since PR #438 the counts join and every id list
  is capped at 200 entries — `MaxIdsPerList` at `:23`, the counts at
  `:54-67`).
- Live 2026-12-30: `create_wall 0,0→1000,0 --level-id 311` →
  `commit_status:"committed"`, `created:[1093199,1093200]`,
  `created_count:2`, `modified:[86962]`, `modified_count:1`,
  `transaction_name:"CLI Create Wall"`,
  `document_title:"model"`, `dry_run:false`, task outcome `applied`. The
  same with `--dry-run` → `commit_status:"rolled_back"`, `dry_run:true`,
  `transaction_name:"[DRY-RUN] CLI Create Wall"`, EMPTY lists, outcome
  still `applied` (a completion is always `applied`,
  `TaskStateMachine.cs:108-113`), and the echoed element id is gone. A
  wall rolled back by `warning_policy=rollback` → task `status:"failed"`,
  `outcome:"rolled_back"`, receipt `commit_status:"rolled_back"`.
- Outcome refinement: a handler that answers an error AFTER a commit
  reads `failed` + `applied`, because
  `OutcomeOf(result).RefinedByReceipt(task.Receipt)`
  (`CliCommandHandler.cs:48`, `TaskStatus.cs:72-77`) turns `unknown`
  into `applied` when the receipt is committed and not empty; a
  rolled_back receipt leaves `unknown`. Handlers that use a raw
  `Transaction` (e.g. `export_view`, `ExportViewHandler.cs:145`), reads
  and pre-handler refusals record no receipt. `create_walls` records one
  too — its `t` is a `DryRunTransaction` (`CreateWallsHandler.cs:84`).

## Gotchas

- `expected_document` (PR #229/#230; live 2026-12-12) — any request may
  carry the top-level field (client flag `--expect-document <title or
  path>`). The router refuses the command BEFORE any handler when it
  matches neither the active document's title nor its path: exit 4,
  message `Document mismatch: expected '<x>', but the active document is
  '<title>' (<path>). Pass the title or path from document_info.` plus a
  structured `document_mismatch{expected,actual_title,actual_path}` and
  top-level `outcome:"not_started"` (`Abstractions/CommandResponse.cs:135-145`; live
  2026-12-18; since PRs #377/#378 the refusal also carries the units
  echo and journals `refused`) —
  these paths are NOT sanitized (built directly, not via Error). No
  document open → the router's `no_document` phase answers FIRST
  (`CommandRouter.cs:263-265` before the mismatch check at `:267-273`),
  so for every command in this file except `doc_open` the "…but no
  document is open." variant is unreachable (live 2026-12-22). Opt-in:
  absent/blank matches everything — under the default
  `require_expected_document` false (PR #289). With that key true, an
  absent expectation refuses every write in this file except `doc_open`
  BEFORE the handler: exit 4 `Command 'create_wall' modifies the
  document but the request named no expected_document. Pass
  --expect-document <title or path> from document_info, or set
  require_expected_document to false.` plus a WARN `document_unconfirmed`
  line; the mismatch check runs first (live 2026-12-14: five refusals,
  `--expect-document nope.rvt` answered the mismatch, `doc_open` and
  `get_levels` passed). A bare file name is neither title nor path:
  `--expect-document model.rvt` on a document titled `model` at
  `…\model.rvt` answers the mismatch (live 2026-12-14). Batch sub-commands inherit the parent
  expectation, and `batch` as a whole carries it.
- The sample copy inherits the source file's read-only attribute
  (`is_readonly_file:true` in `doc_list`/`document_info`); Revit still
  opens it writable (`is_readonly:false`) and every mutation works —
  the model is simply never saved.
- `document_info.is_modifiable` read `false` on every document the
  harness opened (read-only file or writable copy). The `IsModifiable`
  guards in `doc_open`/`doc_save`/`doc_save_as`/`doc_sync` therefore
  never fired in any drive; do not claim they protect anything until a
  drive shows one firing. Unlike that guard, `doc_sync`'s `IsWorkshared`
  refusal DOES fire and was live-proven 2026-12-12 (PR #242): on the
  non-workshared sample, `doc_sync --wait_for_lock false` exits 4
  `Document is not workshared. Synchronize with central requires a
  workshared document.` — which proves the flag passes the client
  (before #242 the client exited 1 `unknown parameter '--wait_for_lock'`
  because the handler read keys its schema did not declare). Since #242
  the schema lists six parameters (`save_local_after` wired to the save
  switch, `wait_for_lock` declared default true); since PR #358 (issue
  #246, closed) `compact` and `save_local_before` are read AND applied:
  `DocSyncOptions.FromParameters` (`DocSyncOptions.cs:32-49`) defaults
  them to false and true, `DocSyncHandler.cs:58` takes the request and
  `:68-69` sets `SaveLocalBefore` and `Compact` on the sync options, and
  the success data carries `compacted`, `saved_local_before` and
  `saved_local_after` (`:95-97`). PR #360 closed #247: no handler reads
  undeclared keys. Live 2026-12-20: the `doc_sync` schema shows
  `compact` default false, `save_local_before` and `save_local_after`
  default true; a `doc_sync` whose parameters were `compact:true,
  save_local_before:false` (plus the two true defaults) on the
  non-workshared document was refused before the sync, exit 4 `Document
  is not workshared. Synchronize with central requires a workshared
  document.` (the error JSON keeps the units echo). Since PR #407
  (merged 0dae07e, 2026-12-28) `doc_sync` implements
  `IDestructiveCommand` ONLY for `compact` or `relinquish`
  (`DocSyncHandler.cs:16-18`), so those calls park on the destructive
  decision BEFORE the handler — live 2026-12-28 on the non-workshared
  scratch: `doc_sync --compact true --no-wait` parked with decision
  `d_5d962a58…` (`pending_decisions 1`), a decline answered
  `not_started` / `declined_by_human` with a `refused` journal record
  and the handler never ran; the same call with NO flags ran ungated
  and hit the `IsWorkshared` refusal immediately (task
  `failed`, outcome `unknown`, zero decisions); raw `compact:"abc"`
  answered the pre-gate `Parameter 'compact' must be a boolean.` with
  `outcome not_started` (PR #378 order). Plain syncs and
  `save_local_before`/`save_local_after` alone stay ungated (live
  2026-12-28).
- `search_elements` matches enum-backed parameters by label AND number
  (live 2026-12-06, `--category OST_Walls`, wall `Structural`: `eq "No"`
  → 45, `eq "Yes"` → 11, `eq "0"` → 45 — the matcher compares
  `AsValueString` for non-string storage; the 48 of 2026-12-03 counted
  three walls that session had created — the pristine sample has 56).
  `--category` takes the built-in name: `Walls` is `Invalid category:
  Walls` (exit 4) here, while `get_elements --category Walls` silently
  lists every element. The rac sample's `Function` still returns 0 hits
  for every
  operator INCLUDING `contains "a"` — no element in the sample carries a
  Function value, so it is a data fact, not a matching failure; use
  `Structural` or a text parameter (`Comments`, `Mark`) for a positive
  enum case. Numeric-stored parameters match numerically
  (`SearchElementsHandler.cs:114-125`, source-read 2026-12-17).
- `steps_posted` counts accepted `PostCommand` calls, not completed undos;
  the handler returns before the Revit UI thread runs them. Sleep ~2 s
  before the element-level proof, and re-query once if it still says found.
- `steps` is NOT a parameter: `undo` reads only `count`
  (`UndoHandler.cs:16`, `:28`), so a raw `steps:2` is ignored and posts
  1 (live 2026-12-20: "Undo posted: 1 of 1 step(s). Revit accepts one
  queued undo at a time; repeat the command to undo more steps.").
  Typed `undo --steps 1` is stopped by the client (exit 1 `Error:
  unknown parameter '--steps' for 'undo'`, PR #168) — and since PR #361
  so is an unconvertible value: `undo --count abc` exits 1 `Error:
  --count must be an integer` before any request, while its raw twin
  `count "abc"` is the bridge's exit 4 `Parameter 'count' must be an
  integer.` — since PRs #377/#378 with the canonical units echo and
  journal `refused` (issue #362 closed; live 2026-12-22 via the
  `undo` schema, which declares `count`; an unknown key such as
  `get_levels count:"abc"` is ignored and answers success). Same
  client-side stop for a missing `--path` on `doc_open`
  (`Error: --path is required`).
- Typed dispatch reads each command's schema LIVE (`GET
  /api/commands/{name}`, `fetcher.go:53-96`) in every process; the 30-min
  disk cache is only the fallback when the bridge is unreachable. Live
  2026-12-10: a cache edited to carry `height` default 9999 was ignored
  (the typed wall still got the type height 4000), and with the bridge
  stopped the same cache served `commands`, `schema` and command
  resolution (the live schema declares no `height` default).
- Undo proofs must be element-level: `get_elements` `count` is the 500
  row page size, not the total (`total_count` carries the total since
  PR #256).
- The sample model is never saved: mutations ride the session and vanish
  when our Revit exits; never call `doc_save`.
- A Revit UI dialog (missing links, template warning) blocks the main
  thread and looks like a timeout — sweep dialogs first, then re-drive.
- A UI (WM_CLOSE) close of the document a parked or running task
  recorded is cancelled by `DocumentClosingGuard`
  (`DocumentClosingGuard.cs:17-25`, wired `BridgeApp.cs:104-109`),
  which logs `document_close_refused`; the guard compares the task's
  recorded title (`task.DocumentTitle`, set at `CliCommandHandler.cs:29`)
  and covers ONE task at a time, sitting idle when nothing is parked
  (`waiting_for_user`, the preferred case) or running against that
  document. The recorded zero-document WM_CLOSE journey only works when
  no task waits or runs against the document being closed.
- Reaching the ZERO-DOCUMENT state needs a fresh launch before the first
  `doc_open` (live 2026-12-19) or a UI close — `WM_CLOSE` to the
  MDI child window of an unmodified document (live 2026-12-17);
  `doc_close` cannot produce it itself (`--all` skips the active
  document), and only that state shows the base `No active document.`
  refusal.
