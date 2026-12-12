using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Units;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Handlers.Query
{
    public class GetRoomsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["area"] = UnitKinds.Area
            };

        public override string CommandName => "get_rooms";
        public override string Description => "Retrieves rooms, optionally filtered by level";
        public override string Category => "Query";
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        protected override string ItemsProperty => "rooms";
        protected override string SuccessMessage(int count) => $"Retrieved {count} rooms.";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "level_id", Type = "int", Required = false, Description = "Level element ID to filter rooms by" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"get_rooms\", \"parameters\": {} }",
            "{ \"command\": \"get_rooms\", \"parameters\": { \"level_id\": 3001 } }"
        };

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            int? levelId = HandlerUtilities.GetIntOrNull(parameters, "level_id");

            return new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .Cast<Room>()
                .Where(r => r.Area > 0)
                .Where(r => !levelId.HasValue || ElementIdCompat.ValueOf(r.LevelId) == levelId.Value)
                .OrderBy(r => ElementIdCompat.ValueOf(r.Id))
                .Select(r => (object)new
                {
                    id = ElementIdCompat.ValueOf(r.Id),
                    name = r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? r.Name,
                    number = r.Number,
                    level_id = ElementIdCompat.ValueOf(r.LevelId),
                    area = r.Area
                })
                .ToList();
        }
    }
}
