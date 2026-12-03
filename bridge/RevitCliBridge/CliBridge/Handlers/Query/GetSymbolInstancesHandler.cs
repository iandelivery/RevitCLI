using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Query
{
    public class GetSymbolInstancesHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        public override string CommandName => "get_symbol_instances";
        public override string Description => "Retrieves all instances of a specific family symbol";
        public override string Category => "Query";

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "symbol_id", Type = "int", Required = true, Description = "FamilySymbol element ID" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID to scope the search" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_symbol_instances\", \"parameters\": { \"symbol_id\": 12345 } }",
            "{ \"command\": \"get_symbol_instances\", \"parameters\": { \"symbol_id\": 12345, \"view_id\": 67890 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            int? symbolId = HandlerUtilities.GetIntOrNull(parameters, "symbol_id");
            if (symbolId is null)
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: symbol_id.").ToJson();

            var symbolElem = doc.GetElement(ElementIdCompat.FromValue(symbolId.Value));
            if (symbolElem is null)
                return CommandResponse.Error(cmd.TaskId, $"Element with ID {symbolId.Value} not found.").ToJson();

            var symbol = symbolElem as FamilySymbol;
            if (symbol is null)
                return CommandResponse.Error(cmd.TaskId, $"Element {symbolId.Value} is not a FamilySymbol.").ToJson();

            if (!HandlerUtilities.TryResolveOptionalView(doc, parameters, ViewPolicy.AnyPrintableView,
                    out var view, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, rejection, view, failure,
                    () => $"View '{view!.Name}' ({view.ViewType}) is not a printable view.").ToJson();

            FilteredElementCollector collector;
            if (view is not null)
            {
                collector = new FilteredElementCollector(doc, view.Id);
            }
            else
            {
                collector = new FilteredElementCollector(doc);
            }

            var matched = collector
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>();

            var instances = new List<object>();
            foreach (var inst in matched)
            {
                if (ElementIdCompat.ValueOf(inst.Symbol.Id) == symbolId.Value)
                {
                    instances.Add(new
                    {
                        element_id = ElementIdCompat.ValueOf(inst.Id),
                        name = inst.Name,
                        category = inst.Category?.Name,
                        level_id = inst.LevelId is { } levelId
                            ? ElementIdCompat.ValueOf(levelId) : -1
                    });
                }
            }

            var result = new
            {
                symbol_id = symbolId.Value,
                symbol_name = symbol.Name,
                family_name = symbol.Family?.Name,
                count = instances.Count,
                instances = instances
            };

            return CommandResponse.Success(cmd.TaskId, result,
                $"Found {instances.Count} instance(s) of symbol '{symbol.Name}'.").ToJson();
        }
    }
}
