# About the view guard

The view guard is the one place that decides whether a command may use a
view. It exists because the Revit API does not answer that question
itself. Some calls throw on the wrong view kind. One call, a spot
dimension in a perspective view, faults the process. Before the guard,
each handler found out at the call site, and the error that reached the
caller was whatever Revit said.

This page explains how the guard works today, where it falls short, and
the rework that closes the three open issues about it. It is a design
document. The code it describes does not exist yet.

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
one property, `ViewPolicy`. Ten handlers do. Before the handler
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

The schema publishes that same list. `CommandSchemaCache.BuildDef` calls
`ViewEligibility.EligibleViewTypes` for every `IViewPolicyCommand` and
stores the result as `eligible_view_types` on the command definition. The
client keeps the field in its schema cache. The advertised list and the
guard read one rule, so they cannot disagree.

The list is longer than the matrix supports. `EligibleViewTypes` judges
each type through `IdealFacts`, which assumes the type is printable and
orthographic, and only the type name separates one entry from another.
Run over the twenty view types the tests enumerate, `Annotation2D`
admits eighteen. The list includes `Schedule`, which the matrix measured
as a throw for every 2D call, and `Legend`, `Rendering`, and `Walkthrough`,
which the matrix never probed. An agent that trusts the list can pick a
schedule for a detail line and get a Revit error.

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
seventeen that it did not probe, from Legend to Report. The guard
handles those through `View.CanBePrinted`, which Revit answers for any
view. That fallback has no measurement behind it, and the advertised list
inherits it. `Annotation2D` publishes eighteen eligible view types when
the matrix supports a handful of plan-like kinds and, for some calls,
orthographic 3D.

## Where the guard falls short

Three open issues describe the gaps. Each one traces to a decision that
was reasonable when it was made and no longer holds.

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

| Command | Resolves by | Template today | Source |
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
`rejection` object like every other view refusal.

## The rework

The rework makes three changes. Each one closes one issue and makes the
guard smaller or stricter, never larger.

### Fail closed on an unknown policy

`Evaluate` throws `ArgumentOutOfRangeException` for a policy it does not
name. The `default` branch goes away. A fifth policy that forgets a case
fails at the first call in a test, not in a user's Revit session.

`EligibleViewTypes` stops deriving the list from `IdealFacts`. Each
policy names the view types it admits as a table, and the table holds
only measured types. The list shrinks from eighteen entries to the
handful the matrix supports, and `Schedule` leaves the `Annotation2D`
list. The table is the same artifact for every policy, so a reviewer
compares it to the matrix row by row.

### Let the policy answer for templates

`TryResolveView` stops checking `IsTemplate`. It passes the template into
`ViewFacts` and lets `Evaluate` return `ViewRejection.Template`, which it
already does. `ViewRejected` then builds the message from the verdict.
The handler loses a check and the caller gains a real answer.
`ViewRejectionKind` gains no value. `Template` travels in `reason`, and
`kind` stays `Product`. The bridge refuses a template by its own choice
before any Revit call. Revit is not consistent about templates, so
`Throws` would be a claim the matrix does not support. The #148 run
shows a template exported by `export_view` and refused by
`export_element_snapshot`.

This is the smallest change that closes #149. The alternative, a new
`ViewRejectionKind.Template`, changes the enum that the client already
parses and buys nothing that `reason` does not carry.

### One resolver for every view-taking command

The seven commands above move to `TryResolveView`. Each one declares the
policy it needs, and `AnyPrintableView` fits all seven. The #148 run
shows Revit refusing a template for each command that reached the API,
including `duplicate_view`, so none of them needs a policy that admits a
template. A template is not a printable view, and `Evaluate` returns
`Template` before any policy runs.

`get_symbol_instances` and `set_active_view` stop leaking `Parameter
name:` text without a second fix. The guard refuses the template before
the Revit call that throws.

`export_view` and `zoom_to_fit` read the active view. The resolver already
handles a null `view_id` by reading `doc.ActiveView`, so they fit the
same path.

## What the rework does not do

The unmeasured view types stay unmeasured. The policy still admits a
Legend or a DraftingView at run time through `CanBePrinted`, because the
guard has no other fact to use. What changes is that the schema stops
advertising them. Closing the run-time gap needs a second probe over the
seventeen unprobed view types, and that probe is a separate piece of work
with its own matrix. When it lands, its rows go into the per-policy
tables and the lists grow again, one measured type at a time.

The geometry-dependent throws stay where they are. A detail line off the
section plane is still a Revit error after the guard passes. The guard
cannot see geometry and should not try.

## How to verify the rework

The unit suite covers the policy. `ViewEligibilityTests` in
`RevitCliBridge.Tests` asserts every verdict for every policy. The
rework adds one test per change.

1. `Evaluate` with a policy value outside the enum throws
   `ArgumentOutOfRangeException`.
2. `TryResolveView` with a template id returns `ViewRejection.Template`
   and a message that names the template.
3. Each of the seven commands returns a `rejection` object for a
   template, and none of them returns text that contains
   `Parameter name:`.

The live check is a disposable Revit 2019 with the rac sample. Make a
template the active view and run `zoom_to_fit`. The command exits 4 with
"is not a graphical view", and after the rework the response also carries
a `rejection` with `reason: Template`. Then run each of the seven
commands against template id 9599 and against id 999999999. Every cell
should carry a `rejection` with a `reason`, and the template cells should
say `Template` while the unknown cells say `NotFound`.

## Related issues

- #147: the fail-open `default` branch in `Evaluate`.
- #148: the seven commands that bypass the guard.
- #149: a template reported as not found.
