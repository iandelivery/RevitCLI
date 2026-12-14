using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Units;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers.Views
{
    public class CheckSheetBoundsHandler : PaginatedQueryHandler<Dictionary<string, object?>>, IReadOnlyCommand
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["x"] = UnitKinds.Length,
                ["y"] = UnitKinds.Length,
                ["min_x"] = UnitKinds.Length,
                ["min_y"] = UnitKinds.Length,
                ["max_x"] = UnitKinds.Length,
                ["max_y"] = UnitKinds.Length,
                ["left"] = UnitKinds.Length,
                ["right"] = UnitKinds.Length,
                ["top"] = UnitKinds.Length,
                ["bottom"] = UnitKinds.Length
            };

        public override string CommandName => "check_sheet_bounds";
        public override string Description => "Reports whether each viewport on a sheet sits inside the drawable area of the title block. out_of_bounds_count, unmeasured_label_count and all_in_bounds cover every selected viewport and stay the same on every page; total_count is the full row count";
        public override string Category => "Query";
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        private (int SheetId, ViewSheet Sheet, FamilyInstance TitleBlock, SheetRect Region,
            List<Viewport> Viewports, bool IncludeLabel)? _check;

        protected override string ItemsProperty => "viewports";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "sheet_id", Type = "int", Required = true, Description = "Sheet element ID" },
            new CommandParamSchema { Name = "titleblock_id", Type = "int", Required = false, Description = "Title block instance on the sheet (defaults to the sheet's single title block)" },
            new CommandParamSchema { Name = "viewport_ids", Type = "int[]", Required = false, Description = "Viewport element IDs to check (defaults to every viewport on the sheet)" },
            new CommandParamSchema { Name = "margin", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Uniform inset applied to all four edges of the title block box (request length unit, default mm; default 0)", Default = 0 },
            new CommandParamSchema { Name = "margin_left", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Left inset (request length unit, default mm; defaults to margin)" },
            new CommandParamSchema { Name = "margin_right", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Right inset (request length unit, default mm; defaults to margin)" },
            new CommandParamSchema { Name = "margin_top", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Top inset (request length unit, default mm; defaults to margin)" },
            new CommandParamSchema { Name = "margin_bottom", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Bottom inset (request length unit, default mm; defaults to margin)" },
            new CommandParamSchema { Name = "include_label", Type = "bool", Required = false, Description = "Also check the viewport label outline (default true)", Default = true }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"check_sheet_bounds\", \"parameters\": { \"sheet_id\": 12345 } }",
            "{ \"command\": \"check_sheet_bounds\", \"parameters\": { \"sheet_id\": 12345, \"margin\": 10 } }",
            "{ \"command\": \"check_sheet_bounds\", \"parameters\": { \"sheet_id\": 12345, \"margin_left\": 5, \"margin_right\": 40, \"include_label\": false } }"
        };

        protected override string? PreQuery(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var (check, error) = Resolve(doc, parameters);
            if (check is null)
                return CommandResponse.Error(cmd.TaskId, error!).ToJson();

            _check = check;
            return null;
        }

        protected override IEnumerable<Dictionary<string, object?>> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            var check = _check!.Value;
            foreach (var viewport in check.Viewports)
                yield return Measure(doc, check.Region, viewport, check.IncludeLabel);
        }

        protected override void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<Dictionary<string, object?>> allRows, Dictionary<string, object> parameters)
        {
            var check = _check!.Value;
            var outOfBoundsCount = 0;
            var unmeasuredLabelCount = 0;
            foreach (var row in allRows)
            {
                if (!(bool)row["box_in_bounds"]! || (bool?)row["label_in_bounds"] == false)
                    outOfBoundsCount++;
                if (row["label_error"] is not null)
                    unmeasuredLabelCount++;
            }

            result["sheet_id"] = check.SheetId;
            result["sheet_number"] = check.Sheet.SheetNumber;
            result["title_block_id"] = ElementIdCompat.ValueOf(check.TitleBlock.Id);
            result["allowed_region"] = SheetViewportHelpers.RectJsonToInternal(check.Region);
            result["out_of_bounds_count"] = outOfBoundsCount;
            result["unmeasured_label_count"] = unmeasuredLabelCount;
            result["all_in_bounds"] = (object?)SheetBoundsCalculator.Verdict(
                allRows.Count, outOfBoundsCount, unmeasuredLabelCount).AllInBounds!;
        }

        protected override string SuccessMessage(Dictionary<string, object> result, int count)
        {
            var total = (int)result["total_count"];
            var verdict = SheetBoundsCalculator.Verdict(
                total,
                (int)result["out_of_bounds_count"],
                (int)result["unmeasured_label_count"]).Message;
            return PagedResultBuilder.WithPageNote(verdict, count, total, "viewports");
        }

        private static Dictionary<string, object?> Measure(
            Document doc, SheetRect region, Viewport viewport, bool includeLabel)
        {
            var view = (View?)doc.GetElement(viewport.ViewId);
            var box = SheetViewportHelpers.BoxRect(viewport);
            string? labelError = null;
            var label = includeLabel ? SheetViewportHelpers.LabelRect(doc, viewport, out labelError) : null;
            var center = viewport.GetBoxCenter();

            var boxInBounds = SheetBoundsCalculator.Contains(region, box);
            var labelInBounds = SheetBoundsCalculator.LabelInBounds(region, label);
            var overflow = SheetBoundsCalculator.OverflowAgainst(region, box);

            return new Dictionary<string, object?>
            {
                ["viewport_id"] = ElementIdCompat.ValueOf(viewport.Id),
                ["view_id"] = ElementIdCompat.ValueOf(viewport.ViewId),
                ["view_name"] = view?.Name,
                ["center"] = new { x = center.X, y = center.Y },
                ["box"] = SheetViewportHelpers.RectJsonToInternal(box),
                ["label"] = label.HasValue ? SheetViewportHelpers.RectJsonToInternal(label!.Value) : null,
                ["label_error"] = labelError,
                ["box_in_bounds"] = boxInBounds,
                ["label_in_bounds"] = labelInBounds,
                ["overflow"] = new
                {
                    left = overflow.Left.MillimeterToFeet(),
                    right = overflow.Right.MillimeterToFeet(),
                    top = overflow.Top.MillimeterToFeet(),
                    bottom = overflow.Bottom.MillimeterToFeet()
                }
            };
        }

        private static ((int SheetId, ViewSheet Sheet, FamilyInstance TitleBlock, SheetRect Region,
            List<Viewport> Viewports, bool IncludeLabel)? Check, string? Error)
            Resolve(Document doc, Dictionary<string, object> parameters)
        {
            int? sheetId = HandlerUtilities.GetIntOrNull(parameters, "sheet_id");
            if (!sheetId.HasValue)
                return (null, "Missing 'sheet_id' parameter.");

            var sheet = SheetViewportHelpers.ResolveSheet(doc, sheetId.Value, out var sheetReason);
            if (sheet is null)
                return (null, sheetReason!);

            var margin = HandlerUtilities.GetDoubleOrNull(parameters, "margin") ?? 0;
            var marginLeft = HandlerUtilities.GetDoubleOrNull(parameters, "margin_left") ?? margin;
            var marginRight = HandlerUtilities.GetDoubleOrNull(parameters, "margin_right") ?? margin;
            var marginTop = HandlerUtilities.GetDoubleOrNull(parameters, "margin_top") ?? margin;
            var marginBottom = HandlerUtilities.GetDoubleOrNull(parameters, "margin_bottom") ?? margin;

            if (margin < 0 || marginLeft < 0 || marginRight < 0 || marginTop < 0 || marginBottom < 0)
                return (null, "margin must be nonnegative.");

            var titleBlock = ResolveTitleBlock(doc, sheet, HandlerUtilities.GetIntOrNull(parameters, "titleblock_id"), out var tbError);
            if (titleBlock is null)
                return (null, tbError!);

            var bbox = titleBlock.get_BoundingBox(sheet);
            if (bbox is null)
                return (null,
                    $"Title block {ElementIdCompat.ValueOf(titleBlock.Id)} has no geometry to derive bounds from.");

            var region = SheetBoundsCalculator.Shrink(
                SheetViewportHelpers.ToRect(bbox.Min, bbox.Max),
                marginLeft.FeetToMillimeter(), marginRight.FeetToMillimeter(),
                marginTop.FeetToMillimeter(), marginBottom.FeetToMillimeter());

            var viewports = SheetViewportHelpers.GetViewports(doc, sheet);
            var filterError = FilterViewports(parameters, viewports, out var selected);
            if (filterError is not null)
                return (null, filterError);

            var includeLabel = true;
            if (parameters.TryGetValue("include_label", out var rawLabel)
                && !ParamConverter.TryConvertBool(rawLabel, out includeLabel))
                return (null, "'include_label' must be a boolean.");

            return ((sheetId.Value, sheet, titleBlock, region,
                selected.OrderBy(vp => ElementIdCompat.ValueOf(vp.Id)).ToList(), includeLabel), null);
        }

        private static FamilyInstance? ResolveTitleBlock(Document doc, ViewSheet sheet, int? titleblockId, out string? error)
        {
            error = null;

            if (titleblockId.HasValue)
            {
                var titleBlockCategoryId = new ElementId(BuiltInCategory.OST_TitleBlocks);
                var instance = doc.GetElement(ElementIdCompat.FromValue(titleblockId.Value)) as FamilyInstance;
                if (instance is null
                    || instance.Category is null
                    || instance.Category.Id != titleBlockCategoryId
                    || instance.OwnerViewId != sheet.Id)
                {
                    error = $"Element with ID {titleblockId.Value} is not a title block on sheet {sheet.SheetNumber}.";
                    return null;
                }
                return instance;
            }

            var candidates = SheetViewportHelpers.GetTitleBlocks(doc, sheet);
            if (candidates.Count == 0)
            {
                error = $"Sheet {sheet.SheetNumber} has no title block.";
                return null;
            }

            if (candidates.Count > 1)
            {
                var ids = string.Join(", ", candidates.Select(tb => ElementIdCompat.ValueOf(tb.Id)));
                error = $"Sheet {sheet.SheetNumber} has {candidates.Count} title blocks: pass titleblock_id. Candidates: {ids}.";
                return null;
            }

            return candidates[0];
        }

        private static string? FilterViewports(Dictionary<string, object> parameters, List<Viewport> viewports, out List<Viewport> selected)
        {
            selected = viewports;
            var ids = HandlerUtilities.GetIntArrayOrNull(parameters, "viewport_ids");
            if (ids is null || ids.Length == 0)
                return null;

            var byId = viewports.ToDictionary(vp => ElementIdCompat.ValueOf(vp.Id));
            foreach (var id in ids.Distinct())
            {
                if (!byId.ContainsKey(id))
                    return $"Viewport {id} is not on this sheet.";
            }

            selected = ids.Distinct().Select(id => byId[id]).ToList();
            return null;
        }
    }
}
