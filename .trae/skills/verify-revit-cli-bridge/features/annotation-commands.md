# Annotation commands

## Sub-features

The text note, detail line, filled region and the two spot commands
live in `bridge\RevitCliBridge\CliBridge\Handlers\Annotation\`
(`tag_rooms` in `Handlers\Views\TagRoomsHandler.cs`, `create_dimensions`
in `Handlers\Creation\CreateDimensionsHandler.cs`). All seven support `--dry-run` (`"[DRY-RUN] <thing> validated and rolled back."`,
the response carries `dry_run:true` and an id that must NOT exist
afterwards), and share one view gate (`HandlerUtilities.TryResolveView`
→ `ViewEligibility.Evaluate`, `RevitCliBridge.Abstractions\ViewEligibility.cs`
— moved from CliBridge by PR #158, which also added `IViewPolicyCommand`:
every guarded handler declares a `ViewPolicy` property and passes it to
the gate, and the schema publishes that same policy as
`eligible_view_types` per command, read by
`ViewEligibility.EligibleViewTypes` from the policy's measured table
(PR #215, issue #190): `AnyPrintableView` publishes the seven types
measured printable in kind on Revit 2019.2.6 — FloorPlan, Elevation,
ThreeD, DrawingSheet, Section, Detail, Rendering — and
`Schedule`/`Report`/browser types left the list (live 2026-12-12:
`create_dimensions` publishes exactly those seven, and
`create_dimensions` on 959491 still answers `Product/NotPrintable`
with the narrowed list in the `rejection`; live 2026-12-19: exit 4
`View 'Planting Schedule' cannot carry this operation.`,
`Product/NotPrintable/AnyPrintableView`, `view_type` Schedule, the
same seven in `eligible_view_types`). The table names 11 view
types in all (`ViewEligibility.cs:107-130`); every other `ViewType`
name stays unadvertised. Live 2026-12-13, the schema's
`eligible_view_types`: `create_text_note` and `tag_rooms` publish
FloorPlan, CeilingPlan, Elevation, DrawingSheet, DraftingView,
EngineeringPlan, AreaPlan, Section, Detail (9);
`create_detail_lines` and `create_filled_region` publish that list
minus DrawingSheet (8); the two spot commands publish it with ThreeD
in place of DrawingSheet (9); `create_dimensions` and the
`AnyPrintableView` commands below publish the seven above. Read each
list as the policy's ceiling, not a promise).
A
view-TEMPLATE id resolves as a View and fails AT the policy with the
shared `View <id> is a view template. Pass a view that is not a
template.` and `rejection` {kind:"Product",reason:"Template",policy,
view_type,view_id} (live 2026-12-03 for `create_text_note` — 9599
"Architectural Reflected Ceiling Plan", one of the rac sample's nine
templates, hidden from `get_views` unless `--is_template true`; PR #165).
An unknown id still gives `View with ID N not found.` (kind NotFound).
A NON-NUMERIC `view_id` is no longer read as "no id": since PR #361 the
typed client stops it before sending — `create_detail_lines --view_id
abc` → exit 1 `Error: Parameter 'view_id' must be an integer.` (the `Error: --view_id must be an integer` form until PR #382) plus the `Usage:`
line — and since PRs #377/#378 the raw twin `view_id "abc"` is a ROUTER
`invalid_parameter` refusal: exit 4 `Parameter 'view_id'
must be an integer.` with `outcome:"not_started"` and the CANONICAL
`units` echo, journal `refused` (no units key live 2026-12-20, issue
#362 closed; the validator runs before units prepare and before the
view gate; the 2026-12-10 reading-as-absent behavior, which
let the ACTIVE view answer `Detail lines cannot be placed in view
'Title Sheet'. Use a 2D view.`, is gone). The policies are:

| `ViewPolicy` | Commands | Rule (in order) | Live refusal text |
|---|---|---|---|
| `Annotation2DWithSheet` | `create_text_note`, `tag_rooms` | ThreeD → refuse; else must be printable (sheets pass) | `Text notes cannot be placed in view '{3D}' (ThreeD).` / `Room tags cannot be placed in view '{3D}' (ThreeD).` |
| `Annotation2D` | `create_detail_lines`, `create_filled_region` | sheet → refuse; ThreeD → refuse; else printable | sheet: `Detail lines cannot be placed in view 'Plans'. Use a 2D view.` (3D: `... in view '{3D}'. ...`; filled regions: `Filled regions cannot be placed in ...`) |
| `SpotDimensionView` | `create_spot_elevation`, `create_spot_coordinate` | perspective → refuse; sheet → refuse; else printable (3D passes) | sheet: `Spot dimensions cannot be placed on sheet 'Plans'. Pass a model view.` / `Perspective views do not support spot dimensions. View 'Kitchen' is a perspective.` |
| `AnyPrintableView` | `create_dimensions`, `isolate_elements`, `hide_elements`, `unhide_elements`, `clear_temporary_isolate` | must be printable (sheets AND 3D pass; schedules and browser rows fail) | `View 'Planting Schedule' cannot carry this operation.` / `View 'Project View' cannot carry this operation.` |

Every refusal in this table, and both resolution failures (unknown id,
no active view), carries a `rejection` object next to `message` (issue
#146): `{kind, reason, policy, view_type?, view_id?,
eligible_view_types[]}`, enums as strings, exit code 4 for every kind,
and since PR #333 a top-level `outcome:"not_started"` beside them —
`HandlerUtilities.ViewRejected` builds every one
(`HandlerUtilities.cs:214-233`, `Abstractions/CommandResponse.cs:118-126`,
the outcome stamp at `:125`; live
2026-12-19 for `create_text_note --view_id 960621`: exit 4 `Text
notes cannot be placed in view '{3D}' (ThreeD).` with
`{kind:"Product", policy:"Annotation2DWithSheet", reason:"ThreeD",
view_id:960621, view_type:"ThreeD"}`, the nine-name list above as
`eligible_view_types`, the outcome, the `units` echo intact; live
2026-12-22 the refusal also carries `error_code:"view_rejected"` and
journals `refused`).
The resolver has only those two failures, `NotFound` and `NoActiveView`
(`HandlerUtilities.cs:100-129`, the failures at 117 and 152 —
`TryResolveActiveView` holds the `NoActiveView` failure since the
`TryResolveOptionalView` split; live-rechecked 2026-12-21).
A template id is not a
resolution failure. It resolves as a View and fails at the policy with
kind `Product` and reason `Template` (`ViewEligibility.cs:134-135`,
`HandlerUtilities.cs:224-229`).
`kind` says what to do next. `Crash`: the API faults the process for
this view (spot dimension on a perspective). `Throws`: the API throws
(spot dimension on a sheet). `Product`: the API would accept the view;
the bridge refuses it by policy or because the view cannot be printed.
`NotFound`: no view with that id. `NoActiveView`: no
`view_id` and no active view. `reason` is the guard's verdict (`ThreeD`,
`Sheet`, `Perspective`, `NotPrintable`, `Template` (PR #165 — the
shared template verdict, kind `Product`); `None` on the resolution
failure, which also omits `view_type` and `view_id`). `policy` is the
command's `ViewPolicy`. Live on 2019: spot persp 699851 →
`Crash/Perspective/SpotDimensionView`, `view_type ThreeD`; spot sheet
382617 → `Throws/Sheet/SpotDimensionView`, `DrawingSheet`; text note 3D
960621 → `Product/ThreeD/Annotation2DWithSheet`; detail lines sheet →
`Product/Sheet/Annotation2D`; hide on browser row 230 →
`Product/NotPrintable/AnyPrintableView`, `view_type ProjectBrowser`;
template 9599 → `Product/Template` with `view_type CeilingPlan` and the
template's own `view_id` (live 2026-12-03); id 99999999 →
`NotFound/None` with no view facts (live 2026-12-19 for 999999 on
`create_text_note`: exit 4 `View with ID 999999 not found.`, no
`view_type`/`view_id` keys). The
`units` echo survives on each one (`length: ft` when requested).
`NoActiveView` is unit-tested only: `doc_open` always activates a view.

`tag_rooms` on a sheet passes the gate; whether rooms can be tagged
there was not driven.

- `create_text_note --view_id --text --x --y [--z --width --type_id
  --rotation --horizontal_alignment --vertical_alignment --leader
  none|straight|arc --leader_side --leader_end_x/y/z --elbow_x/y/z]` →
  `{text_note_id,view_id,owner_view_id,text,x,y,z,width,height,
  leader_count,dry_run}`. `x/y/z/leader_*/elbow_*/width` are `unit_kind`
  length and `rotation` is angle. `width` follows `--units` since PR #172
  (default mm): `--units length=ft --width 300` is refused with exit 4,
  `width 300 ft is outside the allowed range 0.001 to 7 ft for text type
  '2.5mm Arial'.`; with default units `--width 300` creates the note and
  echoes `width: 300`. The type's allowed range is compared in internal
  feet and reported in the request unit (`CreateTextNoteHandler.cs:88-94`);
  the 2.5 mm Arial minimum is ~0.3 mm, so `--width 1` succeeds in mm AND
  under `length=ft` (live 2026-12-06: x 10, y 5, width 1). `text` comes
  back with a trailing `\r`; `height` is 0 on Revit 2019.
- `create_detail_lines --view_id --points x,y,z,x,y,z,... [--close
  --line_style]` → `{curve_ids[],count,closed,owner_view_id,view_id,
  segments[{start_x..end_z}],dry_run}`; `points` is a flat `unit_kind`
  length array (10 ft in → segment `end_x:10` under `length=ft`; live
  2026-12-19: raw `points:[0,5000,0,3000,5000,0,3000,7000,0]` with
  `close:true` exits 0 "Detail lines created."). Since PR #378 a NESTED
  `[[0,5000,0],[3000,5000,0]]` is refused by the router's
  `double[][]` grammar before the handler: exit 4 `Parameter
  'points[0]' must be a number.` (`invalid_parameter`, canonical units
  echo, journal `refused`; live 2026-12-22 — the 2026-12-19 build
  answered `points must hold at least two x, y, z triplets.` from the
  handler), so the count text now fires only for flat arrays with too
  few values.
  `closed` is the plain `--close` flag echo (defaults `false`);
  coinciding endpoints never set it. With `--close`, the final segment
  closes the loop — but only above two points: `--close` on exactly two
  points echoes `closed:true` and creates ONE segment
  (`CreateDetailLinesHandler.cs:86`, live 2026-12-10). Pass only the
  distinct triplets (a repeated first
  point at the end plus `--close` produces a zero-length segment and
  Revit rejects it: "Curve length is too small for Revit's tolerance").
- `create_filled_region --view_id --loops [[x,y,z],...] [--type_id]` →
  `{filled_region_id,boundary_count,is_masking,owner_view_id,view_id,
  dry_run}`. `loops` is schema `double[][][]` with `unit_kind: length`
  (PR #141): every leaf converts from the request unit (a 4000 x 3000 mm
  loop under mm → a 4000 x 3000 mm region; 13.123 x 9.842 ft under ft →
  3999.89 x 2999.84 mm). Points are `[x, y, z]` triplets — a two-value
  point answers `Loop 0 holds a point that is not an [x, y, z] array.`
  (live 2026-12-15). Guard order: a typed `--loops 0,0,0` never leaves
  the CLIENT since PR #382 — `coerce` keeps the text a string
  (`client/.../dynamic.go:346-347`), the client validator refuses it, exit
  1 `Error: Parameter 'loops[0]' must be a number.` + `Usage:` (live
  2026-12-22). Only `raw -j` reaches the bridge, where the router's
  `double[][][]` grammar refuses a string or flat `loops` first
  (`CommandRouter.cs:244-251`, `ParamValidator.cs:191-200`): raw
  `"loops":[0,0,0]` → exit 4 `Parameter 'loops[0]' must be a number.`,
  `error_code:"invalid_parameter"`, journal `refused` (live 2026-12-22);
  the handler's `'loops' must be an array of loops.` answer at
  `CreateFilledRegionHandler.cs:109` is unreachable via the router.
  The remaining in-handler order holds: `loops` shape and `type_id`
  are parsed BEFORE the view gate
  (`CreateFilledRegionHandler.cs:38-66`), so bad loops/type on a refused
  view answer the type/loop error, not the view refusal (same pattern in
  `create_detail_lines`: the flat-array point count is checked before the view
  gate, the line style looked up after it —
  `CreateDetailLinesHandler.cs:48-69`). The loop
  refusal texts sit in `TryParseLoops`,
  `CreateFilledRegionHandler.cs:103-169`: `'loops' must be an array of
  loops.` (`:109`, router-unreachable), `Loop N must be an array of [x, y, z]
  points.` (`:116`, router-unreachable), `Loop N holds a point that is not an
  [x, y, z] array.` (`:123`), `Loop N holds a point whose coordinates are not
  numeric.` (`:130`, reachable with four coordinates, e.g. `[[0,0,0,0]]`),
  `Each loop needs at least three points. Loop N has K.` (`:140`, checked
  FIRST — a two-point loop of identical points answers this, not the
  coincidence text), and `'loops' must hold at least one loop.` (`:166`).
  Since PR #383 (issue #356) every adjacent pair AND the closing pair are
  checked for coincidence (`:142-147`, closure via `j=(i+1)%n`; exact
  equality on the converted doubles) and answer `Loop N: point i and point
  j coincide at (x, y). Each segment needs two different points.` with the
  coordinates in internal feet (`GeometryPointGuard.LoopCoincidentText`;
  live 2026-12-22: `[[0,0,0],[4000,0,0],[4000,0,0]]` → `Loop 0: point 1 and
  point 2 coincide at ((13.12336, 0)). …`, and the repeated-first-point
  habit `[[0,0,0],[4000,0,0],[4000,3000,0],[0,0,0]]` → `Loop 0: point 3 and
  point 0 coincide at ((0, 0)). …`). No `error_details` on any of them. A
  gap below Revit's short-curve tolerance (~0.78 mm) but above zero passes
  the guard and reaches `Line.CreateBound`, whose typed catch answers
  `Loop N: Revit refused the loop's geometry: <Revit text>` (`:149-159`).
  `create_detail_lines` has NO coincidence guard: identical points reach
  `Line.CreateBound` and the handler's own catch answers `Failed to create
  detail lines: Curve length is too small for Revit's tolerance (as
  identified by Application.ShortCurveTolerance).` (live 2026-12-22; the
  wire text carries the `Failed to create detail lines: ` prefix,
  `CreateDetailLinesHandler.cs:95`) — a product gap recorded for the
  owner, not fixed.
- `create_spot_elevation --view_id --element_id [--x --y --leader
  --bend_x/y/z --end_x/y/z]` → `{spot_id,element_id,elevation,
  value_string,leader,view_id,x,y,z,dry_run}`; the point is the centre of
  the element's top face found by a downward ray (`x:4061.932,
  y:-201.594` for element 176804), `elevation:0`, `value_string:"0"`.
  The element is resolved BEFORE the view: a missing `element_id`
  answers `Element with ID N not found.` even when the view would be
  refused too, and a lone `--x` or `--y` is accepted (live 2026-12-10).
  Two more rungs follow the view gate (source-read, partially driven:
  `SpotDimensionSupport.cs:69-102`, `SpotReferenceFinder.cs:36,51`). The
  element must be VISIBLE in the view, else `Element {id} is not
  visible in view '{name}'. Pass a view that shows it.` — but only when
  the element HAS a category (`element.Category is not null`,
  `SpotDimensionSupport.cs:69-77`): a category-less element bypasses the
  visibility check. When the resolved view is not a `View3D` (or is a 3D
  template), the face lookup creates a temporary isometric View3D inside
  the transaction and deletes it before the spot is created
  (`SpotDimensionSupport.cs:85-102`). Then the face
  lookup answers `No 3D view is available for the face lookup.` or a
  ray miss, `No face of element {id} was hit from above. Element has
  no bounding box and no x/y hint was given.` / `No face of element
  {id} was hit from above at ({x}, {y}).`
  `create_spot_coordinate` → the same fields minus `elevation`, plus
  `lower_value_string` (both value strings empty; live 2026-12-06 keys:
  dry_run, element_id, leader, lower_value_string, spot_id, value_string,
  view_id, x, y, z). Live 2026-12-19 on a FRESHLY OPENED copy:
  `create_spot_elevation --view_id 312 --element_id 176804` (the floor)
  → "Spot elevation created.", `spot_id` 1093210; the same call in
  `{3D}` (960621) → `spot_id` 1093239.
- Gotcha, recorded and not fixed (live 2026-12-19): the visibility guard
  can refuse an element the view shows. On a scratch copy whose plan
  312 had earlier been through `hide_elements` + `isolate_elements` +
  `unhide_elements` + `clear_temporary_isolate` in the same session
  (each answered success) and after a `doc_save_as`, the guard's
  `FilteredElementCollector(doc, view.Id).OfCategoryId(...)`
  (`SpotDimensionSupport.cs:69-77`) answered `Element 176804 is not
  visible in view 'Level 1'. Pass a view that shows it.` for the floor
  the plan view shows, while `get_element_boxes --view_id 312` still
  found it; a fresh `doc_open` of the same file cleared it. Stated as
  observed: not isolated to one of the four commands, not fixed (the
  hide/isolate side is in view-commands.md).
- `tag_rooms --view_id [--tag_type_id] [--room_ids <int[]>]` →
  `{view_id,tag_type_id,total,success_count,fail_count,dry_run,
  results[{room_id,success,tag_id,error?}]}` (PR #209). The default set
  is the rooms VISIBLE in the resolved view
  (`FilteredElementCollector(doc, view.Id)`, `TagRoomsHandler.cs:150-156`,
  cap 500): the Level 1 plan answers "Tag rooms: 6 succeeded, 0 failed."
  and the Level 2 plan scopes to its own 8 rooms — the
  `get_rooms --level_id 245423` total_count (its `count` is the page
  size, equal at the default limit; live 2026-12-11). `room_ids` IS
  declared in the schema (`int[]`; typed flag or `raw -j`). `--dry-run`
  carries `dry_run:true` and `[DRY-RUN] Room tags validated and rolled
  back.`; real runs `dry_run:false` with the counts message — the
  rollback proof stays the `OST_RoomTags` count (14 → 20 after a real
  run on plan 312, unchanged after the dry one; live 2026-12-11, not
  re-measured in the 2026-12-13 pass, which counted 6 rooms tagged).
  Live 2026-12-19 on a scratch copy: "Tag rooms: 3 succeeded, 0
  failed.", `fail_count` 0, a `tag_id` per room — `ResolveRooms` has
  no already-tagged filter (`TagRoomsHandler.cs:150-156`), so the count
  is whatever the view-filtered collector returns; read 6 as the
  pristine-copy value, not a contract.
  An explicit `--tag_type_id` that is not a `FamilySymbol` exits 4
  `Room tag type with ID N not found.` (`TagRoomsHandler.cs:54-59`;
  live 2026-12-13 on plan 312 with `--tag_type_id 1 --dry-run`); only
  an OMITTED id keeps the default type (857184 in rac). Any id that
  resolves to a `FamilySymbol` passes, title block types included
  (Gotchas). Guard order: rooms resolve FIRST, so a view with an empty
  visible-room set answers `No rooms found to tag.` even with a bad
  `tag_type_id` (live 2026-12-11 and 2026-12-13:
  `tag_rooms --view_id 382617 --tag_type_id 1` — run the bad-type
  check with an explicit plan `view_id`). With no document open the
  command never reaches the handler — since PR #378 the router's
  `no_document` phase answers `No active document.` first
  (`CommandRouter.cs:263-265`, `refused` journal; live 2026-12-22 via
  `get_levels`; `tag_rooms` is a `DocumentCommandBase`, so the
  handler's `No active UI document.` branch at `TagRoomsHandler.cs`
  needs an open document with no active VIEW to be reachable), and
  non-Room or zero-area ids in
  `room_ids` are dropped SILENTLY (`:141-147`, source-read 2026-12-17).
- `create_dimensions --element_ids <grid ids> [--view_id --offset
  --line_start_x/y --line_end_x/y]` (element_ids REQUIRED, grids only)
  → `{dimension_id,view_id,element_ids,line{start_x,start_y,end_x,
  end_y},dry_run}` in request units. `view_id` defaults to the ACTIVE view
  — which after a `doc_open` can be a sheet (live: Title Sheet A001, and
  the dimension was created there); pass a plan id or `set_active_view`
  first. Fewer than two grid ids → `Provide at least two element_ids
  referencing grid lines.` `--dry-run` (PR #140) exits 0 with
  `dry_run:true`, the rolled-back `dimension_id` echoed and
  `[DRY-RUN] Dimension validated and rolled back.`; the id is gone on
  re-query (live 2026-12-19 for `--view_id 312 --element_ids
  195169,195239 --dry-run`).
- `hide_elements` / `unhide_elements --view_id --element_ids` (PR #143:
  two commands, no longer an alias) → `{view_id,view_name,action,count,
  element_ids}` with "Hidden N element(s) in view 'X'." / "Unhidden N
  element(s) ..."; since PR #264 a dry run adds `data.dry_run:true`
  while the message carries no marker, `isolate_elements` included
  (live 2026-12-13), and real runs carry no field. Unknown
  ids in `element_ids` are dropped silently — one valid
  + one missing answers `Hidden 1 element(s)`, only-missing answers exit
  4 `No valid elements found.` (live 2026-12-10); an EMPTY or absent
  `element_ids` answers `Missing required parameter: element_ids.`
  instead, before the view gate (`HideElementsHandler.cs:35-37`,
  source-read 2026-12-18). The
  target view itself in `element_ids` → `View 'X' (id) cannot hide
  itself; remove it from element_ids.` — the text is per-action, so
  unhide answers `cannot unhide itself` (`HideElementsHandler.cs:60-62`,
  source-read 2026-12-18). See view-commands.md.
- Re-guarded older commands — `isolate_elements --view_id <sheet>`
  works ("Isolated 1 element(s) in view 'Plans'."), a schedule is
  refused with the generic `cannot carry this operation` text
  (`rejection` {kind:"Product",reason:"NotPrintable"}, re-driven live
  2026-12-17); `isolate_elements` and `clear_temporary_isolate` carry
  an explicit temporary-visibility guard (`IsolateElementsHandler.cs:39-41`,
  `ClearTemporaryIsolateHandler.cs:32-34`, source-read 2026-12-17);
  `clear_temporary_isolate` rejects `--dry-run` client-side (exit 1
  "Error: command 'clear_temporary_isolate' does not support
  --dry-run", then "Usage: ..."; live 2026-12-13);
  `get_element_boxes` on a template id (9599 in the rac sample) →
  `View 9599 is a view template. Pass a view that is not a template.`
  with the shared Template rejection (live 2026-12-03; the old
  "has no bounding box space" text is gone).
- Dry-run markers (live 2026-12-13). The seven creators in this file
  (`create_text_note`, `create_detail_lines`, `create_filled_region`,
  `create_spot_elevation`, `create_spot_coordinate`, `tag_rooms`,
  `create_dimensions`) carry both under `--dry-run`, `data.dry_run`
  true and a `[DRY-RUN] <thing> validated and rolled back.` message.
  `hide_elements`, `unhide_elements` and `isolate_elements` keep
  their plain message, and since PR #264 their dry runs add
  `data.dry_run:true` (`Hidden 2 element(s) in view 'Level 1'.`,
  `Unhidden 2 element(s) in view 'Level 1'.`, `Isolated 1 element(s)
  in view 'Plans'.`, each with `dry_run:true`; live 2026-12-13) and
  the transaction rolls back (live 2026-12-13: an
  `IsHidden` read is false after the dry-run hide and true after a real
  one). `clear_temporary_isolate` has no dry run at all; the
  client refuses the flag before any /api/execute call (bullet above).
  Since PR #332 `DryRunTransaction.Commit()` throws unless
  `Transaction.Commit()` left the status Committed
  (`DryRunTransaction.cs:63-79`), except a rollback that
  `warning_policy=rollback` asked for; a real run Revit leaves
  uncommitted answers exit 4 `Command '<cmd>' failed: Revit reports
  transaction '<name>' as <status> after Commit, so nothing was
  committed.` (the Execute catch, `CommandRouter.cs:171-183`, the throw at
  `DryRunTransaction.cs:78-79`; source-read — no drive
  reproduced a non-Committed status). Since PR #336 every dry-run in
  this family also records a `WriteReceipt` on the task that ran it
  (`commit_status:"rolled_back"`, `dry_run:true`,
  `transaction_name:"[DRY-RUN] …"`, `DryRunTransaction.cs:82-84`,
  attached at `CommandRouter.cs:190-192`); the response shape is
  unchanged. document-commands.md has the receipt section.

## How to get to it (user POV)

"Put a note, a detail line, a filled region, a spot or a dimension on
this view from the agent" — the sheet annotation loop, proven by
re-querying the created element and by undo/dry-run removal.

## Driving it with the revit-cli client

rac sample ids: Level 1 plan 312, sheet A102 'Plans' 382617, {3D}
960621, 'Planting Schedule' 959491, Project Browser row 230, grids
195169 + 195239 (Grid "1" and "2": `get_selected_elements` after
`select_elements --element_ids 195169,195239` reads both as
`class_type:"Grid"`, live 2026-12-19 — grid lines suit the grids-only
`create_dimensions` and are no spot-elevation target), a floor-ish
element 176804, text type 2.5 mm Arial.

```powershell
Run "tn"     ($U + @("create_text_note","--view_id","312","--text","Kitchen note","--x","3000","--y","2000"))
# exit 0 "Text note created."; data.text_note_id 1093237, owner_view_id 312, x 3000 y 2000, width 0, text echoed with a trailing \r (live 2026-12-19)
Run "tn-q"    ($U + @("get_element_by_id","--element_id","<TEXT_NOTE_ID>"))   # class_type "TextNote", category "Text Notes", name "2.5mm Arial" (live 2026-12-19)
Run "tn-ft-300" ($U + @("--units","length=ft","create_text_note","--view_id","312","--text","F","--x","10","--y","5","--width","300"))
# exit 4 "width 300 ft is outside the allowed range 0.001 to 7 ft for text type '2.5mm Arial'."
Run "tn-ft-1"   ($U + @("--units","length=ft","create_text_note","--view_id","312","--text","F","--x","10","--y","5","--width","1"))
# exit 0: x 10, y 5, width 1 — all in ft since PR #172
Run "tn-dry"  ($U + @("create_text_note","--view_id","312","--text","Dry","--x","1000","--y","1000","--dry-run"))
# exit 0, "[DRY-RUN] Text note validated and rolled back.", dry_run:true
Run "tn-dryq" ($U + @("get_element_by_id","--element_id","<DRY_ID>"))         # exit 4 not found
Run "tn-leader"  ($U + @("create_text_note","--view_id","312","--text","L","--x","3000","--y","5000",
                         "--leader","straight","--leader_end_x","3000","--leader_end_y","5600"))   # leader_count 1
# error ladder (all exit 4 unless noted). With require_expected_document=true
# every write above is refused FIRST with the "named no expected_document" text
# (PR #289; live 2026-12-14 for create_text_note and tag_rooms; --expect-document <title> passes).
# A bad view id beats the leader check (live 2026-12-13):
Run "tn-badview-leader" ($U + @("create_text_note","--view_id","999999","--text","x","--x","0","--y","0","--leader","straight"))
#   "View with ID 999999 not found."; rejection.kind "NotFound", reason "None", no view_type/view_id keys (live 2026-12-19). The same call on view 312 reaches the leader check:
Run "tn-leaderbad" ($U + @("create_text_note","--view_id","312","--text","x","--x","0","--y","0","--leader","straight"))
#   "leader_end_x and leader_end_y are required when leader is not none."
Run "tn-notext"   ($U + @("create_text_note","--view_id","312","--x","0","--y","0"))   # CLIENT exit 1 "Error: --text is required", then "Usage: ..."
Run "tn-typo"     ($U + @("create_text_note","--view_id","312","--text","x","--x","0","--y","0","--widht","5"))   # CLIENT exit 1 "Error: unknown parameter '--widht' for 'create_text_note'", then "Known parameters: ..." (PR #168)
Run "tn-empty"    ($U + @("raw","-j",'{"command":"create_text_note","parameters":{"view_id":312,"text":"","x":0,"y":0}}'))
#   "text must be a non-empty string." (the binder binds "" — not a Missing required parameter error)
Run "tn-badtype"  ($U + @("create_text_note","--view_id","312","--text","x","--x","0","--y","0","--type_id","<NOT_A_TEXT_TYPE>"))
#   "Element <id> is not a text type."
# view matrix:
Run "tn-sheet"   ($U + @("create_text_note","--view_id","382617","--text","S","--x","152.4","--y","152.4"))   # exit 0, owner_view_id 382617
Run "tn-3d"      ($U + @("create_text_note","--view_id","960621","--text","x","--x","0","--y","0"))         # exit 4 "(ThreeD)"; rejection.kind "Product", reason "ThreeD", policy "Annotation2DWithSheet", view_type "ThreeD", outcome not_started (live 2026-12-19)
Run "tn-tpl"     ($U + @("create_text_note","--view_id","9599","--text","x","--x","0","--y","0"))           # exit 4 "View 9599 is a view template. Pass a view that is not a template."; rejection.kind "Product", reason "Template"
Run "tn-badview" ($U + @("create_text_note","--view_id","999999","--text","x","--x","0","--y","0"))        # exit 4 "View with ID 999999 not found."; rejection.kind "NotFound", reason "None", no view_type/view_id (live 2026-12-19)

Run "dl"      ($U + @("create_detail_lines","--view_id","312","--points","0,0,0,3000,0,0,3000,2000,0,0,0,0"))
# exit 0 "Detail lines created."; count 3, closed true ONLY with --close
# (flag echo); without it closed is false — and do NOT repeat the first
# point when using --close (zero-length segment → ShortCurveTolerance error)
Run "dl-q"     ($U + @("get_element_by_id","--element_id","<CURVE_ID>"))
Run "dl-dry"   ($U + @("create_detail_lines","--view_id","312","--points","0,0,0,1000,0,0","--dry-run"))   # "[DRY-RUN] Detail lines validated and rolled back."
Run "dl-dryq"  ($U + @("get_element_by_id","--element_id","<DRY_CURVE_ID>"))                             # exit 4
Run "dl-ft"    ($U + @("--units","length=ft","create_detail_lines","--view_id","312","--points","0,0,0,10,0,0"))  # segment end_x 10
Run "dl-style" ($U + @("create_detail_lines","--view_id","312","--points","0,0,0,1000,0,0","--line_style","Nope"))  # "Line style 'Nope' not found."
Run "dl-short" ($U + @("create_detail_lines","--view_id","312","--points","0,0,0"))                              # "points must hold at least two x, y, z triplets."
Run "dl-flat"   ($U + @("raw","-j",'{"command":"create_detail_lines","parameters":{"view_id":312,"points":[0,5000,0,3000,5000,0,3000,7000,0],"close":true}}'))   # exit 0 "Detail lines created." — points is a FLAT array (live 2026-12-19)
Run "dl-nested" ($U + @("raw","-j",'{"command":"create_detail_lines","parameters":{"view_id":312,"points":[[0,5000,0],[3000,5000,0]]}}'))                       # since PR #378: exit 4 ROUTER refusal "Parameter 'points[0]' must be a number." (invalid_parameter, canonical echo, journal refused; was the handler's "points must hold at least two x, y, z triplets." live 2026-12-19)
Run "dl-identical" ($U + @("raw","-j",'{"command":"create_detail_lines","parameters":{"view_id":312,"points":[0,5000,0,0,5000,0]}}'))                            # exit 4 "Failed to create detail lines: Curve length is too small for Revit's tolerance (as identified by Application.ShortCurveTolerance)." — no coincidence guard on this command (PR #383 left it out; live 2026-12-22)
Run "dl-sheet" ($U + @("create_detail_lines","--view_id","382617","--points","0,0,0,1000,0,0"))                  # "Detail lines cannot be placed in view 'Plans'. Use a 2D view."
Run "dl-3d"    ($U + @("create_detail_lines","--view_id","960621","--points","0,0,0,1000,0,0"))                  # "... in view '{3D}'. Use a 2D view."

# filled region: `loops` is a nested array -> raw -j, JSON from a file (see sheet-viewports.md for the quoting rule)
('{"command":"create_filled_region","parameters":{"view_id":312,"loops":[[[0,0,0],[4000,0,0],[4000,3000,0],[0,3000,0]]]}}') | Set-Content "$SCRATCH\fr.json" -NoNewline
Run "fr"       ($U + @("raw","-j",(Get-Content "$SCRATCH\fr.json" -Raw)))   # exit 0 "Filled region created.", boundary_count 0, is_masking false (live 2026-12-19 with loops [[[6000,5000,0],[8000,5000,0],[8000,7000,0]]]: filled_region_id 1093201, boundary_count 0)
Run "fr-boxes" ($U + @("get_element_boxes","--element_ids","<REGION_ID>"))  # max_x 4000, max_y 3000 — loops convert from the request unit (PR #141); under ft 13.123 x 9.842 -> 3999.89 x 2999.84
Run "fr-dry"   ($U + @("raw","-j",'{"command":"create_filled_region","parameters":{...},"dry_run":true}'))   # "[DRY-RUN] Filled region validated and rolled back."
Run "fr-dryq"  ($U + @("get_element_by_id","--element_id","<DRY_REGION_ID>"))                                   # exit 4
Run "fr-2pts"  ($U + @("raw","-j",'{"command":"create_filled_region","parameters":{"view_id":312,"loops":[[[0,0,0],[1000,0,0]]]}}'))
#   "Each loop needs at least three points. Loop 0 has 2."
Run "fr-empty" ($U + @("raw","-j",'{"command":"create_filled_region","parameters":{"view_id":312,"loops":[]}}'))   # "'loops' must hold at least one loop."
Run "fr-flag"  ($U + @("create_filled_region","--view_id","312","--loops","0,0,0"))                            # CLIENT exit 1 "Error: Parameter 'loops[0]' must be a number." + "Usage:" — nothing sent since PR #382 (was the bridge's exit 4 "'loops' must be an array of loops."; live 2026-12-22)
Run "fr-flag-raw" ($U + @("raw","-j",'{"command":"create_filled_region","parameters":{"view_id":312,"loops":[0,0,0]}}'))  # exit 4 ROUTER refusal "Parameter 'loops[0]' must be a number.", error_code invalid_parameter (live 2026-12-22)
Run "fr-adjacent" ($U + @("raw","-j",'{"command":"create_filled_region","parameters":{"view_id":312,"loops":[[[0,0,0],[4000,0,0],[4000,0,0]]]}}'))   # exit 4 "Loop 0: point 1 and point 2 coincide at ((13.12336, 0)). Each segment needs two different points." — feet, no error_details (PR #383; live 2026-12-22)
Run "fr-closure"  ($U + @("raw","-j",'{"command":"create_filled_region","parameters":{"view_id":312,"loops":[[[0,0,0],[4000,0,0],[4000,3000,0],[0,0,0]]]}}'))   # exit 4 "Loop 0: point 3 and point 0 coincide at ((0, 0)). Each segment needs two different points." (live 2026-12-22)
Run "fr-sheet" ($U + @("raw","-j",...view_id 382617...))   # "Filled regions cannot be placed in view 'Plans'. Use a 2D view."

Run "spot"    ($U + @("create_spot_elevation","--view_id","312","--element_id","176804"))   # exit 0 "Spot elevation created.", leader false (live 2026-12-19 on a freshly opened copy: spot_id 1093210; in {3D} 960621: spot_id 1093239)
Run "spot-q"   ($U + @("get_element_by_id","--element_id","<SPOT_ID>"))
Run "spot-dry" ($U + @("create_spot_elevation","--view_id","312","--element_id","176804","--dry-run"))   # "[DRY-RUN] Spot elevation validated and rolled back."
Run "spot-leader" ($U + @("create_spot_elevation","--view_id","312","--element_id","176804","--leader","true"))   # leader true
Run "spot-3d"  ($U + @("create_spot_elevation","--view_id","960621","--element_id","176804"))              # exit 0 — 3D IS allowed
Run "spot-sheet" ($U + @("create_spot_elevation","--view_id","382617","--element_id","176804"))            # "Spot dimensions cannot be placed on sheet 'Plans'. Pass a model view."; rejection.kind "Throws"
Run "spot-persp" ($U + @("create_spot_elevation","--view_id","699851","--element_id","176804"))            # "Perspective views do not support spot dimensions. View 'Kitchen' is a perspective."; rejection.kind "Crash"
Run "spot-noelem" ($U + @("create_spot_elevation","--view_id","312","--element_id","999999"))              # "Element with ID 999999 not found."
Run "spot-noparam-raw" ($U + @("raw","-j",'{"command":"create_spot_elevation","parameters":{"view_id":312}}'))   # since PRs #377/#378: "Parameter 'element_id' is required." (router invalid_parameter; was "element_id is required and must be an integer." — live 2026-12-22)
Run "spot-noparam" ($U + @("create_spot_elevation","--view_id","312"))                                      # CLIENT exit 1 "Error: --element_id is required"
Run "spot-noparam-raw" ($U + @("raw","-j",'{"command":"create_spot_elevation","parameters":{"view_id":312}}'))   # exit 4 "element_id is required and must be an integer."
Run "coord"    ($U + @("create_spot_coordinate","--view_id","312","--element_id","176804"))   # value_string "" / lower_value_string ""
Run "coord-dry" ($U + @("create_spot_coordinate","--view_id","312","--element_id","176804","--dry-run"))

Run "tag-plan"      ($U + @("tag_rooms","--view_id","312"))                          # "Tag rooms: 6 succeeded, 0 failed." (not 14: live 2026-12-13 dry run on 312 counted success_count 6, fail_count 0; live 2026-12-19 on a scratch copy: 3 succeeded, 0 failed, a tag_id per room)
Run "tag-plan-dry"  ($U + @("tag_rooms","--view_id","312","--dry-run"))              # exit 0 "[DRY-RUN] Room tags validated and rolled back.", dry_run true, total 6, success_count 6, fail_count 0 (live 2026-12-13)
Run "tag-badorder"  ($U + @("tag_rooms","--view_id","382617","--tag_type_id","1"))   # exit 4 "No rooms found to tag." Rooms are checked BEFORE the tag type (live 2026-12-13)
Run "tag-badtype"   ($U + @("tag_rooms","--view_id","312","--tag_type_id","1","--dry-run"))   # exit 4 "Room tag type with ID 1 not found." (1 is not a FamilySymbol; live 2026-12-13)
Run "tag-tbtype"    ($U + @("tag_rooms","--view_id","312","--tag_type_id","382615","--dry-run"))   # PRODUCT GAP: exit 0, success_count 6, tag_type_id 382615, the A1 metric title block type (live 2026-12-13)
Run "tag-3d"   ($U + @("tag_rooms","--view_id","960621"))          # "Room tags cannot be placed in view '{3D}' (ThreeD)."
Run "tag-tpl"  ($U + @("tag_rooms","--view_id","9599"))             # "View 9599 is a view template. Pass a view that is not a template." (Product/Template)

# the comma list in --element_ids must reach the exe as ONE token (SKILL.md Drive section)
Run "dim-plan"   ($U + @("create_dimensions","--view_id","312","--element_ids","195169,195239"))   # exit 0, line start/end in mm
Run "dim-3d"     ($U + @("create_dimensions","--view_id","960621","--element_ids","195169,195239")) # exit 0 — 3D IS allowed
Run "dim-sched"  ($U + @("create_dimensions","--view_id","959491","--element_ids","195169,195239")) # "View 'Planting Schedule' cannot carry this operation."
Run "dim-browser" ($U + @("create_dimensions","--view_id","230","--element_ids","195169,195239"))   # "View 'Project View' cannot carry this operation."
Run "dim-one"    ($U + @("create_dimensions","--element_ids","195169"))                           # "Provide at least two element_ids referencing grid lines."
Run "dim-noview" ($U + @("create_dimensions","--element_ids","195169,195239"))                   # active view; after a doc_open that can be Title Sheet A001 (959510)
Run "dim-dry"    ($U + @("create_dimensions","--view_id","312","--element_ids","195169,195239","--dry-run"))
# exit 0, dry_run true, "[DRY-RUN] Dimension validated and rolled back." (PR #140; live 2026-12-19: dimension_id echoed, gone on re-query)
Run "dim-dryq"   ($U + @("get_element_by_id","--element_id","<DRY_DIMENSION_ID>"))             # exit 4

# re-guarded older commands:
Run "iso-sheet" ($U + @("isolate_elements","--view_id","382617","--element_ids","176804"))   # exit 0 "Isolated 1 element(s) in view 'Plans'."
Run "iso-dry"   ($U + @("isolate_elements","--view_id","382617","--element_ids","176804","--dry-run"))   # exit 0, the SAME message plus data.dry_run:true (live 2026-12-13)
Run "hide-dry"  ($U + @("hide_elements","--view_id","312","--element_ids","195169,195239","--dry-run"))    # exit 0 "Hidden 2 element(s) in view 'Level 1'.", dry_run:true (live 2026-12-13)
Run "unhide-dry" ($U + @("unhide_elements","--view_id","312","--element_ids","195169,195239","--dry-run"))  # exit 0 "Unhidden 2 element(s) in view 'Level 1'.", dry_run:true (live 2026-12-13)
Run "iso-clear" ($U + @("clear_temporary_isolate","--view_id","382617"))                     # "Temporary hide/isolate cleared in view 'Plans'."
Run "iso-sched" ($U + @("isolate_elements","--view_id","959491","--element_ids","176804"))  # "View 'Planting Schedule' cannot carry this operation."
Run "clear-dry" ($U + @("clear_temporary_isolate","--view_id","382617","--dry-run"))         # CLIENT exit 1 "does not support --dry-run"

# cleanup: one undo per created element, element-level proof
Run "undo-1" ($U + @("undo")); Start-Sleep 2
Run "gone-1" ($U + @("get_element_by_id","--element_id","<LAST_ID>"))   # exit 4
```

## Gotchas

- The destructive gate (`CommandRouter.cs:292-293`, `:327-367`) gates
  none of these
  commands — its implementors are only `doc_close`, `doc_save_as` and
  `doc_sync` (with `compact` or `relinquish`, PR #407); `execute_raw`
  (PR #394) and `delete_element` (PR #407) are not gated any more.
  `ParamValidator.Validate`
  (`CommandRouter.cs:244-251`) precedes the view gate, so a bad typed
  value answers the `invalid_parameter` refusal before any view policy
  runs (live 2026-12-22: `points[0]`, `element_id is required`, the
  view_id twin).
- Nothing in this feature is paged (source-read: no handler here
  derives from `PaginatedQueryHandler`), and no response carries
  `limit`, `offset`, `has_more` or `total_count`. `tag_rooms.total` is
  the resolved-room count (`rooms.Count`, `TagRoomsHandler.cs:125`),
  not a paging total. Probe caution: `create_dimensions.offset` is a
  `unit_kind` length shift of the auto dimension line along the grid
  (`CreateDimensionsHandler.cs:34`), only a namesake of the paging
  `offset`.
- `tag_rooms --tag_type_id` accepts any `FamilySymbol`, a product gap.
  `TagRoomsHandler.cs:54-59` casts the element and never checks its
  category. Live 2026-12-13: `tag_rooms --view_id 312 --tag_type_id
  382615 --dry-run`, the A1 metric title block type, exits 0 with
  `success_count` 6, `fail_count` 0 and `tag_type_id` echoed as
  382615. The `Room tag type with ID N not found.` text answers only
  an id that is not a `FamilySymbol`. A 4 here would mean the product
  closed the gap, not a regression.
- Failure preprocessor echoes (PR #293 widened the field to every
  handler; live 2026-12-14) — when Revit's failure preprocessor resolves
  problems during the transaction, the success response gains a top-level
  `resolved_failures` array and the message the suffix
  ` Revit auto-resolved N error(s), see resolved_failures.` (only when
  non-empty — clean successes keep the exact message and no field).
  Warnings the preprocessor dismissed are LOG-ONLY under the default
  `warning_policy=suppress`: the bridge log's
  `command_executed` line for that task carries
  `warnings=N warning_texts=…` (deduplicated; e.g. the 2026-12-12
  `RoomNotEnclosed` probe logged `warnings=1 warning_texts="… is not in
  a properly enclosed region"` while a clean run logs
  `warnings=0 warning_texts=`), next to `resolved_errors=N
  resolved_error_texts=…` (#293) and `rollback_failures=N
  rollback_texts=…` (#299). Under `warning_policy=rollback` a warned
  write loses its success: exit 4 `Rolled back by warning_policy=rollback:
  N warning(s): <texts>` with top-level `outcome:"rolled_back"`
  (stamped by the finalizer rebuild; live 2026-12-18); since
  PR #377 the rebuild keeps `data` and the units echo
  (`ResponseFinalizer.cs:121-137`; no data live 2026-12-18 — re-drive
  on the current build before quoting), the
  transaction rolled back, the log
  line `status=error … rollback_failures=1` (auth-and-config.md);
  `--dry-run` never reached the policy in any drive (observed both
  2026-12-14 and 2026-12-15) — emergent Revit behavior on the rollback
  path, not a coded guarantee; do not assert it as a contract. Error text (e.g. `Failed to create
  dimension: …`) is sanitized by `CommandResponse.Error` since PR #226 —
  file paths collapse to basenames, and `document_mismatch` is the
  deliberate exception (paths verbatim).
- `create_dimensions` refusal surface (PR #244, live 2026-12-12) — the
  first catch names `Autodesk.Revit.Exceptions.ApplicationException` (the
  base of the `ArgumentException` Revit documents for `NewDimension`), so
  a Revit refusal answers exit 4 `The grid references could not be used
  for a dimension in this view. Use a plan view where all grids are
  visible and parallel.` instead of `Failed to create dimension: <Revit
  text>`. The refusal itself was NOT reproduced live in the rac sample:
  a hidden grid is still accepted as a reference (auto and explicit
  line both exit 0 — undo after each), and single-reference or non-grid
  inputs are refused by earlier guards (`Provide at least two
  element_ids referencing grid lines.` / `Element with ID … is not a
  Grid element.`). A duplicate id is refused BEFORE any Revit call
  since PR #359 (issue #249, closed): `--element_ids 195169,195169` →
  exit 4 `Element ID 195169 appears more than once in element_ids.
  List each grid once.` — a handler error with no `error_details`
  (`DimensionRequestValidator.RepeatedElementIdError`,
  `HandlerSupport\DimensionRequestValidator.cs:18-29`, called at
  `CreateDimensionsHandler.cs:53-54`), where it used to throw
  `ArgumentsInconsistentException … ShortCurveTolerance` at
  `Line.CreateBound` with a stack in `error_details`. Two distinct ids
  (195169,195239) exit 0 with `dimension_id` and the `line`; an explicit
  `line_start` equal to `line_end` → exit 4 `line_start and line_end are
  the same point, so the dimension line has no length. Give the two ends
  different coordinates.` (`CreateDimensionsHandler.cs:115-120`; all
  live 2026-12-20).
- `create_dimensions --dry-run` used to fail (exit 4,
  `InvalidObjectException ... its creation was undone`) because the
  handler read `dimension.Id` after the rollback; PR #140 builds the
  result inside the commit, so the dry-run now exits 0 and the echoed
  `dimension_id` must be gone on re-query. A 4 here is a regression.
- `create_filled_region.loops` used to be read as raw internal feet
  (a "4000 x 3000" loop became a 1,219,200 x 914,400 mm region); PR #141
  types `loops` as `double[][][]` with `unit_kind: length`. Expect the
  request unit now; the huge region is a regression.
- `create_text_note.width` converts both ways like the other text-note
  lengths since PR #172; before it was millimetres on input in every unit
  mode and converted on output only.
- Sheets pass the gate for three of the seven commands, not one:
  `create_text_note` and `tag_rooms` (both `Annotation2DWithSheet` —
  only ThreeD is refused, and a sheet prints) and `create_dimensions`
  (`AnyPrintableView`, sheets AND 3D pass; live: a dimension was
  created on Title Sheet A001 through the default active view). Spot
  dimensions accept 3D but refuse sheets; detail lines and filled
  regions accept neither (`Annotation2D`). The policy table above is
  the source.
- A view template fails AT the policy with the shared message
  `View <id> is a view template. Pass a view that is not a template.`
  (kind `Product`, reason `Template`, carrying the template's own
  `view_type`/`view_id`; PR #165, live 2026-12-03). `NotFound/None` is
  now exclusively a missing id — a `NotFound` on 9599 is a regression.
  A `NoActiveView` on a given id is also a regression (the first #146
  build inferred the kind from a null view, which holds on the missing-id
  path).
- Enums must stay strings. The first #146 build serialized `kind`,
  `reason` and `policy` as integers (`"kind": 0`); an xUnit assertion on
  a deserialized value passed anyway, so assert on the raw JSON.
- The pass leaves many elements in the scratch model (notes, lines,
  spots, tags). Undo depth is not one per call once dry-runs and
  re-opens intervened: prove removal element by element, and rely on
  "never saved" rather than on counting undos.
