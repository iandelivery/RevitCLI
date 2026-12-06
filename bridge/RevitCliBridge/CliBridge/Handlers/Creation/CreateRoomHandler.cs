using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Creation
{
    public class CreateRoomHandler : DocumentCommandBase
    {
        public override string CommandName => "create_room";
        public override string Description => "Creates a new room on a specified level";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "level_id", Type = "int", Required = true, Description = "Level element ID to place the room on" },
            new CommandParamSchema { Name = "x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Room location X (request length unit, default mm)" },
            new CommandParamSchema { Name = "y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Room location Y (request length unit, default mm)" },
            new CommandParamSchema { Name = "name", Type = "string", Required = false, Description = "Room name" },
            new CommandParamSchema { Name = "number", Type = "string", Required = false, Description = "Room number" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_room\", \"parameters\": { \"level_id\": 3001, \"x\": 2500, \"y\": 2000, \"name\": \"Living Room\", \"number\": \"101\" } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            int? levelId = HandlerUtilities.GetIntOrNull(parameters, "level_id");
            double? x = HandlerUtilities.GetDoubleOrNull(parameters, "x");
            double? y = HandlerUtilities.GetDoubleOrNull(parameters, "y");
            string? roomName = HandlerUtilities.GetStringOrNull(parameters, "name");
            string? roomNumber = HandlerUtilities.GetStringOrNull(parameters, "number");

            if (!levelId.HasValue)
                return CommandResponse.Error(cmd.TaskId, "Missing 'level_id' parameter.").ToJson();

            if (!x.HasValue || !y.HasValue)
                return CommandResponse.Error(cmd.TaskId, "Missing 'x' and/or 'y' parameters.").ToJson();

            var level = doc.GetElement(ElementIdCompat.FromValue(levelId.Value)) as Level;
            if (level is null)
                return CommandResponse.Error(cmd.TaskId, $"Level with ID {levelId.Value} not found.").ToJson();

            var phase = GetLastPhase(doc);
            if (phase is null)
                return CommandResponse.Error(cmd.TaskId, "No phase found in document.").ToJson();

            Room? room = null;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Create Room", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    var point = new XYZ(x.Value, y.Value, level.Elevation);
                    room = doc.Create.NewRoom(phase);

                    if (room is not null)
                    {
                        if (!string.IsNullOrEmpty(roomNumber))
                            room.Number = roomNumber;

                        if (!string.IsNullOrEmpty(roomName))
                        {
                            var nameParam = room.get_Parameter(BuiltInParameter.ROOM_NAME);
                            if (nameParam is not null && !nameParam.IsReadOnly)
                                nameParam.Set(roomName);
                        }
                    }
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create room: {ex.Message}").ToJson();
                }

                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            if (room is null)
                return CommandResponse.Error(cmd.TaskId, "Failed to create room.").ToJson();

            var result = new
            {
                element_id = ElementIdCompat.ValueOf(room.Id),
                name = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? room.Name,
                number = room.Number,
                level_id = levelId.Value
            };

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result, "Room created successfully.", resolvedFailures).ToJson();
        }

        private Phase? GetLastPhase(Document doc)
        {
            var phases = new FilteredElementCollector(doc)
                .OfClass(typeof(Phase))
                .Cast<Phase>()
                .OrderBy(p => ElementIdCompat.ValueOf(p.Id))
                .ToList();

            return phases.LastOrDefault();
        }
    }
}
