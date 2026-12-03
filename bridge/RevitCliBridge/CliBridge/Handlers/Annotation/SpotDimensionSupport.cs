using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Annotation
{
    internal static class SpotDimensionSupport
    {
        internal static ViewPolicy ViewPolicy => ViewPolicy.SpotDimensionView;

        internal static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["x"] = UnitKinds.Length,
                ["y"] = UnitKinds.Length,
                ["z"] = UnitKinds.Length,
                ["elevation"] = UnitKinds.Length,
                ["bend_x"] = UnitKinds.Length,
                ["bend_y"] = UnitKinds.Length,
                ["bend_z"] = UnitKinds.Length,
                ["end_x"] = UnitKinds.Length,
                ["end_y"] = UnitKinds.Length,
                ["end_z"] = UnitKinds.Length
            };

        internal static CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_id", Type = "int", Required = true, Description = "Element whose top face carries the spot" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "Target view (defaults to active view); the element must be visible in it" },
            new CommandParamSchema { Name = "x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Horizontal X of the ray (request length unit, default mm; defaults to the bounding-box center)" },
            new CommandParamSchema { Name = "y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Horizontal Y of the ray (request length unit, default mm)" },
            new CommandParamSchema { Name = "leader", Type = "bool", Required = false, Description = "Draw a leader (default false)" },
            new CommandParamSchema { Name = "bend_x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader bend X (request length unit, default mm; defaults to hit + 2 ft right)" },
            new CommandParamSchema { Name = "bend_y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader bend Y (request length unit, default mm)" },
            new CommandParamSchema { Name = "bend_z", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader bend Z (request length unit, default mm; defaults to hit + 2 ft up)" },
            new CommandParamSchema { Name = "end_x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader end X (request length unit, default mm; defaults to bend + 1 ft right)" },
            new CommandParamSchema { Name = "end_y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader end Y (request length unit, default mm)" },
            new CommandParamSchema { Name = "end_z", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader end Z (request length unit, default mm; defaults to bend Z)" }
        };

        internal static string Execute(
            Document doc, Dictionary<string, object> parameters, QueuedCommand cmd,
            string transactionName, string dryRunMessage, string successMessage,
            Func<View, Reference, XYZ, XYZ, XYZ, bool, SpotDimension> create,
            Func<SpotDimension, XYZ, int, bool, object> snapshot)
        {
            var p = SpotDimensionParams.Bind(parameters);
            if (p is null)
                return CommandResponse.Error(cmd.TaskId, "element_id is required and must be an integer.").ToJson();

            var element = doc.GetElement(ElementIdCompat.FromValue(p.ElementId));
            if (element is null)
                return CommandResponse.Error(cmd.TaskId, $"Element with ID {p.ElementId} not found.").ToJson();

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy, out var view, out var rejection, out var viewError))
            {
                if (viewError is not null)
                    return CommandResponse.Error(cmd.TaskId, viewError).ToJson();
                if (rejection == ViewRejection.Perspective)
                    return CommandResponse.Error(cmd.TaskId,
                        $"Perspective views do not support spot dimensions. View '{view!.Name}' is a perspective.").ToJson();
                if (rejection == ViewRejection.Sheet)
                    return CommandResponse.Error(cmd.TaskId,
                        $"Spot dimensions cannot be placed on sheet '{view!.Name}'. Pass a model view.").ToJson();
                return CommandResponse.Error(cmd.TaskId, $"View '{view!.Name}' cannot carry spot dimensions.").ToJson();
            }

            if (element.Category is not null)
            {
                var visible = new FilteredElementCollector(doc, view!.Id)
                    .OfCategoryId(element.Category.Id)
                    .Any(e => ElementIdCompat.ValueOf(e.Id) == p.ElementId);
                if (!visible)
                    return CommandResponse.Error(cmd.TaskId,
                        $"Element {p.ElementId} is not visible in view '{view.Name}'. Pass a view that shows it.").ToJson();
            }

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, transactionName, cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                var view3d = view as View3D;
                bool tempView3d = false;

                if (view3d is null || view3d.IsTemplate)
                {
                    var typeId = SpotReferenceFinder.ResolveViewFamilyTypeId(doc);
                    if (typeId is null)
                        return CommandResponse.Error(cmd.TaskId, "No 3D view is available for the face lookup.").ToJson();
                    view3d = View3D.CreateIsometric(doc, typeId);
                    tempView3d = true;
                }

                if (!SpotReferenceFinder.TryFindTopFace(doc, element, view3d, p.HorizontalHint,
                        out var reference, out var hitPoint, out var finderError))
                    return CommandResponse.Error(cmd.TaskId, finderError).ToJson();

                if (tempView3d)
                    doc.Delete(view3d.Id);
                var bend = new XYZ(p.BendX ?? hitPoint.X + 2, p.BendY ?? hitPoint.Y, p.BendZ ?? hitPoint.Z + 2);
                var end = new XYZ(p.EndX ?? bend.X + 1, p.EndY ?? bend.Y, p.EndZ ?? bend.Z);
                bool hasLeader = p.Leader ?? false;

                SpotDimension spot;

                try
                {
                    spot = create(view!, reference, hitPoint, bend, end, hasLeader);
                    doc.Regenerate();
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create spot dimension: {ex.Message}").ToJson();
                }

                var result = t.Commit(() => snapshot(spot, hitPoint, p.ElementId, t.IsDryRun));

                resolvedFailures = t.ResolvedFailures;

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                    t.Describe(dryRunMessage, successMessage), resolvedFailures).ToJson();
            }
        }
    }

    internal class SpotDimensionParams
    {
        internal int ElementId { get; set; }
        internal XYZ? HorizontalHint { get; set; }
        internal bool? Leader { get; set; }
        internal double? BendX { get; set; }
        internal double? BendY { get; set; }
        internal double? BendZ { get; set; }
        internal double? EndX { get; set; }
        internal double? EndY { get; set; }
        internal double? EndZ { get; set; }

        internal static SpotDimensionParams? Bind(Dictionary<string, object> parameters)
        {
            int? elementId = HandlerUtilities.GetIntOrNull(parameters, "element_id");
            if (elementId is null)
                return null;

            double? x = HandlerUtilities.GetDoubleOrNull(parameters, "x");
            double? y = HandlerUtilities.GetDoubleOrNull(parameters, "y");
            XYZ? hint = x.HasValue && y.HasValue ? new XYZ(x.Value, y.Value, 0) : null;

            return new SpotDimensionParams
            {
                ElementId = elementId.Value,
                HorizontalHint = hint,
                Leader = HandlerUtilities.GetBoolOrNull(parameters, "leader"),
                BendX = HandlerUtilities.GetDoubleOrNull(parameters, "bend_x"),
                BendY = HandlerUtilities.GetDoubleOrNull(parameters, "bend_y"),
                BendZ = HandlerUtilities.GetDoubleOrNull(parameters, "bend_z"),
                EndX = HandlerUtilities.GetDoubleOrNull(parameters, "end_x"),
                EndY = HandlerUtilities.GetDoubleOrNull(parameters, "end_y"),
                EndZ = HandlerUtilities.GetDoubleOrNull(parameters, "end_z")
            };
        }
    }
}
