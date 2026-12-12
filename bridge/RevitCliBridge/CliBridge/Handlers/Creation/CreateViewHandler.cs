using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Handlers.Creation
{
    public class CreateViewHandler : DocumentCommandBase
    {
        public override string CommandName => "create_view";
        public override string Description => "Creates a new view (plan, section, ceiling plan, structural plan, area plan, or 3D)";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "type", Type = "string", Required = true, Description = "View type to create", EnumValues = new[] { "plan", "ceiling_plan", "structural_plan", "area_plan", "section", "3d" } },
            new CommandParamSchema { Name = "level_id", Type = "int", Required = false, Description = "Level element ID (required for plan/section views)" },
            new CommandParamSchema { Name = "name", Type = "string", Required = false, Description = "View name" },
            new CommandParamSchema { Name = "template_id", Type = "int", Required = false, Description = "View template element ID to apply" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_view\", \"parameters\": { \"type\": \"plan\", \"level_id\": 3001, \"name\": \"Level 1 - Floor Plan\" } }",
            "{ \"command\": \"create_view\", \"parameters\": { \"type\": \"3d\", \"name\": \"3D View 1\" } }",
            "{ \"command\": \"create_view\", \"parameters\": { \"type\": \"section\", \"level_id\": 3001 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            string? viewType = HandlerUtilities.GetStringOrNull(parameters, "type")?.ToLower();
            string? viewName = HandlerUtilities.GetStringOrNull(parameters, "name");
            int? templateId = HandlerUtilities.GetIntOrNull(parameters, "template_id");

            if (string.IsNullOrEmpty(viewType))
                return CommandResponse.Error(cmd.TaskId, "Missing 'type' parameter. Supported: plan, section, ceiling_plan, structural_plan, area_plan, 3d.").ToJson();

            View? newView = null;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Create View", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    switch (viewType)
                    {
                        case "plan":
                        case "floorplan":
                            newView = CreateFloorPlanView(doc, parameters);
                            break;

                        case "ceiling_plan":
                        case "ceilingplan":
                            newView = CreateCeilingPlanView(doc, parameters);
                            break;

                        case "structural_plan":
                        case "structuralplan":
                            newView = CreateStructuralPlanView(doc, parameters);
                            break;

                        case "area_plan":
                        case "areaplan":
                            newView = CreateAreaPlanView(doc, parameters);
                            break;

                        case "section":
                            newView = CreateSectionView(doc, parameters);
                            break;

                        case "3d":
                            newView = Create3DView(doc);
                            break;

                        default:
                            return CommandResponse.Error(cmd.TaskId,
                                $"Unsupported view type: '{viewType}'. Supported: plan, ceiling_plan, structural_plan, area_plan, section, 3d.").ToJson();
                    }
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create view: {ex.Message}").ToJson();
                }

                if (newView is null)
                    return CommandResponse.Error(cmd.TaskId, "Failed to create view. Check level_id and view type.").ToJson();

                if (!string.IsNullOrEmpty(viewName))
                {
                    try
                    {
                        newView.Name = viewName;
                    }
                    catch
                    {
                    }
                }

                if (templateId.HasValue && templateId.Value > 0)
                {
                    var tplElement = doc.GetElement(ElementIdCompat.FromValue(templateId.Value));
                    if (!(tplElement is View tplView && tplView.IsTemplate))
                        return CommandResponse.Error(cmd.TaskId,
                            $"Element with ID {templateId.Value} is not a view template.").ToJson();
                    newView.ViewTemplateId = tplView.Id;
                }

                var result = t.Commit(() => new
                {
                    element_id = ElementIdCompat.ValueOf(newView.Id),
                    name = newView.Name,
                    view_type = newView.ViewType.ToString(),
                    dry_run = t.IsDryRun
                });

                resolvedFailures = t.ResolvedFailures;

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                    t.Describe("[DRY-RUN] View validated and rolled back.",
                               "View created successfully."), resolvedFailures).ToJson();
            }
        }

        private static ViewFamilyType? FindViewFamilyType(Document doc, ViewFamily family)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(x => x.ViewFamily == family);
        }

        private static Level? RequireLevel(Document doc, Dictionary<string, object> parameters)
        {
            int? levelId = HandlerUtilities.GetIntOrNull(parameters, "level_id");
            if (!levelId.HasValue)
                return null;

            return doc.GetElement(ElementIdCompat.FromValue(levelId.Value)) as Level;
        }

        private View? CreateFloorPlanView(Document doc, Dictionary<string, object> parameters)
        {
            var level = RequireLevel(doc, parameters);
            var viewType = FindViewFamilyType(doc, ViewFamily.FloorPlan);
            if (level is null || viewType is null)
                return null;

            return ViewPlan.Create(doc, viewType.Id, level.Id);
        }

        private View? CreateCeilingPlanView(Document doc, Dictionary<string, object> parameters)
        {
            var level = RequireLevel(doc, parameters);
            var viewType = FindViewFamilyType(doc, ViewFamily.CeilingPlan);
            if (level is null || viewType is null)
                return null;

            return ViewPlan.Create(doc, viewType.Id, level.Id);
        }

        private View? CreateStructuralPlanView(Document doc, Dictionary<string, object> parameters)
        {
            var level = RequireLevel(doc, parameters);
            var viewType = FindViewFamilyType(doc, ViewFamily.StructuralPlan);
            if (level is null || viewType is null)
                return null;

            return ViewPlan.Create(doc, viewType.Id, level.Id);
        }

        private View? CreateAreaPlanView(Document doc, Dictionary<string, object> parameters)
        {
            var level = RequireLevel(doc, parameters);
            var viewType = FindViewFamilyType(doc, ViewFamily.AreaPlan);
            if (level is null || viewType is null)
                return null;

            return ViewPlan.Create(doc, viewType.Id, level.Id);
        }

        private View? CreateSectionView(Document doc, Dictionary<string, object> parameters)
        {
            var level = RequireLevel(doc, parameters);
            var viewType = FindViewFamilyType(doc, ViewFamily.Section);
            if (level is null || viewType is null)
                return null;

            double elevation = level.Elevation;
            var bb = doc.ActiveView?.get_BoundingBox(null) ?? ComputeModelBounds(doc);
            double minX = bb is not null ? bb.Min.X : 0;
            double maxX = bb is not null ? bb.Max.X : 100;
            double minY = bb is not null ? bb.Min.Y : 0;
            double maxY = bb is not null ? bb.Max.Y : 100;

            var box = new BoundingBoxXYZ
            {
                Min = new XYZ(minX, minY, elevation - 10),
                Max = new XYZ(maxX, maxY, elevation + 30)
            };

            return ViewSection.CreateSection(doc, viewType.Id, box);
        }

        private static BoundingBoxXYZ? ComputeModelBounds(Document doc)
        {
            XYZ? min = null;
            XYZ? max = null;
            foreach (Element element in new FilteredElementCollector(doc)
                         .WhereElementIsNotElementType()
                         .WhereElementIsViewIndependent())
            {
                var box = element.get_BoundingBox(null);
                if (box is null)
                    continue;

                min = min is null ? box.Min : new XYZ(Math.Min(min.X, box.Min.X), Math.Min(min.Y, box.Min.Y), Math.Min(min.Z, box.Min.Z));
                max = max is null ? box.Max : new XYZ(Math.Max(max.X, box.Max.X), Math.Max(max.Y, box.Max.Y), Math.Max(max.Z, box.Max.Z));
            }

            return min is null || max is null ? null : new BoundingBoxXYZ { Min = min, Max = max };
        }

        private View Create3DView(Document doc)
        {
            var viewType = FindViewFamilyType(doc, ViewFamily.ThreeDimensional);
            if (viewType is null)
                throw new InvalidOperationException("No 3D view family type found.");

            return View3D.CreateIsometric(doc, viewType.Id);
        }
    }
}
