# About the view guard

The view guard is the one place that decides whether a command may use a
view. It exists because the Revit API does not answer that question
itself. Some calls throw on the wrong view kind. One call, a spot
dimension in a perspective view, faults the process. Before the guard,
each handler found out at the call site, and the error that reached the
caller was whatever Revit said.

This page explains how the guard works, where it fell short, and the
rework that closed the three open issues about it. The rework is
implemented. The page describes the shipped design.

## How the guard works today

Three pieces make up the guard. All of them live in
`RevitCliBridge.Abstractions`, so a plugin can reuse the policy without
referencing the add-in.

| Piece | Type | Job |
|---|---|---|
| `ViewPolicy` | enum | Names what a command needs from a view. Four values. |
| `ViewFacts` | class | The measured properties of one view. |
| `ViewEligibility.Evaluate` | static method | Turns a policy and facts into a `ViewRejection`. |

A handler opts in by implementing `IViewPolicyCommand`, which exposes
one property, `ViewPolicy`. Fifteen handler classes do, and
`unhide_elements` inherits the policy from `hide_elements`, so sixteen
commands carry one. Before the handler
touches the view, it calls `HandlerUtilities.TryResolveView` with the
document, the parameters, and its policy. That method resolves the view
and calls `Evaluate`. When the verdict is a refusal, the handler returns
`HandlerUtilities.ViewRejected`, which builds an error response with a
`rejection` object.

The `rejection` object is the part a caller can act on without reading
the message. It carries six fields. `view_type` and `view_id` appear only
when a view was resolved.

```json
{
  "kind": "Crash",
  "reason": "Perspective",
  "policy": "SpotDimensionView",
  "view_type": "ThreeD",
  "view_id": 699851,
  "eligible_view_types": ["FloorPlan", "Section", "ThreeD", "..."]
}
```

`kind` says who refuses. `Crash` and `Throws` mean the Revit API refuses
the view, and the guard refuses first so that the caller gets an error
instead of a fault. `Product` means the API would accept the view and the
bridge refuses it by policy. `NotFound` and `NoActiveView` mean no view
was resolved. `eligible_view_types` lists the view types the policy
admits, so an agent can pick another view without guessing.

The schema publishes a list from the same class. `CommandSchemaCache.BuildDef`
calls `ViewEligibility.EligibleViewTypes` for every `IViewPolicyCommand` and
stores the result as `eligible_view_types` on the command definition. The
client keeps the field in its schema cache.

The list and the guard are two rules. The list filters the view types through
a measured table for each policy (`ViewEligibility.AdmittedViewTypes`), so it
advertises only what a probe measured. `Annotation2D` advertises eight names:
FloorPlan, CeilingPlan, AreaPlan, EngineeringPlan, Section, Elevation, Detail
and DraftingView. `Schedule` is in no constrained list, because the matrix
measured it as a throw for every 2D call. `Evaluate` reads no table. It judges
the view instance, so the list can underclaim and never overclaim (see "What
the rework does not do").

## What the measured matrix says, and what the policy does with it

The four policies were derived from one probe on Revit 2019.2.6. The
probe ran five API calls against six view kinds in the rac sample, inside
one transaction that was rolled back. Issue #147 records the result.

| API call | Plan | Section | Ortho 3D | Perspective 3D | Sheet | Schedule |
|---|---|---|---|---|---|---|
| `TextNote.Create` | OK | OK | OK | OK | OK | Throws |
| `NewDetailCurve` | OK | Throws | Throws | Throws | OK | Throws |
| `FilledRegion.Create` | OK | Throws | Throws | Throws | OK | Throws |
| `NewSpotElevation` | OK | OK | OK | **Faults** | Throws | Throws |
| `NewDimension` | OK | Throws | OK | Throws | OK | OK |

The Throws cells split into two groups, and the split matters. In some
cells the view kind is the fault, so every call of that kind on that view
fails. In others the fault is the geometry. A section throws on a detail
line because the line lies off the section plane, not because sections
reject detail lines. A plan throws on a dimension whose line points the
wrong way. The policy encodes only the first group. The second group
still reaches the caller as a Revit error after the guard passes, and
that is correct, because the guard cannot see geometry.

The probe never touched the other `ViewType` values. Issue #147 names
seventeen that it did not probe, from Legend to Report. `Evaluate` handles
those through `View.CanBePrinted`, which Revit answers for any view. That
fallback has no measurement behind it. The advertised lists do not inherit
it. Each one comes from a measured table and names eight types for
`Annotation2D`.

## Where the guard fell short

Three open issues describe the gaps. Each one traces to a decision that
was reasonable when it was made and no longer holds.

This section describes the guard before commit `9893c04`. Read every
"today" and "now" below as that commit. The rework in the next section
changed each behavior.

### An unknown policy admits every view

`ViewEligibility.Evaluate` ends with a `default` branch that returns
`ViewRejection.None`. Any `ViewPolicy` value the switch does not name
passes. Today the switch names all four values, so the branch is
unreachable. The day someone adds a fifth policy and forgets a case, the
new policy admits every view, including a perspective view for spot
dimensions, and Revit faults the process. This is issue #147.

The same shape hides one layer down. `EligibleViewTypes` runs `Evaluate`
over `HandlerUtilities.ViewTypeNames`, a filtered list of the Revit
`ViewType` enum, and `IdealFacts` marks every one printable. So the
fail-open `default` and the idealized facts share one assumption. A view
type the guard has never measured is treated as if the measurement had
gone well.

### A template is reported as not found

`HandlerUtilities.TryResolveView` checks `IsTemplate` before it calls
`Evaluate`.

```csharp
if (!(element is View v) || v.IsTemplate)
{
    failure = (ViewRejectionKind.NotFound, $"View with ID {viewId.Value} not found.");
    return false;
}
```

A template returns "not found" although the view exists. The caller gets
the same text for a template and for a typo, so an agent cannot tell
whether to pick a different id or stop looking for a view. This is issue
#149.

The policy layer already has the right answer. `Evaluate` returns
`ViewRejection.Template` for a template fact, and `ViewEligibilityTests`
asserts it for every policy. The resolver never lets the policy see a
template. The enum value `ViewRejection.Template` exists and no
production path can return it.

### Seven commands resolve a view without the guard

The ten guarded handlers are the ones that implement
`IViewPolicyCommand`. Seven other commands take a view and resolve it
themselves. Issue #148 lists them with a live matrix from a run on
Revit 2019 on 2026-12-02. Commit `1efb29a` landed later that day and
changed two of the seven, so the current state differs from the issue
text.

| Command | Resolves by | Template before the rework | Source |
|---|---|---|---|
| `get_element_boxes` | `view_id` or model space | Own message, "has no bounding box space" | `Query/GetElementBoxesHandler.cs` |
| `get_symbol_instances` | `view_id` or whole document | Not checked. The collector throws and the text leaks. | `Query/GetSymbolInstancesHandler.cs` |
| `duplicate_view` | `view_id`, required | Not checked. `CanViewBeDuplicated` refuses. | `Views/DuplicateViewHandler.cs` |
| `export_element_snapshot` | `view_id` or active view | Own message, "is a view template" | `Views/ExportElementSnapshotHandler.cs` |
| `export_view` | `view_name` or active view | Name lookup skips templates. The active view is not checked. | `Views/ExportViewHandler.cs` |
| `set_active_view` | `view_id` or `view_name` | Own message, "cannot be activated". Added in `1efb29a`. | `Views/SetActiveViewHandler.cs` |
| `zoom_to_fit` | Active view only. No `view_id` parameter. | `CanBePrinted` refuses. Added in `1efb29a`. | `Views/ZoomToFitHandler.cs` |

Four of the seven now refuse a template on their own. Three check
`IsTemplate` with their own wording, and `zoom_to_fit` refuses through
`CanBePrinted`. Three do not check it at all. When a template reaches
the Revit API, the exception escapes the handler and `CliCommandHandler`
wraps it as `Command execution failed: {ex.Message}`. For
`get_symbol_instances`, `ex.Message` ends with the .NET `Parameter
name:` line, so the raw text reaches the client. `set_active_view` had
the same leak until `1efb29a`.

`zoom_to_fit` explains the one success cell in the issue matrix. It has
no `view_id`, so the run behind #148 made a template the active view
first. Before `1efb29a` the command had no `CanBePrinted` check and
zoomed whatever was active. The commit added the check, so a template
active view now fails with "is not a graphical view". The rework still
moves the command onto the shared resolver so that the refusal carries a
`rejection` object like every other view refusal. It enters through
`HandlerUtilities.TryResolveActiveView`, the half of `TryResolveView` that
reads no `view_id`, because the command's schema declares no `view_id`
(#247).

## The rework

The rework made three changes. Each one closes one issue and makes the
guard smaller or stricter, never larger.

### Fail closed on an unknown policy

`Evaluate` throws `ArgumentOutOfRangeException` for a policy it does not
name. The `default` branch is gone. A fifth policy that forgets a case
fails at the first call in a test, not in a user's Revit session.

`EligibleViewTypes` reads a measured table for every policy. The three
constrained policies list the view types the matrix measured. The
`Annotation2D` list dropped from eighteen entries to eight, and `Schedule`
left every constrained list. `AnyPrintableView` lists the view types
measured printable in kind (issue #190), so `Schedule` left that list too.
Its run-time rule is still `CanBePrinted` on the view instance, so a view
of an advertised type is refused when it is a template or cannot be printed.

### Let the policy answer for templates

`TryResolveView` no longer checks `IsTemplate`. It passes the template
into `ViewFacts` and `Evaluate` returns `ViewRejection.Template`.
`ViewRejected` answers a Template verdict with a shared message that
names the id, so no handler repeats the wording. `ViewRejectionKind`
gained no value. `Template` travels in `reason`, and `kind` stays
`Product`. The bridge refuses a template by its own choice before any
Revit call. Revit is not consistent about templates, so `Throws` would
be a claim the matrix does not support. The #148 run shows a template
exported by `export_view` and refused by `export_element_snapshot`.

The alternative, a new `ViewRejectionKind.Template`, would change the
enum that the client already parses and buy nothing that `reason` does
not carry.

### One resolver for every view-taking command

Five commands moved onto the shared resolvers and implement
`IViewPolicyCommand` with `AnyPrintableView`, so their schemas publish
`eligible_view_types`. `export_element_snapshot` uses
`HandlerUtilities.TryResolveView`, whose missing case falls back to the
active view. The other four needed a second resolver shape.
`get_element_boxes` and `get_symbol_instances` treat a missing
`view_id` as meaningful, model space or whole document, and `duplicate_view`
requires the id, while the resolver's missing case falls back to the active
view. They use `HandlerUtilities.TryResolveOptionalView`, which keeps the
view null when no id is given and judges an explicit id under the policy.
`zoom_to_fit` declares no `view_id`, so it enters through
`HandlerUtilities.TryResolveActiveView`, the half of `TryResolveView` that
reads no parameter (#247).

`set_active_view` and `export_view` keep their own name lookups and route
refusals through `ViewRejected`. `set_active_view` resolves a `view_id`
through the shared `HandlerUtilities.TryResolveOptionalView`, so a template
id answers a Template rejection; only its
`view_name` path skips templates and answers a plain not-found error. The
schema declares `view_name` next to `view_id` and requires neither alone,
so the client accepts either flag (#247). `export_view` has no `view_id`.
It takes a `view_name` or the active view. The handler also refuses a
template active view with a Template rejection, and that is the only check
on the active view. No caller reaches it, because Revit throws `Cannot make a
template view active` when a template is assigned to `ActiveView`. A
template named in `view_name` is skipped by the lookup, so that call
answers `View '<name>' not found in the document.` with no `rejection`
object. `export_view` does not read `CanBePrinted`,
so a schedule that is active reaches `doc.ExportImage`, and Revit
refuses it with `Failed to export view: The current view cannot be
exported as an image`. Neither implements
`IViewPolicyCommand`, because its name path bypasses the policy and an
advertised `eligible_view_types` list would overclaim.

## What the rework does not do

The unmeasured view types stay unmeasured. The tables keep them out of
every advertised list, and the guard does not refuse them. `Evaluate` reads
no table. It judges the template flag, the sheet flag, the `ThreeD` type,
the perspective flag (`SpotDimensionView` only) and `CanBePrinted`, so a
printable view of an unmeasured type passes every
constrained policy and `AnyPrintableView` alike. Closing the remaining gap
needs a second probe over the seventeen unprobed view types. When it lands,
its rows go into the per-policy tables, the constrained lists grow, and
`Evaluate` gains a refusal for each type the probe measures as a throw.

The geometry-dependent throws stay where they are. A detail line off the
section plane is still a Revit error after the guard passes. The guard
cannot see geometry and should not try.

## How to verify the rework

The unit suite covers the policy. `ViewEligibilityTests` in
`RevitCliBridge.Tests` asserts every verdict for every policy. The
rework added one test per change.

1. `Evaluate` with a policy value outside the enum throws
   `ArgumentOutOfRangeException`.
2. `TryResolveView` with a template id returns `ViewRejection.Template`
   and a message that names the template.
3. Five of the seven commands return a `rejection` object for a template
   id, and none of the seven returns text that contains
   `Parameter name:`. `export_view` and `zoom_to_fit` take no `view_id`.
   Each checks the active view for a template and answers a `rejection`.
   That path is source-read only, because Revit refuses to make a
   template the active view.

The live check is a disposable Revit 2019 with the rac sample. Run the
five commands that take a `view_id` against template id 9599 and against id
999999999. Every cell carries a `rejection` with a `reason`. The template
cells say `Template` and the unknown cells say `NotFound`. For
`get_symbol_instances` pass a real `FamilySymbol`, such as 857184, because
a wrong symbol id fails before the guard runs. A template named in
`export_view --view_name` is skipped by the lookup, so that call answers
"not found in the document" with no `rejection`. The template active view
of `zoom_to_fit` and `export_view` cannot be driven. Assigning a template
to `ActiveView` throws `ArgumentException: Cannot make a template view
active.`

## Related issues

- #147: the fail-open `default` branch in `Evaluate`.
- #148: the seven commands that bypass the guard.
- #149: a template reported as not found.
