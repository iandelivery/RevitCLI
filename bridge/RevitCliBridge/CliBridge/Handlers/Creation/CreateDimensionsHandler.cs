using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Creation
{
    public class CreateDimensionsHandler : DocumentCommandBase, IViewPolicyCommand
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["start_x"] = UnitKinds.Length,
                ["start_y"] = UnitKinds.Length,
                ["end_x"] = UnitKinds.Length,
                ["end_y"] = UnitKinds.Length
            };

        public override string CommandName => "create_dimensions";
        public override string Description => "Creates a linear dimension across two or more grid lines in a view (grids only; multi-segment when more than two grids are given)";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = true, Description = "Two or more Grid element IDs, in the order they appear on the dimension (grids should be parallel)" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID (defaults to active view)" },
            new CommandParamSchema { Name = "offset", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Shifts the auto dimension line along the grid direction (request length unit, default mm; used when explicit line points are omitted)", Default = 0 },
            new CommandParamSchema { Name = "line_start_x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Dimension line start X (request length unit, default mm; explicit mode, overrides offset)" },
            new CommandParamSchema { Name = "line_start_y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Dimension line start Y (request length unit, default mm; explicit mode)" },
            new CommandParamSchema { Name = "line_end_x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Dimension line end X (request length unit, default mm; explicit mode)" },
            new CommandParamSchema { Name = "line_end_y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Dimension line end Y (request length unit, default mm; explicit mode)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_dimensions\", \"parameters\": { \"element_ids\": [123, 456] } }",
            "{ \"command\": \"create_dimensions\", \"parameters\": { \"element_ids\": [123, 456, 789], \"offset\": 2000 } }",
            "{ \"command\": \"create_dimensions\", \"parameters\": { \"element_ids\": [123, 456], \"line_start_x\": 0, \"line_start_y\": -1500, \"line_end_x\": 10000, \"line_end_y\": -1500 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var elementIds = HandlerUtilities.GetIntArrayOrNull(parameters, "element_ids");
            if (elementIds is null || elementIds.Length < 2)
                return CommandResponse.Error(cmd.TaskId, "Provide at least two element_ids referencing grid lines.").ToJson();
            if (DimensionRequestValidator.RepeatedElementIdError(cmd.TaskId, elementIds) is { } repeatedError)
                return repeatedError.ToJson();

            var grids = new List<Grid>();
            foreach (var id in elementIds)
            {
                var grid = doc.GetElement(ElementIdCompat.FromValue(id)) as Grid;
                if (grid is null)
                    return CommandResponse.Error(cmd.TaskId, $"Element with ID {id} is not a Grid element.").ToJson();
                grids.Add(grid);
            }

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy, out var view, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy, rejection, view, failure,
                    () => $"View '{view!.Name}' cannot carry this operation.").ToJson();

            double offset = HandlerUtilities.GetDoubleOrNull(parameters, "offset") ?? 0.0;
            double? startX = HandlerUtilities.GetDoubleOrNull(parameters, "line_start_x");
            double? startY = HandlerUtilities.GetDoubleOrNull(parameters, "line_start_y");
            double? endX = HandlerUtilities.GetDoubleOrNull(parameters, "line_end_x");
            double? endY = HandlerUtilities.GetDoubleOrNull(parameters, "line_end_y");
            bool explicitLine = startX.HasValue && startY.HasValue && endX.HasValue && endY.HasValue;

            var curve1 = grids.First().Curve;
            var curve2 = grids.Last().Curve;
            XYZ bestA = curve1.Evaluate(0.5, true);
            XYZ bestB = curve2.Evaluate(0.5, true);
            double bestDist = double.MaxValue;

            for (int i = 0; i <= 100; i++)
            {
                var p = curve1.Evaluate((double)i / 100, true);
                var proj = curve2.Project(p);
                if (proj.Distance < bestDist)
                {
                    bestDist = proj.Distance;
                    bestA = p;
                    bestB = proj.XYZPoint;
                }
            }

            Line dimLine;
            try
            {
                if (explicitLine)
                {
                    var z = bestA.Z;
                    dimLine = Line.CreateBound(
                        new XYZ(startX!.Value, startY!.Value, z),
                        new XYZ(endX!.Value, endY!.Value, z));
                }
                else
                {
                    var shift = XYZ.Zero;
                    if (Math.Abs(offset) > 1e-9)
                    {
                        var tangent = curve1.ComputeDerivatives(0.5, true).BasisX.Normalize();
                        shift = tangent * offset;
                    }
                    dimLine = Line.CreateBound(bestA + shift, bestB + shift);
                }
            }
            catch (Autodesk.Revit.Exceptions.ArgumentsInconsistentException)
            {
                return CommandResponse.Error(cmd.TaskId, explicitLine
                    ? "line_start and line_end are the same point, so the dimension line has no length. Give the two ends different coordinates."
                    : $"Grids {elementIds.First()} and {elementIds.Last()} coincide or cross, so the dimension line between them has no length. Use parallel grids that are apart.").ToJson();
            }

            Dimension dimension;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Create Dimensions", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    var references = new ReferenceArray();
                    foreach (var grid in grids)
                        references.Append(new Reference(grid));

                    dimension = doc.Create.NewDimension(view, dimLine, references);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    return CommandResponse.Error(cmd.TaskId,
                        "The grid references could not be used for a dimension in this view. Use a plan view where all grids are visible and parallel.").ToJson();
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create dimension: {ex.Message}").ToJson();
                }

                var result = t.Commit(() => new
                {
                    dimension_id = ElementIdCompat.ValueOf(dimension.Id),
                    view_id = ElementIdCompat.ValueOf(view!.Id),
                    line = new
                    {
                        start_x = dimLine.GetEndPoint(0).X,
                        start_y = dimLine.GetEndPoint(0).Y,
                        end_x = dimLine.GetEndPoint(1).X,
                        end_y = dimLine.GetEndPoint(1).Y
                    },
                    element_ids = elementIds,
                    dry_run = t.IsDryRun
                });

                resolvedFailures = t.ResolvedFailures;

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                    t.Describe("[DRY-RUN] Dimension validated and rolled back.",
                               "Dimension created successfully."), resolvedFailures).ToJson();
            }
        }
    }
}
