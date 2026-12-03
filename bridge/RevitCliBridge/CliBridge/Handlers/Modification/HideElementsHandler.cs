using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Modification
{
    public class HideElementsHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public override string CommandName => "hide_elements";
        public override string Description => "Hides or unhides elements in a view";
        public override string Category => "UI";
        public override bool SupportsDryRun => true;
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        protected virtual bool Unhide => false;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = true, Description = "Element IDs to hide/unhide" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID (defaults to active view)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"hide_elements\", \"parameters\": { \"element_ids\": [123, 456] } }",
            "{ \"command\": \"hide_elements\", \"parameters\": { \"element_ids\": [123, 456], \"view_id\": 789 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            var elementIds = HandlerUtilities.GetIntArrayOrNull(parameters, "element_ids");
            if (elementIds is null || elementIds.Length == 0)
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: element_ids.").ToJson();

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy, out var view, out _, out var viewError))
            {
                if (viewError is not null)
                    return CommandResponse.Error(cmd.TaskId, viewError).ToJson();
                return CommandResponse.Error(cmd.TaskId, $"View '{view!.Name}' cannot carry this operation.").ToJson();
            }

            var ids = elementIds.Select(id => ElementIdCompat.FromValue(id)).ToList();

            var validIds = new List<ElementId>();
            foreach (var eid in ids)
            {
                var elem = doc.GetElement(eid);
                if (elem is not null)
                    validIds.Add(eid);
            }

            if (validIds.Count == 0)
                return CommandResponse.Error(cmd.TaskId, "No valid elements found.").ToJson();

            string verb = Unhide ? "unhide" : "hide";
            string action = Unhide ? "Unhide" : "Hide";
            string done = Unhide ? "Unhidden" : "Hidden";

            if (validIds.Contains(view!.Id))
                return CommandResponse.Error(cmd.TaskId,
                    $"View '{view.Name}' ({ElementIdCompat.ValueOf(view.Id)}) cannot {verb} itself; remove it from element_ids.").ToJson();

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, $"CLI {action} Elements", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    if (Unhide)
                        view!.UnhideElements(validIds);
                    else
                        view!.HideElements(validIds);
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to {verb} elements: {ex.Message}").ToJson();
                }

                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            var result = new
            {
                view_id = ElementIdCompat.ValueOf(view.Id),
                view_name = view.Name,
                action = verb,
                count = validIds.Count,
                element_ids = validIds.Select(id => ElementIdCompat.ValueOf(id)).ToArray()
            };

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                $"{done} {validIds.Count} element(s) in view '{view.Name}'.", resolvedFailures).ToJson();
        }
    }
}
