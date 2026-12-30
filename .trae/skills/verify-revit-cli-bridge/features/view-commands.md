# View commands (create, duplicate, activate, zoom, template, section box, exports, visibility)

## Sub-features

Read-only lock — since PR #233 every command in this file is a WRITE to
the lock except `get_element_boxes` and `get_views`. Both carry
`IReadOnlyCommand` (`GetElementBoxesHandler.cs:10`,
`GetViewsHandler.cs:10`), and the schema of `get_element_boxes` shows
`read_only` true (live 2026-12-13). So the router lets them through
while the lock is on (`CommandRouter.cs:288-290`; `get_element_boxes`
source-read, not driven under the lock; `get_views` shares the branch
with the `get_*` list commands). No write command here carries it, so
`set_active_view`,
`zoom_to_fit`, `export_view`, `export_element_snapshot`, and the rest
are refused with exit 4 "…is blocked: the bridge is in read-only mode."
carrying top-level `outcome:"not_started"`, the units echo and journal
outcome `refused` (`CommandRouter.cs:288-290` then `:304-310`; live
2026-12-18 for `zoom_to_fit`, echo + refused re-proven live 2026-12-22
on `create_wall`)
while the lock is on (see auth-and-config.md). `select_elements`
carries no marker either, so the lock blocks its read half as well as
its write half (live 2026-12-13: `select_elements --limit 1` and
`select_elements --element_ids 198694` both exit 4 under the lock).
`get_views` — the read
sibling of this family — is itself paged since PR #231. Its envelope
has the keys count, has_more, limit,
offset, total_count and views (`PaginatedQueryHandler.cs:146` calling
`PagedResultBuilder.ToEnvelope`, `PagedResultBuilder.cs:184-192`, PR #296).
In it, count is the rows on this page and total_count is every row
the filter matches. The default `limit` is 500 (live 2026-12-12). Live
2026-12-13 on a pristine rac_basic: `get_views` answers count 43 equal
to total_count 43 with has_more false (an earlier pass read 45 after
that session had duplicated views, inferred; live 2026-12-19 the 45 is
measured: 43 before, then `create_view --type plan --level_id 311
--name "Maint 336"` → `element_id` 1093217 "View created
successfully." and `duplicate_view --view_id 1093217 --name "Maint 336
dup" --activate true` → `new_view_id` 1093227, `activated:true`, and
`get_views` answers 45; `--is_template true` still totals 9). `--limit 2` answers
count 2, total_count 43 and has_more true, and the client prints
`has_more: true. Run again with --offset 2 for the next page.` on
stderr (PR #252). `limit` is 1 to 5000 and `offset` is 0 or more
(`PagedResultBuilder.cs:67-81`). Any other value is status `error`,
client exit 4 (`--limit 0`: `Parameter 'limit' must be an integer from
1 to 5000. Got '0'.`, live 2026-12-13). A page over
`max_page_size_bytes` (4 MiB default) is cut and answers has_more
true. On golden_nugget with `max_page_size_bytes` at 2400,
`get_views --limit 100` gave 22 of 426, and `--offset 22` gave the
next 23 (live 2026-12-13). `--is_template` FILTERS, it does not merge:
the default (absent) hides every template, `--is_template true` returns
TEMPLATES ONLY (`.Where(v => isTemplate is null || v.IsTemplate ==
isTemplate.Value)`, `GetViewsHandler.cs:47` — non-templates are dropped,
so the schema text "include view templates in results" misleads), and
`--is_template false` behaves like the default. Live 2026-12-15 on the
pristine rac copy: `get_views` totals 43, `get_views --is_template true`
totals 9 with nine `is_template:true` rows and zero false rows.

Shared guard — the temporary-visibility quartet (`hide_elements`,
`unhide_elements`, `isolate_elements`, `clear_temporary_isolate`)
resolves its view through `HandlerUtilities.TryResolveView` +
`ViewEligibility` (see annotation-commands.md for the policy matrix and
the PR #158 `eligible_view_types` schema field). Every
`IViewPolicyCommand` publishes `eligible_view_types` — in this family
the quartet AND `duplicate_view`, `zoom_to_fit`,
`export_element_snapshot`, `get_element_boxes` (`DuplicateViewHandler.cs:10`, `ZoomToFitHandler.cs:11`,
`ExportElementSnapshotHandler.cs:13`, `GetElementBoxesHandler.cs:10-12`;
live schema 2026-12-12: `get_element_boxes` publishes the seven-name
AnyPrintableView measured table, PR #215; eight more implement it
outside this family — `TagRooms`, `GetSymbolInstances`,
`CreateDimensions`, `CreateTextNote`, `CreateSpotElevation`,
`CreateSpotCoordinate`, `CreateFilledRegion`, `CreateDetailLines` —
and all fifteen are published by the one `BuildDef` branch,
`CliBridge/Discovery/CommandSchemaCache.cs:91`); the
bespoke resolvers below (`set_section_box`, `export_view`,
`create_view`, `apply_view_template`) do not. Two extra up-front rules
landed in PR #143: a non-printable target (`CanBePrinted == false`:
schedules, Project Browser, placeholder sheets) is refused before the
Revit API is touched, and the target view itself cannot be in
`element_ids`. Only hide and unhide enforce that second rule
(`HideElementsHandler.cs:60-62`). `isolate_elements` has no self check
(see Gotchas). Sheets ARE printable, so plan/sheet/3D pass and only
schedules and browser rows fall to the generic refusal.

- `create_view --type plan|ceiling_plan|structural_plan|area_plan|section|3d
  [--level_id --name --template_id]` (level_id required for the four plan
  types and section; PR #142 fixed `ViewPlan.Create(doc, viewFamilyTypeId,
  levelId)` — all four plan types used to fail) → `{element_id,name,
  view_type,dry_run}` (FloorPlan / CeilingPlan / EngineeringPlan / AreaPlan
  / Section / ThreeD). Since PRs #377/#378 the missing/bad type checks
  run in the router pre-flight (`ParamValidator` over the schema enum,
  `CommandRouter.cs:244-251`): missing → `Parameter 'type' is
  required.` (raw only — typed, the client exits 1 `Error: --type is
  required`), bad type → `Parameter 'type' must be one of: plan,
  ceiling_plan, structural_plan, area_plan, section, 3d.` — live
  2026-12-22 for `type:"nope"` (exit 4, `invalid_parameter`,
  `outcome:"not_started"`, canonical units echo, journal `refused`;
  the handler's own `CreateViewHandler.cs` branches are unreachable
  via the router); the 2026-12-08/13 build answered `Missing 'type'
  parameter. …` / `Unsupported view type: 'nope'. …`;
  missing/bad level → `Failed to create view. Check level_id and view
  type.`. Since PR #243 a `template_id` that names no view template —
  an unknown id or an element that is not a template — refuses with
  exit 4 `Element with ID <id> is not a view template.` (live
  2026-12-12 for 999999999 and for the level id 311, on create_view
  and duplicate_view alike; the rollback leaves no view behind —
  get_views count unchanged) where it used to exit 0 and create the
  view without the template. A NON-NUMERIC `template_id` never
  reaches that check since PR #361: typed `create_view --template_id
  abc` is a client exit 1 `Error: --template_id must be an integer`
  plus the `Usage:` line, and raw `template_id "abc"` is exit 4
  `Parameter 'template_id' must be an integer.` with the CANONICAL
  `units` echo and journal `refused` (PRs #377/#378 closed issue #362;
  no units key live 2026-12-20) — the silent
  without-template creation of #248 is gone. A taken
  `name` is swallowed by Revit (`Level 1(1)`), unlike `duplicate_view`.
  Dry-run: `dry_run:true`, `[DRY-RUN] View validated and rolled back.`,
  and the result still carries the rolled-back `element_id`, `name` and
  `view_type` (the snapshot is evaluated inside the transaction before
  the rollback, PR #180; live 2026-12-08) — the id does NOT exist
  afterwards, so prove the rollback by re-querying it. Live 2026-12-19:
  the dry-run's `name` is "Level 1(1)" (Revit's own auto-name beside the
  existing Level 1) and the `element_id` is echoed.
- `duplicate_view --view_id [--mode duplicate|with_detailing|as_dependent
  --name --template_id --activate]` → `{new_view_id,name,mode,activated}`.
  A missing id stops before the view lookup. Typed, the client exits 1
  with `Error: --view_id is required` plus a Usage line. Raw
  `{"command":"duplicate_view","parameters":{}}` exits 4 with
  `Parameter 'view_id' is required.` — since PRs #377/#378 a router
  `invalid_parameter` refusal (`view_id` is `Required` in the schema;
  `DuplicateViewHandler.cs` check unreachable; live 2026-12-22 — the
  2026-12-13 build answered `Missing required parameter: view_id.`).
  An id that names no View → `View with ID N not
  found.` (`HandlerUtilities.cs:196` — the `TryResolveOptionalView`
  sibling; `:100` is `TryResolveView`) with a `rejection`
  {kind:"NotFound",reason:"None",policy:"AnyPrintableView"} (live
  2026-12-03; the old `Element with ID N is not a view.` is gone with the
  guard rework) and top-level `outcome:"not_started"` — every view
  refusal carries it, since each branch funnels through
  `CommandResponse.ViewRejected` (`HandlerUtilities.cs:214-233`, the
  Template arm at `:224-229`,
  `Abstractions/CommandResponse.cs:118-126`; PR #333; since PRs
  #377/#378 with the units echo and journal `refused`). Template source → `View N is a
  view template. Pass a
  view that is not a template.` (the shared TemplateMessage, before the
  cannot-be-duplicated wording); taken name → exit 4
  `Failed to duplicate view: Name must be unique.` followed by
  `\r\nParameter name: name` (rolled back, no duplicate left; live
  2026-12-06); activation failure → `View duplicated as 'X' (id N) but
  could not be activated: ...` (not reachable in the rac sample; a
  duplicated schedule activates fine). Dependent duplicates get Revit's
  own `Level 1 - Dependent 1` name. The `mode` mapping runs through
  `ParseMode` (DuplicateViewHandler): every declared value has an arm
  and an undeclared value throws `ParameterReader.NotOneOf` with the
  validator's sentence — the router pre-flight refuses it first, so
  both layers answer `Parameter 'mode' must be one of: duplicate,
  with_detailing, as_dependent.` (live 2026-12-22 on the merged build:
  raw `mode:"bogus"` refused, `as_dependent` still duplicates).
- `set_active_view --view_id` → `{view_id,view_name,view_type}`; sets
  `UIDocument.ActiveView` immediately (no `RequestViewChange`), so the
  next queued command sees the new view. The id path goes through
  `TryResolveOptionalView` + `AnyPrintableView` (live 2026-12-03):
  template → `View 9599 is a view template. Pass a view that is not a
  template.` with `rejection` {kind:"Product",reason:"Template",
  view_type:"CeilingPlan",view_id} and `outcome:"not_started"` (live
  2026-12-18 and 2026-12-19: exit 4, the same template 9599, with
  `policy:"AnyPrintableView"`; 960621 → exit 0); missing id → `View with
  ID N not
  found.` (kind NotFound); a schedule is REFUSED — `View 'Planting
  Schedule' (Schedule) is not a printable view.`
  {reason:"NotPrintable"} (exit 4, live 2026-12-13 with
  `--view_id 959491`) — because a schedule cannot be activated
  anyway (the Revit API answers "Cannot make a template view active" for
  templates). `view_name` IS declared (`SetActiveViewHandler.cs:23-26`;
  `view_id` itself is `Required = false` at `:21`), so the typed name
  path works: `set_active_view --view_name "Level 1"` → exit 0
  `{view_id:312,view_name:"Level 1",view_type:"FloorPlan"}`, "Active
  view changed successfully." (live 2026-12-20). A bare
  `set_active_view` passes the client (neither parameter is required)
  and exits 4 at the bridge `Missing required parameter: view_id or
  view_name.` (`:44-45`; live 2026-12-20). The name path matches
  NON-template views only: its
  refusals exclude templates (`SetActiveViewHandler.cs:57-66`,
  source-read 2026-12-17). Sheets and 3D are printable and activate.
- `zoom_to_fit [--element_id | --element_ids]` → `{zoom_type:"all"}` or
  `{zoom_type:"elements",element_count,element_ids}`; acts on the ACTIVE
  view only, on BOTH paths — the handler declares and reads only
  `element_id`/`element_ids` (`ZoomToFitHandler.cs:19-23`, `:44-45`) and
  takes the view from `TryResolveActiveView` (`:38-42`). Typed
  `--view_id 312` is a client exit 1 `Error: unknown parameter
  '--view_id' for 'zoom_to_fit'` + `Known parameters: element_id,
  element_ids` (live 2026-12-19 and 2026-12-20); a RAW `view_id` is
  IGNORED — live 2026-12-20, `raw -j {"command":"zoom_to_fit",
  "parameters":{"view_id":312}}` while `{3D}` was active answered
  "Zoomed to fit all elements." for the ACTIVE `{3D}`, not view 312
  (the earlier source-read claim that it zooms 312 was wrong:
  `HandlerUtilities.cs:128` belongs to another resolver). Non-graphical active view → `View 'Planting Schedule'
  (Schedule) is not a graphical view; there is nothing to zoom.`; a null
  active view → `No active view.`; a printable view not open in the UI →
  `Active view is not open in the UI.`
- `apply_view_template` declares seven parameters (PR #166; live
  2026-12-03): `template_id` (optional) or `template_name` (either one),
  plus target selectors `view_ids`, `view_id`, `view_type`, `all_views`,
  `all_non_template`. → `{template_id,total,success_count,fail_count,
  results[{view_id,view_name,success,error}]}` — the result carries
  `template_id` even when the caller passed `template_name` (live
  2026-12-13: `--template-name "Architectural Elevation" --view-type
  Elevation` answers `template_id: 9605`, `total: 4`,
  `success_count: 4`; live 2026-12-19: `--template_id 9599 --view_ids
  1093224` → "Applied view template: 1 succeeded, 0 failed.",
  `results[0].view_name` "Maint 336 tpl", `error` null). `all_non_template` is read
  as an alias of `all_views` (live: `--template-id 9599
  --all-non-template true` reports rows for every non-template view).
  Per-view failures are rows, the command stays exit 0. `Element with ID
  N is not a view template.` / `No target views found. Use view_id,
  view_ids, view_type, or all_views.`
- `set_section_box --view_id <3D> --element_ids` (or all six bounds) →
  `{view_id,view_name,active:true,source:"elements"|"explicit",
  min_x..max_z}` in the request length unit (live: the result carries
  `view_name:"{3D}"`); `toggle_section_box --view_id [--enable]` →
  `{view_id,view_name,active}` ("Section box enabled./disabled.").
  Non-3D id → `Element with ID N is not a 3D view.`; non-3D active view →
  `Active view is not a 3D view. Provide view_id of a 3D view instead.`;
  perspective → `Perspective views do not support section boxes.`
  (`SetSectionBoxHandler.cs:187-188`, live 2026-12-06 on Kitchen 699851);
  a view TEMPLATE as the target answers the not-3D text, not a template
  wording — `set_section_box --view_id 9599` exits 4
  `Element with ID 9599 is not a 3D view.` (live 2026-12-15); a
  template whose family IS 3D passes that check and answers
  `Cannot set a section box on a view template.`
  (`SetSectionBoxHandler.cs:184-185`, source-read 2026-12-17);
  `min >= max` → `Invalid bounds: each min coordinate must be less than
  the corresponding max coordinate.` Both support `--dry-run` with no
  marker in the message. `-ids` (the schema's short flag) IS bound by
  the Go client as `element_ids` (live 2026-12-03: `set_section_box
  --view_id 960621 -ids 176804` exited 0 with real bounds); the old
  "not bound" gotcha is stale.
- `export_view --view_name [--output_path --file_type --dpi --fit_direction
  --zoom_type --resolution --zoom_value]` → `{view_id,view_name,
  output_path,file_size,file_type,dpi,fit_direction,zoom_type,resolution,
  export_range,shadow_file_type}` and "View exported successfully."
  (live 2026-12-10, after PR #187: by name it exits 0, `--dpi 72` echoes
  `dpi:"DPI_72"`, file_size 98225. Live 2026-12-13 and 2026-12-19 the same drive
  exits 0 with file_size 98410). The handler checks only `IsTemplate`
  on the view that is ACTIVE when the command starts
  (`ExportViewHandler.cs:57-58` — no `TryResolveView`, no printability
  guard; the `cannot be exported` text is handed to `ViewRejected`, which
  emits the shared template message for a Template verdict,
  `HandlerUtilities.cs:240-245`) — unreachable live, because the Revit
  API refuses to make a template active (live: even `execute_raw`
  setting `ActiveView` to a template throws "Cannot make a template view
  active"). By name, templates are EXCLUDED from the match and the
  comparison is case-insensitive over ALL non-template views
  (`ExportViewHandler.cs:64-77`): exactly one match exports (`level 1`
  exports Level 1), zero matches keep the name miss `View
  'Architectural Reflected Ceiling Plan' not found in the document.`
  (live 2026-12-06 and 2026-12-10), and MORE THAN ONE match refuses with
  exit 4 `More than one view is named '<name>'. Pass a unique view name.
  Candidates: <id> <name> (<view_type>); ...` listing every candidate
  (PR #208, `ViewEligibility.AmbiguousNameMessage`,
  ViewEligibility.cs:185-186; live 2026-12-11: rac 'Kitchen' lists
  `699851 Kitchen (ThreeD); 998189 Kitchen (Rendering)`). The refusal is
  a plain error — NO structured `rejection` object
  (live 2026-12-13: `export_view --view_name Kitchen` exits 4 with
  `More than one view is named 'Kitchen'. Pass a unique view name.
  Candidates: 699851 Kitchen (ThreeD); 998189 Kitchen (Rendering)`. The
  JSON has the keys message, status, task_id and units and no rejection
  key). With a name the
  handler switches the active view to the target BEFORE opening the
  transaction (`:141-147`) and restores the previous one in a `finally`
  (`:167-171`), so the
  active view is unchanged afterwards — also after a failed export (live
  2026-12-10: {3D} and Level 2 both survived). Without `--view_name` the
  active view is exported. `--output_path` defaults to
  `<temp>\revit_export.png` (`:80-82`); `--dpi` defaults to `300` →
  `dpi:"DPI_300"`; `dpi` is a schema string enum, so a bad value refuses
  in the router pre-flight `Parameter 'dpi' must be one of: 72, 150,
  300, 600.` before units and the view gate. The value mappings live in
  `ImageExportFormats` (Handlers/Views), shared by both export
  handlers: every declared value has an arm, an absent `dpi` defaults
  at the read (`?? "300"`, `ExportViewHandler.cs:86`), an absent
  `file_type` is DERIVED from the output path's extension
  (`:88-94`; the snapshot falls back to `"png"` only when
  `output_path` is also absent, `ExportElementSnapshotHandler.cs:98`),
  and an undeclared value throws
  `ParameterReader.NotOneOf` with the SAME sentence the router uses —
  so the API-visible refusal is unchanged while the old silent-default
  arms are gone (live 2026-12-22 on the merged build: raw
  `file_type:"jpg"` and `dpi:"900"` answer the one-of sentences, and
  `shadow_file_type` names its own key; the jpg/tga/tif spellings the
  schema never declared are refused too). All five declared file types
  export with real files (png, bmp, jpeg, tiff, targa; live
  2026-12-22). `--resolution` defaults to 2000,
  `ExportViewHandler.cs:101`). The typed client
  has NO `--view_id` parameter: `export_view --view_id 312` is a client
  exit 1 `Error: unknown parameter '--view_id' for 'export_view'` (live
  2026-12-15) — export a specific view by id via `set_active_view` first,
  then drive `export_view` bare (live 2026-12-15: exit 0, `dpi:"DPI_72"`,
  file_size 84823). The
  result echoes `export_range` and `shadow_file_type`, and BOTH ARE
  declared parameters (`ExportViewHandler.cs:32-36`, enum
  `current_view|visible_region`, default `current_view`; `:22-26`,
  enum png/bmp/jpeg/tiff/targa with NO published default — an omitted
  value derives from the extension, and `shadow_file_type` FOLLOWS the
  derived `file_type` when omitted, `:25`, `:98`): live
  2026-12-20, `export_view --export_range visible_region
  --shadow_file_type png` exits 0 with `"export_range":
  "VisibleRegionOfCurrentView"` and `"shadow_file_type": "PNG"` in the
  result. The 2026-12-13 statement that the flags were a client exit 1
  `Error: unknown parameter '--export_range' for 'export_view'` is
  stale. The schema's full list is view_name, output_path, file_type,
  dpi, fit_direction, zoom_type, resolution, zoom_value, export_range
  and shadow_file_type.
  `--dry-run` is refused on both paths: client exit 1 `command
  'export_view' does not support --dry-run`, raw exit 4 `Command
  'export_view' does not support --dry-run`. No `CanBePrinted` guard: a
  schedule is Revit's own refusal, wrapped by the handler — exit 4
  `Failed to export view: The current view cannot be exported as an
  image\r\nParameter name: options` (live 2026-12-10).
- `export_element_snapshot --element_ids --view_id --output_path [--dpi
  --resolution --file_type --with_section_box]` → `{view_id,view_name,output_path,
  file_size,isolated_count,isolation_transactions,section_box{min_x..max_z}|null}`
  (section_box non-null only on a non-perspective 3D target). Since PR
  #415 the isolation runs in ONE transaction: the handler hides
  everything but the target set in a single bulk pass — the hide set is
  filtered by `element.CanBeHidden(targetView)` first
  (`ExportElementSnapshotHandler.cs:137-142`) — exports, and restores,
  so `isolation_transactions` reads 1 (`:223-224`); it reads N when the
  bulk pass fails and the per-element fallback runs, and 0 when there
  is nothing else to hide. Live 2026-12-29 on main b1e0496: `--
  element_ids 198694 --view_id 312` → "Element snapshot exported
  successfully.", `isolated_count: 1`, `isolation_transactions: 1`,
  `file_size` 12230 (the same 12,230-byte PNG as the 2026-12-19 drive,
  so the single-transaction change left the image identical); the N and
  0 branches are source-read. Template → `View 9599
  is a view template. Pass a view that is not a template.` with
  `rejection` {kind:"Product",reason:"Template"} and the same top-level
  `outcome:"not_started"` (live 2026-12-03; the
  old `The specified view is a view template.` is gone); schedule/browser
  → `View 'Planting Schedule' (Schedule) cannot be exported as an
  image.`; sheet → `Snapshot export is not supported on sheet views.`
  (keyed on the RESOLVED target, `ExportElementSnapshotHandler.cs:125-126`
  — the active view when no `view_id` is passed; live 2026-12-19: with
  `--view_id 312` on wall 198694 → "Element snapshot exported
  successfully.", `file_size` 12230); no
  valid element → `No valid elements found for the given element_ids.`
  The typed `--element_ids 176804` flag works (int[] coercion) — `raw -j`
  is optional; a perspective target exports with `section_box: null`
  (live 2026-12-06). WITHOUT `element_ids` the command silently uses the
  CURRENT SELECTION and only then fails with `No element_ids provided
  and the current selection is empty.` when that is empty too
  (`ExportElementSnapshotHandler.cs:72-76`, source-read 2026-12-15) —
  pass `--element_ids` explicitly in every drive.
- `hide_elements` / `unhide_elements --element_ids [--view_id]` (two
  commands since PR #143; the old router alias made `unhide_elements`
  hide) → `{view_id,view_name,action,count,element_ids}`, "Hidden N
  element(s) in view 'X'." / "Unhidden N element(s) ...". Both are
  idempotent in Revit 2019 (hiding a hidden element, unhiding a visible
  one: exit 0). Self → `View 'X' (N) cannot hide itself; remove it from
  element_ids.` (live 2026-12-13: `hide_elements --view_id 312
  --element_ids 312` exits 4 with `View 'Level 1' (312) cannot hide
  itself; remove it from element_ids.`); non-printable → `View 'X'
  cannot carry this operation.`
- `isolate_elements --element_ids [--view_id]` → "Isolated N element(s)
  in view 'X'." — sheets support temporary hide/isolate in 2019, so
  `--view_id 382617` succeeds; `clear_temporary_isolate --view_id` →
  `{view_id,view_name,cleared:true}` ("Temporary hide/isolate cleared in
  view 'X'."), no dry-run support (client exit 1). Live 2026-12-19 on
  plan 312, real runs in a row: `Isolated 1 element(s) in view 'Level
  1'.`, `Hidden 2 element(s) in view 'Level 1'.`, `Unhidden 2
  element(s) in view 'Level 1'.`, then `clear_temporary_isolate`
  `cleared:true` "Temporary hide/isolate cleared in view 'Level 1'." —
  see the Gotcha below for what that session did to a later
  view-filtered check. A schedule target is
  refused by the policy before the isolation code runs: `View 'Planting
  Schedule' cannot carry this operation.`
  {reason:"NotPrintable"} (live 2026-12-03 — the "does not support
  temporary visibility modes" wording is never reached; the guard fires
  first).
- Gotcha, recorded and not fixed (live 2026-12-19): after
  `hide_elements` (grids 195169,195239), `isolate_elements` (floor
  176804), `unhide_elements` and `clear_temporary_isolate` had each
  answered success on plan 312 — and a `doc_save_as` in the same
  session — a later view-filtered visibility check, the spot-elevation
  guard's `FilteredElementCollector(doc, view.Id)`
  (`SpotDimensionSupport.cs:69-77`), refused the floor as `Element
  176804 is not visible in view 'Level 1'. Pass a view that shows it.`
  while `get_element_boxes --view_id 312` still returned it; a fresh
  `doc_open` of the same file cleared it. Not isolated to one of
  hide/unhide/isolate/clear, not fixed (annotation-commands.md).

## How to get to it (user POV)

"Make a view, switch to it, frame it, export it, or change what it shows"
— the view half of a drawing workflow; everything here is per-view and
refuses early when the target cannot carry the operation.

## Driving it with the revit-cli client

rac_basic ids: plan Level 1 = 312, level element = 311, sheet A102 =
382617 ("Plans"), 3D {3D} = 960621, schedule Planting Schedule = 959491,
Project Browser = 230, view template 9599, floor 176804, grids
195169/195239. `view_ids` takes a typed comma list; `raw -j` is the
alternative.

```powershell
foreach ($t in 'plan','ceiling_plan','structural_plan','area_plan','section','3d') {
  Run "cv-$t" ($U + @("create_view","--type",$t,"--level_id","311"))   # 3d needs no level; exit 0, view_type per type, dry_run false
}
Run "cv-dry"   ($U + @("create_view","--type","plan","--level_id","311","--dry-run"))   # dry_run true, "[DRY-RUN] View validated and rolled back.", name "Level 1(1)", element_id echoed (live 2026-12-19)
Run "cv-bad"   ($U + @("create_view","--type","plan"))                                  # "Failed to create view. Check level_id and view type."
Run "cv-tpl-bad"  ($U + @("create_view","--type","plan","--level_id","311","--template_id","999999999"))   # exit 4 "Element with ID 999999999 is not a view template." (no view left, PR #243)
Run "cv-tpl-lvl"  ($U + @("create_view","--type","plan","--level_id","311","--template_id","311"))         # exit 4 "Element with ID 311 is not a view template." (a level, not a template)
Run "dup-tpl-bad" ($U + @("duplicate_view","--view_id","312","--template_id","999999999"))                # exit 4, same refusal (PR #243)
Run "cv-tpl-abc" ($U + @("create_view","--type","3d","--name","v-cli","--template_id","abc"))              # CLIENT exit 1 "Error: --template_id must be an integer" + Usage — nothing sent (PR #361; live 2026-12-20)
Run "cv-tpl-abc-raw" ($U + @("raw","-j",'{"command":"create_view","parameters":{"type":"plan","level_id":311,"name":"v-raw","template_id":"abc"}}'))   # exit 4 "Parameter 'template_id' must be an integer." — router refusal with the CANONICAL units echo + journal "refused" since PRs #377/#378 (no units key live 2026-12-20, issue #362 closed)
Run "avt-name" ($U + @("apply_view_template","--template_name","Architectural Elevation","--view_type","Elevation"))   # exit 0, template_id 9605, total 4
Run "avt-all"   ($U + @("apply_view_template","--template_id","9599","--all_non_template","true"))                     # exit 0, rows for every non-template view
Run "avt"      ($U + @("apply_view_template","--template_id","9599","--view_ids","<NEW_CEILING_PLAN_ID>"))   # typed int[] flag works (raw -j with "view_ids":[...] is equivalent) — success_count 1; live 2026-12-19 with view_ids 1093224: "Applied view template: 1 succeeded, 0 failed.", results[0].view_name "Maint 336 tpl", error null
Run "dup"      ($U + @("duplicate_view","--view_id","312","--name","ZT dup","--activate","true"))   # activated true
Run "dup-bogus" ($U + @("duplicate_view","--view_id","999999999"))                                  # exit 4 "View with ID 999999999 not found." + NotFound rejection
Run "dup-taken" ($U + @("duplicate_view","--view_id","312","--name","ZT dup"))                     # exit 4 "Name must be unique."
Run "sav-3d"   ($U + @("set_active_view","--view_id","960621"))       # ThreeD (exit 0, live 2026-12-19)
Run "sav-tpl"  ($U + @("set_active_view","--view_id","9599"))         # exit 4 "View 9599 is a view template. Pass a view that is not a template." + Template rejection (policy "AnyPrintableView", view_type "CeilingPlan", outcome not_started; live 2026-12-19)
Run "sav-sched" ($U + @("set_active_view","--view_id","959491"))      # exit 4 "not a printable view" (schedules are refused before activation)
Run "sav-plan" ($U + @("set_active_view","--view_id","312")); Run "zoom-plan" ($U + @("zoom_to_fit"))           # zoom_type all, "Zoomed to fit all elements." (live 2026-12-19)
Run "zoom-bad" ($U + @("zoom_to_fit","--view_id","312"))                                                              # CLIENT exit 1 "Error: unknown parameter '--view_id' for 'zoom_to_fit'" — the schema declares only element_id/element_ids (live 2026-12-19 and 2026-12-20)
Run "sav-name" ($U + @("set_active_view","--view_name","Level 1"))       # exit 0 {view_id 312, view_name "Level 1", view_type FloorPlan}, "Active view changed successfully." — view_name IS declared (live 2026-12-20)
Run "sav-bare" ($U + @("set_active_view"))                              # exit 4 "Missing required parameter: view_id or view_name." — neither is required, so the client sends the empty command (live 2026-12-20)
Run "sav-3d-2" ($U + @("set_active_view","--view_id","960621")); Run "zoom-raw-vid" ($U + @("raw","-j",'{"command":"zoom_to_fit","parameters":{"view_id":312}}'))   # "Zoomed to fit all elements." for the ACTIVE {3D}: the raw view_id is ignored (live 2026-12-20)
Run "sb-set"   ($U + @("set_section_box","--view_id","960621","--element_ids","176804"))   # source elements, active true, view_name "{3D}" (live 2026-12-19)
Run "sb-plan"  ($U + @("set_section_box","--view_id","312"))                              # "Element with ID 312 is not a 3D view."
Run "sb-off"   ($U + @("toggle_section_box","--view_id","960621","--enable","false"))    # "Section box disabled." (live 2026-12-19)
Run "snap-3d"  ($U + @("raw","-j",'{"command":"export_element_snapshot","parameters":{"element_ids":[176804],"view_id":960621,"output_path":"<SCRATCH>\\s.png","dpi":"72"}}'))   # section_box non-null, file written
Run "snap-plan" ($U + @("export_element_snapshot","--element_ids","198694","--view_id","312","--output_path","<SCRATCH>\\w.png"))   # exit 0 "Element snapshot exported successfully.", file_size 12230 (typed flags work; live 2026-12-19)
Run "snap-tpl" ($U + @("raw","-j",'{"command":"export_element_snapshot","parameters":{"element_ids":[176804],"view_id":9599}}'))      # exit 4 "View 9599 is a view template. ..." + Template rejection
Run "snap-sched" ($U + @("raw","-j",'{"command":"export_element_snapshot","parameters":{"element_ids":[176804],"view_id":959491}}'))  # "cannot be exported as an image."
Run "ev"       ($U + @("export_view","--view_name","Level 1","--output_path","<SCRATCH>\\l1.png","--dpi","72"))   # live 2026-12-10 (main 187bca7) and 2026-12-19: exit 0, "View exported successfully.", view_name "Level 1", file_size 98410 — and the previous ACTIVE view is restored (read it back with execute_raw)
Run "ev-miss"   ($U + @("export_view","--view_name","nope"))                    # exit 4 "View 'nope' not found in the document."
Run "ev-sched"  ($U + @("export_view","--view_name","Planting Schedule"))        # exit 4 "Failed to export view: The current view cannot be exported as an image ..."; the active view still survives
Run "ev-dry"    ($U + @("export_view","--view_name","Level 1","--dry-run"))     # CLIENT exit 1 "command 'export_view' does not support --dry-run"
Run "ev-range"  ($U + @("export_view","--view_name","Level 1","--output_path","<SCRATCH>\\l1.png","--dpi","72","--export_range","visible_region","--shadow_file_type","png"))   # exit 0, file_size 54726, "export_range":"VisibleRegionOfCurrentView", "shadow_file_type":"PNG" — both flags ARE declared (live 2026-12-20)
Run "ev-jpg"    ($U + @("export_view","--output_path","<SCRATCH>\\x.jpg"))   # no file_type: derived jpeg, exit 0, a real JPEG at x.jpg (FF D8 FF; live 2026-12-22)
Run "ev-gif"    ($U + @("export_view","--output_path","<SCRATCH>\\x.gif"))   # exit 4 "Parameter 'output_path' ('…x.gif') names an extension the bridge cannot map to a file type. …" (live 2026-12-22)
Run "ev-mismatch" ($U + @("export_view","--output_path","<SCRATCH>\\m.jpg","--file_type","png"))   # exit 4 UP FRONT "Parameter 'output_path' must end in .png for file_type png. Got '…m.jpg'." — the TypeMismatchError refusal, no file (PR #399; live 2026-12-28; the 2026-12-22 missing-file answer is superseded)
Run "ev-cjpeg"  ($U + @("export_view","--output_path","<SCRATCH>\\c.jpeg","--file_type","jpeg"))   # exit 0, response output_path ends .jpg — the canonical rewrite (PR #399; live 2026-12-28)
Run "hide"     ($U + @("hide_elements","--view_id","312","--element_ids","195169,195239"))    # "Hidden 2 element(s) in view 'Level 1'." (live 2026-12-19)
Run "hide-self" ($U + @("hide_elements","--view_id","312","--element_ids","312"))              # "... cannot hide itself ..."
Run "unhide"   ($U + @("unhide_elements","--view_id","312","--element_ids","195169,195239"))  # action "unhide", "Unhidden 2 element(s) in view 'Level 1'." (live 2026-12-19)
Run "iso"      ($U + @("isolate_elements","--view_id","382617","--element_ids","176804"))     # exit 0 on a sheet too
Run "iso-plan" ($U + @("isolate_elements","--view_id","312","--element_ids","176804"))        # "Isolated 1 element(s) in view 'Level 1'." (live 2026-12-19)
Run "clear"    ($U + @("clear_temporary_isolate","--view_id","382617"))                      # cleared true
Run "clear-plan" ($U + @("clear_temporary_isolate","--view_id","312"))                       # cleared true, "Temporary hide/isolate cleared in view 'Level 1'." (live 2026-12-19)
Run "sel-empty" ($U + @("select_elements"))                              # with nothing selected: mode "get", count 0, total_count 0, has_more false, "No elements selected." (live 2026-12-14)
Run "sel-set"   ($U + @("select_elements","--element_ids","195169,195239"))   # mode "set", selected_count 2, element_ids echoed, "Selected 2 elements.", no paging keys (live 2026-12-14 and 2026-12-19)
Run "sel-grids" ($U + @("get_selected_elements"))                             # count 2, both class_type "Grid" (live 2026-12-19)
Run "sel-read"  ($U + @("select_elements","--limit","1"))               # since #202: mode "get", count 1, total_count 2, has_more true; since #294: "Retrieved 1 selected elements. Page shows 1 of 2 elements." (live 2026-12-14)
Run "sel-bad"   ($U + @("select_elements","--limit","0"))               # exit 4, the limit error
# cleanup: delete_element --element_id <id> (one id per call) on every id created above (create_view x6, duplicate_view); live 2026-12-19: delete_element --element_id 1093217 on the created plan → exit 0 (scratch copy, never saved). delete_element needs NO decision any more (PR #407: it runs as sent and undo restores the ids; live 2026-12-28 the no-wait delete answered a task_id line at once with zero decisions)
```

## Gotchas

- Decision gate drift (u5, amended 2026-12-28 twice): the gate's
  members as of PR #407 are `doc_close` (unless `--save true`),
  `doc_save_as --overwrite true` and `doc_sync --compact`/`--relinquish`
  (`CommandRouter.cs:292-293`, `:327-367`). `delete_element` LEFT the
  gate (deletes run as sent, `undo` restores the ids — live 2026-12-28:
  a no-wait delete answered immediately with zero decisions and one
  `undo` brought the wall back), and `execute_raw` left it in PR #394.
  No Views handler implements `IDestructiveCommand` — typed view
  commands are never gated.
- Templates fail AT the policy with one shared message (PR #165,
  live 2026-12-03): `View <id> is a view template. Pass a view that is
  not a template.` with `rejection` {kind:"Product",reason:"Template",
  policy, view_type, view_id} and top-level `outcome:"not_started"`, like
  every other view refusal (`CommandResponse.ViewRejected`,
  `Abstractions/CommandResponse.cs:118-126`; live 2026-12-18 on
  `set_active_view`; live 2026-12-22 the refusal also carries
  `error_code:"view_rejected"` and the units echo).
  The old per-command wordings
  (`View with ID 9599 not found.`, `... cannot be activated.`, `The
  specified view is a view template.`) are gone; `View with ID N not
  found.` (kind NotFound) now means the id does not name a View at all.
- Non-printable refusals name the `ViewType` in zoom_to_fit,
  export_element_snapshot AND set_active_view (`View 'X' (Schedule) is
  not a printable view.`); hide/isolate/clear say `cannot carry this
  operation` (also on a schedule target — the guard fires before the
  temporary-visibility code); export_view applies only the template
  check to the view active at call time
  (`ExportViewHandler.cs:57-59`) — a template is theoretically refused
  there, which stays unreachable; see the export_view bullet.
- Product gap, recorded and not fixed: `isolate_elements` accepts its
  own target view in `element_ids`. `isolate_elements --view_id 312
  --element_ids 312` exits 0 with `Isolated 1 element(s) in view
  'Level 1'.` (live 2026-12-13). The handler builds `validIds` from
  the ids that resolve and never compares them with the view id
  (`IsolateElementsHandler.cs:43-52`). `hide_elements` refuses the same
  input with exit 4.
- `--limit` is not universal, although the paging stack makes it look
  that way. Two list-like commands in this family are unpaged:
  `get_element_boxes` returns `elements` and `apply_view_template`
  returns `results`. Neither declares `limit`, so a typed `--limit` is a
  client exit 1 `unknown parameter` (schema 2026-12-13, `dynamic.go:59-75`,
  source-read). stderr then adds a `Commands accepting 'limit': ...`
  line that names up to three paged commands in schema order.
- `select_elements` pages since #202 (PR #260), but only its read half
  (`SelectElementsHandler.cs:43-64`: `PreQuery` is the write half,
  `QuerySource` the read half, `SetSelection` at 66-95). Since PR #294
  both halves carry `data.mode`. Without `element_ids` it is `get`:
  it reads
  the selection into `elements` rows `{id,name,category,class_type}`
  ordered by id, with the envelope `{count,total_count,offset,limit,
  has_more,mode,elements}`; the message is `Retrieved N selected
  elements.` with the page size, plus ` Page shows <count> of
  <total_count> elements.` on a partial page (#294), or `No elements
  selected.` when total_count is 0. The schema labels this read path
  deprecated ("use get_selected_elements").
  With `element_ids` it answers `mode:"set"`, the old write shape
  `{selected_count,element_ids}` and `Selected N elements.`, with no
  paging keys, and it ignores `limit` and `offset`. The paging
  parameters are still validated first, so `--element_ids <ids>
  --limit 0` exits 4 with the limit text and selects nothing, while
  `--element_ids <id> --limit 1 --offset 9` exits 0 and selects (live
  2026-12-13). An id no element has is dropped, and a list with no
  valid id exits 4 `No valid elements found to select.` Live
  2026-12-13 with seven walls selected: flagless count 7 equal to
  total_count 7, `--limit 2` count 2 with has_more true, `--limit 2
  --offset 6` count 1 with has_more false; with the selection cleared,
  flagless count 0, total_count 0, has_more false.
  Product notes, recorded and not fixed: the schema advertises `limit`
  and `offset` on a command whose write half ignores them, and a bad
  value fails the write before it runs; the read half is blocked by
  the read-only lock because the handler has no marker, and by
  `require_expected_document` for the same reason (auth-and-config.md;
  live 2026-12-14). Every write in this file answers the
  `warning_policy=rollback` rewrite when Revit warns on it
  (auth-and-config.md).
- Dry-run markers, as one matrix. Eight commands in this file declare
  `supports_dry_run` true (schema 2026-12-13). Since PR #264, and since
  PR #377 stamped by `ResponseFinalizer.ApplyDryRun`
  (`ResponseFinalizer.cs:150-167`; `CommandResponse.MarkDryRun` is
  deleted), all eight answer `data.dry_run:true`
  on a dry run. `create_view` is still the only one that also carries
  the `[DRY-RUN]` message marker: its handler stamps
  `dry_run = t.IsDryRun` itself (`CreateViewHandler.cs:120`) and the
  finalizer writes the same true. The other seven keep a success
  message that reads like a real commit, with no `[DRY-RUN]` text.
  `duplicate_view` is live 2026-12-13: `--view_id 312 --name
  "ZT dup" --activate true --dry-run` exits 0 with `View duplicated as
  'ZT dup'.`, `dry_run:true` and `activated:false`. Hide and isolate
  are live 2026-12-13 as well (`Hidden 1 element(s) in view 'Level 1'.`,
  `Isolated 1 element(s) in view 'Plans'.`, both with `dry_run:true`;
  the wall dry-run re-proven live 2026-12-22 in document-commands.md).
  `unhide_elements`, `apply_view_template`
  (`ApplyViewTemplateHandler.cs:108-118`),
  `set_section_box` (`SetSectionBoxHandler.cs:97-110`) and
  `toggle_section_box` (`ToggleSectionBoxHandler.cs:47-54`) build
  their data with no dry-run field; the stamp happens in the
  finalizer epilogue (`ResponseFinalizer.cs:150-167`). The pre-#264
  claim that
  `dry_run` appears only for create_view is obsolete. Since PR #332
  `DryRunTransaction.Commit()` throws unless `Transaction.Commit()` left
  the status Committed (`DryRunTransaction.cs:78-79`), except a rollback
  that `warning_policy=rollback` asked for; a real run Revit leaves
  uncommitted answers exit 4 `Command '<cmd>' failed: Revit reports
  transaction '<name>' as <status> after Commit, so nothing was
  committed.` (the Execute catch, `CommandRouter.cs:171-183`;
  source-read — no drive
  reproduced a non-Committed status). One visible
  effect remains on `duplicate_view
  --dry-run --activate true`: it SKIPS the activation (`didActivate =
  activate && !t.IsDryRun`, `DuplicateViewHandler.cs:99`) and answers
  `activated:false` — live
  2026-12-08, the active view is unchanged after a dry-run duplicate.
- `export_view --view_name` used to fail through v3.0.0 (live
  2026-12-08, 3/3: `Failed to export view: Cannot change the active view
  of a modifiable document (with a transaction curently open).` — the
  name path switched the active view while a transaction was open). PR
  #187 moved the switch before the transaction and the restore into a
  `finally`; live 2026-12-10 on main `187bca7` the by-name export exits
  0 and the previous view is back afterwards. A 4 with that text is now
  a REGRESSION.
- The extension gap is FIXED (the plan's C7): `file_type` is derived
  from the output path's extension when the caller omits it, an
  extension with no mapping answers `Parameter 'output_path' ('…')
  names an extension the bridge cannot map to a file type. Use png,
  bmp, jpeg, tiff or targa.` (live 2026-12-28: `.gif`), and every export now checks the reported
  path: a missing or empty file answers `Revit reported success but no
  file was written at '<path>'.` instead of success with a zero size.
  PR #399 (merged 56e7243) added two more arms. A DECLARED `file_type`
  that disagrees with the path is refused UP FRONT by
  `OutputFile.TypeMismatchError` (`OutputFile.cs:56-62`,
  `ExportViewHandler.cs:95-96`; snapshot `ExportElementSnapshotHandler.cs:95-97`)
  — `Parameter 'output_path' must end in .png for file_type png. Got
  '<path>'.` — so the missing-file error now fires only when Revit
  writes nothing despite an agreeing path (live 2026-12-28: `m.jpg` +
  `--file_type png` answered the must-end-in error and no file
  appeared; the 2026-12-22 observation of the missing-file error on
  this combination is superseded). And `output_path` in the RESULT is
  the path Revit actually wrote, canonically rewritten by
  `OutputFile.CanonicalPath` (`OutputFile.cs:65-84`, applied at
  `ExportViewHandler.cs:97` → echoed `:181`; snapshot `:116` → `:282`):
  `.jpeg` → `.jpg`, `.tiff` → `.tif`, an extensionless path gains the
  type's extension (live 2026-12-28: `c.jpeg --file_type jpeg` exited 0
  with `output_path` ending `.jpg`). The schema row no longer publishes
  a default for `file_type` —
  an omitted value stays absent so the derivation can run. The export
  handlers share the mapper (`ImageExportFormats`) and the check
  (`OutputFile`, HandlerSupport).
- Bare `toggle_section_box` on a view whose section box is ALREADY active
  answers `Section box enabled.` with `active:true` again (live
  2026-12-08, 3 consecutive drives, and live 2026-12-13: two bare
  `toggle_section_box --view_id 960621` drives in a row both answered
  `Section box enabled.` with active true) — it does not flip off. To
  turn the box off, pass `--enable false` (live proven 2026-12-03 as
  "Section box disabled."). Product gap candidate; re-drive before
  trusting either way.
- `set_section_box` element boxes: a WALL id answered `No bounding boxes
  found for the given element IDs. Skipped: [195169]` (live 2026-12-08)
  while the floor 176804 set real bounds — pick a floor or furniture
  element for the section-box drive.
- `set_active_view` declares NEITHER `view_id` nor `view_name` as
  required (`SetActiveViewHandler.cs:21`, `:23-26`) and enforces the
  choice itself: a bare call exits 4 `Missing required parameter:
  view_id or view_name.` (`:44-45`; live 2026-12-20), and the typed
  `--view_name` path works (exit 0). The older note that the client
  rejected `--view_name` is stale.
- `export_element_snapshot` leaves nothing on the model and the undo
  stack (PR #400, merged a7256e0): the hide, the section box and the
  export all run inside ONE TransactionGroup ("CLI Element Snapshot",
  `ExportElementSnapshotHandler.cs:158`) that is always
  `group.RollBack()`-ed in a `finally` (`:257`), so the committed
  hide-and-restore cycle the older text described is REMOVED —
  `undo` after a snapshot reaches only the caller's own changes, and a
  section box the snapshot set is gone again afterwards. Oracle trap
  (measured 2026-12-28): rac_basic's `{3D}` view 960621 SHIPS with
  `IsSectionBoxActive == true`, so a pristine scratch reads `true`
  before and after the snapshot — check the DELTA against a probe
  taken BEFORE the snapshot, not an absolute. Check with
  `execute_raw`:
  `return (doc.GetElement(new ElementId(960621)) as View3D).IsSectionBoxActive;`.
