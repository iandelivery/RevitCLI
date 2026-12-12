using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Query
{
    public class GetSelectedElementsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        public override string CommandName => "get_selected_elements";
        public override string Description => "Gets the currently selected elements in Revit";
        public override string Category => "Query";

        protected override string ItemsProperty => "elements";
        protected override string SuccessMessage(int count) =>
            count == 0 ? "No elements selected." : $"Retrieved {count} selected elements.";

        protected override CommandParamSchema[] BaseParameters => Array.Empty<CommandParamSchema>();

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_selected_elements\", \"parameters\": {} }"
        };

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            var selectedIds = app.ActiveUIDocument?.Selection.GetElementIds() ?? new HashSet<ElementId>();

            return selectedIds
                .OrderBy(id => ElementIdCompat.ValueOf(id))
                .Select(id => doc.GetElement(id))
                .Where(e => e is not null)
                .Select(e => (object)new
                {
                    id = ElementIdCompat.ValueOf(e!.Id),
                    name = e.Name ?? string.Empty,
                    category = e.Category?.Name,
                    class_type = e.GetType().Name
                })
                .ToList();
        }
    }
}
