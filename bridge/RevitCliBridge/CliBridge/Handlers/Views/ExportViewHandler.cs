using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.IO;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using System.Linq;

namespace RevitCliBridge.Handlers.Views
{
    public class ExportViewHandler : DocumentCommandBase
    {
        public override string CommandName => "export_view";
        public override string Description => "Exports a view to an image file (defaults to the active view)";
        public override string Category => "Export";

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "view_name", Type = "string", Required = false, Description = "Name of the view to export (defaults to the active view)" },
            new CommandParamSchema { Name = "output_path", Type = "string", Required = false, Description = "Output file path (defaults to temp directory)" },
            new CommandParamSchema { Name = "file_type", Type = "string", Required = false, Description = "Image format; derived from the output path's extension when omitted, refused when it disagrees with that extension, written as .jpg for jpeg and .tif for tiff", EnumValues = ParameterEnums.ImageFileType },
            new CommandParamSchema
            {
                Name = "shadow_file_type", Type = "string", Required = false, Description = "Image format for views that show shadows; follows file_type when omitted",
                EnumValues = ParameterEnums.ImageFileType
            },
            new CommandParamSchema { Name = "dpi", Type = "string", Required = false, Description = "DPI resolution", EnumValues = ParameterEnums.Dpi, Default = "300" },
            new CommandParamSchema { Name = "fit_direction", Type = "string", Required = false, Description = "Fit direction", EnumValues = new[] { "horizontal", "vertical" }, Default = "horizontal" },
            new CommandParamSchema { Name = "zoom_type", Type = "string", Required = false, Description = "Zoom type", EnumValues = new[] { "fit", "zoom" }, Default = "fit" },
            new CommandParamSchema { Name = "resolution", Type = "int", Required = false, Description = "Pixel resolution for fit-to-page mode" },
            new CommandParamSchema { Name = "zoom_value", Type = "double", Required = false, Description = "Zoom percentage (for zoom mode)", Default = 100 },
            new CommandParamSchema
            {
                Name = "export_range", Type = "string", Required = false, Description = "Portion of the view to export: the whole view or only its visible region",
                EnumValues = new[] { "current_view", "visible_region" }, Default = "current_view"
            }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"export_view\", \"parameters\": {} }",
            "{ \"command\": \"export_view\", \"parameters\": { \"view_name\": \"Level 1 - Floor Plan\", \"output_path\": \"C:\\\\output\\\\view.png\" } }",
            "{ \"command\": \"export_view\", \"parameters\": { \"view_name\": \"3D View 1\", \"file_type\": \"jpeg\", \"dpi\": \"300\" } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {

            var uiDoc = app.ActiveUIDocument;
            if (uiDoc is null)
                return CommandResponse.Error(cmd.TaskId, "No active UI document.").ToJson();

            var activeView = doc.ActiveView;
            if (activeView is null)
                return CommandResponse.Error(cmd.TaskId, "No active view.").ToJson();
            if (activeView.IsTemplate)
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, ViewRejection.Template, activeView, null,
                    () => $"View '{activeView.Name}' cannot be exported.").ToJson();

            string? viewNameParam = HandlerUtilities.GetStringOrNull(parameters, "view_name");
            Autodesk.Revit.DB.View targetView = activeView;
            if (!string.IsNullOrWhiteSpace(viewNameParam))
            {
                var matches = new FilteredElementCollector(doc)
                    .OfClass(typeof(Autodesk.Revit.DB.View))
                    .Cast<Autodesk.Revit.DB.View>()
                    .Where(v => v.Name.Equals(viewNameParam, StringComparison.OrdinalIgnoreCase)
                                && !v.IsTemplate)
                    .ToList();
                if (matches.Count == 0)
                    return CommandResponse.Error(cmd.TaskId,
                        $"View '{viewNameParam}' not found in the document.").ToJson();
                if (matches.Count > 1)
                    return CommandResponse.Error(cmd.TaskId,
                        ViewEligibility.AmbiguousNameMessage(viewNameParam!, Candidates(matches))).ToJson();
                targetView = matches[0];
            }

            string? outputPathParam = HandlerUtilities.GetStringOrNull(parameters, "output_path");
            string outputPath = outputPathParam
                ?? Path.Combine(Path.GetTempPath(), "revit_export.png");

            string fitDirectionStr = HandlerUtilities.GetStringOrNull(parameters, "fit_direction") ?? "horizontal";
            string zoomTypeStr = HandlerUtilities.GetStringOrNull(parameters, "zoom_type") ?? "fit";
            string dpiStr = HandlerUtilities.GetStringOrNull(parameters, "dpi") ?? "300";
            string? fileTypeStr = HandlerUtilities.GetStringOrNull(parameters, "file_type");
            if (fileTypeStr is null)
            {
                var derived = OutputFile.DeriveFileType(outputPath);
                if (derived is null)
                    return CommandResponse.Error(cmd.TaskId, OutputFile.NoMappingError(outputPath)).ToJson();
                fileTypeStr = derived;
            }
            else if (OutputFile.TypeMismatchError(outputPath, fileTypeStr) is { } typeMismatch)
                return CommandResponse.Error(cmd.TaskId, typeMismatch).ToJson();
            outputPath = OutputFile.CanonicalPath(outputPath, fileTypeStr);
            string shadowFileTypeStr = HandlerUtilities.GetStringOrNull(parameters, "shadow_file_type") ?? fileTypeStr;
            string exportRangeStr = HandlerUtilities.GetStringOrNull(parameters, "export_range") ?? "current_view";

            int? resolution = HandlerUtilities.GetIntOrNull(parameters, "resolution") ?? 2000;
            double zoomValue = HandlerUtilities.GetDoubleOrNull(parameters, "zoom_value") ?? 100.0;

            FitDirectionType fitDirection = fitDirectionStr.Equals("vertical", StringComparison.OrdinalIgnoreCase)
                ? FitDirectionType.Vertical : FitDirectionType.Horizontal;

            ZoomFitType zoomType = zoomTypeStr.Equals("zoom", StringComparison.OrdinalIgnoreCase)
                ? ZoomFitType.Zoom : ZoomFitType.FitToPage;

            ImageResolution dpi = ImageExportFormats.ParseDpi(dpiStr);
            ImageFileType fileType = ImageExportFormats.ParseFileType(fileTypeStr, "file_type");
            ImageFileType shadowFileType = ImageExportFormats.ParseFileType(shadowFileTypeStr, "shadow_file_type");

            ExportRange exportRange = exportRangeStr.Equals("visible_region", StringComparison.OrdinalIgnoreCase)
                ? ExportRange.VisibleRegionOfCurrentView
                : ExportRange.CurrentView;

            string directory = Path.GetDirectoryName(outputPath) ?? Path.GetTempPath();
            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            var imageExportOptions = new ImageExportOptions
            {
                ExportRange = exportRange,
                FilePath = outputPath,
                FitDirection = fitDirection,
                ImageResolution = dpi,
                HLRandWFViewsFileType = fileType,
                ShadowViewsFileType = shadowFileType,
                ViewName = targetView.Name,
                ZoomType = zoomType,
                Zoom = (int)zoomValue
            };

            if (resolution.HasValue && zoomType == ZoomFitType.FitToPage)
                imageExportOptions.PixelSize = resolution.Value;

            var previousActiveView = doc.ActiveView;
            bool switchedView = false;

            try
            {
                if (!targetView.Id.Equals(previousActiveView?.Id))
                {
                    uiDoc.ActiveView = targetView;
                    switchedView = true;
                }

                using (Transaction t = new Transaction(doc, "CLI Export View"))
                {
                    t.Start();
                    t.ConfigureFailureHandling();

                    try
                    {
                        doc.ExportImage(imageExportOptions);
                        t.Commit();
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        return CommandResponse.Error(cmd.TaskId,
                            $"Failed to export view: {ex.Message}").ToJson();
                    }
                }
            }
            finally
            {
                if (switchedView && previousActiveView is not null)
                    uiDoc.ActiveView = previousActiveView;
            }

            if (!OutputFile.IsWritten(outputPath))
                return CommandResponse.Error(cmd.TaskId, OutputFile.MissingError(outputPath)).ToJson();

            var fileInfo = new FileInfo(outputPath);
            var result = new
            {
                view_name = targetView.Name,
                view_id = ElementIdCompat.ValueOf(targetView.Id),
                output_path = outputPath,
                file_size = fileInfo.Exists ? fileInfo.Length : 0,
                fit_direction = fitDirection.ToString(),
                zoom_type = zoomType.ToString(),
                dpi = dpi.ToString(),
                file_type = fileType.ToString(),
                shadow_file_type = shadowFileType.ToString(),
                resolution = resolution,
                export_range = exportRange.ToString()
            };

            return CommandResponse.Success(cmd.TaskId, result, "View exported successfully.").ToJson();
        }

        private static List<string> Candidates(List<Autodesk.Revit.DB.View> views)
        {
            return views.Select(v => $"{ElementIdCompat.ValueOf(v.Id)} {v.Name} ({v.ViewType})").ToList();
        }
    }
}
