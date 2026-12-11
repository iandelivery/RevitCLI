using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Handlers.Views
{
    public class TagRoomsHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public override string CommandName => "tag_rooms";
        public override string Description => "Tags rooms in a view";
        public override string Category => "Modify";
        public override bool SupportsDryRun => true;
        public ViewPolicy ViewPolicy => ViewPolicy.Annotation2DWithSheet;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID (defaults to active view). Without room_ids, only the rooms visible in this view are tagged" },
            new CommandParamSchema { Name = "tag_type_id", Type = "int", Required = false, Description = "RoomTagType element ID (uses default if omitted)" },
            new CommandParamSchema { Name = "room_ids", Type = "int[]", Required = false, Description = "Room element IDs to tag (overrides the view-scoped default set)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"tag_rooms\", \"parameters\": {} }",
            "{ \"command\": \"tag_rooms\", \"parameters\": { \"view_id\": 12345 } }",
            "{ \"command\": \"tag_rooms\", \"parameters\": { \"view_id\": 12345, \"tag_type_id\": 67890 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            var uiDoc = app.ActiveUIDocument;
            if (uiDoc is null)
                return CommandResponse.Error(cmd.TaskId, "No active UI document.").ToJson();

            var roomIds = HandlerUtilities.GetIntArrayOrNull(parameters, "room_ids");
            int? tagTypeId = HandlerUtilities.GetIntOrNull(parameters, "tag_type_id");

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy, out var activeView, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy, rejection, activeView, failure,
                    () => $"Room tags cannot be placed in view '{activeView!.Name}' ({activeView.ViewType}).").ToJson();

            var rooms = ResolveRooms(doc, activeView!, roomIds);
            if (rooms.Count == 0)
                return CommandResponse.Error(cmd.TaskId, "No rooms found to tag.").ToJson();

            FamilySymbol? tagType = null;
            if (tagTypeId.HasValue)
            {
                tagType = doc.GetElement(ElementIdCompat.FromValue(tagTypeId.Value)) as FamilySymbol;
            }

            if (tagType is null && tagTypeId.HasValue)
                return CommandResponse.Error(cmd.TaskId,
                    $"Room tag type with ID {tagTypeId.Value} not found.").ToJson();

            if (tagType is null)
            {
                tagType = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_RoomTags)
                    .WhereElementIsElementType()
                    .Cast<FamilySymbol>()
                    .FirstOrDefault();
            }

            if (tagType is null)
                return CommandResponse.Error(cmd.TaskId, "No room tag type found in document.").ToJson();

            var results = new List<object>();
            int successCount = 0;
            int failCount = 0;

            bool isDryRun;
            string message;
            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Tag Rooms", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                if (!tagType.IsActive)
                    tagType.Activate();

                foreach (var room in rooms)
                {
                    try
                    {
                        var location = room.Location as LocationPoint;
                        if (location is null)
                        {
                            results.Add(new { room_id = ElementIdCompat.ValueOf(room.Id), success = false, error = "Room has no location point" });
                            failCount++;
                            continue;
                        }

                        var tag = IndependentTag.Create(doc, tagType.Id, activeView!.Id,
                            new Reference(room), false, TagOrientation.Horizontal, location.Point);

                        results.Add(new { room_id = ElementIdCompat.ValueOf(room.Id), tag_id = ElementIdCompat.ValueOf(tag.Id), success = true });
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        results.Add(new { room_id = ElementIdCompat.ValueOf(room.Id), success = false, error = ex.Message });
                        failCount++;
                    }
                }

                t.Commit();

                isDryRun = t.IsDryRun;
                message = t.Describe("[DRY-RUN] Room tags validated and rolled back.",
                    $"Tag rooms: {successCount} succeeded, {failCount} failed.");
                resolvedFailures = t.ResolvedFailures;
            }

            var result = new
            {
                view_id = ElementIdCompat.ValueOf(activeView!.Id),
                tag_type_id = ElementIdCompat.ValueOf(tagType.Id),
                total = rooms.Count,
                success_count = successCount,
                fail_count = failCount,
                dry_run = isDryRun,
                results = results
            };

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                message, resolvedFailures).ToJson();
        }

        private List<Room> ResolveRooms(Document doc, View view, int[]? roomIds)
        {
            if (roomIds is not null && roomIds.Length > 0)
            {
                var rooms = new List<Room>();
                foreach (var id in roomIds)
                {
                    var room = doc.GetElement(ElementIdCompat.FromValue(id)) as Room;
                    if (room is not null && room.Area > 0)
                        rooms.Add(room);
                }
                return rooms;
            }

            return new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .Cast<Room>()
                .Where(r => r.Area > 0)
                .Take(500)
                .ToList();
        }
    }
}
