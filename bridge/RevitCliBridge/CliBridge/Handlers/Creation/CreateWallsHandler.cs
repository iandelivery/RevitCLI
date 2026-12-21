using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Handlers;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;
using RevitCliBridge.Tasks;

namespace RevitCliBridge.Handlers.Creation
{
    public class CreateWallsHandler : DocumentCommandBase
    {
        public override string CommandName => "create_walls";
        public override string Description => "Creates multiple walls in a single transaction from an array of wall definitions";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema
            {
                Name = "walls", Type = "object", Required = true, UnitKind = UnitKinds.Length, Description = "Array of wall definitions",
                Properties = new[]
                {
                    new CommandParamSchema { Name = "start_x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Start X (request length unit, default mm)" },
                    new CommandParamSchema { Name = "start_y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Start Y (request length unit, default mm)" },
                    new CommandParamSchema { Name = "end_x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "End X (request length unit, default mm)" },
                    new CommandParamSchema { Name = "end_y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "End Y (request length unit, default mm)" },
                    new CommandParamSchema { Name = "level_id", Type = "int", Required = true, Description = "Level element ID" },
                    new CommandParamSchema { Name = "height", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Wall height (request length unit; omit for the wall type height)" }
                }
            }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_walls\", \"parameters\": { \"walls\": [ { \"start_x\": 0, \"start_y\": 0, \"end_x\": 5000, \"end_y\": 0, \"level_id\": 3001 }, { \"start_x\": 5000, \"start_y\": 0, \"end_x\": 5000, \"end_y\": 4000, \"level_id\": 3001 } ] } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            if (!parameters.TryGetValue("walls", out var wallsVal) || wallsVal is null)
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: walls.").ToJson();

            var wallsList = wallsVal as JArray;
            if (wallsList is null || wallsList.Count == 0)
                return CommandResponse.Error(cmd.TaskId, "Walls array is empty or invalid.").ToJson();

            var wallEntries = new List<WallItem>();
            foreach (var wallObj in wallsList)
            {
                var wallDict = wallObj as JObject;
                if (wallDict is null)
                    return CommandResponse.Error(cmd.TaskId, "Invalid wall entry format.").ToJson();

                double? startX = wallDict.TryGetValue("start_x", out var sx) ? (double?)sx : null;
                double? startY = wallDict.TryGetValue("start_y", out var sy) ? (double?)sy : null;
                double? endX = wallDict.TryGetValue("end_x", out var ex) ? (double?)ex : null;
                double? endY = wallDict.TryGetValue("end_y", out var ey) ? (double?)ey : null;
                int? levelId = wallDict.TryGetValue("level_id", out var lid) ? (int?)lid : null;
                double? height = wallDict.TryGetValue("height", out var h) ? (double?)h : null;

                if (startX is null || startY is null || endX is null || endY is null || levelId is null)
                    return CommandResponse.Error(cmd.TaskId,
                        $"Missing required fields in wall entry. Required: start_x, start_y, end_x, end_y, level_id.").ToJson();

                wallEntries.Add(new WallItem
                {
                    StartX = startX.Value,
                    StartY = startY.Value,
                    EndX = endX.Value,
                    EndY = endY.Value,
                    LevelId = levelId.Value,
                    Height = height
                });
            }

            var resultPairs = new List<object>();
            int totalWalls = wallEntries.Count;

            using (var t = new DryRunTransaction(doc, "CLI Create Walls", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                for (int i = 0; i < wallEntries.Count; i++)
                {
                    var entry = wallEntries[i];

                    TaskRegistry.SetProgress(cmd.TaskId,
                        (int)((i + 1) / (double)totalWalls * 100),
                        $"Creating wall {i + 1}/{totalWalls}");

                    var start = new XYZ(entry.StartX, entry.StartY, 0);
                    var end = new XYZ(entry.EndX, entry.EndY, 0);

                    if (GeometryPointGuard.CoincidentError(cmd.TaskId, entry.StartX, entry.StartY, entry.EndX, entry.EndY) is { } coincident)
                        return CommandResponse.Error(cmd.TaskId, $"Wall {i + 1}: {coincident.Message}").ToJson();

                    Line line;
                    try
                    {
                        line = Line.CreateBound(start, end);
                    }
                    catch (Exception ex) when (ex.GetType().Name == "ArgumentsInconsistentException")
                    {
                        return CommandResponse.Error(cmd.TaskId,
                            $"Wall {i + 1}: "
                            + (GeometryPointGuard.CoincidentError(cmd.TaskId, entry.StartX, entry.StartY, entry.EndX, entry.EndY)?.Message
                                ?? ex.Message)).ToJson();
                    }

                    var wall = Wall.Create(
                        doc,
                        line,
                        ElementIdCompat.FromValue(entry.LevelId),
                        false);

                    if (entry.Height is > 0)
                    {
                        var heightParam = wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM);
                        if (heightParam != null && !heightParam.IsReadOnly)
                        {
                            heightParam.Set(entry.Height.Value);
                        }
                    }

                    resultPairs.Add(new object[] { ElementIdCompat.ValueOf(wall.Id), entry.LevelId });
                }

                t.Commit();

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, resultPairs,
                    $"Created {resultPairs.Count} walls.", t.ResolvedFailures).ToJson();
            }
        }

        private sealed class WallItem
        {
            public double StartX { get; set; }
            public double StartY { get; set; }
            public double EndX { get; set; }
            public double EndY { get; set; }
            public int LevelId { get; set; }
            public double? Height { get; set; }
        }
    }
}
