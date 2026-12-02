using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Annotation
{
    public class CreateDetailLinesHandler : DocumentCommandBase
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["start_x"] = UnitKinds.Length,
                ["start_y"] = UnitKinds.Length,
                ["start_z"] = UnitKinds.Length,
                ["end_x"] = UnitKinds.Length,
                ["end_y"] = UnitKinds.Length,
                ["end_z"] = UnitKinds.Length
            };

        public override string CommandName => "create_detail_lines";
        public override string Description => "Draws a polyline of detail lines in a 2D view; Revit projects the points onto the view plane";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "points", Type = "double[]", Required = true, UnitKind = UnitKinds.Length, Description = "Flat array of x, y, z triplets in model space, at least two points; Revit projects them onto the view plane" },
            new CommandParamSchema { Name = "close", Type = "bool", Required = false, Description = "Add a segment from the last point back to the first (default false)" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "Target view (defaults to active view)" },
            new CommandParamSchema { Name = "line_style", Type = "string", Required = false, Description = "Name of a line style in the Lines category (defaults to the view default)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_detail_lines\", \"parameters\": { \"points\": [0, 0, 0, 3000, 0, 0, 3000, 2000, 0], \"close\": true } }",
            "{ \"command\": \"create_detail_lines\", \"parameters\": { \"points\": [0, 0, 0, 1000, 0, 0], \"line_style\": \"Thin Lines\" } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var points = ReadPoints(parameters);
            if (points is null || points.Count < 2)
                return CommandResponse.Error(cmd.TaskId, "points must hold at least two x, y, z triplets.").ToJson();

            bool close = HandlerUtilities.GetBoolOrNull(parameters, "close") ?? false;

            var view = ResolveView(doc, parameters);
            if (view is null || view is View3D || view.IsTemplate || !view.CanBePrinted)
            {
                var name = view is null ? "(not found)" : view.Name;
                return CommandResponse.Error(cmd.TaskId,
                    $"Detail lines cannot be placed in view '{name}'. Use a 2D view.").ToJson();
            }

            GraphicsStyle? style = null;
            var styleName = HandlerUtilities.GetStringOrNull(parameters, "line_style");
            if (!string.IsNullOrWhiteSpace(styleName))
            {
                style = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_Lines)
                    .OfClass(typeof(GraphicsStyle))
                    .Cast<GraphicsStyle>()
                    .FirstOrDefault(g => string.Equals(g.Name, styleName, StringComparison.Ordinal));
                if (style is null)
                    return CommandResponse.Error(cmd.TaskId, $"Line style '{styleName}' not found.").ToJson();
            }

            List<DetailCurve> curves;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Create Detail Lines", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                curves = new List<DetailCurve>();

                try
                {
                    for (int i = 0; i < points.Count - 1; i++)
                        curves.Add(doc.Create.NewDetailCurve(view, Line.CreateBound(points[i], points[i + 1])));

                    if (close && points.Count > 2)
                        curves.Add(doc.Create.NewDetailCurve(view, Line.CreateBound(points[points.Count - 1], points[0])));

                    if (style is not null)
                        foreach (var c in curves)
                            c.LineStyle = style;
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create detail lines: {ex.Message}").ToJson();
                }

                var result = t.Commit(() => new
                {
                    curve_ids = curves.Select(c => ElementIdCompat.ValueOf(c.Id)).ToArray(),
                    count = curves.Count,
                    closed = close,
                    view_id = ElementIdCompat.ValueOf(view.Id),
                    owner_view_id = ElementIdCompat.ValueOf(curves[0].OwnerViewId),
                    segments = curves.Select(c =>
                    {
                        var g = c.GeometryCurve;
                        var a = g.GetEndPoint(0);
                        var b = g.GetEndPoint(1);
                        return new
                        {
                            start_x = a.X,
                            start_y = a.Y,
                            start_z = a.Z,
                            end_x = b.X,
                            end_y = b.Y,
                            end_z = b.Z
                        };
                    }).ToArray(),
                    dry_run = t.IsDryRun
                });

                resolvedFailures = t.ResolvedFailures;

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                    t.Describe("[DRY-RUN] Detail lines validated and rolled back.",
                               "Detail lines created."), resolvedFailures).ToJson();
            }
        }

        private static List<XYZ>? ReadPoints(Dictionary<string, object> parameters)
        {
            if (!parameters.TryGetValue("points", out var raw) || raw is null || raw is string)
                return null;

            if (!(raw is IEnumerable enumerable))
                return null;

            var flat = new List<double>();
            foreach (var item in enumerable)
            {
                try { flat.Add(Convert.ToDouble(item)); }
                catch { return null; }
            }

            if (flat.Count < 6 || flat.Count % 3 != 0)
                return null;

            var points = new List<XYZ>();
            for (int i = 0; i < flat.Count; i += 3)
                points.Add(new XYZ(flat[i], flat[i + 1], flat[i + 2]));
            return points;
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
