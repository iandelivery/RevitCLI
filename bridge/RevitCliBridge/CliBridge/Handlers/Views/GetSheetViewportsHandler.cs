using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Views
{
    public class GetSheetViewportsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["x"] = UnitKinds.Length,
                ["y"] = UnitKinds.Length,
                ["min_x"] = UnitKinds.Length,
                ["min_y"] = UnitKinds.Length,
                ["max_x"] = UnitKinds.Length,
                ["max_y"] = UnitKinds.Length
            };

        public override string CommandName => "get_sheet_viewports";
        public override string Description => "Lists the viewports placed on a sheet with their box and label outlines in the request length unit (default mm)";
        public override string Category => "Query";
        public override string[] Aliases => new[] { "list_sheet_viewports" };
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        private ViewSheet? _sheet;

        protected override string ItemsProperty => "viewports";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "sheet_id", Type = "int", Required = true, Description = "Sheet element ID" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_sheet_viewports\", \"parameters\": { \"sheet_id\": 12345 } }"
        };

        protected override string? PreQuery(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var sheetId = HandlerUtilities.GetIntOrNull(parameters, "sheet_id");
            if (!sheetId.HasValue)
                return CommandResponse.Error(cmd.TaskId, "Missing 'sheet_id' parameter.").ToJson();

            var sheet = SheetViewportHelpers.ResolveSheet(doc, sheetId.Value, out var reason);
            if (sheet is null)
                return CommandResponse.Error(cmd.TaskId, reason!).ToJson();

            _sheet = sheet;
            return null;
        }

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            return SheetViewportHelpers.GetViewports(doc, _sheet!)
                .OrderBy(vp => ElementIdCompat.ValueOf(vp.Id))
                .Select(vp =>
                {
                    var view = (View?)doc.GetElement(vp.ViewId);
                    var center = vp.GetBoxCenter();
                    var label = SheetViewportHelpers.LabelRect(doc, vp, out _);
                    return (object)new
                    {
                        viewport_id = ElementIdCompat.ValueOf(vp.Id),
                        view_id = ElementIdCompat.ValueOf(vp.ViewId),
                        view_name = view?.Name,
                        view_type = view?.ViewType.ToString(),
                        pinned = vp.Pinned,
                        center = new { x = center.X, y = center.Y },
                        box = SheetViewportHelpers.RectJsonToInternal(SheetViewportHelpers.BoxRect(vp)),
                        label = label.HasValue ? SheetViewportHelpers.RectJsonToInternal(label!.Value) : null
                    };
                });
        }

        protected override void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<object> allRows, Dictionary<string, object> parameters)
        {
            result["sheet_id"] = HandlerUtilities.GetIntOrNull(parameters, "sheet_id")!.Value;
            result["sheet_number"] = _sheet!.SheetNumber;
        }

        protected override string SuccessMessage(Dictionary<string, object> result, int count) =>
            $"Retrieved {count} viewports from sheet {result["sheet_number"]}.";
    }
}
