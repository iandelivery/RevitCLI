# View capability probe

Measures which Revit API view operations succeed per ViewType on a live
Revit, and generates the bridge's view guard
(`bridge/RevitCliBridge/CliBridge/ViewEligibility.cs`) from the result.
The JSON matrix is the source of truth; everything downstream is generated
from it or tested against it.

## Pipeline

1. `run-dump-api-surface.ps1` — reflect over the Revit API inside a running
   Revit, index every public member that takes a `View`, map members to
   bridge commands. Output: `api-surface-<Year>.json`. Optional but useful
   for coverage checks; the guard does not read it.
2. `fixture.cs` — build one view of every creatable ViewType (named
   `VIEWCAP <ViewType>`), plus the 3D locked and perspective variants, and
   inventory every view template in the document. Idempotent: deletes prior
   fixture views first (elevation views through their `ElevationMarker`
   owner).
3. `run-probe.ps1` — run `probe.cs` once per operation (crash-class ops
   last), one rolled-back transaction per cell, dialogs suppressed, export
   artifacts hashed. Output: `view-capability-<version>.json`, LF, no
   timestamps. Run it twice and compare hashes; a diff must mean "Revit
   behaved differently", never harness noise.
4. `generator/` — merge the matrix (one or more `--matrix` files) with
   `view-policies.json` and emit the decision table. `--check` byte-compares
   against the committed `ViewEligibility.cs`.
5. `live-table.ps1` / `live-ids.cs` / `live-report.ps1` — drive the real
   bridge commands against every fixture view and render a before/after
   Markdown table. Evidence, not a matrix; not byte-stable.

The test project links the generator sources and copies the JSON files, so
`dotnet test bridge/RevitCliBridge.Tests` enforces the golden file, matrix
soundness, and the schema ETag flip without a running Revit.

## Running on a Revit version other than 2019

Prerequisites, per the `verify-revit-cli-bridge` skill (`.trae/skills/`):
a disposable instance of that Revit version (never a developer's live
session), the bridge built and deployed for that version, and a scratch
copy of a sample model open in it. Build/deploy with
`pwsh -File bridge/build.ps1 -Versions <Year>`; the deployed port is
`5000+(v-2018)*10+1` (2019: 5011, 2024: 5061).

```powershell
# 1. API surface (optional, coverage only)
pwsh -File bridge/probes/view-capability/run-dump-api-surface.ps1 -TargetPid <pid> -Year <Year>

# 2. Matrix; run twice and compare SHA-256
pwsh -File bridge/probes/view-capability/run-probe.ps1 -TargetPid <pid>
pwsh -File bridge/probes/view-capability/run-probe.ps1 -TargetPid <pid> -OutDir <other-dir>
(Get-FileHash bridge/probes/view-capability/view-capability-<Year>.json).Hash

# 3. Regenerate the guard from every measured version, then verify
dotnet run --project bridge/probes/view-capability/generator/ViewEligibilityGen.csproj -c Debug -- `
  --matrix bridge/probes/view-capability/view-capability-2019.json `
  --matrix bridge/probes/view-capability/view-capability-<Year>.json `
  --policies bridge/probes/view-capability/view-policies.json `
  --out bridge/RevitCliBridge/CliBridge/ViewEligibility.cs
dotnet run --project bridge/probes/view-capability/generator/ViewEligibilityGen.csproj -c Debug --no-build -- `
  --matrix ... --policies ... --check --out bridge/RevitCliBridge/CliBridge/ViewEligibility.cs
dotnet test bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj

# 4. Live before/after on the disposable instance
pwsh -File bridge/probes/view-capability/live-table.ps1 -TargetPid <pid> -Out <evidence-dir>\after.json
```

The generator merges matrices and is fail-closed: a decision diverges
between versions and the stricter outcome (crash > throws > none) wins;
a view type no version measured emits `UnsupportedViewType`. If a version
must be gated in code, name the legacy versions in `#if` and leave the
modern branch as `#else`.

## Version-specific gotchas found on 2019 (verify each on a new version)

- Uncreatable ViewTypes differ per version; the fixture derives them from
  the `ViewType` enum after attempting every known create path (Revit 2019
  spells the report type `PresureLossReport`). Expect the creatable set to
  change; the fixture records `via: none` rather than failing.
- `ElevationMarker.GetMarkerByViewId` does not exist in 2019; the fixture
  walks `GetViewId(i)` instead. If a newer version gains a direct lookup,
  the fixture still works as written.
- `IndependentTag.Create` requires a locked 3D view; `TextNote.AddLeader`
  throws on perspective 3D; `NewSpotElevation`/`NewSpotCoordinate` crash
  (`AccessViolationException`) on 3D view templates. Spot dimensions use a
  `ReferenceIntersector` hit from above the wall in `VIEWCAP ThreeD`,
  matching production, not view-filtered face geometry.
- `ExportImage` by `ViewName` of a non-active view silently renders the
  active view. The probe parks the active view on `VIEWCAP DraftingView`,
  activates the target outside the transaction, and records
  `view_was_active`, bytes and SHA-256.
- Revit refuses to delete the active view; the fixture parks the active
  view off the fixture views before deleting, and pins the sheet number
  (`SheetNumber = "VIEWCAP"`) so the title block renders the same bytes.
- `execute_raw` compiles with CodeDOM (C# 5): no `$"..."`, `?.`, `out var`,
  or expression-bodied members in `probe.cs`, `fixture.cs`, `live-ids.cs`,
  or anything you add to `experiments/`.
- Fixture names are load-bearing: the probe selects views by the
  `VIEWCAP ` prefix. Do not rename views or the pinned sheet number.

## Adding an operation

Add the op name to `$ops` in `run-probe.ps1` and a `case` to the switch in
`probe.cs`. If the op is (or replaces) what a bridge command calls, update
`view-policies.json` so the policy measures the right method — the
`tag_rooms`/`NewRoomTag` vs `IndependentTag.Create` mismatch was caught
live, not by the matrix. Multi-operation policies accept a view type only
when every operation accepts it. Then rerun the whole chain above.
