using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using RevitCliBridge.Tasks;
using RevitCliBridge.Transport;
using RevitCliBridge.Discovery;
using RevitCliBridge.Dialogs;
using RevitCliBridge.Decisions;
using RevitCliBridge.Host;

namespace RevitCliBridge.Hosting
{
    /// <summary>
    /// Manage CLI Bridge state.
    /// Provides start, stop, and toggle functionality for CLI Bridge.
    /// Supports dynamic port allocation and instance registry for multi-instance scenarios.
    /// </summary>
    public static class CliBridgeStateManager
    {
        private static readonly object _lock = new();
        private static CliHttpServer? _cliServer;
        private static ExternalEvent? _cliExternalEvent;
        private static volatile bool _isEnabled;
        private static int _revitVersion;
        private static int _actualPort;
        private static UIApplication? _uiApp;
        private static Thread? _uiThread;
        private static ConfigReloadCoordinator? _configReload;
        private static HostMonitor? _hostMonitor;
        private static DialogGate? _dialogGate;
        private static DecisionHost? _decisions;

        /// <summary>
        /// Get if CLI Bridge is enabled.
        /// </summary>
        public static bool IsEnabled => _isEnabled;

        /// <summary>
        /// Get external event instance for TaskRegistry.
        /// </summary>
        public static ExternalEvent? RevitEvent => _cliExternalEvent;

        /// <summary>
        /// Get the Revit version (year, e.g. 2022) of the running instance.
        /// </summary>
        public static int RevitVersion => _revitVersion;

        /// <summary>
        /// Get the actual port the bridge is listening on.
        /// May differ from config if auto_port is enabled.
        /// </summary>
        public static int ActualPort => _actualPort;

        /// <summary>
        /// Get the UIApplication reference (set by CliCommandHandler on first execution).
        /// </summary>
        public static UIApplication? UIApplication => _uiApp;

        /// <summary>
        /// The reload coordinator, or null before Initialize and after Cleanup.
        /// </summary>
        public static ConfigReloadCoordinator? ConfigReload => _configReload;

        /// <summary>
        /// The host monitor of the running bridge, or null while it is
        /// stopped. It owns the published host state.
        /// </summary>
        public static HostMonitor? HostMonitor => _hostMonitor;

        /// <summary>
        /// The dialog gate of the running bridge, or null while it is
        /// stopped. BridgeApp forwards every DialogBoxShowing to it.
        /// </summary>
        public static DialogGate? DialogGate => _dialogGate;

        /// <summary>
        /// The decision service of the running bridge, or null while it is
        /// stopped. The HTTP threads raise, list and answer through it and
        /// the router asks it before a destructive command runs.
        /// </summary>
        public static DecisionHost? Decisions => _decisions;

        /// <summary>
        /// Store the UIApplication reference for use by endpoints that need
        /// access to the active document (e.g. /api/llms.txt).
        /// Called by CliCommandHandler.Execute on each wake-up.
        /// </summary>
        public static void SetUIApplication(UIApplication app)
        {
            Volatile.Write(ref _uiApp, app);
        }

        /// <summary>
        /// Initialize CLI Bridge.
        /// Based on the enabled value in configuration, decide if to enable it by default.
        /// </summary>
        /// <param name="revitVersion">Revit version year (e.g. 2022). 0 if unknown.</param>
        public static void Initialize(int revitVersion = 0)
        {
            lock (_lock)
            {
                if (_isEnabled)
                {
                    CliLogger.Info("CLI Bridge is already enabled.");
                    return;
                }

                _revitVersion = revitVersion;
                _uiThread = Thread.CurrentThread;
                var config = CliBridgeConfigLoader.Config;
                StartConfigReload();

                if (!config.Enabled)
                {
                    CliLogger.Info("CLI Bridge is disabled in configuration. Use the toggle command to enable it.");
                    _isEnabled = false;
                    return;
                }

                int port = ResolvePort(config);
                _isEnabled = StartBridge(port);
            }
        }

        /// <summary>
        /// Toggle CLI Bridge on/off.
        /// </summary>
        /// <returns>State after toggle (true = enabled, false = disabled)</returns>
        public static bool Toggle()
        {
            lock (_lock)
            {
                if (_isEnabled)
                {
                    CliLogger.Info($"Begin to disable CLI Bridge...");
                    bool stopped = Stop();
                    _isEnabled = !stopped;
                }
                else
                {
                    CliLogger.Info($"Begin to enable CLI Bridge...");
                    var config = CliBridgeConfigLoader.Config;
                    int port = ResolvePort(config);
                    _isEnabled = StartBridge(port);
                }
                return _isEnabled;
            }
        }

        /// <summary>
        /// Starts the config file watcher. Every later change to the file is
        /// reloaded on the coordinator's own thread; nothing reloads on the
        /// Revit thread.
        /// </summary>
        private static void StartConfigReload()
        {
            if (_configReload is not null)
                return;
            var path = CliBridgeConfigLoader.ResolveConfigPath();
            _configReload = new ConfigReloadCoordinator(
                path,
                CliBridgeConfigLoader.Snapshots,
                CliBridgeConfigLoader.CreateFileLoader(),
                new FileSystemWatcherDetector(path),
                ConfigReloadCoordinator.DefaultDebounce);
            _configReload.Subscribe((_, _) => CommandSchemaCache.Invalidate());
            _configReload.Start();
        }

        private static int ResolvePort(CliBridgeConfig config)
        {
            if (config.AutoPort && _revitVersion > 0)
            {
                return PortAllocator.AllocatePort(_revitVersion, config.Port);
            }
            return config.Port;
        }

        private static bool StartBridge(int port)
        {
            try
            {
                if (_isEnabled)
                {
                    CliLogger.Info("CLI Bridge is already enabled.");
                    return false;
                }

                if (_cliServer != null)
                {
                    CliLogger.Warn("Found server instances; attempting to clean them up...");
                    try { _cliServer.Stop(); } catch { }
                    try { _cliServer.Dispose(); } catch { }
                    _cliServer = null;
                }

                InstanceRegistry.CleanupStale();
                CliLogger.Info("data_directory", ("data_dir", CliDataDirectory.Resolve()), ("log_dir", CliLogger.LogDirectory));
                PurgeFailureJournal();
                MarkLostOperations();
                StartDecisions();

                var handler = new CliCommandHandler();
                _cliExternalEvent = ExternalEvent.Create(handler);
                TaskRegistry.RevitEvent = _cliExternalEvent;

                int pid = Process.GetCurrentProcess().Id;
                _cliServer = new CliHttpServer(port);
                _cliServer.SetIdentity(_revitVersion, pid);
                _cliServer.Start();
                _actualPort = _cliServer.Port;

                var probe = new HostProbe((uint)pid);
                _hostMonitor = new HostMonitor(probe.Tick, HostFacts, () => CliBridgeConfigLoader.Config.HangThresholdSeconds);
                _hostMonitor.DialogGone += OnDialogGone;
                _hostMonitor.Start();

                DialogLadder.Active = new DialogLadder(CurrentRules, () => TimeSpan.FromSeconds(CliBridgeConfigLoader.Config.DialogWaitSeconds));
                _dialogGate = new DialogGate(DialogLadder.Active);
                _dialogGate.HoldOpened = (taskId, dialogId, message, hold) =>
                {
                    _hostMonitor?.SetHold(true);
                    var raised = _decisions?.Raise(DecisionKind.Dialog, taskId, null, DecisionGate.HoldQuestion(dialogId, message),
                        DecisionGate.HoldOptions, hold, FingerprintOfRunning(taskId), window: true, answered: _decisions.ApplyAnswer);
                    TaskStateMachine.SetWaitingForUser(TaskRegistry.GetTask(taskId), raised?.Record);
                };
                _dialogGate.HoldClosed = (taskId, code) =>
                {
                    _hostMonitor?.SetHold(false);
                    if (code != 0)
                    {
                        _hostMonitor?.ClearDialog();
                        TaskRegistry.SetRunning(taskId);
                    }
                    _decisions?.HoldEnded(taskId);
                };

                var pluginDir = System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(typeof(CliBridgeStateManager).Assembly.Location) ?? "",
                    "CliBridgePlugins");
                BridgePluginLoader.LoadPlugins(
                    pluginDir,
                    allowUnsigned: CliBridgeConfigLoader.Config.AllowUnsignedPlugins,
                    trustedPublishers: CliBridgeConfigLoader.Config.TrustedPublishers);

                InstanceRegistry.Register(new InstanceRegistry.InstanceInfo
                {
                    Pid = pid,
                    Version = _revitVersion,
                    Port = _actualPort,
                    Document = null,
                    StartedAt = DateTime.UtcNow,
                    Hostname = "localhost",
                    CommandsCount = CommandRouter.GetAllHandlers().Count(),
                    ApiKey = CliBridgeConfigLoader.Config.ApiKey,
                    DefaultTimeoutSeconds = CliBridgeConfigLoader.Config.TimeoutSeconds
                });

                CliLogger.Info($"CLI Bridge enabled on port {_actualPort} (Revit {_revitVersion}, PID {pid}).");
                return true;
            }
            catch (Exception ex)
            {
                _hostMonitor?.Stop();
                _hostMonitor = null;
                _decisions?.CloseAll();
                _decisions = null;
                CliLogger.Error($"Failed to enable CLI Bridge: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// The registry of the running bridge. Decisions a crash left
        /// pending are cancelled in the journal, because their tasks are
        /// lost; the journal is purged like the failure journal. A journal
        /// that cannot be read or purged is logged and left alone: the
        /// bridge starts with an empty registry either way.
        /// </summary>
        private static void StartDecisions()
        {
            var journal = DecisionJournal.Default;
            var registry = new DecisionRegistry(journal: journal);
            try
            {
                int lost = registry.MarkLostOnStartup();
                if (lost > 0) CliLogger.Warn("decisions_marked_lost", ("count", lost));
                journal.PurgeOldDays(DateTime.Today);
            }
            catch (Exception ex)
            {
                CliLogger.Warn("decision_journal_startup_failed", ("error", ex.Message));
            }
            _decisions = new DecisionHost(registry, Dispatcher.FromThread(_uiThread!) ?? Dispatcher.CurrentDispatcher);
        }

        private static string? FingerprintOfRunning(string taskId)
        {
            var document = _uiApp?.ActiveUIDocument?.Document;
            return document is null ? null : DocumentFingerprint.Of(document.Title, document.PathName);
        }

        /// <summary>
        /// The task facts of the host state: the task the main thread is
        /// on, running or parked on a person, the queue depth, and whether
        /// it is parked.
        /// </summary>
        private static HostTaskFacts HostFacts()
        {
            string? waiting = TaskRegistry.WaitingTaskId();
            return new HostTaskFacts(TaskRegistry.ActiveTaskId() ?? waiting, TaskRegistry.PendingCount(), waiting is not null);
        }

        private static DateTime _rulesStamp = DateTime.MinValue;
        private static DialogRules _rules = DialogRules.Empty;

        /// <summary>
        /// The user's dialog rules, read again whenever the file changed.
        /// Called on the UI thread only. A data directory that cannot be
        /// resolved, or a file that cannot be stamped or read, logs
        /// <c>dialog_rules_unreadable</c> and answers with no rules, so
        /// the ladder still runs and no dialog is lost to an exception.
        /// </summary>
        private static DialogRules CurrentRules()
        {
            try
            {
                var path = System.IO.Path.Combine(CliDataDirectory.Resolve(), "dialog_rules.json");
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (stamp != _rulesStamp)
                {
                    _rulesStamp = stamp;
                    _rules = DialogRules.Load(path);
                    CliLogger.Info("dialog_rules_loaded", ("path", "dialog_rules.json"), ("count", _rules.Rules.Count));
                }
                return _rules;
            }
            catch (Exception ex)
            {
                CliLogger.Warn("dialog_rules_unreadable", ("error", ex.Message));
                return DialogRules.Empty;
            }
        }

        private static void OnDialogGone()
        {
            var waiting = TaskRegistry.WaitingTaskId();
            if (waiting is not null) TaskRegistry.ResumeWaiting(waiting);
        }

        private static void PurgeFailureJournal()
        {
            try
            {
                FailureJournal.Default.PurgeOldDays(DateTime.Today);
            }
            catch (Exception ex)
            {
                CliLogger.Warn("failure_journal_purge_failed", ("error", ex.Message));
            }
        }

        private static void MarkLostOperations()
        {
            try
            {
                int marked = TaskRegistry.MarkLostOnStartup();
                if (marked > 0)
                    CliLogger.Warn("operation_ledger_marked_lost", ("count", marked));
                TaskRegistry.Ledger.PurgeOldDays(DateTime.Today);
            }
            catch (Exception ex)
            {
                CliLogger.Warn("operation_ledger_startup_failed", ("error", ex.Message));
            }
        }

        /// <summary>
        /// Stop CLI Bridge.
        /// </summary>
        public static bool Stop()
        {
            if (!_isEnabled)
            {
                CliLogger.Info("CLI Bridge is already disabled.");
                return false;
            }

            try
            {
                _cliServer?.Stop();
            }
            catch (Exception ex)
            {
                CliLogger.Warn($"Error stopping CLI server: {ex.Message}");
                return false;
            }

            bool disposed = false;
            try
            {
                _cliServer?.Dispose();
                disposed = true;
            }
            catch (Exception ex)
            {
                CliLogger.Error($"Error disposing CLI server: {ex.Message}");
                return false;
            }

            if (disposed)
            {
                DialogLadder.Active = null;
                _dialogGate = null;
                _decisions?.CloseAll();
                _decisions = null;
                _hostMonitor?.Stop();
                _hostMonitor = null;
                InstanceRegistry.Unregister();

                _cliServer = null;
                _cliExternalEvent = null;
                TaskRegistry.RevitEvent = null;
                _actualPort = 0;
                CliLogger.Info("CLI Bridge disabled.");
                return true;
            }
            else
            {
                CliLogger.Error("CLI Bridge failed to stop completely; state remains enabled.");
                return false;
            }
        }

        /// <summary>
        /// Complete cleanup of CLI Bridge resources.
        /// </summary>
        public static void Cleanup()
        {
            lock (_lock)
            {
                _ = Stop();
                _configReload?.Dispose();
                _configReload = null;
            }
            CliLogger.Shutdown();
        }

        /// <summary>
        /// Update the active document name in the instance registry.
        /// Called when the active document changes in Revit.
        /// </summary>
        public static void UpdateActiveDocument(string? documentName)
        {
            InstanceRegistry.UpdateDocument(documentName);
        }
    }
}
