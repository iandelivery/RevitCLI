using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Annotation
{
    public class CreateFilledRegionHandler : DocumentCommandBase
    {
        public override string CommandName => "create_filled_region";
        public override string Description => "Creates a filled region from closed loops of points in a 2D view; the handler closes each loop";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds =>
            new Dictionary<string, string>();

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "loops", Type = "object", Required = true, Description = "Array of loops; each loop is an array of [x, y, z] points in model coordinates. Nested arrays are not parsed by the dynamic flags — pass them with raw -j" },
            new CommandParamSchema { Name = "type_id", Type = "int", Required = false, Description = "FilledRegionType element ID (defaults to the first filled region type)" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "Target view (defaults to active view)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_filled_region\", \"parameters\": { \"loops\": [[[0, 0, 0], [4000, 0, 0], [2000, 3000, 0]]] } }",
            "{ \"command\": \"create_filled_region\", \"parameters\": { \"loops\": [[[0, 0, 0], [4000, 0, 0], [4000, 3000, 0], [0, 3000, 0]], [[1000, 1000, 0], [3000, 1000, 0], [3000, 2000, 0], [1000, 2000, 0]]] } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            if (!parameters.TryGetValue("loops", out var rawLoops))
                return CommandResponse.Error(cmd.TaskId, "loops is required.").ToJson();

            var parseError = TryParseLoops(rawLoops, out var loops);
            if (parseError is not null)
                return CommandResponse.Error(cmd.TaskId, parseError).ToJson();

            ElementId? typeId;
            if (HandlerUtilities.GetIntOrNull(parameters, "type_id") is int typeIdValue)
            {
                var typeElement = doc.GetElement(ElementIdCompat.FromValue(typeIdValue));
                if (!(typeElement is FilledRegionType))
                    return CommandResponse.Error(cmd.TaskId, $"Element {typeIdValue} is not a filled region type.").ToJson();
                typeId = typeElement.Id;
            }
            else
            {
                typeId = new FilteredElementCollector(doc)
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>()
                    .Select(t => t.Id)
                    .FirstOrDefault();
                if (typeId is null)
                    return CommandResponse.Error(cmd.TaskId, "No filled region type exists in the document.").ToJson();
            }

            var view = ResolveView(doc, parameters);
            if (view is null || view is View3D || view.IsTemplate || !view.CanBePrinted)
            {
                var name = view is null ? "(not found)" : view.Name;
                return CommandResponse.Error(cmd.TaskId,
                    $"Filled regions cannot be placed in view '{name}'. Use a 2D view.").ToJson();
            }

            FilledRegion region;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Create Filled Region", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    region = FilledRegion.Create(doc, typeId, view.Id, loops);
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create filled region: {ex.Message}").ToJson();
                }

                var result = t.Commit(() => new
                {
                    filled_region_id = ElementIdCompat.ValueOf(region.Id),
                    is_masking = region.IsMasking,
                    boundary_count = region.GetBoundaries().Count,
                    view_id = ElementIdCompat.ValueOf(view.Id),
                    owner_view_id = ElementIdCompat.ValueOf(region.OwnerViewId),
                    dry_run = t.IsDryRun
                });

                resolvedFailures = t.ResolvedFailures;

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                    t.Describe("[DRY-RUN] Filled region validated and rolled back.",
                               "Filled region created."), resolvedFailures).ToJson();
            }
        }

        private static string? TryParseLoops(object raw, out List<CurveLoop> loops)
        {
            loops = new List<CurveLoop>();

            IEnumerable? outer = raw switch
            {
                JArray array => array,
                List<object> list => list,
                object[] elements => elements,
                _ => null
            };
            if (outer is null)
                return "'loops' must be an array of loops.";

            int loopIndex = 0;
            foreach (var loopEntry in outer)
            {
                IEnumerable? points = loopEntry switch
                {
                    JArray array => array,
                    List<object> list => list,
                    object[] elements => elements,
                    _ => null
                };
                if (points is null)
                    return $"Loop {loopIndex} must be an array of [x, y, z] points.";

                var xyz = new List<XYZ>();
                foreach (var pointEntry in points)
                {
                    IEnumerable? coords = pointEntry switch
                    {
                        JArray array => array,
                        List<object> list => list,
                        object[] elements => elements,
                        _ => null
                    };
                    if (coords is null)
                        return $"Loop {loopIndex} holds a point that is not an [x, y, z] array.";

                    var values = new double[3];
                    int i = 0;
                    foreach (var coord in coords)
                    {
                        if (i > 2 || !TryToDouble(coord, out values[i]))
                            return $"Loop {loopIndex} holds a point whose coordinates are not numeric.";
                        i++;
                    }
                    if (i != 3)
                        return $"Loop {loopIndex} holds a point that is not an [x, y, z] array.";

                    xyz.Add(new XYZ(values[0], values[1], values[2]));
                }

                if (xyz.Count < 3)
                    return $"Each loop needs at least three points. Loop {loopIndex} has {xyz.Count}.";

                var lines = new List<Curve>();
                for (int i = 0; i < xyz.Count - 1; i++)
                    lines.Add(Line.CreateBound(xyz[i], xyz[i + 1]));
                lines.Add(Line.CreateBound(xyz[xyz.Count - 1], xyz[0]));

                loops.Add(CurveLoop.Create(lines));
                loopIndex++;
            }

            if (loops.Count == 0)
                return "'loops' must hold at least one loop.";

            return null;
        }

        private static bool TryToDouble(object value, out double result)
        {
            try { result = Convert.ToDouble(value); return true; }
            catch { result = 0; return false; }
        }

        private static View? ResolveView(Document doc, Dictionary<string, object> parameters)
        {
            int? viewId = HandlerUtilities.GetIntOrNull(parameters, "view_id");
            if (viewId is not null)
            {
                var viewElem = doc.GetElement(ElementIdCompat.FromValue(viewId.Value));
                if (viewElem is View v && !v.IsTemplate)
                    return v;
                return null;
            }

            return doc.ActiveView;
        }
    }
}
