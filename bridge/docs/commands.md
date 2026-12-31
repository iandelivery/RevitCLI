# Commands

> Command catalog, naming conventions, parameter binding, and how to add a
> command. For HTTP shapes see [api-reference.md](api-reference.md); for routing
> internals see [components.md](components.md#commandrouter--commandnameresolver).

## Naming Convention

| Pattern | Prefix | Examples |
|------|------|------|
| Query | `get_` | `get_elements`, `get_levels`, `get_family_symbols` |
| Create | `create_` | `create_wall`, `create_grid`, `create_family_instance` |
| Set | `set_` | `set_parameter`, `set_wall_constraint`, `set_active_view` |
| Transform | `verb_element` | `move_element`, `copy_element`, `rotate_element` |
| Batch | `batch_` or plural | `batch_set_param`, `batch_export`, `create_walls` |
| Other | direct verb | `delete_element`, `select_elements`, `export_view`, `undo` |

## Unit Convention

Commands speak the **units contract**: a caller never receives a Revit
internal unit. Every dimensional parameter and response field carries the
request unit of its kind, and every response echoes the effective units in
its `units` envelope field.

- Canonical units: `length=mm`, `area=m2`, `volume=m3`, `angle=deg`.
  Allowed per kind: length `mm cm m ft in`, area `m2 mm2 ft2`,
  volume `m3 cm3 mm3 ft3 in3 l`, angle `deg rad`.
- A request chooses units with the top-level `units` field: a kind-to-unit
  map, or the string `project` to follow the active document's decimal
  display units (`get_units` reports them).
- Name resolution keeps the units. A domain path such as
  `elements.walls.create` and the underscore-reversed form such as
  `wall_create` convert and echo the same `units` as the registered name.
- Handlers declare `unit_kind` on schema parameters (converted inputs) and
  `ResponseFieldKinds` (rewritten outputs), or use `ParameterUnits` when the
  spec belongs to the element's parameter. Handlers stay unit-blind and emit
  internal-unit values; the middleware converts at the choke point.
- Outputs round to 3 decimals; inputs are never rounded. Specs the contract
  does not convert yet report `unit_kind: "raw"`.

## Pagination

The list queries page instead of returning every row. Each accepts two
optional parameters: `limit` (page size, default 500, at most 5000) and
`offset` (rows to skip, default 0). The description of `limit` in each
command's schema states its default and its maximum. Each answers with the
page's `count`, `total_count` (the number of rows the filter matches, across
all pages), the echoed `offset` and `limit`, and `has_more` (`true` when
another page follows). An `offset` past the end answers `count: 0` and
`has_more: false` with the full `total_count`. Rows are ordered by element
id, so paging with the same filter walks the list without repeats or gaps. A
page that returns fewer rows than `limit` with `has_more: false` is the last
page.

A `limit` outside 1 to 5000 or a negative `offset` fails the command. The error
names the parameter, the accepted range, and the value received, and the client
exits with code 4. A value that is not an integer, such as `5o0`, is stopped
before that check: the client prints `Error: --limit must be an integer` and
exits 1 without sending, and a raw request gets
`Parameter 'limit' must be an integer.` with exit 4. The declared type check
is described in [components.md](components.md).

A page is also cut when its rows weigh more than 4 MiB of JSON. A cut page
answers `has_more: true`, and the next page starts at `offset + count`. The
first row of a page always stays. The config key `max_page_size_bytes` sets
the budget. The Go client prints one stderr line on a cut page, on the SSE
path and on `task -ti <id>` alike: `has_more: true. Run again with --offset
<offset+count> for the next page.`

`get_elements`, `get_element_types`, `get_family_symbols`, `get_links`,
`search_elements`, `get_ducts`, `get_duct_types`, `get_duct_system_types`,
`get_pipes`, `get_pipe_types`, `get_pipe_system_types`, `get_cable_trays`,
`get_cable_tray_types`, `get_levels`, `get_sheets`, `get_views`, `get_rooms`,
`get_selected_elements`, `get_symbol_instances`, `get_sheet_viewports`,
`check_sheet_bounds`, `check_viewport_overlaps`, and `select_elements`
without `element_ids` page this way. `count` is the size of the page and
`total_count` is the size of the whole list. A caller that needs the whole
list pages until `has_more` is `false`.

On `check_sheet_bounds` and `check_viewport_overlaps` the page holds the
rows, and the counts describe the whole sheet. `out_of_bounds_count`,
`unmeasured_label_count`, and `all_in_bounds` cover every viewport that
`check_sheet_bounds` selects, and `viewport_count`, `overlap_count`, and
`has_overlaps` cover every viewport that `check_viewport_overlaps`
compares. The counts stay the same on every page. The rows of
`check_viewport_overlaps` are ordered by the ids of the two viewports. A page
of `check_sheet_bounds` that holds part of the rows says so in the message:
"Page shows 2 of 5 viewports."; `check_viewport_overlaps` says the same
of its rows as "pairs".

`select_elements` answers `data.mode`. With `element_ids` it is `"set"`, next
to `selected_count` and `element_ids`, and the response has no paging keys.
Without `element_ids` it is `"get"` on the read path, which duplicates
`get_selected_elements` and is deprecated. The schema Description of the
command and of `element_ids` names the replacement.

## Command Versioning

Handlers expose a `Version` property (default `"v1"` via `BridgeCommandBase`).
Overriding it lets you ship breaking changes under a new version tag without
disrupting existing callers:

```csharp
public class CreateWallHandlerV2 : DocumentCommandBase
{
    public override string CommandName => "create_wall";
    public override string Version => "v2";   // pin via create_wall@v2
    // ...
}
```

Clients pin a version by appending `@v2` to the command name:
`{"command": "create_wall@v2", ...}`. Requests without a suffix resolve to the
default version (`v1`). The router registers each handler under both
`{name}@{version}` and (for `v1`) the bare `{name}`. The same rules apply to
aliases and to the domain-path / underscore-reversal matching in
`CommandNameResolver` — e.g. `domain.create_wall@v2` and `wall_create@v2` both
resolve to `create_wall@v2`.

## Document Pin

`expected_document` (client `--expect-document`) must equal the active
document's **title** or its **full path**, the two values `document_info`
reports. The file name alone is neither: on a document titled `model` at
`D:\p\model.rvt`, `--expect-document model.rvt` is refused with exit 4;
pass `model` or the full path.

## Catalog (112 commands, 15 categories)

| Category | Command | Modifies Model |
|------|------|:------------:|
| **General** | `ping`, `undo` | undo: Yes |
| **Documents** | `document_info`, `doc_list`, `doc_open`, `doc_close`, `doc_save`, `doc_save_as`, `doc_sync` | save/save_as/sync: Yes |
| **Query** | `get_links`, `get_elements`, `get_element_by_id`, `get_element_locations`, `get_element_boxes`, `get_element_types`, `get_family_symbols`, `get_family_symbol`, `get_symbol_instances`, `get_levels`, `get_parameters`, `get_units`, `get_views`, `get_sheets`, `get_sheet_viewports`, `check_sheet_bounds`, `check_viewport_overlaps`, `get_rooms`, `get_selected_elements`, `search_elements` | No |
| **Creation** | `create_wall`, `create_walls`, `create_door`, `create_window`, `create_grid`, `create_family_instance`, `create_view`, `create_dimensions`, `create_sheet`, `create_room`, `create_text_note`, `create_spot_elevation`, `create_spot_coordinate`, `create_detail_lines`, `create_filled_region` | Yes |
| **Modification** | `move_element`, `copy_element`, `rotate_element`, `mirror_element`, `delete_element`, `hide_elements`, `unhide_elements`, `isolate_elements`, `clear_temporary_isolate`, `select_elements`, `set_offset` | most: Yes |
| **Parameters** | `set_parameter`, `set_parameter_by_id`, `batch_set_param` | Yes |
| **Architecture** | `set_wall_constraint`, `set_walls_constraint` | Yes |
| **Views** | `set_active_view`, `zoom_to_fit`, `export_view`, `export_element_snapshot`, `apply_view_template`, `place_on_sheet`, `move_viewport`, `offset_viewport`, `remove_view_from_sheet`, `tag_rooms`, `duplicate_view`, `set_section_box`, `toggle_section_box` | apply_view_template, place_on_sheet, move_viewport, offset_viewport, remove_view_from_sheet, tag_rooms, duplicate_view, set/toggle_section_box: Yes |
| **Electrical** | `get_cable_tray_types`, `get_cable_trays`, `create_cable_tray`, `modify_cable_tray`, `create_elbow_fitting`, `create_transition_fitting`, `create_union_fitting`, `create_tee_fitting`, `create_cross_fitting` | create/modify/fitting: Yes |
| **Mechanical** | `get_duct_types`, `get_duct_system_types`, `get_ducts`, `create_duct`, `modify_duct`, `create_duct_elbow_fitting`, `create_duct_transition_fitting`, `create_duct_union_fitting`, `create_duct_tee_fitting`, `create_duct_cross_fitting`, `create_duct_takeoff_fitting` | create/modify/fitting: Yes |
| **Piping** | `get_pipe_types`, `get_pipe_system_types`, `get_pipes`, `create_pipe`, `modify_pipe`, `create_pipe_elbow_fitting`, `create_pipe_transition_fitting`, `create_pipe_union_fitting`, `create_pipe_tee_fitting`, `create_pipe_cross_fitting`, `create_pipe_takeoff_fitting` | create/modify/fitting: Yes |
| **MEP** | `create_mep_fitting` | fitting: Yes |
| **Structural** | `create_structural_column`, `modify_structural_column`, `create_beam`, `modify_beam` | Yes |
| **Batch** | `batch`, `batch_export` | Yes |
| **Raw** | `execute_raw` (gated by `allow_raw_execution`) | Yes |

> Full per-command schemas (params, types, examples, aliases) are available at
> runtime via `GET /api/commands` or the lightweight `GET /api/catalog`.

## Linked-Document Queries

`get_links` lists every placed RVT link (id, load state, source path,
placement origin). Four query commands accept a `link` parameter —
`RevitLinkInstance` id or exact link name — and run against that linked
document instead of the host:

```bash
revit-cli.exe get_links
revit-cli.exe get_elements --category OST_Walls --link 184324
revit-cli.exe get_element_by_id --element-id 100123 --link "Structural Model.rvt"
revit-cli.exe get_parameters --element-id 100123 --link 184324
revit-cli.exe search_elements --category OST_Walls --param_name Comments --param_operator contains --param_value Review --link 184324
```

Element ids are per document: the same integer can name different elements
in the host and the link. Responses from a link carry `link_id` and
`link_name`; `link_id` plus the item `id` together identify the element the
way Revit's `LinkElementId` does. Linked documents are read-only, so modify
commands cannot target them, and a `link` value that names an unloaded link
returns an error naming that link.

## Synchronize with Central

`doc_sync` saves the active workshared document to central. Three of its
parameters say what that save writes:

- `compact` (default `false`) compacts the central model during the save to
  central. It reduces the size of the central model and may make the save
  take longer.
- `save_local_before` (default `true`) saves the local file before the first
  reload latest, when the local file has unsaved changes.
- `save_local_after` (default `true`) saves the local file after the save to
  central.

Revit ignores both save-local flags when the document open in the session is
the central model itself. `GET /api/commands` lists the other `doc_sync`
parameters, `comment`, `relinquish` and `wait_for_lock`.

The response reports the flags that were set on the sync request: `compacted`,
`saved_local_before`, `saved_local_after` and `relinquished`. `saved_local` is
the older name of `saved_local_after` and keeps its value. These fields echo
the request, so `saved_local_before` reads `true` even when the open document
is the central and Revit skipped the save.

## Parameter Binding

New handlers use a declarative POCO + `[Param]` attribute instead of manual
`GetXxxOrNull` calls. See [components.md](components.md#parameterbinder--typed-binding)
for the binder internals.

```csharp
public class CreateWallParams
{
    [Param("start_x", Required = true)] public double StartX { get; set; }
    [Param("start_y", Required = true)] public double StartY { get; set; }
    [Param("end_x",   Required = true)] public double EndX { get; set; }
    [Param("end_y",   Required = true)] public double EndY { get; set; }
    [Param("level_id",Required = true)] public int LevelId { get; set; }
    [Param("height")]                  public double? Height { get; set; }
}
```

Supported types: `int`, `int?`, `double`, `double?`, `string`, `int[]`, `bool`,
`bool?`. Nullable value types are optional. Missing required →
`MissingParameterException`; bad type → `ParameterTypeException`. Both map to
`CommandResponse.Error` via `BridgeCommandBase.TryBind<T>`.

## Array-of-Objects Parameters

`ParameterBinder` binds scalars and `int[]` only. A parameter that is an array
of objects (`views: [{view_id, x, y}]`, `walls: [{start_x, ...}]`) is parsed by
a pure static class under `CliBridge/HandlerSupport/`, never inline in the
handler. `SheetPlacementParser` is the template, and `PlaceOnSheetHandler`
shows the handler side:

```csharp
if (!SheetPlacementParser.TryParse(
        parameters.TryGetValue("views", out var rawViews) ? rawViews : null,
        "views", "view_id", false, out var items, out var parseError))
    return CommandResponse.Error(cmd.TaskId, parseError!).ToJson();
```

A parser in this shape:

- has no Revit API dependency, so `RevitCliBridge.Tests` links the file and
  covers every error path without Revit;
- accepts the raw value as `JArray`, `List<object>` or `object[]`;
- returns `false` with an error that names the array and the item index
  (`'views' item 2 needs numeric 'x' and 'y'.`) instead of throwing, so the
  handler maps it straight to `CommandResponse.Error`;
- returns immutable items with typed fields, nullable where the field is
  optional; resolving Revit elements and building the response stay in the
  handler;
- relies on the schema for units: declare `UnitKind` on the array and on its
  dimensional `Properties`, and `UnitsJson` converts the item fields before
  the parser runs.

Item types belong to the one handler that parses them as a private nested
class (`CreateWallsHandler.WallItem`), or to `HandlerSupport` next to a shared
parser (`PlacementItem`). Do not add them to `CliBridge/Models`: the
architecture tests require every type there to be referenced from outside the
handlers.

## Adding a New Command

1. Create a handler in `CliBridge/Handlers/{Category}/`, inheriting
   `BridgeCommandBase` (or `DocumentCommandBase` if you need an active doc):

```csharp
public class MyCommandHandler : DocumentCommandBase
{
    public override string CommandName => "my_command";
    public override string Description => "Does something useful";
    public override string Category => "Custom";
    public override bool SupportsDryRun => false;
    public override string[] Aliases => new[] { "my_cmd" };
    public override CommandParamSchema[] Parameters => new[]
    {
        new() { Name = "param", Type = "string", Required = true }
    };

    protected override string Execute(UIApplication app, Document doc,
        Dictionary<string, object> parameters, QueuedCommand cmd)
    {
        var p = TryBind<MyParams>(cmd, out var error);
        if (p is null) return error!;
        // ... Revit API operations ...
        return CommandResponse.Success(cmd.TaskId, new { result = "done" }).ToJson();
    }
}
```

2. No manual registration — `CommandRouter` auto-discovers via reflection.

3. To support `--dry-run`, set `SupportsDryRun => true`, wrap the writes in a
   `DryRunTransaction`, and build the result **before** the commit:

```csharp
protected override string Execute(UIApplication app, Document doc,
    Dictionary<string, object> parameters, QueuedCommand cmd)
{
    var p = TryBind<MyParams>(cmd, out var error);
    if (p is null) return error!;

    using var tx = new DryRunTransaction(doc, "CLI My Command", cmd.DryRun);
    tx.ConfigureFailureHandling();

    var element = CreateOrModify(doc, p);

    var result = tx.Commit(() => new
    {
        element_id = ElementIdCompat.ValueOf(element.Id),
        dry_run = tx.IsDryRun
    });

    return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
        tx.Describe("[DRY-RUN] My command validated and rolled back.",
                    "My command completed."), tx.ResolvedFailures).ToJson();
}
```

`Commit(snapshot)` evaluates the snapshot while the element is still valid. A
plain `tx.Commit()` rolls the element back first. Any later read of the element
throws `InvalidObjectException`. For more, see
[components.md](components.md#dryruntransaction--auto-rollback).

The bridge adds `data.dry_run: true` to every successful `--dry-run` response,
whatever the handler returns. A caller can therefore tell a dry run from a real
one by that key alone. The key is also added to the error of a dry run rolled
back by `warning_policy=rollback`, whose `data` is kept, and a response whose
`data` is null or absent gains `data: {"dry_run": true}`; a response whose
`data` is not an object (an array, a string) is left as it is.

4. For third-party plugins: compile a DLL implementing `IBridgeCommand` and place
   it in `CliBridgePlugins/` next to `RevitCliBridge.dll`. No recompilation of
   the bridge needed. By default the DLL must carry a valid Authenticode
   signature (publisher checked against `trusted_publishers` when configured);
   set `allow_unsigned_plugins: true` for local dev builds. See
   [components.md](components.md#bridgepluginloader--signature-gating) for
   details.

## Cable Tray & Fittings

The Electrical category provides 9 commands for cable tray management. All
coordinates and sizes use the request length unit (default millimeters).
Fitting handlers auto-select the closest
connector pair when explicit indices are not provided.

### Query

```bash
# List available cable tray types
revit-cli.exe get_cable_tray_types

# List cable tray instances (optionally filtered by level or type)
revit-cli.exe get_cable_trays
revit-cli.exe get_cable_trays --level-id 3001
revit-cli.exe get_cable_trays --type-id 12345 --limit 100
```

### Create & Modify

```bash
# Create a straight segment
revit-cli.exe create_cable_tray \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 5000 --end-y 0 --end-z 3000 \
  --level-id 3001

# Create with explicit type and dimensions
revit-cli.exe create_cable_tray \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 5000 --end-y 0 --end-z 3000 \
  --level-id 3001 --type-id 12345 --width 200 --height 100

# Modify endpoints (partial update — only provided fields change)
revit-cli.exe modify_cable_tray --element-id 12345 --end-x 6000

# Change type and dimensions
revit-cli.exe modify_cable_tray --element-id 12345 --width 300 --height 150
```

### Fittings

All fitting commands accept `--dry-run` to validate without committing.

```bash
# Elbow: 2 trays meeting at an angle (2°–95°)
revit-cli.exe create_elbow_fitting --element-id-1 12345 --element-id-2 12346

# Transition: 2 collinear trays of differing cross-section
revit-cli.exe create_transition_fitting --element-id-1 12345 --element-id-2 12346

# Union: 2 collinear trays of identical cross-section
revit-cli.exe create_union_fitting --element-id-1 12345 --element-id-2 12346

# Tee: branch meets main (main is auto-split at the intersection)
revit-cli.exe create_tee_fitting --main-element-id 12345 --branch-element-id 12346

# Cross: 2 branches meet a pre-split main (caller splits main first)
revit-cli.exe create_cross_fitting \
  --main-element-id-1 12345 --main-element-id-2 12346 \
  --branch-element-id-1 12347 --branch-element-id-2 12348
```

| Fitting | Connectors | Constraint |
|------|:---:|------|
| Elbow | 2 | Angle 2°–95° |
| Transition | 2 | Collinear, different width/height |
| Union | 2 | Collinear, same width/height |
| Tee | 3 | Branch ⊥ main within 1°; main auto-split |
| Cross | 4 | Main pre-split; both branches ⊥ main within 1° |

> **Note**: `create_takeoff_fitting` is a registered alias of
> `create_duct_takeoff_fitting`, so the name resolves and runs the duct takeoff
> under [Ducts & Fittings](#ducts--fittings). It is not a cable tray command:
> the Revit API's `NewTakeoffFitting` is documented as duct/pipe-only and
> throws `ArgumentException` for cable trays.

## Ducts & Fittings

The Mechanical category provides 11 commands for HVAC duct management. All
coordinates and sizes use the request length unit (default millimeters). Like
cable trays, fitting handlers auto-select
the closest connector pair when explicit indices are not provided. Duct
commands are prefixed with `duct_` to avoid clashing with the cable tray
fitting handlers (the command registry keys by `CommandName`).

### Query

```bash
# List available duct types (round / rectangular / oval)
revit-cli.exe get_duct_types

# List HVAC mechanical system types (SupplyAir, ReturnAir, ExhaustAir, ...)
revit-cli.exe get_duct_system_types

# List duct instances (optionally filtered by level, system type, or shape)
revit-cli.exe get_ducts
revit-cli.exe get_ducts --level-id 3001
revit-cli.exe get_ducts --system-type-id 4 --shape round
```

### Create & Modify

`create_duct` requires a `system_type_id` (resolve it via
`get_duct_system_types`). Shape-specific size params are applied only when
they match the duct type's shape — `diameter` for round, `width` /
`height` for rectangular or oval. Mismatched params are silently ignored
at create time but rejected at modify time.

```bash
# Round duct: diameter applies
revit-cli.exe create_duct \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 5000 --end-y 0 --end-z 3000 \
  --level-id 3001 --system-type-id 4 --diameter 200

# Rectangular duct: width / height apply
revit-cli.exe create_duct \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 5000 --end-y 0 --end-z 3000 \
  --level-id 3001 --system-type-id 4 --duct-type-id 12345 \
  --width 400 --height 200

# Partial update — only provided fields change
revit-cli.exe modify_duct --element-id 12345 --end-x 6000

# Change size (shape-aware: rejects diameter on a rectangular duct)
revit-cli.exe modify_duct --element-id 12345 --width 500 --height 250
```

### Fittings

All fitting commands accept `--dry-run` to validate without committing.

```bash
# Elbow: 2 ducts meeting at an angle (2°–95°)
revit-cli.exe create_duct_elbow_fitting --element-id-1 12345 --element-id-2 12346

# Transition: 2 collinear ducts of differing size
revit-cli.exe create_duct_transition_fitting --element-id-1 12345 --element-id-2 12346

# Union: 2 collinear ducts of identical size
revit-cli.exe create_duct_union_fitting --element-id-1 12345 --element-id-2 12346

# Tee: branch meets main (main is auto-split at the intersection)
revit-cli.exe create_duct_tee_fitting --main-element-id 12345 --branch-element-id 12346

# Cross: 2 branches meet a pre-split main (caller splits main first)
revit-cli.exe create_duct_cross_fitting \
  --main-element-id-1 12345 --main-element-id-2 12346 \
  --branch-element-id-1 12347 --branch-element-id-2 12348

# Takeoff: branch taps the main body (duct-specific, no pre-split needed)
revit-cli.exe create_duct_takeoff_fitting --branch-element-id 12346 --main-element-id 12345
```

| Fitting | Connectors | Constraint |
|------|:---:|------|
| Elbow | 2 | Angle 2°–95° |
| Transition | 2 | Collinear, different diameter/width/height |
| Union | 2 | Collinear, same diameter/width/height |
| Tee | 3 | Branch ⊥ main within 1°; main auto-split |
| Cross | 4 | Main pre-split; both branches ⊥ main within 1° |
| Takeoff | 2 | Branch connector taps main body; duct-specific |

> **Note**: Unlike cable trays, ducts support `create_duct_takeoff_fitting`
> because the Revit API's `NewTakeoffFitting` accepts duct (and pipe) curves.
> The branch connector is passed first, then the main duct; Revit places the
> tap on the main body automatically — no manual splitting required.

## Pipes & Fittings

The Piping category provides 11 commands for water (pipe) management, plus the
cross-discipline `create_mep_fitting` broker. All coordinates and sizes use
the request length unit (default millimeters). Pipes are round, so only
`diameter` applies (there is no
width/height). A **piping system type** is required at creation time — resolve
it via `get_pipe_system_types`. Fitting handlers auto-select the closest
connector pair when explicit indices are not provided; all fitting commands
accept `--dry-run`.

### Query

```bash
# List available pipe types
revit-cli.exe get_pipe_types

# List piping system types (Supply/Drain/Fire), optionally by classification
revit-cli.exe get_pipe_system_types
revit-cli.exe get_pipe_system_types --system-class Sanitary

# List pipe instances (optionally filtered by level, system type, or diameter)
revit-cli.exe get_pipes
revit-cli.exe get_pipes --level-id 3001
revit-cli.exe get_pipes --diameter 100 --limit 100
```

### Create & Modify

`create_pipe` requires a `system_type_id` (resolve it via
`get_pipe_system_types`) and uses the optional `diameter` to override the
nominal size.

```bash
# Create a straight segment on a piping system type
revit-cli.exe create_pipe \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 5000 --end-y 0 --end-z 3000 \
  --level-id 3001 --system-type-id 12345

# Create with explicit type and diameter
revit-cli.exe create_pipe \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 5000 --end-y 0 --end-z 3000 \
  --level-id 3001 --system-type-id 12345 --pipe-type-id 6789 --diameter 100

# Partial update — only provided fields change
revit-cli.exe modify_pipe --element-id 12345 --end-x 6000

# Change pipe type and diameter
revit-cli.exe modify_pipe --element-id 12345 --pipe-type-id 6789 --diameter 150
```

### Fittings

```bash
# Elbow: 2 pipes meeting at an angle (2°–95°)
revit-cli.exe create_pipe_elbow_fitting --element-id-1 12345 --element-id-2 12346

# Transition: 2 collinear pipes of differing diameter
revit-cli.exe create_pipe_transition_fitting --element-id-1 12345 --element-id-2 12346

# Union: 2 collinear pipes of identical diameter
revit-cli.exe create_pipe_union_fitting --element-id-1 12345 --element-id-2 12346

# Tee: branch meets main (main is auto-split at the intersection)
revit-cli.exe create_pipe_tee_fitting --main-element-id 12345 --branch-element-id 12346

# Cross: 2 branches meet a pre-split main (caller splits main first)
revit-cli.exe create_pipe_cross_fitting \
  --main-element-id-1 12345 --main-element-id-2 12346 \
  --branch-element-id-1 12347 --branch-element-id-2 12348

# Takeoff: branch taps the main body (no pre-split needed)
revit-cli.exe create_pipe_takeoff_fitting --branch-element-id 12346 --main-element-id 12345
```

| Fitting | Connectors | Constraint |
|------|:---:|------|
| Elbow | 2 | Angle 2°–95° |
| Transition | 2 | Collinear, different diameter |
| Union | 2 | Collinear, same diameter |
| Tee | 3 | Branch ⊥ main within 1°; main auto-split |
| Cross | 4 | Main pre-split; both branches ⊥ main within 1° |
| Takeoff | 2 | Branch connector taps main body; pipe-specific |

### Unified MEP Fitting

`create_mep_fitting` is a discipline-agnostic broker for Agent discoverability.
It dispatches to the same Revit calls behind the per-discipline fitting
commands above, for any of `duct` / `pipe` / `cable_tray`. Cross requires four
elements (two main halves + two branches) that the compact two-id interface
cannot carry, so the broker rejects it and points the caller at
`create_<class>_cross_fitting`.

```bash
# Elbow between two pipes
revit-cli.exe create_mep_fitting --type elbow --class pipe \
  --element-id-1 12345 --element-id-2 12346

# Transition between two ducts
revit-cli.exe create_mep_fitting --type transition --class duct \
  --element-id-1 12345 --element-id-2 12346

# Tee: element-id-1 = main, element-id-2 = branch
revit-cli.exe create_mep_fitting --type tee --class pipe \
  --element-id-1 12345 --element-id-2 12346
```

## Structural Columns & Beams

The Structural category provides 4 commands for structural framing. All
coordinates are in millimeters; all four commands accept `--dry-run`. Reading
and deleting go through the existing generic commands — no domain-specific
get/delete handlers (see below).

### Create & Modify

```bash
# Create a structural column on a level (type falls back to the first
# loaded structural column type when --symbol-id is omitted)
revit-cli.exe create_structural_column --level-id 3001 --x 1000 --y 2000

# Create with an explicit column type
revit-cli.exe create_structural_column --level-id 3001 --x 1000 --y 2000 --symbol-id 3413

# Create a beam between two points (type falls back to the first
# loaded structural framing type when --symbol-id is omitted)
revit-cli.exe create_beam \
  --level-id 3001 \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 6000 --end-y 0 --end-z 3000

# Partial updates — omitted fields keep their current value
revit-cli.exe modify_structural_column --element-id 12345 --x 6000
revit-cli.exe modify_beam --element-id 12345 --end-x 6000

# Change family types
revit-cli.exe modify_structural_column --element-id 12345 --symbol-id 3413
revit-cli.exe modify_beam --element-id 12345 --symbol-id 3417

# Column constraints — top level, base/top offsets
revit-cli.exe create_structural_column --level-id 3001 --x 1000 --y 2000 \
  --top-level-id 3002 --base-offset 0 --top-offset -100
revit-cli.exe modify_structural_column --element-id 12345 \
  --base-level-id 3001 --top-level-id 3002 --base-offset 0 --top-offset -100

# Beam constraints — reference level, per-end level offsets
revit-cli.exe create_beam \
  --level-id 3001 \
  --start-x 0 --start-y 0 --start-z 3000 \
  --end-x 6000 --end-y 0 --end-z 3000 \
  --start-level-offset 50 --end-level-offset -100
revit-cli.exe modify_beam --element-id 12345 \
  --reference-level-id 3002 --start-level-offset 50 --end-level-offset -100
```

For columns, `--level-id` is the **base level**; the top constraint and both
offsets are optional. For beams, `--level-id` is the **reference level** and
both per-end offsets are optional. All offsets are lengths in the request
unit (default mm) and map to the
Revit parameters `FAMILY_BASE_LEVEL_PARAM` / `FAMILY_BASE_LEVEL_OFFSET_PARAM` /
`FAMILY_TOP_LEVEL_PARAM` / `FAMILY_TOP_LEVEL_OFFSET_PARAM` (columns) and
`INSTANCE_REFERENCE_LEVEL_PARAM` / `START_Z_OFFSET_VALUE` / `END_Z_OFFSET_VALUE`
(beams). The create/modify responses echo these back as `base_level_id`,
`top_level_id`, `base_offset`, `top_offset` (columns) and
`start_level_offset`, `end_level_offset` (beams).

`modify_beam` only accepts elements with `StructuralType.Beam` — braces are
rejected with a typed error.

### Read & Delete via Generic Commands

There are no `get_structural_columns` / `get_beams` handlers; use the generic
query commands instead:

```bash
# List column/beam family types (resolve symbol_id for create/modify)
revit-cli.exe get_family_symbols --category OST_StructuralColumns
revit-cli.exe get_family_symbols --category OST_StructuralFraming

# List instances (thin projection: id, name, category, class_type)
revit-cli.exe get_elements --category OST_StructuralColumns
revit-cli.exe get_elements --category OST_StructuralFraming

# Delete (any element kind)
revit-cli.exe delete_element --element-id 12345
```

Note: `OST_StructuralFraming` also contains braces; `get_elements` cannot
separate them. The create/modify responses include a rich snapshot (location
or endpoints, type, level, length), which is the reliable way to read back
full column/beam geometry.

→ Next: [threading.md](threading.md) for concurrency & safety.
