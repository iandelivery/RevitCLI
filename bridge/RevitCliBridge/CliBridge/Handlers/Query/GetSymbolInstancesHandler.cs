using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Query
{
    public class GetSymbolInstancesHandler : PaginatedQueryHandler<object>, IViewPolicyCommand, IReadOnlyCommand
    {
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        public override string CommandName => "get_symbol_instances";
        public override string Description => "Retrieves all instances of a specific family symbol";
        public override string Category => "Query";

        private int _symbolId;
        private FamilySymbol? _symbol;
        private ElementId? _viewId;

        protected override string ItemsProperty => "instances";
        protected override string SuccessMessage(int count) =>
            $"Found {count} instance(s) of symbol '{_symbol?.Name}'.";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "symbol_id", Type = "int", Required = true, Description = "FamilySymbol element ID" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID to scope the search" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_symbol_instances\", \"parameters\": { \"symbol_id\": 12345 } }",
            "{ \"command\": \"get_symbol_instances\", \"parameters\": { \"symbol_id\": 12345, \"view_id\": 67890 } }"
        };

        protected override string? PreQuery(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            int? symbolId = HandlerUtilities.GetIntOrNull(parameters, "symbol_id");
            if (symbolId is null)
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: symbol_id.").ToJson();

            var symbolElem = doc.GetElement(ElementIdCompat.FromValue(symbolId.Value));
            if (symbolElem is null)
                return CommandResponse.Error(cmd.TaskId, $"Element with ID {symbolId.Value} not found.").ToJson();

            _symbol = symbolElem as FamilySymbol;
            if (_symbol is null)
                return CommandResponse.Error(cmd.TaskId, $"Element {symbolId.Value} is not a FamilySymbol.").ToJson();

            if (!HandlerUtilities.TryResolveOptionalView(doc, parameters, ViewPolicy.AnyPrintableView,
                    out var view, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, rejection, view, failure,
                    () => $"View '{view!.Name}' ({view.ViewType}) is not a printable view.").ToJson();

            _symbolId = symbolId.Value;
            _viewId = view?.Id;
            return null;
        }

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            var collector = _viewId is not null
                ? new FilteredElementCollector(doc, _viewId)
                : new FilteredElementCollector(doc);

            return collector
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>()
                .Where(i => ElementIdCompat.ValueOf(i.Symbol.Id) == _symbolId)
                .OrderBy(i => ElementIdCompat.ValueOf(i.Id))
                .Select(i => (object)new
                {
                    element_id = ElementIdCompat.ValueOf(i.Id),
                    name = i.Name,
                    category = i.Category?.Name,
                    level_id = i.LevelId is { } levelId
                        ? ElementIdCompat.ValueOf(levelId) : -1
                })
                .ToList();
        }

        protected override void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<object> allRows, Dictionary<string, object> parameters)
        {
            result["symbol_id"] = _symbolId;
            result["symbol_name"] = _symbol?.Name ?? string.Empty;
            result["family_name"] = _symbol?.Family?.Name!;
        }
    }
}
