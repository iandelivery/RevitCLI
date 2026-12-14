using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Views
{
    public class CheckViewportOverlapsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["min_x"] = UnitKinds.Length,
                ["min_y"] = UnitKinds.Length,
                ["max_x"] = UnitKinds.Length,
                ["max_y"] = UnitKinds.Length,
                ["overlap_area"] = UnitKinds.Area
            };

        public override string CommandName => "check_viewport_overlaps";
        public override string Description => "Reports which viewports on a sheet overlap each other, with the overlap rectangle and area in the request units; box overlap does not prove the drawn contents overlap. viewport_count, overlap_count and has_overlaps cover every compared viewport and stay the same on every page; total_count is the full row count";
        public override string Category => "Query";
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        private (int SheetId, ViewSheet Sheet, List<(Viewport Viewport, SheetRect Box)> Boxes)? _check;

        protected override string ItemsProperty => "overlaps";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "sheet_id", Type = "int", Required = true, Description = "Sheet element ID" },
            new CommandParamSchema { Name = "viewport_ids", Type = "int[]", Required = false, Description = "Viewport element IDs to compare (defaults to every viewport on the sheet)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"check_viewport_overlaps\", \"parameters\": { \"sheet_id\": 12345 } }",
            "{ \"command\": \"check_viewport_overlaps\", \"parameters\": { \"sheet_id\": 12345, \"viewport_ids\": [135790, 135791] } }"
        };

        protected override string? PreQuery(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var (check, error) = Resolve(doc, parameters);
            if (check is null)
                return CommandResponse.Error(cmd.TaskId, error!).ToJson();

            _check = check;
            return null;
        }

        protected override IEnumerable<(long Key, object Row)> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            var boxes = _check!.Value.Boxes;
            foreach (var (first, second, overlap) in SheetBoundsCalculator.OverlappingPairs(boxes.Select(b => b.Box).ToList()))
            {
                var viewA = (View?)doc.GetElement(boxes[first].Viewport.ViewId);
                var viewB = (View?)doc.GetElement(boxes[second].Viewport.ViewId);
                var idA = ElementIdCompat.ValueOf(boxes[first].Viewport.Id);
                var idB = ElementIdCompat.ValueOf(boxes[second].Viewport.Id);

                yield return Row(PairKey(idA, idB), new
                {
                    viewport_a = idA,
                    viewport_b = idB,
                    view_name_a = viewA?.Name,
                    view_name_b = viewB?.Name,
                    overlap = SheetViewportHelpers.RectJsonToInternal(overlap),
                    overlap_area = UnitContracts.ToInternal(UnitKinds.Area, "mm2",
                        SheetBoundsCalculator.Area(overlap))
                });
            }
        }

        /// <summary>
        /// Sort key of an overlapping pair: the first viewport id in the
        /// high 32 bits and the second in the low 32, so pairs order by
        /// <c>viewport_a</c>, then <c>viewport_b</c>. Viewport ids are
        /// positive, so the key is unique per pair.
        /// </summary>
        private static long PairKey(long first, long second) => (first << 32) | (uint)second;

        protected override void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<object> allRows, Dictionary<string, object> parameters)
        {
            var check = _check!.Value;

            result["sheet_id"] = check.SheetId;
            result["sheet_number"] = check.Sheet.SheetNumber;
            result["viewport_count"] = check.Boxes.Count;
            result["overlap_count"] = allRows.Count;
            result["has_overlaps"] = allRows.Count > 0;
        }

        protected override string SuccessMessage(Dictionary<string, object> result, int count)
        {
            var overlaps = (int)result["overlap_count"];
            var pairs = overlaps == 1 ? "viewport pair overlaps" : "viewport pairs overlap";
            var message = overlaps == 0
                ? $"No viewport boxes overlap on sheet {result["sheet_number"]}."
                : $"{overlaps} {pairs} on sheet {result["sheet_number"]}.";
            return PagedResultBuilder.WithPageNote(message, count, overlaps, "pairs");
        }

        private static ((int SheetId, ViewSheet Sheet, List<(Viewport Viewport, SheetRect Box)> Boxes)? Check, string? Error)
            Resolve(Document doc, Dictionary<string, object> parameters)
        {
            int? sheetId = HandlerUtilities.GetIntOrNull(parameters, "sheet_id");
            if (!sheetId.HasValue)
                return (null, "Missing 'sheet_id' parameter.");

            var sheet = SheetViewportHelpers.ResolveSheet(doc, sheetId.Value, out var sheetReason);
            if (sheet is null)
                return (null, sheetReason!);

            var viewports = SheetViewportHelpers.GetViewports(doc, sheet);
            var ids = HandlerUtilities.GetIntArrayOrNull(parameters, "viewport_ids");
            if (ids is not null && ids.Length > 0)
            {
                var byId = viewports.ToDictionary(vp => ElementIdCompat.ValueOf(vp.Id));
                foreach (var id in ids.Distinct())
                {
                    if (!byId.ContainsKey(id))
                        return (null, $"Viewport {id} is not on this sheet.");
                }
                viewports = ids.Distinct().Select(id => byId[id]).ToList();
            }

            var boxes = viewports
                .Select(vp => (vp, SheetViewportHelpers.BoxRect(vp)))
                .ToList();

            return ((sheetId.Value, sheet, boxes), null);
        }
    }
}
