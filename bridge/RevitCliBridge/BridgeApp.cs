using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RevitCliBridge;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using RevitCliBridge.Hosting;
using RevitCliBridge.Tasks;

namespace RevitCliBridge
{
    /// <summary>
    /// Revit external application entry point for the CLI Bridge add-in.
    /// Initializes the HTTP server and creates the Ribbon UI.
    /// </summary>
    public class BridgeApp : IExternalApplication
    {
        public const string TabName = "Revit CLI Bridge";
        public const string PanelName = "AI Tools";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                AppDomain.CurrentDomain.AssemblyResolve += CurrentDomain_AssemblyResolve;

                int revitVersion = 0;
                try
                {
                    var versionString = application.ControlledApplication.VersionNumber;
                    int.TryParse(versionString, out revitVersion);
                }
                catch { }

                CliBridgeStateManager.Initialize(revitVersion);

                application.ControlledApplication.DocumentChanged += OnDocumentChanged;
                application.ControlledApplication.DocumentClosing += OnDocumentClosing;
                application.DialogBoxShowing += OnDialogBoxShowing;

                try
                {
                    ToggleBridgeEventHandler.ToggleEvent =
                        ExternalEvent.Create(ToggleBridgeEventHandler.Instance);
                }
                catch (Exception ex)
                {
                    CliLogger.Warn($"Failed to create toggle external event: {ex.Message}");
                    ToggleBridgeEventHandler.ToggleEvent = null;
                }

                try
                {
                    application.CreateRibbonTab(TabName);
                }
                catch (Exception)
                {
                }

                RibbonPanel panel = application.CreateRibbonPanel(TabName, PanelName);

                string assemblyPath = Assembly.GetExecutingAssembly().Location;
                string directoryName = Path.GetDirectoryName(assemblyPath) ?? "";

                var pushButtonData = new PushButtonData(
                    "ToggleCliBridge",
                    "Settings",
                    assemblyPath,
                    "RevitCliBridge.ToggleBridgeCommand")
                {
                    ToolTip = "Open the Revit CLI Bridge settings (AI mode, commands, safety, connection, plugins)",
                    AvailabilityClassName = "RevitCliBridge.AlwaysAvailableCommand",
                    LargeImage = LoadIcon("icons/icon_cli-bridge.png"),
                    Image = LoadIcon("icons/icon_cli-bridge-s.png")
                };

                panel.AddItem(pushButtonData);

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Revit CLI Bridge", "Failed to start: " + ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
            application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
            application.DialogBoxShowing -= OnDialogBoxShowing;
            CliBridgeStateManager.Cleanup();
            AppDomain.CurrentDomain.AssemblyResolve -= CurrentDomain_AssemblyResolve;
            return Result.Succeeded;
        }

        private static void OnDialogBoxShowing(object sender, DialogBoxShowingEventArgs e)
        {
            CliBridgeStateManager.HostMonitor?.OnDialogBoxShowing(e.DialogId, (e as TaskDialogShowingEventArgs)?.Message);
            CliBridgeStateManager.DialogGate?.Handle(e);
        }

        private static void OnDocumentClosing(object sender, Autodesk.Revit.DB.Events.DocumentClosingEventArgs e)
        {
            if (!DocumentClosingGuard.Refuse(e.Document?.Title)) return;
            e.Cancel();
            CliLogger.Warn("document_close_refused", ("title", e.Document?.Title ?? "-"));
        }

        private static void OnDocumentChanged(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
        {
            try
            {
                WriteReceiptCapture.RecordChange(
                    Ids(e.GetAddedElementIds()),
                    Ids(e.GetDeletedElementIds()),
                    Ids(e.GetModifiedElementIds()));
            }
            catch (Exception ex)
            {
                CliLogger.Warn("write_receipt_change_failed", ("error", ex.Message));
            }
        }

        private static IEnumerable<long> Ids(ICollection<Autodesk.Revit.DB.ElementId> ids)
        {
            foreach (var id in ids)
                yield return ElementIdCompat.ValueOf(id);
        }

        private Assembly? CurrentDomain_AssemblyResolve(object sender, ResolveEventArgs args)
        {
            var assemblyName = new AssemblyName(args.Name);
            string location = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
            var file = Path.Combine(location, $"{assemblyName.Name}.dll");
            if (File.Exists(file))
            {
                return Assembly.LoadFrom(file);
            }
            return null;
        }

        /// <summary>
        /// Load a PNG embedded as a WPF Resource into the add-in assembly.
        /// Returns null on failure so the button simply renders without an icon.
        /// </summary>
        private static System.Windows.Media.Imaging.BitmapImage? LoadIcon(string relativePath)
        {
            try
            {
                var uri = new Uri(
                    $"pack://application:,,,/RevitCliBridge;component/{relativePath}",
                    UriKind.Absolute);
                return new System.Windows.Media.Imaging.BitmapImage(uri);
            }
            catch (Exception ex)
            {
                CliLogger.Warn($"Failed to load icon '{relativePath}': {ex.Message}");
                return null;
            }
        }
    }
}
