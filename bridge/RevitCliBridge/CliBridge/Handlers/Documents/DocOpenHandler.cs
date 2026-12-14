using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.IO;

namespace RevitCliBridge.Handlers.Documents
{
    public class DocOpenHandler : BridgeCommandBase, IDocumentEstablishingCommand
    {
        public override string CommandName => "doc_open";
        public override string Description => "Opens a Revit document (.rvt, .rte, .rfa)";
        public override string Category => "Document";

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "path", Type = "string", Required = true, Description = "File path to open (.rvt, .rte, or .rfa)" },
            new CommandParamSchema { Name = "detach", Type = "bool", Required = false, Description = "Detach from central" },
            new CommandParamSchema { Name = "audit", Type = "bool", Required = false, Description = "Audit the document on open" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"doc_open\", \"parameters\": { \"path\": \"C:\\\\Projects\\\\Building.rvt\" } }",
            "{ \"command\": \"doc_open\", \"parameters\": { \"path\": \"C:\\\\Projects\\\\Building.rvt\", \"detach\": true } }"
        };

        protected override string Execute(UIApplication app, QueuedCommand cmd)
        {
            var parameters = cmd.Parameters as Dictionary<string, object> ?? new Dictionary<string, object>();

            string? path = HandlerUtilities.GetStringOrNull(parameters, "path");
            if (string.IsNullOrEmpty(path))
                return CommandResponse.Error(cmd.TaskId, "Missing 'path' parameter.").ToJson();

            if (!File.Exists(path))
                return CommandResponse.Error(cmd.TaskId, $"File not found: {path}").ToJson();

            string ext = Path.GetExtension(path).ToLower();
            if (ext != ".rvt" && ext != ".rte" && ext != ".rfa")
                return CommandResponse.Error(cmd.TaskId, $"Unsupported file type: {ext}. Expected .rvt, .rte, or .rfa.").ToJson();

            bool detach = HandlerUtilities.GetBoolOrNull(parameters, "detach") ?? false;
            bool audit = HandlerUtilities.GetBoolOrNull(parameters, "audit") ?? false;

            var activeDoc = app.ActiveUIDocument?.Document;
            if (activeDoc is not null && activeDoc.IsModifiable)
                return CommandResponse.Error(cmd.TaskId, "Cannot open document while the active document has uncommitted transactions.").ToJson();

            try
            {
                UIDocument uiDoc;

                if (detach || audit)
                {
                    var modelPath = new FilePath(path);
                    var openOptions = new OpenOptions();

                    if (detach)
                        openOptions.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;

                    if (audit)
                        openOptions.Audit = true;

                    uiDoc = app.OpenAndActivateDocument(modelPath, openOptions, false);
                }
                else
                {
                    uiDoc = app.OpenAndActivateDocument(path);
                }

                if (uiDoc is null || uiDoc.Document is null)
                    return CommandResponse.Error(cmd.TaskId, "Failed to open document.").ToJson();

                var openedDoc = uiDoc.Document;
                var data = new
                {
                    title = openedDoc.Title,
                    path = openedDoc.PathName,
                    is_family = openedDoc.IsFamilyDocument,
                    is_workshared = openedDoc.IsWorkshared,
                    is_readonly = openedDoc.IsReadOnly,
                    is_modified = openedDoc.IsModified
                };

                return CommandResponse.Success(cmd.TaskId, data, $"Document opened: {openedDoc.Title}").ToJson();
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                return CommandResponse.Error(cmd.TaskId, $"Cannot open document: {ex.Message}").ToJson();
            }
            catch (Autodesk.Revit.Exceptions.FileArgumentNotFoundException ex)
            {
                return CommandResponse.Error(cmd.TaskId, $"File not found: {ex.Message}").ToJson();
            }
            catch (Exception ex)
            {
                CliLogger.Error("command_failed",
                    ("command", "doc_open"),
                    ("task_id", cmd.TaskId),
                    ("error_details", ex.ToString()));
                return CommandResponse.Error(cmd.TaskId, $"Failed to open document: {ex.Message}", ex.ToString()).ToJson();
            }
        }
    }
}
