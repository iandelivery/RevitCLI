using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Handlers;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Tasks;

namespace RevitCliBridge.Handlers.Architecture
{
    public class SetWallsConstraintHandler : DocumentCommandBase
    {
        public override string CommandName => "set_walls_constraint";
        public override string Description => "Sets base and/or top level constraint on multiple walls";
        public override string Category => "Modify";
        public override bool SupportsDryRun => true;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "top_level_id", Type = "int", Required = false, Description = "Top constraint level element ID" },
            new CommandParamSchema { Name = "base_level_id", Type = "int", Required = false, Description = "Base constraint level element ID" },
            new CommandParamSchema { Name = "walls", Type = "int[]", Required = false, Description = "Array of wall element IDs to update" },
            new CommandParamSchema { Name = "category", Type = "string", Required = false, Description = "BuiltInCategory to target all walls of that category" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"set_walls_constraint\", \"parameters\": { \"walls\": [123, 456, 789], \"top_level_id\": 3002 } }",
            "{ \"command\": \"set_walls_constraint\", \"parameters\": { \"base_level_id\": 3001, \"top_level_id\": 3002 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            int? topLevelId = HandlerUtilities.GetIntOrNull(parameters, "top_level_id");
            int? baseLevelId = HandlerUtilities.GetIntOrNull(parameters, "base_level_id");

            if (topLevelId is null && baseLevelId is null)
                return CommandResponse.Error(cmd.TaskId, "At least one of top_level_id or base_level_id is required.").ToJson();

            if (parameters.TryGetValue("walls", out var wallsVal) && wallsVal is not null)
                return HandleBatchWalls(doc, cmd, wallsVal, topLevelId, baseLevelId);

            return HandleAllWalls(doc, cmd, parameters, topLevelId, baseLevelId);
        }

        private string HandleBatchWalls(Document doc, QueuedCommand cmd, object wallsVal, int? topLevelId, int? baseLevelId)
        {
            var wallsList = wallsVal as JArray;
            if (wallsList is null || wallsList.Count == 0)
                return CommandResponse.Error(cmd.TaskId, "Walls array is empty or invalid.").ToJson();

            var wallIds = new List<int>();
            foreach (var wallObj in wallsList)
            {
                if (wallObj is JValue jVal && jVal.Type == JTokenType.Integer)
                {
                    wallIds.Add(jVal.Value<int>());
                }
                else if (wallObj is JObject jObj)
                {
                    int? wallId = HandlerUtilities.GetIntOrNull(jObj.ToObject<Dictionary<string, object>>(), "wall_id");
                    if (wallId is null)
                        return CommandResponse.Error(cmd.TaskId, "Invalid wall entry format.").ToJson();
                    wallIds.Add(wallId.Value);
                }
                else
                {
                    return CommandResponse.Error(cmd.TaskId, "Invalid wall entry format.").ToJson();
                }
            }

            var resultPairs = new List<object>();
            int totalWalls = wallIds.Count;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Set Walls Constraint", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                for (int i = 0; i < wallIds.Count; i++)
                {
                    var wallId = wallIds[i];

                    if ((i + 1) % 10 == 0 || i == totalWalls - 1)
                    {
                        TaskRegistry.SetProgress(cmd.TaskId,
                            (int)((i + 1) / (double)totalWalls * 100),
                            $"Setting constraint {i + 1}/{totalWalls}");
                    }

                    var wall = doc.GetElement(ElementIdCompat.FromValue(wallId)) as Wall;
                    if (wall is null)
                    {
                        resultPairs.Add(new object[] { wallId, false });
                        continue;
                    }

                    bool success = true;

                    if (baseLevelId is not null)
                    {
                        var baseParam = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT);
                        if (baseParam is null || baseParam.IsReadOnly || !baseParam.Set(ElementIdCompat.FromValue(baseLevelId.Value)))
                            success = false;
                    }

                    if (topLevelId is not null && success)
                    {
                        var topParam = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE);
                        if (topParam is null || !topParam.Set(ElementIdCompat.FromValue(topLevelId.Value)))
                            success = false;
                    }

                    resultPairs.Add(new object[] { wallId, success });
                }

                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            var result = BuildResult(resultPairs, topLevelId, baseLevelId);

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                $"Processed {resultPairs.Count} wall constraints.", resolvedFailures).ToJson();
        }

        private string HandleAllWalls(Document doc, QueuedCommand cmd, Dictionary<string, object> parameters, int? topLevelId, int? baseLevelId)
        {
            string? category = parameters.TryGetValue("category", out var catVal) ? catVal?.ToString() : null;

            var filter = new ElementClassFilter(typeof(Wall));
            var collector = new FilteredElementCollector(doc).WherePasses(filter);

            if (!string.IsNullOrEmpty(category))
            {
                var bic = GetBuiltInCategory(category);
                if (bic == BuiltInCategory.INVALID)
                    return CommandResponse.Error(cmd.TaskId, $"Unknown category: '{category}'. Supported: OST_Walls, OST_CurtainWallPanels").ToJson();
                var catFilter = new ElementCategoryFilter(bic);
                collector = collector.WherePasses(catFilter);
            }

            var walls = collector.ToElements();
            var resultPairs = new List<object>();
            int totalWalls = walls.Count;
            int processedCount = 0;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Set All Walls Constraint", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                foreach (Element elem in walls)
                {
                    var wall = elem as Wall;
                    if (wall is null) continue;

                    processedCount++;
                    if (processedCount % 10 == 0 || processedCount == totalWalls)
                    {
                        TaskRegistry.SetProgress(cmd.TaskId,
                            (int)(processedCount / (double)totalWalls * 100),
                            $"Setting constraint {processedCount}/{totalWalls}");
                    }

                    bool success = true;

                    if (baseLevelId is not null)
                    {
                        var baseParam = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT);
                        if (baseParam is null || baseParam.IsReadOnly || !baseParam.Set(ElementIdCompat.FromValue(baseLevelId.Value)))
                            success = false;
                    }

                    if (topLevelId is not null && success)
                    {
                        var topParam = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE);
                        if (topParam is null || !topParam.Set(ElementIdCompat.FromValue(topLevelId.Value)))
                            success = false;
                    }

                    resultPairs.Add(new object[] { ElementIdCompat.ValueOf(wall.Id), success });
                }

                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            var result = BuildResult(resultPairs, topLevelId, baseLevelId);

            var messages = new List<string>();
            if (baseLevelId is not null) messages.Add($"base constraint to level {baseLevelId}");
            if (topLevelId is not null) messages.Add($"top constraint to level {topLevelId}");

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                $"Set {string.Join(" and ", messages)} for {resultPairs.Count} walls.", resolvedFailures).ToJson();
        }

        private object BuildResult(List<object> resultPairs, int? topLevelId, int? baseLevelId)
        {
            var result = new Dictionary<string, object>
            {
                ["results"] = resultPairs
            };

            if (topLevelId is not null)
                result["top_level_id"] = topLevelId.Value;

            if (baseLevelId is not null)
                result["base_level_id"] = baseLevelId.Value;

            return result;
        }

        private BuiltInCategory GetBuiltInCategory(string? category)
        {
            return category switch
            {
                "OST_Walls" => BuiltInCategory.OST_Walls,
                "OST_CurtainWallPanels" => BuiltInCategory.OST_CurtainWallPanels,
                _ => BuiltInCategory.INVALID
            };
        }
    }
}
