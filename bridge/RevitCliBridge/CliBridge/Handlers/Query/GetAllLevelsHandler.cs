using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Handlers.Query
{
    public class GetAllLevelsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        public override string CommandName => "get_levels";
        public override string Description => "Retrieves all levels in the active document";
        public override string Category => "Query";

        protected override string ItemsProperty => "levels";
        protected override string SuccessMessage(int count) => $"Retrieved {count} levels.";

        protected override CommandParamSchema[] BaseParameters => Array.Empty<CommandParamSchema>();

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_levels\", \"parameters\": {} }"
        };

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => ElementIdCompat.ValueOf(l.Id))
                .Select(l => (object)new { id = ElementIdCompat.ValueOf(l.Id), name = l.Name, elevation = l.Elevation })
                .ToList();
        }
    }
}
