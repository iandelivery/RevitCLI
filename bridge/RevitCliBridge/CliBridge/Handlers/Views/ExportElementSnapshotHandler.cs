using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Units;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers.Views
{
    public class ExportElementSnapshotHandler : DocumentCommandBase, IViewPolicyCommand
    {
        public ViewPolicy ViewPolicy => ViewPolicy.AnyPrintableView;

        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["min_x"] = UnitKinds.Length,
                ["min_y"] = UnitKinds.Length,
                ["min_z"] = UnitKinds.Length,
                ["max_x"] = UnitKinds.Length,
                ["max_y"] = UnitKinds.Length,
                ["max_z"] = UnitKinds.Length
            };

        public override string CommandName => "export_element_snapshot";
        public override string Description => "Exports an image of the given elements (or the current selection) by temporarily isolating them, tightening the section box on 3D views, and restoring the view state afterwards";
        public override string Category => "Export";
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "element_ids", Type = "int[]", Required = false, Description = "Element IDs to snapshot (defaults to the current selection)" },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View element ID (defaults to the active view)" },
            new CommandParamSchema { Name = "output_path", Type = "string", Required = false, Description = "Output file path (defaults to a timestamped file in the temp directory)" },
            new CommandParamSchema { Name = "file_type", Type = "string", Required = false, Description = "Image format; derived from the output path's extension when omitted, refused when it disagrees with that extension, written as .jpg for jpeg and .tif for tiff", EnumValues = ParameterEnums.ImageFileType },
            new CommandParamSchema { Name = "dpi", Type = "string", Required = false, Description = "DPI resolution", EnumValues = ParameterEnums.Dpi, Default = "300" },
            new CommandParamSchema { Name = "resolution", Type = "int", Required = false, Description = "Pixel resolution for fit-to-page mode", Default = 2000 },
            new CommandParamSchema { Name = "with_section_box", Type = "bool", Required = false, Description = "Tighten the section box around the elements on non-perspective 3D views", Default = true }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"export_element_snapshot\", \"parameters\": {} }",
            "{ \"command\": \"export_element_snapshot\", \"parameters\": { \"element_ids\": [123, 456] } }",
            "{ \"command\": \"export_element_snapshot\", \"parameters\": { \"element_ids\": [123], \"view_id\": 789, \"output_path\": \"C:\\\\output\\\\snapshot.png\" } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var uiDoc = app.ActiveUIDocument;
            if (uiDoc is null)
                return CommandResponse.Error(cmd.TaskId, "No active UI document.").ToJson();

            var elementIds = HandlerUtilities.GetIntArrayOrNull(parameters, "element_ids");
            var targetIds = new List<ElementId>();

            if (elementIds is { Length: > 0 })
            {
                foreach (var id in elementIds)
                {
                    var element = doc.GetElement(ElementIdCompat.FromValue(id));
                    if (element is not null)
                        targetIds.Add(element.Id);
                }

                if (targetIds.Count == 0)
                    return CommandResponse.Error(cmd.TaskId, "No valid elements found for the given element_ids.").ToJson();
            }
            else
            {
                targetIds = uiDoc.Selection.GetElementIds().ToList();
                if (targetIds.Count == 0)
                    return CommandResponse.Error(cmd.TaskId, "No element_ids provided and the current selection is empty.").ToJson();
            }

            Autodesk.Revit.DB.View targetView;
            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy.AnyPrintableView,
                    out var resolved, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy.AnyPrintableView, rejection, resolved, failure,
                    () => $"View '{resolved!.Name}' ({resolved.ViewType}) cannot be exported as an image.").ToJson();
            targetView = resolved!;

            string? outputPathParam = HandlerUtilities.GetStringOrNull(parameters, "output_path");
            string? fileTypeStr = HandlerUtilities.GetStringOrNull(parameters, "file_type");
            if (fileTypeStr is null && outputPathParam is not null)
            {
                var derived = OutputFile.DeriveFileType(outputPathParam);
                if (derived is null)
                    return CommandResponse.Error(cmd.TaskId, OutputFile.NoMappingError(outputPathParam)).ToJson();
                fileTypeStr = derived;
            }
            else if (fileTypeStr is not null && outputPathParam is not null
                     && OutputFile.TypeMismatchError(outputPathParam, fileTypeStr) is { } typeMismatch)
                return CommandResponse.Error(cmd.TaskId, typeMismatch).ToJson();
            fileTypeStr ??= "png";

            string dpiStr = HandlerUtilities.GetStringOrNull(parameters, "dpi") ?? "300";
            int? resolution = HandlerUtilities.GetIntOrNull(parameters, "resolution") ?? 2000;

            bool withSectionBox = true;
            if (parameters.TryGetValue("with_section_box", out var wsbObj))
            {
                if (!ParamConverter.TryConvertBool(wsbObj, out withSectionBox))
                    return CommandResponse.Error(cmd.TaskId,
                        "Parameter 'with_section_box' must be a boolean.").ToJson();
            }

            var imageFileType = ImageExportFormats.ParseFileType(fileTypeStr, "file_type");
            var dpi = ImageExportFormats.ParseDpi(dpiStr);

            string outputPath = outputPathParam
                ?? Path.Combine(Path.GetTempPath(), $"revit_snapshot_{DateTime.Now:yyyyMMdd_HHmmss}.{fileTypeStr.ToLowerInvariant()}");
            outputPath = OutputFile.CanonicalPath(outputPath, fileTypeStr);
            string directory = Path.GetDirectoryName(outputPath) ?? Path.GetTempPath();
            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            var view3D = targetView as View3D;
            bool useSectionBox = withSectionBox && view3D is { IsPerspective: false };
            BoundingBoxXYZ? oldBox = null;
            bool wasActive = false;
            BoundingBoxXYZ? appliedBounds = null;

            if (targetView is ViewSheet)
                return CommandResponse.Error(cmd.TaskId, "Snapshot export is not supported on sheet views.").ToJson();

            if (useSectionBox)
            {
                var bounds = SectionBoxUtilities.ComputeElementsBounds(
                    doc, targetIds.Select(i => (int)ElementIdCompat.ValueOf(i)).ToArray(), cmd, out var computeError);
                if (bounds is null)
                    return computeError!;
                appliedBounds = bounds;
            }

            var targetIdSet = new HashSet<ElementId>(targetIds);
            var others = new FilteredElementCollector(doc, targetView.Id)
                .ToElementIds()
                .Where(id => !targetIdSet.Contains(id))
                .ToList();

            var previousActiveView = doc.ActiveView;
            bool switchedView = false;
            string? exportError = null;
            var hiddenIds = new List<ElementId>();

            try
            {
                bool bulkOk = false;
                using (var t = new Transaction(doc, "CLI Element Snapshot - Isolate"))
                {
                    t.Start();
                    t.ConfigureFailureHandling();

                    try
                    {
                        if (others.Count > 0)
                            targetView.HideElements(others);

                        if (useSectionBox)
                        {
                            oldBox = view3D!.GetSectionBox();
                            wasActive = view3D.IsSectionBoxActive;

                            view3D.SetSectionBox(appliedBounds);
                            view3D.IsSectionBoxActive = true;
                        }

                        t.Commit();
                        bulkOk = true;
                        hiddenIds.AddRange(others);
                    }
                    catch
                    {
                    }
                }

                if (!bulkOk)
                {
                    foreach (var id in others)
                    {
                        using (var t = new Transaction(doc, "CLI Element Snapshot - Isolate One"))
                        {
                            t.Start();
                            t.ConfigureFailureHandling();
                            try
                            {
                                targetView.HideElements(new[] { id });
                                t.Commit();
                                hiddenIds.Add(id);
                            }
                            catch { }
                        }
                    }

                    if (hiddenIds.Count == 0 && others.Count > 0)
                        return CommandResponse.Error(cmd.TaskId, "None of the other view elements could be hidden for isolation.").ToJson();

                    if (useSectionBox)
                    {
                        using (var t = new Transaction(doc, "CLI Element Snapshot - Section Box"))
                        {
                            t.Start();
                            t.ConfigureFailureHandling();

                            oldBox = view3D!.GetSectionBox();
                            wasActive = view3D.IsSectionBoxActive;

                            view3D.SetSectionBox(appliedBounds);
                            view3D.IsSectionBoxActive = true;

                            t.Commit();
                        }
                    }
                }

                if (previousActiveView is null || !previousActiveView.Id.Equals(targetView.Id))
                {
                    uiDoc.ActiveView = targetView;
                    switchedView = true;
                }

                using (var tExport = new Transaction(doc, "CLI Element Snapshot - Export"))
                {
                    tExport.Start();
                    tExport.ConfigureFailureHandling();

                    doc.Regenerate();

                    var options = new ImageExportOptions
                    {
                        ExportRange = ExportRange.CurrentView,
                        FilePath = outputPath,
                        FitDirection = FitDirectionType.Horizontal,
                        ImageResolution = dpi,
                        HLRandWFViewsFileType = imageFileType,
                        ShadowViewsFileType = imageFileType,
                        ViewName = targetView.Name,
                        ZoomType = ZoomFitType.FitToPage,
                        Zoom = 100
                    };
                    options.PixelSize = resolution.Value;

                    doc.ExportImage(options);

                    tExport.Commit();
                }
            }
            catch (Exception ex)
            {
                exportError = $"Failed to export element snapshot: {ex.Message}";
            }
            finally
            {
                try
                {
                    if (hiddenIds.Count > 0)
                    {
                        bool restored = false;
                        using (var t = new Transaction(doc, "CLI Element Snapshot - Restore"))
                        {
                            t.Start();
                            t.ConfigureFailureHandling();
                            try
                            {
                                targetView.UnhideElements(hiddenIds);
                                t.Commit();
                                restored = true;
                            }
                            catch { }
                        }

                        if (!restored)
                        {
                            foreach (var id in hiddenIds)
                            {
                                using (var t = new Transaction(doc, "CLI Element Snapshot - Restore One"))
                                {
                                    t.Start();
                                    t.ConfigureFailureHandling();
                                    try
                                    {
                                        targetView.UnhideElements(new[] { id });
                                        t.Commit();
                                    }
                                    catch { }
                                }
                            }
                        }
                    }

                    if (useSectionBox && oldBox is not null)
                    {
                        using (var t = new Transaction(doc, "CLI Element Snapshot - Restore Box"))
                        {
                            t.Start();
                            t.ConfigureFailureHandling();

                            view3D!.SetSectionBox(oldBox);
                            view3D.IsSectionBoxActive = wasActive;

                            t.Commit();
                        }
                    }
                }
                catch { }

                if (switchedView && previousActiveView is not null)
                    uiDoc.ActiveView = previousActiveView;
            }

            if (exportError is not null)
                return CommandResponse.Error(cmd.TaskId, exportError).ToJson();

            if (!OutputFile.IsWritten(outputPath))
                return CommandResponse.Error(cmd.TaskId, OutputFile.MissingError(outputPath)).ToJson();

            var fileInfo = new FileInfo(outputPath);
            var result = new
            {
                view_id = ElementIdCompat.ValueOf(targetView.Id),
                view_name = targetView.Name,
                output_path = outputPath,
                file_size = fileInfo.Exists ? fileInfo.Length : 0,
                isolated_count = targetIds.Count,
                section_box = appliedBounds is null
                    ? null
                    : new
                    {
                        min_x = appliedBounds.Min.X,
                        min_y = appliedBounds.Min.Y,
                        min_z = appliedBounds.Min.Z,
                        max_x = appliedBounds.Max.X,
                        max_y = appliedBounds.Max.Y,
                        max_z = appliedBounds.Max.Z
                    }
            };

            return CommandResponse.Success(cmd.TaskId, result, "Element snapshot exported successfully.").ToJson();
        }
    }
}
