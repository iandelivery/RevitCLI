using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Modification
{
    public class ClearTemporaryIsolateHandler : DocumentCommandBase
    {
        public override string CommandName => "clear_temporary_isolate";
        public override string Description => "Clears the temporary hide/isolate mode in a view";
        public override string Category => "UI";

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID (defaults to active view)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"clear_temporary_isolate\", \"parameters\": {} }",
            "{ \"command\": \"clear_temporary_isolate\", \"parameters\": { \"view_id\": 789 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy.DisableTemporaryViewMode, out var view, out var rejection, out var viewError))
            {
                if (viewError is not null)
                    return CommandResponse.Error(cmd.TaskId, viewError).ToJson();
                return CommandResponse.Error(cmd.TaskId,
                    HandlerUtilities.DescribeViewRejection(CommandName, view!, ViewPolicy.DisableTemporaryViewMode, rejection)).ToJson();
            }

            if (!view!.CanUseTemporaryVisibilityModes())
                return CommandResponse.Error(cmd.TaskId,
                    $"View '{view.Name}' does not support temporary visibility modes.").ToJson();

            using (var t = new Transaction(doc, "CLI Clear Temporary Isolate"))
            {
                t.Start();
                t.ConfigureFailureHandling();

                view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);

                t.Commit();
            }

            var result = new
            {
                view_id = ElementIdCompat.ValueOf(view.Id),
                view_name = view.Name,
                cleared = true
            };

            return CommandResponse.Success(cmd.TaskId, result,
                $"Temporary hide/isolate cleared in view '{view.Name}'.").ToJson();
        }
    }
}
