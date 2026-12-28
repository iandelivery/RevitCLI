# The units contract

## Sub-features

- Vocabulary — kinds `length/area/volume/angle`; canonical `mm/m2/m3/deg`;
  allowed: length `mm cm m ft in`, area `m2 mm2 ft2`, volume `m3 cm3 mm3
  ft3 in3 l`, angle `deg rad`. (`raw` is a `unit_kind` label on unconverted
  parameter specs, NOT a valid `units`-map kind — `{"raw": "x"}` is rejected.)
- Request side — top-level `units` = map (per-kind overrides) or the
  string `"project"` (needs an active document; the echo then carries
  the RESOLVED project kinds, which on the mm-based sample models equal
  the canonical mm/m2/m3/deg — a dropped `project` resolution is
  invisible there; a project display unit outside the sixteen mapped
  ones echoes the canonical unit — `UnitsContext.cs:135-157` on the
  R19/R20 branch, the identical `Map` at `:171-190` for Revit 2021+
  builds, source-read 2026-12-22). Declared `unit_kind` inputs (schema-level, incl.
  defaults and nested object items) convert request-unit → internal
  units (feet, ft2, ft3, radians; factor table `UnitContracts.cs:50-90`,
  the unrounded multiply at `:120-126` applied by
  `UnitsJson.ApplyToParameters`), never
  rounded. `create_text_note --width` joined them in PR #172
  (annotation-commands.md).
- Response side — fields named in the handler's `ResponseFieldKinds`
  convert internal → request unit, rounded to 3 decimals; every response
  the handler RETURNS carries a top-level `units` echo with ALL FOUR
  kinds — `{"length":"ft","area":"m2","volume":"m3","angle":"deg"}` for
  `--units length=ft` — on success AND on error, and it survives a
  paging range error (live 2026-12-13: `get_rooms --limit 0 --units
  area=ft2` exits 4 with the echo). Since PRs #377/#378 the echo is
  stamped by `ResponseFinalizer.Run` — the ONE exit of
  `CommandRouter.Execute` (`UnitsContext.Finish` is deleted) — on EVERY
  /api/execute answer: success, handler error, `warning_policy=rollback`
  rewrite (PR #299's fresh error body is rebuilt IN PLACE now, keeping
  `data` and the echo), an exception escaping a handler, and every
  router-level refusal (unknown command, invalid parameter,
  unsupported dry-run, units parse failure, `"project"` without a
  document, document mismatch `--expect-document`
  (`CommandRouter.cs:267-273`), the `require_expected_document` refusal
  (`:275-286`), the read-only block (`:288-290`), the destructive-gate
  fingerprint mismatch (`:340-343`) and the decision-gate decline/expiry
  (`:327-367`)). The echo VALUE is `cmd.ResolvedUnits ??
  UnitContracts.CanonicalUnits`: refusals that fire before units
  prepare echo the canonical mm/m2/m3/deg — live 2026-12-22: raw
  `get_units` with `units length=yard` answers `Unit 'yard' is not
  allowed for kind 'length'. Allowed units: mm, cm, m, ft, in.` WITH
  `{"angle":"deg","area":"m2","length":"mm","volume":"m3"}` (exit 4,
  `outcome:"not_started"`), and raw `get_views` with `limit "abc"` and
  `units {"area":"ft2"}` answers `Parameter 'limit' must be an
  integer.` WITH the canonical m2 echo — the ParamValidator pre-flight
  runs BEFORE `UnitsContext.Prepare` (`CommandRouter.cs:244-252` before
  `:258-261`), closing issue #362. Errors that fire AFTER prepare keep the
  requested units — the control still holds: `--units area=ft2
  get_views --limit 0` answers `Parameter 'limit' must be an integer
  from 1 to 5000. Got '0'.` WITH
  `"units":{"angle":"deg","area":"ft2","length":"mm","volume":"m3"}`
  (re-proven live 2026-12-22). Typed, the client still exits 1 before
  any request (`Error: --limit must be an integer`), so the type
  refusal is reachable only through `raw -j`. The only echo-less
  answers left are the HTTP pre-queue refusals: the dialog-answers 400
  (`CliHttpServer.cs:393-399` / `SseExecuteHandler.cs:81-87`), the
  fingerprint 400 (`CliHttpServer.cs:401-407` /
  `SseExecuteHandler.cs:89-95`), the `RefusedWhileWaiting` 409
  (`CliHttpServer.cs:409-414`, built by `WaitingRefusal`), and
  non-object JSON bodies. The three pre-queue refusals still run
  strictly before units parsing. Live 2026-12-19 (re-stamped shape):
  a raw `get_units` with `units length=yard` AND `dialog_answers
  {"dlg":"nope"}` still answers the dialog-answers 400, not the yard
  error. A bad parameter on a DESTRUCTIVE command now refuses BEFORE
  any decision is raised (PR #378 closed issue #363): the refusal is
  `invalid_parameter` / `not_started`, the journal gains a `refused`
  record, and `/api/decisions` stays empty — live 2026-12-22: raw
  `delete_element` with `element_id "abc"` answered the type refusal
  with zero pending decisions. The
  rewrite recurses into paged item arrays:
  `get_pipes` (x/y/z/diameter/length), `get_ducts`, `get_cable_trays`
  and `get_cable_tray_types` (source-read), and — since PR #231 —
  `get_rooms` (`area` declared as `UnitKinds.Area`,
  `GetRoomsHandler.cs:13-22`; the
  row emits raw internal ft² and the middleware converts, replacing the
  old `UnitContracts.FromInternal(cmd.ResolvedUnits, …)` call — same
  output, e.g. `--units area=ft2` echoes ft2 values). Since #202
  (PR #260) the three paged sheet reads rewrite their rows by kind as
  well: `get_sheet_viewports` declares x, y, min_x, min_y, max_x and
  max_y as length, so `center`, `box`, `label` and `allowed_region`
  follow `--units`; `check_sheet_bounds` declares those six plus
  `left`, `right`, `top` and `bottom` as length, so the per-row
  `overflow` follows `--units` too; `check_viewport_overlaps` declares
  min_x, min_y, max_x and max_y as length plus `overlap_area` as area,
  with no `x` or `y` (source-read).
  Outside the paged family, the response-rewrite inventory also covers
  `export_element_snapshot` (`ExportElementSnapshotHandler.cs:17-26`,
  source-read 2026-12-17).
  Live 2026-12-13: the first A001 viewport reads box max_x 488.184 in mm
  and 1.602 under `--units length=ft`. `select_elements` rows carry no
  numbers.
- Name resolution keeps units — `wall_create` (underscore reversal),
  `elements.create_wall` (domain-path suffix) and `wall_create@v1`
  convert and echo like `create_wall`. `elements.walls.create` does NOT
  resolve (the suffix rules try `walls.create`, then `create`) →
  `Unknown command: elements.walls.create`, exit 4, no echo, and NO
  suggestion for that name — the `Did you mean: ...?` suffix appears only
  when a close name exists (`create_wal` → "Did you mean: create_wall,
  create_walls, create_beam?").
- Rejections name the vocabulary — `Unknown unit kind 'mass' in 'units'.
  Allowed kinds: length, area, volume, angle.` and `Unit 'yard' is not
  allowed for kind 'length'. Allowed units: mm, cm, m, ft, in.`
- `get_units` — `{project, canonical, allowed}`; `project` reflects the
  document's decimal display units, **null without a document**. Live
  2026-12-19: a raw `POST /api/execute {"command":"get_units"}` right
  after a fresh launch, before any `doc_open`, answered
  `data.project: null` with the canonical and allowed tables; with a
  document `get_units` answered `project` {length mm, area m2, volume
  m3, angle deg}. `doc_close` cannot reach the document-less state from
  the client, because the active document is never closable
  (document-commands.md covers the two refusals).
- `get_parameters` reports each parameter's `unit_kind` and converts its
  `value` to the request unit (`raw` when the contract does not convert
  that spec — ids, enums, integers). A 5000 x 2500 mm wall reads
  `Length 5000` / `Unconnected Height 2500` in mm and `16.404` / `8.202`
  in ft, while `Area 12.5` / `Volume 1.5` stay in m2 / m3. The list is
  the ELEMENT's own parameter map — type parameters are NOT merged in
  (live 2026-12-10: a wall answered 32 entries and none of its type's
  25 type-only names such as `Width`, `Function`, `Structure`;
  `get_parameters --element_id <type id>` returns those). A name can
  still appear twice ("Category"): Revit's own parameter map lists it
  twice, and so does the type's.

## How to get to it (user POV)

"Give me that wall length in feet, and let me create it in feet" — an
agent never sees a Revit internal unit.

## Driving it with the revit-cli client

```powershell
Run "units-no-doc" ($U + @("get_units"))
# before doc_open: success with "project": null + full canonical/allowed

# ... doc_open a scratch model first (see document-commands.md) ...
Run "units-doc" ($U + @("get_units"))       # project matrix populated (live 2026-12-19: length mm, area m2, volume m3, angle deg)

Run "units-bad-unit" ($U + @("raw","-j",'{"command":"get_units","units":{"length":"yard"}}'))
# failed event: "Unit 'yard' is not allowed for kind 'length'. Allowed units: mm, cm, m, ft, in." (exit 4 WITH the canonical units echo + journal "refused" — no units key live 2026-12-19, echo since PRs #377/#378, re-proven live 2026-12-22)
Run "units-bad-kind" ($U + @("raw","-j",'{"command":"get_units","units":{"mass":"kg"}}'))
# "Unknown unit kind 'mass' in 'units'. Allowed kinds: length, area, volume, angle." (exit 4; live 2026-12-19)

# input+output round-trip in ft (5000 mm == 16.404 ft):
Run "wall-ft" ($U + @("--units","length=ft","create_wall","--start-x","0","--start-y","0",
                      "--end-x","16.404","--end-y","0","--level-id","<LEVEL_ID>"))
# live 2026-12-19: data.height 13.123, data.end_x 16.404, units.length ft
Run "box-ft"  ($U + @("--units","length=ft","get_element_boxes","--element-ids","<WALL_ID>"))
# box max_x == 16.404 (request-unit echo both ways); response carries units echo
# live 2026-12-19: that wall in ft reads max_x 16.404; the same wall re-read in mm reads max_x 4999.939
# live 2026-12-20: a wall created with --units length=ft and --end-x 10 echoes data.end_x 10,
# data.height 13.123 under units.length ft; get_element_boxes reads max_x 3048 / max_y 60 /
# max_z 4000 in mm and max_x 10 / max_y 0.197 / max_z 13.123 under --units length=ft
Run "undo"    ($U + @("undo"))

# name rewrite keeps units (live 2026-11-26, fixed in PR #123). The client
# resolves schema-declared aliases on typed commands too, but the
# underscore-reversal / domain-suffix names ONLY on the raw path —
# `wall_create` typed as a command name is "Unknown command" client-side
# (exit 1; live 2026-12-06: "Did you mean: create_beam, create_duct, or
# create_pipe?"; see schema-discovery.md in the client skill). Use raw -j:
'{"command":"wall_create","parameters":{"start_x":0,"start_y":1000,"end_x":16.404,"end_y":1000,"level_id":<LEVEL_ID>},"units":{"length":"ft"}}' |
  Set-Content "$SCRATCH\alias.json" -NoNewline
Run "wall-alias-ft" ($U + @("raw","-j",(Get-Content "$SCRATCH\alias.json" -Raw)))
# exit 0; "units":{"length":"ft"}, data.end_x 16.404, data.height 13.123 (4000 mm wall type in ft)
Run "box-alias-ft" ($U + @("--units","length=ft","get_element_boxes","--element_ids","<ID>"))  # max_x 16.404
Run "box-alias-mm" ($U + @("get_element_boxes","--element_ids","<ID>"))                        # max_x 4999.939
# same for "elements.create_wall" and "wall_create@v1" (live 2026-12-02: both exit 0, height 13.123, max_x 16.404);
# "elements.walls.create" -> exit 4 "Unknown command: elements.walls.create" (no suggestion, no echo)
Run "undo" ($U + @("undo"))    # one per created wall

# echo-on-error proof (live): a handler-returned error still carries the units map —
Run "err-echo" ($U + @("--units","length=ft","get_element_by_id","--element_id","99999999"))
# exit 4 "Element with ID 99999999 not found." WITH "units":{"length":"ft","area":"m2","volume":"m3","angle":"deg"} (live 2026-12-19: units.length ft; re-proven live 2026-12-22 with a just-undone wall id, units.length m)
# since PRs #377/#378 EVERY execute answer carries the echo — unknown command, parse
# failures, "project" without a document, handler exceptions, all router refusals.
# The PR #361 type error is now a router invalid_parameter refusal — raw only,
# because typed `--limit abc` exits 1 at the client with "Error: --limit must be an integer":
Run "type-gate-raw" ($U + @("raw","-j",'{"command":"get_views","parameters":{"limit":"abc"},"units":{"area":"ft2"}}'))
# exit 4 "Parameter 'limit' must be an integer." WITH the CANONICAL echo (m2, not ft2 —
# the validator runs before units prepare) and journal outcome "refused" (live 2026-12-22)
Run "limit0-ft2" ($U + @("--units","area=ft2","get_views","--limit","0"))
# control: exit 4 "Parameter 'limit' must be an integer from 1 to 5000. Got '0'." WITH "units":{"angle":"deg","area":"ft2","length":"mm","volume":"m3"}

# "project" + get_parameters (live 2026-12-02): --units is a client flag; placed before the name here, but its position does not matter (see Gotchas)
Run "units-project" ($U + @("--units","project","get_units"))        # echo = resolved project kinds (mm/m2/m3/deg on the samples)
Run "wall-project"  ($U + @("--units","project","create_wall","--start-x","0","--start-y","0",
                             "--end-x","5000","--end-y","0","--level-id","<LEVEL_ID>","--height","2500"))
Run "params-mm"     ($U + @("get_parameters","--element_id","<WALL_ID>"))                        # Length 5000, Unconnected Height 2500
Run "params-ft"     ($U + @("--units","length=ft","get_parameters","--element_id","<WALL_ID>"))  # Length 16.404, Unconnected Height 8.202
Run "undo"          ($U + @("undo"))

# client-side flag handling (live 2026-12-06):
Run "units-after-name" ($U + @("get_levels","--units","length=ft"))   # exit 0, echo ft — the flag is scanned over the whole argument line
Run "units-bad-value"  ($U + @("--units","ft","get_units"))           # CLIENT exit 1: invalid --units value: ft (expected 'project' or kind=unit, e.g. length=ft)
Run "units-dryrun"     ($U + @("get_units","--dry-run"))              # CLIENT exit 1: command 'get_units' does not support --dry-run

# paging keeps the echo, and the flag beats the JSON (live 2026-12-13):
Run "rooms-paged-ft2" ($U + @("--units","area=ft2","get_rooms","--limit","1"))   # count 1, total_count 14, has_more true, area 290.316 ft2 (26.971 m2) for room 206 "Master Bedroom" (live 2026-12-19)
Run "rooms-bad-ft2"   ($U + @("--units","area=ft2","get_rooms","--limit","0"))   # exit 4 "Parameter 'limit' must be an integer from 1 to 5000. Got '0'." and the error JSON still carries the units echo, units.area ft2 (live 2026-12-19)
Run "flag-beats-json" ($U + @("raw","-j",'{"command":"get_units","units":{"length":"yard"}}',"--units","length=mm"))   # exit 0, echo mm
```

## Gotchas

- `--units` is a client flag scanned over the whole argument line
  (`client\cmd\revit-cli\main.go:81-159`, the `--units` case at
  `:144-145`), so it works before OR after
  the command name (live 2026-12-06: `get_units --units length=ft`
  echoes ft). The client validates only the flag's SHAPE (`--units ft`
  → exit 1 `invalid --units value: ft (expected 'project' or kind=unit,
  e.g. length=ft)`); kind and unit typos reach the bridge and draw the
  vocabulary errors above.
- A `--units` flag placed after `raw -j` replaces a `units` key inside
  the JSON (`main.go:286-296` appends it after the raw handler's own
  extras and the later map wins, `sseclient.go:212-216`; live
  2026-12-13: the JSON said yard, the flag said mm, exit 0 with an mm
  echo). Bad-unit probes must not carry the flag.
- The page byte budget (`max_page_size_bytes`, 4 MiB default) weighs
  rows in INTERNAL units before this rewrite
  (`PaginatedQueryHandler.cs:144` calling
  `PagedResultBuilder.TrimToByteBudget`, `PagedResultBuilder.cs:152-174`
  with the PR #297 counting writer, then the `ResponseFieldKinds`
  rewrite at `ResponseFinalizer.cs:81-82`),
  so an mm2 page can exceed the budget on the wire. Live 2026-12-13 on
  golden_nugget with a 2400 budget: `get_rooms` answered 26 rows under
  m2, mm2 and ft2 at 2337, 2494 and 2367 wire bytes.
- Product gap, recorded and not fixed: under `--units length=ft`,
  `get_element_boxes` answered `max_z: 13.123000000000001` for a wall
  created with `--height 13.123`, while `max_x` 16.404 and `max_y` 0.197
  in the same row were rounded. Inches, m, cm and mm rounded the same
  box (157.476, 4, 399.989, 3999.89), and a wall created with
  `--height 2000` in mm answered `max_z: 6.562` in ft (live
  2026-12-13). In-process `UnitContracts.FromInternal("length", "ft",
  13.123000000000001)` answers 13.123, so the long form does not come
  from that call. Cause not found.
- `"project"` without a document fails with `units "project" requires an
  active document.` — drive it only with a document open.
- To prove `project` resolution against a non-canonical document unit,
  switch the unit with `doc.SetUnits(u)` INSIDE a transaction
  (`var u = doc.GetUnits(); var fo = u.GetFormatOptions(UnitType.UT_Volume);
  fo.DisplayUnits = DisplayUnitType.DUT_CUBIC_CENTIMETERS;
  u.SetFormatOptions(UnitType.UT_Volume, fo); doc.SetUnits(u);`).
  Setting `DisplayUnits` on the `FormatOptions` alone returns success and
  leaves the document unchanged (`get_units` keeps reporting `m3`) — the
  getter hands back a copy. Live 2026-12-03: cm3 and in3 both round-trip
  through `units: "project"` as `cm3`/`in3` after the in-transaction form
  (PR #166).
- Input conversion applies to schema-declared params only; raw payload
  fields the handler reads itself stay in internal units unless the
  handler converts. Nested arrays convert leaf by leaf when the schema
  types them (`create_filled_region.loops` is `double[][][]` with
  `unit_kind: length` since PR #141 — 16.404 x 8.202 ft in view becomes a
  4999.94 x 2499.97 mm region). Known bypass: any handler without
  `ResponseFieldKinds`, e.g. `get_levels.elevation` (raw feet under a mm
  echo, see document-commands.md).
- Output rounding is 3 decimals (AwayFromZero); tolerance assertions
  should use ±0.001.
- `data.end_x` alone does NOT discriminate a dropped-units regression
  (16.404 mm in → 16.404 mm out echoes the same number). Assert on
  `units.length` AND `data.height` (13.123 ft vs 4000 mm) or re-read the
  geometry (`max_x` 16.404 vs 0.054).
- `batch` DOES pass the request `units` to every sub-command (PR #206:
  `BatchHandler.cs:78-87` copies `Units = cmd.Units` into each
  `QueuedCommand`, so each sub-command's `Prepare` fills its own
  `ResolvedUnits`): with `"units":{"length":"m"}` a `create_wall`
  operation with `end_x: 5` builds a 5 M wall and the sub-result reads
  `height: 4` (`results[0].data.height`), `end_x: 5`, under the batch's
  top-level `"length":"m"` echo (live 2026-12-19;
  `get_element_boxes --units length=m` re-read `max_x: 5`). A
  `$0.data.<field>` reference converts ONCE (the producer's Finish
  already rewrote the field, the consumer's ApplyInputs converts it back
  under the shared map). Send sub-command numbers in REQUEST units —
  canonical numbers under a `units` map convert twice (1000x for m).
- Client-side shape checks stop two mistakes before any /api/execute
  call (live 2026-12-10; the schema fetch still runs first,
  `main.go:494-499`): `--units project --units length=ft ...` exits 1
  `cannot mix 'project' with kind=unit pairs in --units`
  (`main.go:272-275`),
  and a `units` that is some other string reaches the bridge and
  answers exit 4 `'units' must be an object of kind-to-unit pairs or
  the string "project".` (`UnitContracts.cs:201,212`).
- Schema `unit_kind` is visible in `schema <command>` and in dynamic
  `--help` as `[unit kind: <kind>]`.
