using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Handlers.Query
{
    public class GetSheetsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        public override string CommandName => "get_sheets";
        public override string Description => "Retrieves all sheets in the active document";
        public override string Category => "Query";

        protected override string ItemsProperty => "sheets";
        protected override string SuccessMessage(int count) => $"Retrieved {count} sheets.";

        protected override CommandParamSchema[] BaseParameters => Array.Empty<CommandParamSchema>();

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_sheets\", \"parameters\": {} }"
        };

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .OrderBy(s => ElementIdCompat.ValueOf(s.Id))
                .Select(s => (object)new
                {
                    id = ElementIdCompat.ValueOf(s.Id),
                    name = s.Name,
                    sheet_number = s.SheetNumber,
                    is_placeholder = s.IsPlaceholder,
                    viewport_count = s.GetAllViewports().Count
                })
                .ToList();
        }
    }
}
