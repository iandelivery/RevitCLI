using System;
using System.Collections.Generic;
using System.Threading;
using RevitCliBridge.Models;

namespace RevitCliBridge.Host
{
    /// <summary>
    /// What one probe tick saw of the Revit process. <see cref="Windows"/>
    /// are the visible, enabled top-level windows of the Revit UI thread
    /// other than the main window, topmost first, with their text read.
    /// </summary>
    public sealed class ProbeResult
    {
        /// <summary>Handle of the main window, 0 when the process has none yet.</summary>
        public long MainWindow { get; set; }

        /// <summary>False while a modal dialog disables its owner.</summary>
        public bool MainWindowEnabled { get; set; } = true;

        /// <summary>
        /// Milliseconds since the main window last answered WM_NULL. The
        /// probe measures it without waiting on the UI thread.
        /// </summary>
        public long LastPumpMs { get; set; }

        public IReadOnlyList<WindowSighting> Windows { get; set; } = Array.Empty<WindowSighting>();
    }

    /// <summary>
    /// The task facts the host state is composed with.
    /// </summary>
    public readonly struct HostTaskFacts
    {
        public HostTaskFacts(string? activeTask, int queueDepth, bool taskWaiting = false)
        {
            ActiveTask = activeTask;
            QueueDepth = queueDepth;
            TaskWaiting = taskWaiting;
        }

        /// <summary>The id of the running task, or null.</summary>
        public string? ActiveTask { get; }

        /// <summary>The number of tasks waiting to run.</summary>
        public int QueueDepth { get; }

        /// <summary>
        /// True while a task is parked on a person with no window to show
        /// for it, as a destructive decision is: the state then reads
        /// <c>waiting_for_user</c> as it does for a dialog.
        /// </summary>
        public bool TaskWaiting { get; }
    }

    /// <summary>
    /// The one owner of <see cref="HostState"/>. A background thread reads
    /// the windows through <see cref="ProbeResult"/> every
    /// <see cref="ProbeIntervalMs"/>, the UI thread reports
    /// <c>DialogBoxShowing</c>, and every reader takes the last published
    /// <see cref="Snapshot"/>. Nothing here touches a Revit object, so any
    /// thread may read it.
    ///
    /// A window is the dialog only while the main window is disabled,
    /// which is what a modal dialog does to its owner. A floating palette
    /// or a modeless window leaves the main window enabled and is never a
    /// dialog. A disabled main window with no readable window still means
    /// a person is needed. <see cref="HostUiState.Unresponsive"/> needs a
    /// running task and a main window that left WM_NULL unanswered for the
    /// hang threshold; it is advisory and changes no task.
    /// </summary>
    public sealed class HostMonitor
    {
        public const int ProbeIntervalMs = 250;

        /// <summary>
        /// The hang threshold when the setting is zero or less.
        /// </summary>
        public const int DefaultHangThresholdSeconds = CliBridgeConfig.DefaultHangThresholdSeconds;

        /// <summary>
        /// The running monitor, or null while the bridge is stopped.
        /// </summary>
        public static HostMonitor? Current { get; private set; }

        private readonly object _gate = new();
        private readonly Func<ProbeResult> _probe;
        private readonly Func<HostTaskFacts> _facts;
        private readonly Func<int> _hangThresholdSeconds;
        private readonly DialogTracker _dialog;
        private readonly HostStateTracker _state = new();
        private readonly ManualResetEvent _stop = new(false);
        private Thread? _thread;

        /// <summary>
        /// A new GUID on every bridge load.
        /// </summary>
        public string BridgeInstanceId { get; } = Guid.NewGuid().ToString("N");

        /// <summary>
        /// The last published host state, or null before the first tick.
        /// </summary>
        public HostState? Snapshot { get; private set; }

        /// <summary>
        /// The main window the last tick saw, or 0 when the process had none.
        /// </summary>
        public long MainWindowHandle { get; private set; }

        /// <summary>
        /// Raised on the monitor's thread when a dialog that was there is
        /// gone, so a task parked on that dialog can resume.
        /// </summary>
        public event Action? DialogGone;

        private volatile bool _holdOpen;

        /// <summary>
        /// Tells the monitor that the ladder holds a dialog on the UI
        /// thread. While a hold is open the dialog has no window yet, so
        /// the monitor keeps it instead of clearing it after the event's
        /// grace ticks.
        /// </summary>
        public void SetHold(bool open) => _holdOpen = open;

        /// <summary>
        /// Forgets the dialog at once, for a hold that ended with an
        /// answer so no window ever comes.
        /// </summary>
        public void ClearDialog()
        {
            lock (_gate)
            {
                _dialog.Clear();
            }
        }

        public bool IsRunning => _thread is { IsAlive: true };

        /// <param name="probe">Reads the windows; runs on the monitor's thread.</param>
        /// <param name="facts">The running task and the queue depth; runs on
        /// the monitor's thread and on the UI thread.</param>
        /// <param name="hangThresholdSeconds">The configured hang threshold;
        /// zero or less means <see cref="DefaultHangThresholdSeconds"/>.</param>
        /// <param name="isExcluded">Class and title test for windows that are
        /// never the dialog.</param>
        public HostMonitor(Func<ProbeResult> probe, Func<HostTaskFacts> facts,
            Func<int>? hangThresholdSeconds = null, Func<string, string, bool>? isExcluded = null)
        {
            _probe = probe;
            _facts = facts;
            _hangThresholdSeconds = hangThresholdSeconds ?? (() => DefaultHangThresholdSeconds);
            _dialog = new DialogTracker(isExcluded ?? IsNeverADialog);
        }

        /// <summary>
        /// The title prefix of the bridge's settings window. Revit prefixes
        /// a task dialog it raises with the add-in's name, so a dialog is
        /// "Revit CLI Bridge - &lt;caption&gt;" and must not match this.
        /// </summary>
        public const string SettingsWindowTitlePrefix = "Revit CLI Bridge v";

        /// <summary>
        /// Windows that are never the dialog: Revit's progress windows,
        /// tooltips, the bridge's own settings window and its decision
        /// window, which is modeless and shows a person a question while
        /// Revit itself stays enabled.
        /// </summary>
        public static bool IsNeverADialog(string className, string title)
        {
            var text = title ?? string.Empty;
            return text.IndexOf("progress", StringComparison.OrdinalIgnoreCase) >= 0
                || text.StartsWith(SettingsWindowTitlePrefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, DecisionWindowTitle, StringComparison.Ordinal)
                || className == "tooltips_class32";
        }

        /// <summary>
        /// The title of the bridge's decision window, mirrored here because
        /// the host module may not reference the decisions module.
        /// </summary>
        public const string DecisionWindowTitle = "Revit CLI Bridge Decision";

        public void Start()
        {
            lock (_gate)
            {
                if (IsRunning) return;
                _stop.Reset();
                _thread = new Thread(Loop) { IsBackground = true, Name = "RevitCliBridge.HostProbe" };
                Current = this;
                _thread.Start();
            }
        }

        public void Stop()
        {
            Thread? thread;
            lock (_gate)
            {
                thread = _thread;
                if (Current == this) Current = null;
            }
            _stop.Set();
            if (thread is not null && thread != Thread.CurrentThread)
                thread.Join(TimeSpan.FromSeconds(2));
            lock (_gate)
            {
                _thread = null;
            }
        }

        private void Loop()
        {
            while (!_stop.WaitOne(ProbeIntervalMs))
            {
                try
                {
                    bool hadDialog = Snapshot?.Dialog is not null;
                    Tick(_probe(), DateTimeOffset.UtcNow);
                    if (hadDialog && Snapshot is { Dialog: null }) DialogGone?.Invoke();
                }
                catch (Exception ex)
                {
                    CliLogger.Warn("host_probe_failed", ("error", ex.Message));
                }
            }
        }

        /// <summary>
        /// The DialogBoxShowing event, raised on the UI thread before the
        /// window exists. Never throws, so Revit's own dialog path is safe.
        /// </summary>
        public void OnDialogBoxShowing(string? dialogId, string? message)
        {
            try
            {
                lock (_gate)
                {
                    var dialog = _dialog.OnEvent(dialogId ?? string.Empty, message ?? string.Empty, _facts().ActiveTask);
                    CliLogger.Info("host_dialog_event",
                        ("dialog_id", dialog.DialogId), ("in_command", dialog.InCommand ?? "-"));
                }
            }
            catch (Exception ex)
            {
                CliLogger.Warn("host_dialog_event_failed", ("error", ex.Message));
            }
        }

        /// <summary>
        /// Folds one probe result into the published state and returns it.
        /// </summary>
        public HostState Tick(ProbeResult result, DateTimeOffset now)
        {
            lock (_gate)
            {
                var facts = _facts();
                var modal = result.MainWindow != 0 && !result.MainWindowEnabled;
                var before = _dialog.Current?.Hwnd ?? 0;
                var dialog = _dialog.OnProbe(modal ? DialogWindows(result) : Array.Empty<WindowSighting>(), facts.ActiveTask);
                if (_holdOpen) dialog = _dialog.OnUnreadable(facts.ActiveTask);
                else if (modal && dialog is null) dialog = _dialog.OnUnreadable(facts.ActiveTask);
                if (dialog is not null && dialog.Hwnd != 0 && dialog.Hwnd != before)
                {
                    CliLogger.Info("host_dialog_seen",
                        ("hwnd", dialog.Hwnd), ("title", dialog.Title), ("buttons", string.Join("|", dialog.Buttons)));
                }

                MainWindowHandle = result.MainWindow;
                var pumpMs = result.MainWindow == 0 ? 0 : Math.Max(0, result.LastPumpMs);
                Snapshot = _state.Compose(dialog, facts.ActiveTask, facts.QueueDepth, pumpMs, ThresholdMs(), BridgeInstanceId, now, facts.TaskWaiting);
                return Snapshot;
            }
        }

        private static readonly WindowSighting[] NoWindows = Array.Empty<WindowSighting>();

        private static IReadOnlyList<WindowSighting> DialogWindows(ProbeResult result) => result.Windows ?? NoWindows;

        private int ThresholdMs()
        {
            var seconds = _hangThresholdSeconds();
            return (seconds > 0 ? seconds : DefaultHangThresholdSeconds) * 1000;
        }
    }
}
