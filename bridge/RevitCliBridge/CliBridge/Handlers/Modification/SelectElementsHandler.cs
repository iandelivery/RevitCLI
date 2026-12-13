using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Modification
{
    /// <summary>
    /// Gets or sets the selected elements in Revit.
    /// Supports retrieving current selection or setting selection by element ID list.
    /// </summary>
    public class SelectElementsHandler : PaginatedQueryHandler<object>
    {
        public override string CommandName => "select_elements";
        public override string Description => "Gets or sets the selected elements in Revit";
        public override string Category => "UI";

        protected override string ItemsProperty => "elements";

        protected override string SuccessMessage(Dictionary<string, object> result, int count) =>
            (int)result["total_count"] == 0 ? "No elements selected." : $"Retrieved {count} selected elements.";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = false, Description = "Element IDs to select (omit to get current selection)" }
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
                selected_count = idsToSelect.Count,
                element_ids = idsToSelect.Select(id => ElementIdCompat.ValueOf(id)).ToArray()
            };

            return CommandResponse.Success(cmd.TaskId, result, $"Selected {idsToSelect.Count} elements.").ToJson();
        }
    }
}
