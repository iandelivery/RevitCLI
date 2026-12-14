using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Modification
{
    /// <summary>
    /// Sets the selected elements in Revit by element ID list, or reads the
    /// current selection when no ID is given. The read path duplicates
    /// get_selected_elements and is deprecated; data.mode tells the two apart.
    /// </summary>
    public class SelectElementsHandler : PaginatedQueryHandler<object>
    {
        public override string CommandName => "select_elements";
        public override string Description => "Selects elements by ID. Without element_ids, returns the current selection (deprecated read path: use get_selected_elements)";
        public override string Category => "UI";

        protected override string ItemsProperty => "elements";

        protected override string SuccessMessage(Dictionary<string, object> result, int count) =>
            (int)result["total_count"] == 0
                ? "No elements selected."
                : PagedResultBuilder.WithPageNote($"Retrieved {count} selected elements.", count, (int)result["total_count"], "elements");

        protected override void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<object> allRows, Dictionary<string, object> parameters) =>
            result["mode"] = "get";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = false, Description = "Element IDs to select (omit to read the current selection; that read path is deprecated, use get_selected_elements)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"select_elements\", \"parameters\": {} }",
            "{ \"command\": \"select_elements\", \"parameters\": { \"element_ids\": [123, 456, 789] } }"
        };

        protected override string? PreQuery(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var elementIds = HandlerUtilities.GetIntArrayOrNull(parameters, "element_ids");
            if (elementIds is null || elementIds.Length == 0)
                return null;

            return SetSelection(app.ActiveUIDocument!, cmd, elementIds);
        }

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            return app.ActiveUIDocument!.Selection.GetElementIds()
                .OrderBy(id => ElementIdCompat.ValueOf(id))
                .Select(id => doc.GetElement(id))
                .Where(e => e is not null)
                .Select(e => (object)new
                {
                    id = ElementIdCompat.ValueOf(e!.Id),
                    name = e.Name ?? string.Empty,
                    category = e.Category?.Name,
                    class_type = e.GetType().Name
                });
        }

        private static string SetSelection(UIDocument uiDoc, QueuedCommand cmd, int[] elementIds)
        {
            var doc = uiDoc.Document;
            var idsToSelect = new List<ElementId>();

            foreach (var id in elementIds)
            {
                var element = doc.GetElement(ElementIdCompat.FromValue(id));
                if (element is not null)
                {
                    idsToSelect.Add(element.Id);
                }
            }

            if (idsToSelect.Count == 0)
            {
                return CommandResponse.Error(cmd.TaskId, "No valid elements found to select.").ToJson();
            }

            uiDoc.Selection.SetElementIds(idsToSelect);

            var result = new
            {
                mode = "set",
                selected_count = idsToSelect.Count,
                element_ids = idsToSelect.Select(id => ElementIdCompat.ValueOf(id)).ToArray()
            };

            return CommandResponse.Success(cmd.TaskId, result, $"Selected {idsToSelect.Count} elements.").ToJson();
        }
    }
}
