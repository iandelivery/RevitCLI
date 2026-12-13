using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers.Views
{
    /// <summary>
    /// Shared engine for the viewport transform commands: parse the items
    /// array, resolve each viewport on its sheet, apply the per-item
    /// transform inside one DryRunTransaction, and echo the resulting
    /// absolute box centers. Derived handlers choose the item shape and
    /// the transform.
    /// </summary>
    public abstract class ViewportMoveHandlerBase : DocumentCommandBase
    {
        /// <summary>Box-center fields of the echoed response, rewritten by the units middleware.</summary>
        protected static readonly IReadOnlyDictionary<string, string> CenterFieldKinds =
            new Dictionary<string, string>
            {
                ["x"] = UnitKinds.Length,
                ["y"] = UnitKinds.Length
            };

        /// <summary>Name of the items array parameter, e.g. "moves" or "offsets".</summary>
        protected abstract string ArrayName { get; }

        /// <summary>Coordinate field names inside each item, e.g. "x"/"y" or "dx"/"dy".</summary>
        protected abstract string CoordXName { get; }

        /// <summary>Coordinate field names inside each item, e.g. "x"/"y" or "dx"/"dy".</summary>
        protected abstract string CoordYName { get; }

        /// <summary>Transaction name shown in the Revit undo menu.</summary>
        protected abstract string TransactionName { get; }

        /// <summary>Builds the success message for the moved count, e.g. "Moved 1 viewports.".</summary>
        protected abstract string SuccessMessage(int count);

        /// <summary>Builds the failure message for a Revit exception during the transform.</summary>
        protected virtual string FailureMessage(Exception ex)
        {
            return $"Failed to move viewport: {ex.Message}";
        }

        /// <summary>Transforms one resolved viewport inside the open transaction.</summary>
        protected abstract void ApplyTo(Viewport viewport, PlacementItem item);

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            if (!SheetPlacementParser.TryParse(
                    parameters.TryGetValue(ArrayName, out var rawItems) ? rawItems : null,
                    ArrayName, "viewport_id", true, out var items, out var parseError,
                    CoordXName, CoordYName))
                return CommandResponse.Error(cmd.TaskId, parseError!).ToJson();

            var viewports = new Viewport[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                var viewport = doc.GetElement(ElementIdCompat.FromValue(items[i].Id)) as Viewport;
                if (viewport is null)
                    return CommandResponse.Error(cmd.TaskId, $"Element with ID {items[i].Id} is not a viewport.").ToJson();
                if (viewport.SheetId == ElementId.InvalidElementId)
                    return CommandResponse.Error(cmd.TaskId, $"Viewport {items[i].Id} is not on a sheet.").ToJson();
                viewports[i] = viewport;
            }

            List<string> resolvedFailures;

            List<object> moved;

            using (var t = new DryRunTransaction(doc, TransactionName, cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    for (var i = 0; i < items.Count; i++)
                        ApplyTo(viewports[i], items[i]);

                    doc.Regenerate();
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, FailureMessage(ex)).ToJson();
                }

                moved = t.Commit(() =>
                {
                    var centers = new List<object>();
                    foreach (var viewport in viewports)
                    {
                        var center = viewport.GetBoxCenter();
                        centers.Add(new
                        {
                            viewport_id = ElementIdCompat.ValueOf(viewport.Id),
                            x = center.X,
                            y = center.Y
                        });
                    }
                    return centers;
                });

                resolvedFailures = t.ResolvedFailures;
            }

            var result = new
            {
                count = moved.Count,
                moved
            };

            return CommandResponse.SuccessWithResolvedFailures(
                cmd.TaskId, result, SuccessMessage(moved.Count), resolvedFailures).ToJson();
        }
    }
}
