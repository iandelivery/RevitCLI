using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Modification
{
    public class IsolateElementsHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public override string CommandName => "isolate_elements";
        public override string Description => "Temporarily isolates elements in a view (all other elements are hidden)";
        public override string Category => "UI";
        public override bool SupportsDryRun => true;
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = true, Description = "Element IDs to isolate" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID (defaults to active view)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"isolate_elements\", \"parameters\": { \"element_ids\": [123, 456] } }",
            "{ \"command\": \"isolate_elements\", \"parameters\": { \"element_ids\": [123, 456], \"view_id\": 789 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var elementIds = HandlerUtilities.GetIntArrayOrNull(parameters, "element_ids");
            if (elementIds is null || elementIds.Length == 0)
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: element_ids.").ToJson();

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy, out var view, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy, rejection, view, failure,
                    () => $"View '{view!.Name}' cannot carry this operation.").ToJson();

            if (!view!.CanUseTemporaryVisibilityModes())
                return CommandResponse.Error(cmd.TaskId,
                    $"View '{view.Name}' does not support temporary visibility modes.").ToJson();

            var validIds = new List<ElementId>();
            foreach (var id in elementIds)
            {
                var element = doc.GetElement(ElementIdCompat.FromValue(id));
                if (element is not null)
                    validIds.Add(element.Id);
            }

            if (validIds.Count == 0)
                return CommandResponse.Error(cmd.TaskId, "No valid elements found.").ToJson();

            if (validIds.Contains(view!.Id))
                return CommandResponse.Error(cmd.TaskId,
                    $"View '{view.Name}' ({ElementIdCompat.ValueOf(view.Id)}) cannot isolate itself; remove it from element_ids.").ToJson();

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Isolate Elements", cmd.DryRun))
            {
                t.ConfigureFailureHandling();
                try
                {
                    view.IsolateElementsTemporary(validIds);
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Cannot isolate elements in view '{view.Name}': {ex.Message}").ToJson();
                }
                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            var result = new
            {
                view_id = ElementIdCompat.ValueOf(view.Id),
                view_name = view.Name,
                count = validIds.Count,
                element_ids = validIds.Select(id => ElementIdCompat.ValueOf(id)).ToArray()
            };

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                $"Isolated {validIds.Count} element(s) in view '{view.Name}'.", resolvedFailures).ToJson();
        }
    }
}
