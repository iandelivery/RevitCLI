# Sheet viewport commands

## Sub-features

- Read — `get_sheets` (id, sheet_number, name, viewport_count,
  is_placeholder; since PR #231 PAGED — count is the page size and the
  envelope gains total_count/offset/limit/has_more, default limit 500,
  rows ordered by id; live 2026-12-12: 6 sheets flagless
  `has_more:false`; live 2026-12-13: count 6 equal to total_count 6,
  has_more false, ids ascending 382617, 503701, 958184, 958251, 959135,
  959510; `--limit 2` → count 2, has_more true; `--limit 2 --offset 4`
  → count 2, has_more false; `--offset 6` → count 0; `--limit 0` →
  exit 4 with the limit error below).
  The paging contract is shared by every paged command in this bullet,
  source-read from `PaginatedQueryHandler.cs:130-132` and
  `PagedResultBuilder.cs:67-81`: `limit` is 1 to
  5000 and `offset` is 0 or more. Any other value is status `error`
  with no data, client exit 4: `Parameter 'limit' must be an integer
  from 1 to 5000. Got '0'.` (live 2026-12-13, `--limit 0`) or
  `Parameter 'offset' must be an integer of 0 or more. Got '-1'.` (not
  driven on a sheet command; live 2026-12-20 on `get_levels --offset
  -1`, the same builder, exit 4 WITH the units echo). Since PR #361 a
  NON-INTEGER never reaches that check typed:
  `get_sheet_viewports --sheet_id 382617 --limit abc` exits 1 at the
  client, `Error: Parameter 'limit' must be an integer.` plus `Usage:
  get_sheet_viewports --sheet_id <int> [--limit <int>] [--offset
  <int>]`, nothing sent (live 2026-12-20 for the exit-1 shape; the
  message wording is the wire sentence since the typed-gate rework,
  `validate.go:77`); the raw twin (`limit "abc"`
  in a `raw -j` body) is the bridge's exit 4 `Parameter 'limit' must be
  an integer.` — since PRs #377/#378 a router `invalid_parameter`
  refusal with `outcome:"not_started"` and the CANONICAL `units` echo
  (the validator runs before units prepare), journal `refused` (no
  units key live 2026-12-20, issue #362 closed; live 2026-12-22 on
  `get_views`). A page whose rows weigh more than `max_page_size_bytes`
  (4 MiB default) is cut and answers has_more true.
  `get_views [--type --template --is_template]` (id,
  name, view_type, is_template, template_id — includes
  DrawingSheet/ProjectBrowser/SystemBrowser rows that can never be
  placed; view TEMPLATES are hidden unless `--is_template true`, rac has
  nine; also PAGED since #231 — live: `--limit 2` → count 2,
  has_more true, `--offset 2` walks distinct id-ordered rows; on stderr
  the client also prints `has_more: true. Run again with --offset 2 for
  the next page.` (live 2026-12-13, PR #252), next to its `task_id:`
  and `Progress: 0% - Execution started` lines, and every response
  carries a top-level `units` echo),
  `get_family_symbols` (paged since long before #231, so it carries
  total_count too; live 2026-12-13: `--category OST_TitleBlocks` gives
  count 1 equal to total_count 1), and
  `get_symbol_instances --symbol_id [--view_id]` (since PR #232 PAGED:
  envelope gains total_count/offset/limit/has_more (total_count
  source-read, not driven), count is the page size, rows
  ordered by element id; `symbol_id`/`symbol_name`/`family_name` still
  top-level via MergeExtraFields; the view guard refuses with the full
  `rejection` object exactly as before — live 2026-12-12: view_id 230
  ProjectBrowser → exit 4 kind Product reason NotPrintable with the
  caller's task id),
  `get_sheet_viewports --sheet_id` (per viewport:
  view_id/view_name/view_type, viewport_id, pinned, box/center/label in
  request length units — PAGED since #202, PR #260: `count` is the page
  size, `total_count` every viewport on the sheet, rows ordered by
  viewport id; a row carries no `label_error`, and `label` is null when
  the viewport type shows no title — or when Revit returned a null or
  inverted outline or THREW while measuring: the handler discards the
  error (`GetSheetViewportsHandler.cs:64`, `out _`;
  `SheetViewportHelpers.cs:88-97`), so a throw is indistinguishable
  from "no title" in this command; live 2026-12-13 on A001 (959510,
  five viewports): flagless count 5 equal to total_count 5, `--limit 2`
  count 2 with has_more true, `--limit 2 --offset 4` count 1,
  `--offset 9` count 0, `--limit 0` exit 4; the message names the page
  size, `Retrieved 2 viewports from sheet A001.`).
  `check_sheet_bounds` and `check_viewport_overlaps` page the same way.
  Their pages hold the rows, and the counts describe the whole
  selection on every page (see Check below). Since PR #294 their
  message names the page when the page is partial: ` Page shows <count>
  of <total_count> viewports.` or ` Page shows <count> of <overlap_count>
  pairs.` is appended (live 2026-12-14: `check_sheet_bounds --sheet_id
  382617 --limit 1` answers `1 of 3 viewports cross the title block
  drawable area. Page shows 1 of 3 viewports.` with out_of_bounds_count
  1; `--limit 1` on a full page carries no note; live 2026-12-20 on a
  fresh A102 with two viewports, `--limit 1` answers `All 2 viewports
  sit inside the title block drawable area. Page shows 1 of 2
  viewports.` with all_in_bounds true and out_of_bounds_count 0).
- Place — `place_on_sheet --sheet_id --views '[{view_id, x?, y?}]'`
  (nested object array; x/y default to `sheet.Origin`
  (`PlaceOnSheetHandler.cs:91-93`), both-or-neither;
  unit_kind length). Result `{sheet_id,count,placed[{view_id,
  viewport_id,location_x,location_y}]}` — no `placed_count`, no `center`.
  A view already on a sheet, a schedule, or a browser row → exit 4
  "View N cannot be placed on sheet A102. A view can sit on one sheet
  only, and schedules are placed as ScheduleSheetInstance, not viewports."
  A placeholder sheet is refused before that with `Sheet '<number>' is a
  placeholder and cannot carry views. Assign a title block to it first.`
  (PR #143, `PlaceOnSheetHandler.cs:57-59` — source-verified only: no
  sample ships a placeholder and the CLI cannot make one on Revit 2019.
  `create_sheet --titleblock_id <unknown id>` exits 4 BEFORE the
  transaction — `Title block type with ID <id> not found. Omit
  titleblock_id to use the first available, or list valid ids with
  get_family_symbols --category OST_TitleBlocks.` — with no `data` and
  no sheet row in `get_sheets` (PR #205, `CreateSheetHandler.cs:44-50`;
  live 2026-12-11; live 2026-12-13: id 99999999 gives the same text).
  Only an id that NO element has takes that path, because the guard
  tests `doc.GetElement` for null alone — and only for POSITIVE ids:
  `titleblock_id` 0 or negative skips the guard entirely and silently
  takes the omit path (first available title block,
  `CreateSheetHandler.cs:44`). A known id that is not a
  title block passes the guard and fails inside the transaction: live
  2026-12-13, `create_sheet --name Z-Test --number Z-999 --titleblock_id
  312` exits 4 with `Failed to create sheet: The ElementId
  titleBlockTypeId does not correspond to a TitleBlock type.` and a
  second line `Parameter name: titleBlockTypeId`, and `get_sheets`
  total_count stays 6. An OMITTED id still picks the first
  `OST_TitleBlocks` type; only a project with no title block type at
  all produces a title-block-less sheet that `check_sheet_bounds`
  refuses — `Sheet <number> has no title block.`, no quotes around the
  number, source-read `CheckSheetBoundsHandler.cs:213`).
- Check — `check_viewport_overlaps --sheet_id [--viewport_ids]`
  (`sheet_id` REQUIRED) → `{sheet_id,sheet_number,viewport_count,
  overlap_count,has_overlaps,overlaps[{viewport_a,viewport_b,view_name_a,
  view_name_b,overlap{min_x..max_y},overlap_area}]}` (`overlap_area` in
  area unit; `sheet_id` echoes the request and `sheet_number` is read
  from the resolved sheet). Since #202 the envelope also carries
  `count,total_count,offset,limit,has_more`. The page holds the pairs,
  ordered by both viewport ids; `viewport_count`, `overlap_count` and
  `has_overlaps` cover every compared viewport on every page, and the
  message uses the whole count: `No viewport boxes overlap on sheet
  A102.`, `1 viewport pair overlaps on sheet A102.`, `3 viewport pairs
  overlap on sheet A102.`, plus ` Page shows <count> of <overlap_count>
  pairs.` on a partial page since PR #294 (live 2026-12-13: North and a duplicate of
  North both placed at 100,200 on A102 give four viewports and three
  pairs; `--limit 2` gives count 2, total_count 3, has_more true, and
  `--limit 2 --offset 2` count 1; live 2026-12-14: `--limit 1` with
  total_count 1 carries no note).
  `check_sheet_bounds --sheet_id [--viewport_ids] [--margin*] [--titleblock_id]
  [--include_label]` → `{all_in_bounds,out_of_bounds_count,
  unmeasured_label_count,allowed_region,count,sheet_id,sheet_number,
  title_block_id,viewports[{viewport_id,view_id,view_name,center,box,
  label,label_error,box_in_bounds,label_in_bounds,overflow{left,right,
  top,bottom}}]}` plus `total_count,offset,limit,has_more` since #202.
  **Out of bounds is exit 0** with
  `all_in_bounds:false` — it is a report, not a failure. Rows are
  ordered by viewport id. `out_of_bounds_count`, `unmeasured_label_count`
  and `all_in_bounds` cover every selected viewport on every page, and
  the message uses `total_count`: `All 5 viewports sit inside the title
  block drawable area.` or `2 of 4 viewports cross the title block
  drawable area.`, then ` Revit could not measure the label outline on N
  of them.` when `unmeasured_label_count` is above zero (source-read,
  `SheetBoundsCalculator.cs:120-131`). Live 2026-12-13 on A102 with
  North at 100,200: `--limit 1` gives count 1, total_count 3,
  out_of_bounds_count 1 and the whole-count message, plus ` Page shows
  1 of 3 viewports.` since PR #294 (live 2026-12-14).
  The label verdict since #221 (PR #259): `label_in_bounds` is `true`
  or `false` only when a label outline was measured, else `null`.
  `label_error` is always present and `null` unless Revit threw while
  it measured the outline, and `unmeasured_label_count` counts only
  those throws. `all_in_bounds` is `true` when nothing crosses and
  every requested label was measured, `false` when a viewport crosses,
  and `null` when nothing crosses but a label could not be measured.
  A viewport type with Show Title off answers `label: null` and
  `label_in_bounds: null` and is NOT counted as unmeasured (live
  2026-12-13: all five A001 viewports sit on type 960008 "No Title" and
  answer all_in_bounds true with unmeasured_label_count 0) — and the
  shows-title test DEFAULTS TO TRUE when the `VIEWPORT_ATTR_SHOW_LABEL`
  parameter is absent (`SheetViewportHelpers.cs:102-107`), so a type
  missing the parameter is measured, not skipped.
  `--include_label false` gives `label_in_bounds: null` on every row and
  leaves the box verdict alone. No model state was found that makes
  Revit throw while the type shows a title, so `all_in_bounds: null` is
  source-read only. A `--viewport_ids`
  filter naming a viewport that is not on the sheet is exit 4 "Viewport
  N is not on this sheet." on BOTH check commands. An explicit
  `--titleblock_id` must be a title-block FamilyInstance owned by that
  sheet — anything else exits 4 `Element with ID N is not a title block
  on sheet <number>.` (`CheckSheetBoundsHandler.cs:195-206`) — and a
  sheet carrying SEVERAL title blocks refuses until one is passed,
  listing the candidates (`:217-222`). A negative `--margin*` exits 4
  `margin must be nonnegative.` (`CheckSheetBoundsHandler.cs:161-162`,
  live 2026-12-17), and a title block with a null bounding box exits 4
  (`:168-171`, source-read). A non-numeric raw `margin "abc"` is
  stopped before the handler — since PR #378 by the router's
  `ParamValidator` (`CommandRouter.cs:244-251`): exit 4 `Parameter
  'margin' must be a number.` WITH the canonical `units` echo,
  `outcome:"not_started"`, journal `refused` (no units key live
  2026-12-20, issue #362 closed; live 2026-12-22 on
  `check_sheet_bounds`), and typed `--margin abc` never leaves the
  client (exit 1
  `Error: Parameter 'margin' must be a number.`, PR #361 with the
  wire-sentence wording since the typed-gate rework, `validate.go:86`;
  source-read
  `dynamic.go:96-102`).
- Move — `move_viewport --moves '[{viewport_id, x, y}]'` (nested array,
  unit_kind length, x/y required) → `{count,moved[{viewport_id,x,y}]}`.
  Under `--dry-run` the move is rolled back AND the echoed `moved[]`
  coordinates are the REQUESTED ones (the snapshot is evaluated inside
  the transaction before the rollback — PR #179/#180; live 2026-12-08:
  requesting {center.x + 1000, center.y} echoes exactly that), so the
  rollback proof is the re-query, not the echo. Since PR #275 the
  schema description says the coordinates are absolute (`Sets each
  viewport's box center to absolute sheet coordinates. Not a relative
  offset.`, live 2026-12-13) — issue #272 called the old wording
  ambiguous. An unplaced `viewport_id` in `moves`/`offsets` exits 4
  `Viewport N is not on a sheet.` (`ViewportMoveHandlerBase.cs:66-67`,
  source-read 2026-12-17) — distinct from the filter guard's "is not on
  this sheet." wording on the check commands.
- Offset — `offset_viewport --offsets '[{viewport_id, dx, dy}]'` (since
  PR #275, alias `viewport_offset`; nested array, unit_kind length,
  dx/dy required) moves each viewport box center by a RELATIVE delta —
  the absolute sibling is `move_viewport` above — and creates no copy.
  Result `{count,moved[{viewport_id,x,y}]}` where x/y are the NEW
  absolute centers. It shares `ViewportMoveHandlerBase` with move, so
  the dry-run echo is built inside the transaction the same way: live
  2026-12-13, center (227.374, 400.678) with dx 100 dy 50 echoes
  (327.374, 450.678) under `dry_run:true` and the center stays put on
  the re-query; the real run lands exactly and the negated delta
  restores (227.374, 400.678). Errors name the per-command fields
  (`'offsets' item 0 is missing 'dx' or 'dy'.` while move still asks
  for 'x' or 'y' — live 2026-12-20: `offset_viewport` with `x`/`y`
  exits 4 with exactly that text and keeps the units echo), and a
  foreign id exits 4 `Element with ID N is not a viewport.`
- Remove — `remove_view_from_sheet --sheet_id --view_ids <int[]>` →
  `{sheet_id,removed_count,results[{view_id,viewport_id,removed,reason?}]}`.
  Removing a view that is not on the sheet is **exit 0** with
  `removed_count:0` and a result row WITHOUT `viewport_id`:
  `reason:"View N is not placed on sheet A102."`; an unknown view id
  gets the same exit-0 shape with `reason:"View with ID N not found."`.
  Duplicate ids in `--view_ids` are deduped
  (`RemoveViewFromSheetHandler.cs:49`, source-read 2026-12-17).
  None of these carry a `rejection` object — `place_on_sheet` guards
  itself via `Viewport.CanAddViewToSheet` with a plain error, and none
  of these commands implements `IViewPolicyCommand`.
- `--dry-run` — place/move/offset/remove AND `create_sheet` support it
  (`CreateSheetHandler.cs:15,66`); since PR #264
  every successful dry-run result carries `data.dry_run:true` (since PR
  #377 stamped by `ResponseFinalizer.ApplyDryRun` in the one epilogue —
  `CommandResponse.MarkDryRun` is deleted — and the message stays the
  real-run
  text, e.g. `Moved 1 viewports.`), so the rollback proof is the
  re-query of `get_sheet_viewports` (count and centers unchanged).
  The typed flag behaves like `raw -j` for place, move and remove
  (live 2026-12-13: `Placed 1 views on sheet A102.`,
  `Removed 1 views from sheet A102. ...`, and `Moved 1 viewports.`,
  each with `dry_run:true`, and the count and centers do not move);
  offset's dry run is proven through the typed flag the same day
  (`Offset 1 viewports.`, echo = center + delta, center unchanged).

## How to get to it (user POV)

Sheet composition from an agent: put views on sheets at exact spots,
detect overlaps/boundary violations, nudge, take off again.

## Driving it with the revit-cli client

`views`/`moves` are nested object arrays. The client forwards a bound
flag's token verbatim and the bridge's units middleware parses a JSON
STRING back into the array (`bridge\RevitCliBridge\CliBridge\Units\UnitsJson.cs:53-55`),
so the typed flags work with a quoted JSON string (live 2026-12-06,
`offset_viewport --offsets` live 2026-12-13):
`place_on_sheet --sheet_id 382617 --views '[{"view_id":8157,"x":100,"y":200}]'`,
`move_viewport --moves '[{"viewport_id":N,"x":300,"y":300}]'` and
`offset_viewport --offsets '[{"viewport_id":N,"dx":100,"dy":50}]'`; a
non-JSON token (`--views foo`) is exit 4 `'views' must be an array of
objects.` `raw -j` remains the alternative. In a pwsh script, inline
JSON with `\"` reaches the exe with literal backslashes (400); write the
JSON to a file with `-f` formatting and pass `(Get-Content $file -Raw)`
as ONE token. `--view_ids` is an `int[]` that the client coerces from a
comma list (`client\internal\client\discovery\dynamic.go:307-317`), so
typed remove works too (live 2026-12-06):
`remove_view_from_sheet --sheet_id 382617 --view_ids 8157` — the ids
are VIEW ids, not viewport ids (a viewport id like 382629 answers
`removed_count 0` with `reason:"View 382629 is not placed on sheet
A102."`; live 2026-12-28). A token
that is not an int is REFUSED at the client since the typed-gate
rework — the old drop-with-a-warning behavior is gone (`validate.go:119-122`;
no `Warning:` string exists anywhere under client/, source-read
2026-12-28): live 2026-12-28, `remove_view_from_sheet --sheet_id
382617 --view_ids 382629,abc` exits 1 `Error: Parameter 'view_ids[1]'
must be an integer.` plus Usage, NOTHING sent (the task list did not
grow). The 2026-12-20 observation (`Warning: cannot parse "abc" as
int, skipping`, exit 0) is stale.

```powershell
Run "sheets" ($U + @("get_sheets"))          # rac sample: 6 sheets; A102 -> 382617, holds Level 1 (312) + Level 2
# NO --json: dynamic commands always print JSON, and a stray flag is a client exit 1 since PR #168
Run "views"  ($U + @("get_views"))  # keys id,name,view_type,is_template; pick the one unplaced elevation (8157 North; 8176 East sits on A105 and 8237 West on A104, live 2026-12-13, and placing either exits 4)
$placed = (& $cli @U get_sheet_viewports --sheet_id 382617 | ConvertFrom-Json).data.viewports
$cand = (& $cli @U get_views | ConvertFrom-Json).data.views |
  Where-Object { $placed.view_id -notcontains $_.id -and $_.view_type -eq 'Elevation' } | Select-Object -First 1

# place at exact coordinates (mm): center round-trip proves unit handling
('{"command":"place_on_sheet","parameters":{"sheet_id":382617,"views":[{"view_id":{0},"x":100,"y":200}]}}' -f $cand.id) |
  Set-Content "$SCRATCH\place.json" -NoNewline
Run "place" ($U + @("raw","-j",(Get-Content "$SCRATCH\place.json" -Raw)))
# exit 0; data.count 1; data.placed[0].viewport_id + location_x 100 / location_y 200
Run "viewports" ($U + @("get_sheet_viewports","--sheet_id","382617"))
# count 3; the new viewport's center == {x:100, y:200}  (request-unit round-trip)

Run "overlaps" ($U + @("check_viewport_overlaps","--sheet_id","382617"))
# exit 0 either way (a report). North placed at 100,200 overlaps the ORIGINAL
# Level 1 viewport: has_overlaps:true, overlap_count 1, viewport_count 3,
# overlap_area 0.016 m2 (live 2026-12-06 and the 2026-12-03 transcript; the
# original Level 1 and Level 2 viewports do NOT overlap each other).
# Assert on the pairs, not on has_overlaps:false.
Run "bounds"   ($U + @("check_sheet_bounds","--sheet_id","382617"))        # exit 0, all_in_bounds:FALSE — North's box spans x -160..360 mm while the allowed region starts at x 2.5, so that ONE viewport reports box_in_bounds:false, label_in_bounds:false, overflow.left ~162.5; the two originals are in bounds
Run "bounds-paged" ($U + @("check_sheet_bounds","--sheet_id","382617","--limit","1"))   # since #202: count 1, total_count 3, out_of_bounds_count 1; since #294 the message ends "Page shows 1 of 3 viewports." and the --offset 1 notice rides stderr (live 2026-12-14)
Run "overlaps-paged" ($U + @("check_viewport_overlaps","--sheet_id","382617","--limit","1"))  # count 1, total_count 1, viewport_count 3, overlap_count 1

# move it far outside the title block -> bounds reports, exit 0
('{"command":"move_viewport","parameters":{"moves":[{"viewport_id":{0},"x":2000,"y":1200}]}}' -f $vpId) |
  Set-Content "$SCRATCH\move.json" -NoNewline
Run "move" ($U + @("raw","-j",(Get-Content "$SCRATCH\move.json" -Raw)))   # data.moved[0].x 2000, y 1200; "Moved 1 viewports."
Run "viewports2" ($U + @("get_sheet_viewports","--sheet_id","382617"))     # center == {2000,1200}
Run "bounds2" ($U + @("check_sheet_bounds","--sheet_id","382617"))        # exit 0; all_in_bounds:false; overflow.right ~1417, top ~690

# dry-run move (typed array form; a single object without brackets is
# the trap below): reports success with data.dry_run:true (PR #264),
# and the echoed moved[]
# coordinates are the REQUESTED {100,200} (the snapshot is built inside the
# transaction before the rollback, PR #179/#180; live 2026-12-08) — NOT the
# original center any more
('{"command":"move_viewport","parameters":{"moves":[{"viewport_id":{0},"x":100,"y":200}]},"dry_run":true}' -f $vpId) |
  Set-Content "$SCRATCH\movedry.json" -NoNewline
Run "move-dry" ($U + @("raw","-j",(Get-Content "$SCRATCH\movedry.json" -Raw)))   # exit 0, "Moved 1 viewports.", moved[0] == {100,200}
Run "viewports3" ($U + @("get_sheet_viewports","--sheet_id","382617"))           # center STILL {2000,1200} — the rollback proof

# offset_viewport (since PR #275, alias viewport_offset) is
# move_viewport's RELATIVE sibling: dx/dy from the CURRENT box center,
# no copy. Live 2026-12-13 on viewport 382629 at (227.374, 400.678):
# the dry run echoed (327.374, 450.678) with data.dry_run:true and the
# center stayed put; the real run landed and dx -100/dy -50 restored.
Run "offset-dry" ($U + @("offset_viewport","--offsets",('[{"viewport_id":' + $vpId + ',"dx":100,"dy":50}]'),"--dry-run"))   # exit 0, dry_run:true, "Offset 1 viewports.", moved[0] == {2100,1250} (center + delta)
Run "viewports3b" ($U + @("get_sheet_viewports","--sheet_id","382617"))     # center STILL {2000,1200} — the rollback proof
Run "offset" ($U + @("offset_viewport","--offsets",('[{"viewport_id":' + $vpId + ',"dx":100,"dy":50}]')))   # "Offset 1 viewports.", moved[0] == {2100,1250}
Run "viewports4" ($U + @("get_sheet_viewports","--sheet_id","382617"))      # center == {2100,1250}
Run "offset-back" ($U + @("offset_viewport","--offsets",('[{"viewport_id":' + $vpId + ',"dx":-100,"dy":-50}]')))   # moved[0] == {2000,1200} — restored

# foreign viewport id in a --viewport_ids filter (raw -j, both check commands):
'{"command":"check_viewport_overlaps","parameters":{"sheet_id":382617,"viewport_ids":[1]}}' | Set-Content "$SCRATCH\badvp.json" -NoNewline
Run "overlaps-badvp" ($U + @("raw","-j",(Get-Content "$SCRATCH\badvp.json" -Raw)))   # exit 4 "Viewport 1 is not on this sheet."

('{"command":"remove_view_from_sheet","parameters":{"sheet_id":382617,"view_ids":[{0}]}}' -f $cand.id) |
  Set-Content "$SCRATCH\rm.json" -NoNewline
Run "remove" ($U + @("raw","-j",(Get-Content "$SCRATCH\rm.json" -Raw)))   # removed_count 1, "Removed 1 views from sheet A102. The views stay in the project."
Run "viewports4" ($U + @("get_sheet_viewports","--sheet_id","382617"))    # count back to 2
Run "remove-again" ($U + @("raw","-j",(Get-Content "$SCRATCH\rm.json" -Raw)))
# exit 0; removed_count 0; results[0].reason "View 8157 is not placed on sheet A102."

# the same journey live 2026-12-20 (fresh copy; A102 = 382617 holds Level 1 (312,
# viewport 382629) + Level 2 (245424, viewport 958041); view 1093211 "v-verify" is a 3D view):
# place_on_sheet --sheet_id 382617 --views '[{"view_id":1093211,"x":100,"y":200}]'
#   -> "Placed 1 views on sheet A102.", placed[0] {view_id 1093211, viewport_id 1093231,
#      location_x 100, location_y 200}; get_sheet_viewports shows its center == {100,200}
# move_viewport --moves '[{"viewport_id":1093231,"x":300,"y":300}]' -> "Moved 1 viewports.",
#   moved[0] {300,300}
# offset_viewport --offsets '[{"viewport_id":1093231,"dx":10,"dy":10}]' -> "Offset 1
#   viewports.", moved[0] {310,310}; get_sheet_viewports --limit 1 --offset 1 reads its
#   center == {310,310}; the same viewport with x/y instead of dx/dy -> exit 4
#   "'offsets' item 0 is missing 'dx' or 'dy'." (units echo kept)
# check_sheet_bounds --sheet_id 382617 --limit 1 (before the place) -> "All 2 viewports sit
#   inside the title block drawable area. Page shows 1 of 2 viewports."
# remove_view_from_sheet --sheet_id 382617 --view_ids 1093211 -> "Removed 1 views from
#   sheet A102. The views stay in the project.", results[0] {removed true, viewport_id 1093231}

# error paths worth one drive each:
# place an already-placed view (312) -> exit 4, "cannot be placed" message
# get_sheet_viewports --sheet_id 99999999 -> exit 4, "Sheet with ID 99999999 not found."
# check_viewport_overlaps without --sheet_id -> client exit 1 "--sheet_id is required"
# viewport_ids [1] on either check -> exit 4 "Viewport 1 is not on this sheet."
# placeholder sheet -> exit 4 "Sheet 'N' is a placeholder ..." — source-verified only: neither the samples
# nor create_sheet yield a sheet that reports is_placeholder:true on Revit 2019 (live 2026-12-10; see Sub-features)
```

Live 2026-12-13, disposable Revit 2019 on the rac sample:

- `get_sheet_viewports --sheet_id 959510` gives count 5 equal to
  total_count 5 with every label null and the message `Retrieved 5
  viewports from sheet A001.`; `--limit 2` gives count 2, has_more true
  and the client's `--offset 2` notice (before #202 that flag was a
  client exit 1).
- `check_sheet_bounds --sheet_id 959510` gives all_in_bounds true,
  count 5, unmeasured_label_count 0, and every row with label null,
  label_error null and label_in_bounds null.
- `check_sheet_bounds --sheet_id 382617 --include_label false` gives
  label null and label_in_bounds null on both rows.
- The typed `place_on_sheet --sheet_id 382617 --views
  '[{"view_id":8157,"x":100,"y":200}]'` works.
  `check_sheet_bounds --sheet_id 382617` then reports that viewport with
  box_in_bounds false, label_in_bounds false and overflow.left 162.522,
  and `check_viewport_overlaps` reports overlap_count 1 and
  viewport_count 3.
- The `moves` value is an ARRAY. The typed form
  `--moves '[{"viewport_id":N,"x":2000,"y":1200}]'` works for real and
  dry runs (live 2026-12-13: the dry run answers `Moved 1 viewports.`
  with `dry_run:true`, and a real run moved 382629 to (150, 250) and
  back). A single object without the brackets,
  `--moves '{"viewport_id":N,"x":2000,"y":1200}'`, used to exit 4 with
  the cryptic `Can not add Newtonsoft.Json.Linq.JProperty to
  Newtonsoft.Json.Linq.JArray.` — the units converter iterated the
  JObject's properties before the parser's own check could run (issue
  #272). PR #275 makes the converter cast the parsed string `as JArray`
  (`UnitsJson.cs:55`), so the token reaches the parser untouched: live
  2026-12-13, the single object answers the clean exit 4 `'moves' must
  be an array of objects.` and `place_on_sheet --views` answers
  `'views' must be an array of objects.` the same way.
- `place_on_sheet` with view 312 exits 4 `View 312 cannot be placed on
  sheet A102. A view can sit on one sheet only, and schedules are placed
  as ScheduleSheetInstance, not viewports.`

Aliases (handler-level, still routed after PR #143 removed the router
alias table): `viewport_move` → move_viewport, `viewport_offset` →
offset_viewport (PR #275), `delete_viewport` →
remove_view_from_sheet, `list_sheet_viewports` → get_sheet_viewports;
only the primary names appear in `revit-cli commands`.

## Gotchas

- Placement coordinates are sheet mm (request length unit); the center
  echo after place/move is the strongest round-trip oracle.
- An already-placed view (e.g. Level 1 on A102 in the rac sample) is the
  natural negative case; pick an unplaced elevation for the happy path.
  `get_views` also lists ProjectBrowser/SystemBrowser/DrawingSheet rows —
  they fail with the same "cannot be placed" message.
- `get_sheet_viewports` count and `get_sheets.viewport_count` for that
  sheet are equal in practice, not by construction (source-read):
  `GetSheetsHandler.cs:37` counts every id, while
  `SheetViewportHelpers.cs:32-38` skips an id that is not a
  `Viewport`. Use the equality as a sanity check, not as an oracle.
- A viewport with no label never makes `all_in_bounds` false, and
  since #221 (PR #259) it no longer reads as in bounds either.
  `SheetBoundsCalculator.cs:107-110` answers `label_in_bounds: null`
  when no outline was measured, so the three verdicts are `true`,
  `false` or `null`. Read `all_in_bounds`, not `label_in_bounds`, and
  treat a null as "not measured" (live 2026-12-13: five rows on 959510,
  and both rows of 382617 under `--include_label false`).
- `place_on_sheet` with x and y omitted puts the viewport on the sheet
  origin (`PlaceOnSheetHandler.cs:91-93`), while the command's `--help`
  text says "defaults to the sheet center"
  (`PlaceOnSheetHandler.cs:35-36`). Product gap, source-read: the help
  text does not match the code. Do not assert on the center of a
  default placement.
- `Run` helpers that `return ,@($out,$code)` wrap the output; read the
  transcript file back when extracting ids, or the regex sees an array.
- Dialogs opened by `doc_open` can stall the whole journey — sweep, then
  re-drive; do not weaken the coordinates to "approximately".
- `get_sheet_viewports` on the sample's Title Sheet A001 (959510, five
  viewports) exits 0 with `Retrieved 5 viewports from sheet A001.`
  and `"label": null` on every row. Since #221 nothing throws there:
  all five sit on viewport type 960008 "No Title", whose Show Title
  value is 0, so `SheetViewportHelpers.LabelRect` returns before it
  asks Revit for an outline (`SheetViewportHelpers.cs:80-81`; live
  2026-12-13 with an `execute_raw` probe of every viewport in the
  model). A102 sits on type 324 "Title w Line" and still returns label
  objects on both rows. The
  `Autodesk.Revit.Exceptions.ApplicationException` catch in
  `SheetViewportHelpers.LabelRect` (PR #217) stays for a type that
  shows a title and still fails; that state was not reached live.
