using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Handlers;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Views
{
    public class ZoomToFitHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        public override string CommandName => "zoom_to_fit";
        public override string Description => "Zooms the active view to fit all elements";
        public override string Category => "UI";

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_id", Type = "int", Required = false, Description = "Single element ID to zoom to" },
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = false, Description = "Array of element IDs to zoom to" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"zoom_to_fit\", \"parameters\": {} }",
            "{ \"command\": \"zoom_to_fit\", \"parameters\": { \"element_id\": 12345 } }",
            "{ \"command\": \"zoom_to_fit\", \"parameters\": { \"element_ids\": [12345, 67890] } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var uiDoc = app.ActiveUIDocument;
            if (uiDoc is null)
                return CommandResponse.Error(cmd.TaskId, "No active document.").ToJson();

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy.AnyPrintableView,
                    out var activeView, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, rejection, activeView, failure,
                    () => $"View '{activeView!.Name}' ({activeView!.ViewType}) is not a graphical view; there is nothing to zoom.").ToJson();
            var view = activeView!;

            int? elementId = HandlerUtilities.GetIntOrNull(parameters, "element_id");
            var elementIds = HandlerUtilities.GetIntArrayOrNull(parameters, "element_ids");

            if (elementId is null && (elementIds is null || elementIds.Length == 0))
            {
                var uiView = uiDoc.GetOpenUIViews()
                    .FirstOrDefault(v => v.ViewId == view.Id);
                if (uiView is null)
                    return CommandResponse.Error(cmd.TaskId, "Active view is not open in the UI.").ToJson();

                uiView.ZoomToFit();
                var result = new { zoom_type = "all" };
                return CommandResponse.Success(cmd.TaskId, result, "Zoomed to fit all elements.").ToJson();
            }

            var idsToShow = new List<ElementId>();

            if (elementId is not null)
            {
                var element = doc.GetElement(ElementIdCompat.FromValue(elementId.Value));
                if (element is null)
                    return CommandResponse.Error(cmd.TaskId, $"Element with ID {elementId.Value} not found.").ToJson();

                idsToShow.Add(element.Id);
            }
            else if (elementIds is not null)
            {
                foreach (var id in elementIds)
                {
                    var element = doc.GetElement(ElementIdCompat.FromValue(id));
                    if (element is not null)
                        idsToShow.Add(element.Id);
                }

                if (idsToShow.Count == 0)
                    return CommandResponse.Error(cmd.TaskId, "No valid elements found.").ToJson();
            }

            uiDoc.ShowElements(idsToShow);

            var resultWithElements = new
            {
                zoom_type = "elements",
                element_count = idsToShow.Count,
                element_ids = idsToShow.Select(id => ElementIdCompat.ValueOf(id)).ToArray()
            };

            return CommandResponse.Success(cmd.TaskId, resultWithElements, "Zoomed to fit elements.").ToJson();
        }
    }
}
