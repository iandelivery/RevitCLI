using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers.Views
{
    public class DuplicateViewHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        public override string CommandName => "duplicate_view";
        public override string Description => "Duplicates a view (optionally with detailing, as dependent, with a new name, template, or activation)";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "view_id", Type = "int", Required = true, Description = "Element ID of the view to duplicate" },
            new CommandParamSchema { Name = "mode", Type = "string", Required = false, Description = "Duplicate option", EnumValues = ParameterEnums.DuplicateMode, Default = "duplicate" },
            new CommandParamSchema { Name = "name", Type = "string", Required = false, Description = "Name for the duplicated view" },
            new CommandParamSchema { Name = "template_id", Type = "int", Required = false, Description = "View template element ID to apply to the duplicate" },
            new CommandParamSchema { Name = "activate", Type = "bool", Required = false, Description = "Set the duplicated view as the active view", Default = false }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"duplicate_view\", \"parameters\": { \"view_id\": 12345 } }",
            "{ \"command\": \"duplicate_view\", \"parameters\": { \"view_id\": 12345, \"mode\": \"with_detailing\", \"name\": \"Level 1 - Copy\" } }",
            "{ \"command\": \"duplicate_view\", \"parameters\": { \"view_id\": 12345, \"mode\": \"as_dependent\", \"activate\": true } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            int? viewId = HandlerUtilities.GetIntOrNull(parameters, "view_id");
            if (!viewId.HasValue)
                return CommandResponse.Error(cmd.TaskId, "Missing required parameter: view_id.").ToJson();

            if (!HandlerUtilities.TryResolveOptionalView(doc, parameters, ViewPolicy.AnyPrintableView,
                    out var sourceView, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, rejection, sourceView, failure,
                    () => $"View '{sourceView!.Name}' ({sourceView!.ViewType}) is not a printable view.").ToJson();
            var source = sourceView!;

            string? modeStr = HandlerUtilities.GetStringOrNull(parameters, "mode") ?? "duplicate";
            var option = ParseMode(modeStr);

            if (!source.CanViewBeDuplicated(option))
                return CommandResponse.Error(cmd.TaskId,
                    $"View '{source.Name}' cannot be duplicated with option '{modeStr}'.").ToJson();

            string? newName = HandlerUtilities.GetStringOrNull(parameters, "name");
            int? templateId = HandlerUtilities.GetIntOrNull(parameters, "template_id");
            bool activate = false;
            if (parameters.TryGetValue("activate", out var activateObj))
            {
                if (!ParamConverter.TryConvertBool(activateObj, out activate))
                    return CommandResponse.Error(cmd.TaskId,
                        "Parameter 'activate' must be a boolean.").ToJson();
            }

            View newView;

            string? duplicatedName;
            long duplicatedId;
            bool didActivate;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Duplicate View", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    var newViewId = source.Duplicate(option);
                    newView = (View)doc.GetElement(newViewId);

                    if (!string.IsNullOrEmpty(newName))
                        newView.Name = newName;

                    if (templateId.HasValue && templateId.Value > 0)
                    {
                        if (!(doc.GetElement(ElementIdCompat.FromValue(templateId.Value)) is View tpl && tpl.IsTemplate))
                            return CommandResponse.Error(cmd.TaskId,
                                $"Element with ID {templateId.Value} is not a view template.").ToJson();
                        newView.ViewTemplateId = tpl.Id;
                    }
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to duplicate view: {ex.Message}").ToJson();
                }

                duplicatedName = newView.Name;
                duplicatedId = ElementIdCompat.ValueOf(newView.Id);
                didActivate = activate && !t.IsDryRun;

                t.Commit();

                resolvedFailures = t.ResolvedFailures;
            }

            if (activate && !cmd.DryRun)
            {
                try
                {
                    app.ActiveUIDocument!.ActiveView = newView;
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId,
                        $"View duplicated as '{duplicatedName}' (id {duplicatedId}) but could not be activated: {ex.Message}").ToJson();
                }
            }

            var result = new
            {
                new_view_id = duplicatedId,
                name = duplicatedName,
                mode = modeStr,
                activated = didActivate
            };

            return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result, $"View duplicated as '{duplicatedName}'.", resolvedFailures).ToJson();
        }

        private static ViewDuplicateOption ParseMode(string mode) => mode switch
        {
            "duplicate" => ViewDuplicateOption.Duplicate,
            "with_detailing" => ViewDuplicateOption.WithDetailing,
            "as_dependent" => ViewDuplicateOption.AsDependent,
            _ => throw ParameterReader.NotOneOf("mode", ParameterEnums.DuplicateMode)
        };
    }
}
