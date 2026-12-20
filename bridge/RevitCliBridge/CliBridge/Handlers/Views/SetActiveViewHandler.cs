using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Views
{
    public class SetActiveViewHandler : DocumentCommandBase
    {
        public override string CommandName => "set_active_view";
        public override string Description => "Sets the active view in Revit";
        public override string Category => "UI";

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema
            {
                Name = "view_id", Type = "int", Required = false, Description = "View element ID to activate. Give view_id or view_name; view_id wins when both are given"
            },
            new CommandParamSchema
            {
                Name = "view_name", Type = "string", Required = false, Description = "Name of the view to activate. A name that several views share is refused; use view_id instead"
            }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"set_active_view\", \"parameters\": { \"view_id\": 12345 } }",
            "{ \"command\": \"set_active_view\", \"parameters\": { \"view_name\": \"Level 1 - Floor Plan\" } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var uiDoc = app.ActiveUIDocument;
            if (uiDoc is null)
                return CommandResponse.Error(cmd.TaskId, "No active document.").ToJson();

            int? viewId = HandlerUtilities.GetIntOrNull(parameters, "view_id");
            string? viewName = HandlerUtilities.GetStringOrNull(parameters, "view_name");

            if (viewId is null && string.IsNullOrEmpty(viewName))
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: view_id or view_name.").ToJson();

            View? targetView = null;

            if (viewId is not null)
            {
                if (!HandlerUtilities.TryResolveOptionalView(doc, parameters, ViewPolicy.AnyPrintableView,
                        out var resolved, out var rejection, out var failure))
                    return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, rejection, resolved, failure,
                        () => $"View '{resolved!.Name}' ({resolved.ViewType}) is not a printable view.").ToJson();
                targetView = resolved;
            }
            else if (!string.IsNullOrEmpty(viewName))
            {
                var collector = new FilteredElementCollector(doc).OfClass(typeof(View));
                var views = collector.Cast<View>().Where(v => !v.IsTemplate && v.Name.Equals(viewName, StringComparison.OrdinalIgnoreCase)).ToList();

                if (views.Count == 0)
                {
                    return CommandResponse.Error(cmd.TaskId, $"View with name '{viewName}' not found.").ToJson();
                }
                else if (views.Count > 1)
                {
                    var viewList = views.Select(v => new { id = ElementIdCompat.ValueOf(v.Id), name = v.Name, type = v.ViewType.ToString() }).ToList();
                    return CommandResponse.Error(cmd.TaskId, $"Multiple views found with name '{viewName}'. Use view_id instead.", JsonConvert.SerializeObject(viewList)).ToJson();
                }

                targetView = views[0];
            }

            if (targetView is null)
                return CommandResponse.Error(cmd.TaskId, "Target view not found.").ToJson();

            try
            {
                uiDoc.ActiveView = targetView;
            }
            catch (Exception ex)
            {
                return CommandResponse.Error(cmd.TaskId, $"Could not activate view '{targetView.Name}': {ex.Message}").ToJson();
            }

            var result = new
            {
                view_id = ElementIdCompat.ValueOf(targetView.Id),
                view_name = targetView.Name,
                view_type = targetView.ViewType.ToString()
            };

            return CommandResponse.Success(cmd.TaskId, result, "Active view changed successfully.").ToJson();
        }
    }
}
