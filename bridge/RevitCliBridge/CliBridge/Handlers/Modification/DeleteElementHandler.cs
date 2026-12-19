using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers.Modification
{
    public class DeleteElementHandler : DocumentCommandBase, IDestructiveCommand
    {
        public override string CommandName => "delete_element";
        public override string Description => "Deletes an element from the document";
        public override string Category => "Modify";
        public override bool SupportsDryRun => true;

        public bool IsDestructive(QueuedCommand command) => true;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_id", Type = "int", Required = true, Description = "Element ID to delete" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"delete_element\", \"parameters\": { \"element_id\": 12345 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            if (!parameters.TryGetValue("element_id", out var idVal) || idVal is null)
                return CommandResponse.Error(cmd.TaskId, "Missing 'element_id' parameter.").ToJson();

            int elementId = Convert.ToInt32(idVal);
            var element = doc.GetElement(ElementIdCompat.FromValue(elementId));

            if (element is null)
                return CommandResponse.Error(cmd.TaskId, $"Element with ID {elementId} not found.").ToJson();

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Delete Element", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                doc.Delete(element.Id);
                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId,
                new { element_id = elementId }, "Element deleted successfully.", resolvedFailures).ToJson();
        }
    }
}