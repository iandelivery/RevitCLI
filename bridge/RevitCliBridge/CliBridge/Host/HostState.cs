using System;
using System.Collections.Generic;
using System.Linq;
namespace RevitCliBridge.Host
{
    /// <summary>
    /// What the Revit UI is doing, as far as the bridge can tell from the
    /// outside. Published on every host payload in the client's naming.
    /// </summary>
    public enum HostUiState
    {
        Idle,
        Running,
        WaitingForUser,
        Unresponsive
    }

    /// <summary>
    /// One dialog the host is showing, as the bridge last saw it.
    /// </summary>
    public sealed class DialogInfo
    {
        /// <summary>
        /// Where the bridge learned of the dialog: the DialogBoxShowing
        /// event, or the window probe.
        /// </summary>
        public string Source { get; set; } = "probe";

        /// <summary>
        /// Revit's dialog id, empty for a standard message box.
        /// </summary>
        public string DialogId { get; set; } = string.Empty;

        public long Hwnd { get; set; }

        public string Title { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;

        public IReadOnlyList<string> Buttons { get; set; } = Array.Empty<string>();

        /// <summary>
        /// True when a button caption names a destructive answer.
        /// </summary>
        public bool Destructive { get; set; }

        /// <summary>
        /// The task that was running when the dialog appeared, or null.
        /// </summary>
        public string? InCommand { get; set; }
    }

    /// <summary>
    /// The host state at one moment. <see cref="Since"/> is when
    /// <see cref="UiState"/> last changed.
    /// </summary>
    public sealed class HostState
    {
        public HostUiState UiState { get; set; }
        public string? ActiveTask { get; set; }
        public int QueueDepth { get; set; }
        public DialogInfo? Dialog { get; set; }
        public long LastPumpMs { get; set; }
        public string BridgeInstanceId { get; set; } = string.Empty;
        public DateTimeOffset Since { get; set; }
    }

    /// <summary>
    /// Decides which window the host is showing as a dialog. Pure: the
    /// probe and the event feed hand it sightings, and tests inject them.
    /// A sighting of a progress window or of the bridge's own window is
    /// never a dialog. The event feed names a dialog at once, before the
    /// window exists, and the probe then enriches it with the handle, the
    /// text and the buttons. A dialog the probe has not seen for two
    /// consecutive ticks is gone.
    /// </summary>
    public sealed class DialogTracker
    {
        /// <summary>
        /// Caption fragments that make a button destructive.
        /// </summary>
        public static readonly string[] DestructiveCaptions = { "Delete", "Overwrite", "Discard", "Purge", "Remove", "Destroy" };

        private const int MissingTicksBeforeGone = 2;

        /// <summary>
        /// Ticks a dialog named by the event alone survives without a
        /// window: three seconds at the probe's 250 ms tick.
        /// </summary>
        private const int EventGraceTicks = 12;

        private readonly Func<string, string, bool> _isExcluded;
        private DialogInfo? _dialog;
        private int _missingTicks;

        /// <param name="isExcluded">Class or title test for windows that are
        /// never a dialog: progress windows and the bridge's own windows.
        /// Receives the class name and the title.</param>
        public DialogTracker(Func<string, string, bool>? isExcluded = null)
        {
            _isExcluded = isExcluded ?? ((_, _) => false);
        }

        public DialogInfo? Current => _dialog;

        /// <summary>
        /// The DialogBoxShowing event raised for <paramref name="dialogId"/>
        /// with <paramref name="message"/>. Starts the dialog when none is
        /// open, or updates its text when the probe already found it.
        /// </summary>
        public DialogInfo OnEvent(string dialogId, string message, string? inCommand)
        {
            if (_dialog is null)
            {
                _dialog = new DialogInfo { Source = "event", DialogId = dialogId ?? string.Empty, Text = message ?? string.Empty, InCommand = inCommand };
            }
            else
            {
                _dialog.DialogId = dialogId ?? _dialog.DialogId;
                if (!string.IsNullOrEmpty(message)) _dialog.Text = message;
                if (_dialog.Source == "probe") _dialog.Source = "event";
            }
            _missingTicks = 0;
            return _dialog;
        }

        /// <summary>
        /// The probe's sighting of one tick. <paramref name="candidates"/>
        /// are the windows that may be the dialog, topmost first. The first
        /// one that is not excluded is the dialog. An open dialog the probe
        /// no longer sees is kept for one more tick, then cleared; a dialog
        /// only the event has named, so without a window yet, is kept for
        /// <see cref="EventGraceTicks"/> ticks, because the event fires
        /// before the window exists.
        /// </summary>
        public DialogInfo? OnProbe(IEnumerable<WindowSighting> candidates, string? inCommand)
        {
            var seen = false;
            foreach (var candidate in candidates)
            {
                if (_isExcluded(candidate.ClassName, candidate.Title)) continue;
                var sameWindow = _dialog is not null && (_dialog.Hwnd == 0 || _dialog.Hwnd == candidate.Hwnd);
                if (sameWindow)
                {
                    _dialog!.Hwnd = candidate.Hwnd;
                    _dialog.Title = candidate.Title;
                    if (!string.IsNullOrEmpty(candidate.Text)) _dialog.Text = candidate.Text;
                    _dialog.Buttons = candidate.Buttons;
                }
                else
                {
                    _dialog = new DialogInfo
                    {
                        Source = "probe",
                        Hwnd = candidate.Hwnd,
                        Title = candidate.Title,
                        Text = candidate.Text,
                        Buttons = candidate.Buttons,
                        InCommand = inCommand
                    };
                }
                _dialog.Destructive = candidate.Buttons.Any(IsDestructive);
                _missingTicks = 0;
                seen = true;
                break;
            }
            if (!seen && _dialog is not null)
            {
                _missingTicks++;
                int limit = _dialog.Hwnd == 0 ? EventGraceTicks : MissingTicksBeforeGone;
                if (_missingTicks >= limit) _dialog = null;
            }
            return _dialog;
        }

        /// <summary>
        /// The main window is disabled, so a modal dialog is up, but the
        /// probe found no window for it. Keeps the dialog open, or opens
        /// one without a window, so the state still says a person is needed.
        /// </summary>
        public DialogInfo OnUnreadable(string? inCommand)
        {
            if (_dialog is null)
            {
                _dialog = new DialogInfo { Source = "probe", InCommand = inCommand };
            }
            _missingTicks = 0;
            return _dialog;
        }

        /// <summary>
        /// Forgets the dialog.
        /// </summary>
        public void Clear()
        {
            _dialog = null;
            _missingTicks = 0;
        }

        /// <summary>
        /// True when the button caption names a destructive answer.
        /// </summary>
        public static bool IsDestructive(string caption)
        {
            var text = (caption ?? string.Empty).Trim();
            return DestructiveCaptions.Any(c => text.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    /// <summary>
    /// One window the probe saw on one tick.
    /// </summary>
    public readonly struct WindowSighting
    {
        public WindowSighting(long hwnd, string className, string title, string text, IReadOnlyList<string> buttons)
        {
            Hwnd = hwnd;
            ClassName = className;
            Title = title;
            Text = text;
            Buttons = buttons;
        }

        public long Hwnd { get; }
        public string ClassName { get; }
        public string Title { get; }
        public string Text { get; }
        public IReadOnlyList<string> Buttons { get; }
    }

    /// <summary>
    /// Composes <see cref="HostState"/> from the dialog, the task facts
    /// and the pump. Pure: callers hand in every fact and the clock.
    /// <see cref="HostUiState.WaitingForUser"/> wins over every other
    /// state, because a dialog holds the thread or a task is parked on a
    /// person. <see cref="HostUiState.Unresponsive"/>
    /// needs a running task, no dialog, and a pump silent for at least the
    /// hang threshold. It is advisory and never changes the task.
    /// </summary>
    public sealed class HostStateTracker
    {
        private HostUiState _last = HostUiState.Idle;
        private DateTimeOffset _since = DateTimeOffset.MinValue;
        private bool _started;

        /// <summary>
        /// The state for this tick.
        /// </summary>
        public HostState Compose(DialogInfo? dialog, string? activeTask, int queueDepth, long lastPumpMs,
            int hangThresholdMs, string bridgeInstanceId, DateTimeOffset now, bool taskWaiting = false)
        {
            var state = dialog is not null || taskWaiting ? HostUiState.WaitingForUser
                : activeTask is not null && lastPumpMs >= hangThresholdMs ? HostUiState.Unresponsive
                : activeTask is not null ? HostUiState.Running
                : HostUiState.Idle;
            if (!_started || state != _last)
            {
                _last = state;
                _since = now;
                _started = true;
            }
            return new HostState
            {
                UiState = state,
                ActiveTask = activeTask,
                QueueDepth = queueDepth,
                Dialog = dialog,
                LastPumpMs = lastPumpMs,
                BridgeInstanceId = bridgeInstanceId,
                Since = _since
            };
        }

        /// <summary>
        /// The wire name of a UI state.
        /// </summary>
        public static string ToWire(HostUiState state) => state switch
        {
            HostUiState.WaitingForUser => "waiting_for_user",
            _ => state.ToString().ToLowerInvariant()
        };

        /// <summary>
        /// The JSON payload of a host state. Every key is always present,
        /// so a client reads <c>active_task</c> and <c>dialog</c> as null
        /// instead of looking for them.
        /// </summary>
        public static Dictionary<string, object?> ToPayload(HostState state)
        {
            var payload = new Dictionary<string, object?>
            {
                ["ui_state"] = ToWire(state.UiState),
                ["active_task"] = state.ActiveTask,
                ["queue_depth"] = state.QueueDepth,
                ["dialog"] = state.Dialog is { } dialog ? DialogPayload(dialog) : null,
                ["last_pump_ms"] = state.LastPumpMs,
                ["bridge_instance_id"] = state.BridgeInstanceId,
                ["since"] = state.Since.ToString("o")
            };
            return payload;
        }

        private static Dictionary<string, object?> DialogPayload(DialogInfo dialog) => new()
        {
            ["source"] = dialog.Source,
            ["dialog_id"] = dialog.DialogId,
            ["hwnd"] = dialog.Hwnd,
            ["title"] = dialog.Title,
            ["text"] = dialog.Text,
            ["buttons"] = dialog.Buttons,
            ["destructive"] = dialog.Destructive,
            ["in_command"] = dialog.InCommand
        };
    }
}
