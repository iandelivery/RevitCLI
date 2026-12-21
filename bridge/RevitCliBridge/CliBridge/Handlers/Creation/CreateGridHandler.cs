using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Handlers;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Creation
{
    public class CreateGridHandler : DocumentCommandBase
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["start_x"] = UnitKinds.Length,
                ["start_y"] = UnitKinds.Length,
                ["end_x"] = UnitKinds.Length,
                ["end_y"] = UnitKinds.Length
            };

        public override string CommandName => "create_grid";
        public override string Description => "Creates a grid line between two points";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "start_x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Start X coordinate (request length unit, default mm)" },
            new CommandParamSchema { Name = "start_y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Start Y coordinate (request length unit, default mm)" },
            new CommandParamSchema { Name = "end_x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "End X coordinate (request length unit, default mm)" },
            new CommandParamSchema { Name = "end_y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "End Y coordinate (request length unit, default mm)" },
            new CommandParamSchema { Name = "name", Type = "string", Required = true, Description = "Grid name/label (e.g. 'A', '1')" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_grid\", \"parameters\": { \"start_x\": 0, \"start_y\": -5000, \"end_x\": 0, \"end_y\": 20000, \"name\": \"A\" } }",
            "{ \"command\": \"create_grid\", \"parameters\": { \"start_x\": -5000, \"start_y\": 0, \"end_x\": 20000, \"end_y\": 0, \"name\": \"1\" } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            double? startX = HandlerUtilities.GetDoubleOrNull(parameters, "start_x");
            double? startY = HandlerUtilities.GetDoubleOrNull(parameters, "start_y");
            double? endX = HandlerUtilities.GetDoubleOrNull(parameters, "end_x");
            double? endY = HandlerUtilities.GetDoubleOrNull(parameters, "end_y");
            string? gridName = HandlerUtilities.GetStringOrNull(parameters, "name");

            if (startX is null || startY is null || endX is null || endY is null)
                return CommandResponse.Error(cmd.TaskId,
                    "Missing required parameters: start_x, start_y, end_x, end_y.").ToJson();

            if (string.IsNullOrWhiteSpace(gridName))
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: name.").ToJson();

            if (GeometryPointGuard.CoincidentError(cmd.TaskId, startX.Value, startY.Value, endX.Value, endY.Value) is { } coincident)
                return coincident.ToJson();

            using (var t = new DryRunTransaction(doc, "CLI Create Grid", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                var start = new XYZ(startX.Value, startY.Value, 0);
                var end = new XYZ(endX.Value, endY.Value, 0);

                Line line;
                try
                {
                    line = Line.CreateBound(start, end);
                }
                catch (Exception ex) when (ex.GetType().Name == "ArgumentsInconsistentException")
                {
                    return CommandResponse.Error(cmd.TaskId,
                        GeometryPointGuard.CoincidentError(cmd.TaskId, startX.Value, startY.Value, endX.Value, endY.Value)?.Message
                        ?? ex.Message).ToJson();
                }

                var grid = Grid.Create(doc, line);
                grid.Name = gridName;

                var result = t.Commit(() => new
                {
                    element_id = ElementIdCompat.ValueOf(grid.Id),
                    name = grid.Name,
                    start_x = startX,
                    start_y = startY,
                    end_x = endX,
                    end_y = endY
                });

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result, "Grid created successfully.", t.ResolvedFailures).ToJson();
            }
        }
    }
}
