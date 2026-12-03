# View commands (create, duplicate, activate, zoom, template, section box, exports, visibility)

## Sub-features

Shared guard — the temporary-visibility quartet (`hide_elements`,
`unhide_elements`, `isolate_elements`, `clear_temporary_isolate`)
resolves its view through `HandlerUtilities.TryResolveView` +
`ViewEligibility` (see annotation-commands.md for the policy matrix and
the PR #158 `eligible_view_types` schema field; the quartet advertises
it, the bespoke resolvers below do not). Two extra up-front rules
landed in PR #143: a non-printable target (`CanBePrinted == false`:
schedules, Project Browser, placeholder sheets) is refused before the
Revit API is touched, and the target view itself cannot be in
`element_ids`. Sheets ARE printable, so plan/sheet/3D pass and only
schedules and browser rows fall to the generic refusal.

- `create_view --type plan|ceiling_plan|structural_plan|area_plan|section|3d
  [--level_id --name --template_id]` (level_id required for the four plan
  types and section; PR #142 fixed `ViewPlan.Create(doc, viewFamilyTypeId,
  levelId)` — all four plan types used to fail) → `{element_id,name,
  view_type,dry_run}` (FloorPlan / CeilingPlan / EngineeringPlan / AreaPlan
  / Section / ThreeD). Missing type → `Missing 'type' parameter. Supported:
  ...`; bad type → `Unsupported view type: 'nope'. Supported: plan,
  ceiling_plan, structural_plan, area_plan, section, 3d.`; missing/bad
  level → `Failed to create view. Check level_id and view type.`. A taken
  `name` is swallowed by Revit (`Level 1(1)`), unlike `duplicate_view`.
  Dry-run: `dry_run:true`, `[DRY-RUN] View validated and rolled back.`,
  id gone.
- `duplicate_view --view_id [--mode duplicate|with_detailing|as_dependent
  --name --template_id --activate]` → `{new_view_id,name,mode,activated}`.
  Not a view → `Element with ID N is not a view.`; template source → `View
  'X' cannot be duplicated with option 'duplicate'.`; taken name → exit 4
  `Failed to duplicate view: Name must be unique.` (rolled back, no
  duplicate left); activation failure → `View duplicated as 'X' (id N) but
  could not be activated: ...` (not reachable in the rac sample; a
  duplicated schedule activates fine). Dependent duplicates get Revit's
  own `Level 1 - Dependent 1` name.
- `set_active_view --view_id` → `{view_id,view_name,view_type}`; sets
  `UIDocument.ActiveView` immediately (no `RequestViewChange`), so the
  next queued command sees the new view. Template → `View with ID N is a
  view template and cannot be activated.`; not a view → `Element with ID
  N is not a view.`; schedules, sheets and 3D all activate.
- `zoom_to_fit [--element_id | --element_ids]` → `{zoom_type:"all"}` or
  `{zoom_type:"elements",element_count,element_ids}`; acts on the ACTIVE
  view only. Non-graphical active view → `View 'Planting Schedule'
  (Schedule) is not a graphical view; there is nothing to zoom.`; a null
  active view → `No active view.`; a printable view not open in the UI →
  `Active view is not open in the UI.`
- `apply_view_template --template_id [--view_ids]` → `{total,
  success_count,fail_count,results[{view_id,view_name,success,error}]}`;
  per-view failures are rows, the command stays exit 0. `Element with ID
  N is not a view template.` / `No target views found. Use view_id,
  view_ids, view_type, or all_views.`
- `set_section_box --view_id <3D> --element_ids` (or all six bounds) →
  `{view_id,active:true,source:"elements"|"explicit",min_x..max_z}` in the
  request length unit; `toggle_section_box --view_id [--enable]` →
  `{view_id,view_name,active}` ("Section box enabled./disabled.").
  Non-3D id → `Element with ID N is not a 3D view.`; non-3D active view →
  `Active view is not a 3D view. Provide view_id of a 3D view instead.`;
  `min >= max` → `Invalid bounds: each min coordinate must be less than
  the corresponding max coordinate.` Both support `--dry-run` with no
  marker in the message. `-ids` (the schema's short flag) IS bound by
  the Go client as `element_ids` (live 2026-12-03: `set_section_box
  --view_id 960621 -ids 176804` exited 0 with real bounds); the old
  "not bound" gotcha is stale.
- `export_view --view_name [--output_path --file_type --dpi --fit_direction
  --zoom_type --resolution --zoom_value]` → `{view_id,view_name,
  output_path,file_size,file_type,dpi,fit_direction,zoom_type,resolution,
  export_range,shadow_file_type}`; name miss or template → `View 'X' not
  found in the document.` No `CanBePrinted` guard: a schedule answer is
  Revit's deep ExportImage failure (product nit).
- `export_element_snapshot --element_ids --view_id --output_path [--dpi
  --resolution --with_section_box]` → `{view_id,view_name,output_path,
  file_size,isolated_count,section_box{min_x..max_z}|null}` (section_box
  non-null only on a non-perspective 3D target). Template → `The
  specified view is a view template.`; schedule/browser → `View
  'Planting Schedule' (Schedule) cannot be exported as an image.`; sheet →
  `Snapshot export is not supported on sheet views.`; no valid element →
  `No valid elements found for the given element_ids.`
- `hide_elements` / `unhide_elements --element_ids [--view_id]` (two
  commands since PR #143; the old router alias made `unhide_elements`
  hide) → `{view_id,view_name,action,count,element_ids}`, "Hidden N
  element(s) in view 'X'." / "Unhidden N element(s) ...". Both are
  idempotent in Revit 2019 (hiding a hidden element, unhiding a visible
  one: exit 0). Self → `View 'X' (N) cannot hide itself; remove it from
  element_ids.`; non-printable → `View 'X' cannot carry this operation.`
- `isolate_elements --element_ids [--view_id]` → "Isolated N element(s)
  in view 'X'." — sheets support temporary hide/isolate in 2019, so
  `--view_id 382617` succeeds; `clear_temporary_isolate --view_id` →
  `{view_id,view_name,cleared:true}` ("Temporary hide/isolate cleared in
  view 'X'."), no dry-run support (client exit 1).

## How to get to it (user POV)

"Make a view, switch to it, frame it, export it, or change what it shows"
— the view half of a drawing workflow; everything here is per-view and
refuses early when the target cannot carry the operation.

## Driving it with the revit-cli client

rac_basic ids: plan Level 1 = 312, level element = 311, sheet A102 =
382617 ("Plans"), 3D {3D} = 960621, schedule Planting Schedule = 959491,
Project Browser = 230, view template 9599, floor 176804, grids
195169/195239. Nested params (`view_ids`) via `raw -j`.

```powershell
foreach ($t in 'plan','ceiling_plan','structural_plan','area_plan','section','3d') {
  Run "cv-$t" ($U + @("create_view","--type",$t,"--level_id","311"))   # 3d needs no level; exit 0, view_type per type, dry_run false
}
Run "cv-dry"   ($U + @("create_view","--type","plan","--level_id","311","--dry-run"))   # dry_run true, "[DRY-RUN] View validated and rolled back."
Run "cv-bad"   ($U + @("create_view","--type","plan"))                                  # "Failed to create view. Check level_id and view type."
Run "avt"      ($U + @("raw","-j",'{"command":"apply_view_template","parameters":{"template_id":9599,"view_ids":[<NEW_CEILING_PLAN_ID>]}}'))   # success_count 1
Run "dup"      ($U + @("duplicate_view","--view_id","312","--name","ZT dup","--activate","true"))   # activated true
Run "dup-taken" ($U + @("duplicate_view","--view_id","312","--name","ZT dup"))                     # exit 4 "Name must be unique."
Run "sav-3d"   ($U + @("set_active_view","--view_id","960621"))       # ThreeD
Run "sav-tpl"  ($U + @("set_active_view","--view_id","9599"))         # exit 4 "... is a view template and cannot be activated."
Run "sav-sched" ($U + @("set_active_view","--view_id","959491")); Run "zoom-sched" ($U + @("zoom_to_fit"))   # exit 4 "not a graphical view"
Run "sav-plan" ($U + @("set_active_view","--view_id","312")); Run "zoom-plan" ($U + @("zoom_to_fit"))           # zoom_type all
Run "sb-set"   ($U + @("set_section_box","--view_id","960621","--element_ids","176804"))   # source elements, active true
Run "sb-plan"  ($U + @("set_section_box","--view_id","312"))                              # "Element with ID 312 is not a 3D view."
Run "sb-off"   ($U + @("toggle_section_box","--view_id","960621","--enable","false"))    # "Section box disabled."
Run "snap-3d"  ($U + @("raw","-j",'{"command":"export_element_snapshot","parameters":{"element_ids":[176804],"view_id":960621,"output_path":"<SCRATCH>\\s.png","dpi":"72"}}'))   # section_box non-null, file written
Run "snap-sched" ($U + @("raw","-j",'{"command":"export_element_snapshot","parameters":{"element_ids":[176804],"view_id":959491}}'))  # "cannot be exported as an image."
Run "ev"       ($U + @("export_view","--view_name","Level 1","--output_path","<SCRATCH>\\l1.png","--dpi","72"))   # file_size > 0
Run "hide"     ($U + @("hide_elements","--view_id","312","--element_ids","195169,195239"))    # "Hidden 2 element(s)"
Run "hide-self" ($U + @("hide_elements","--view_id","312","--element_ids","312"))              # "... cannot hide itself ..."
Run "unhide"   ($U + @("unhide_elements","--view_id","312","--element_ids","195169,195239"))  # action "unhide", "Unhidden 2 element(s)"
Run "iso"      ($U + @("isolate_elements","--view_id","382617","--element_ids","176804"))     # exit 0 on a sheet too
Run "clear"    ($U + @("clear_temporary_isolate","--view_id","382617"))                      # cleared true
# cleanup: delete_element on every id created above (create_view x6, duplicate_view)
```

## Gotchas

- Template ids never reach a policy; each handler words it its own way
  (`View with ID 9599 not found.` in hide/isolate, `... cannot be
  activated.` in set_active_view, `The specified view is a view template.`
  in export_element_snapshot). Expect the wording per command.
- Non-printable refusals name the `ViewType` only in zoom_to_fit and
  export_element_snapshot; hide/isolate/clear say `cannot carry this
  operation` and export_view has no guard at all.
- `dry_run` appears in the result only for create_view; the other
  dry-run commands (duplicate_view, hide/unhide, isolate, section box)
  commit-or-rollback silently with no field and no `[DRY-RUN]` text.
- `set_active_view` declares `view_id` required although a `view_name`
  path exists; the Go client therefore rejects `--view_name` client-side.
- `export_element_snapshot` restores the previous section box only when
  the 3D view had one before the snapshot (`if (useSectionBox && oldBox
  is not null)`, ExportElementSnapshotHandler.cs); a 3D view that started
  without a box may keep the snapshot box. Check with `execute_raw`:
  `return (doc.GetElement(new ElementId(960621)) as View3D).IsSectionBoxActive;`.
