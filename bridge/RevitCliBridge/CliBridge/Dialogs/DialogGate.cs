using System;
using Autodesk.Revit.UI.Events;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Dialogs
{
    /// <summary>
    /// The Revit side of the ladder: the <c>DialogBoxShowing</c> handler
    /// that asks <see cref="DialogLadder"/> and applies the answer, and
    /// the command the handler is running for. Runs on the UI thread. The
    /// event is never cancelled and no document is modified here.
    /// </summary>
    public sealed class DialogGate
    {
        private readonly DialogLadder _ladder;
        private QueuedCommand? _command;
        private int _depth;

        public DialogGate(DialogLadder ladder)
        {
            _ladder = ladder;
        }

        /// <summary>
        /// Raised on the UI thread when a hold opens: the task id, the
        /// dialog id, the message and how long the hold waits. The task
        /// parks on a person, the host monitor keeps the dialog while the
        /// hold is open, and the bridge raises a dialog decision for it.
        /// </summary>
        public Action<string, string, string, TimeSpan>? HoldOpened { get; set; }

        /// <summary>
        /// Raised on the UI thread when a hold ends, with the task id and
        /// the code, 0 when the hold ran out and the dialog goes native.
        /// </summary>
        public Action<string, int>? HoldClosed { get; set; }

        /// <summary>
        /// The command the main thread is running, so a dialog it raises
        /// finds its declared answers and its hold. Null between commands.
        /// </summary>
        public void EnterCommand(QueuedCommand? command) => _command = command;

        public void Handle(DialogBoxShowingEventArgs e)
        {
            var message = (e as TaskDialogShowingEventArgs)?.Message;
            var command = _command;
            TimeSpan? requestedHold = command?.DialogWaitSeconds is int seconds ? TimeSpan.FromSeconds(seconds) : null;
            var decision = _ladder.Resolve(e.DialogId, message, DialogLadder.DeclaredAnswers(command), requestedHold, _depth > 0);
            CliLogger.Info("dialog_ladder",
                ("dialog_id", e.DialogId ?? "-"),
                ("action", decision.Action.ToString().ToLowerInvariant()),
                ("source", decision.Source),
                ("task_id", command?.TaskId ?? "-"));

            if (decision.Action == LadderAction.Answer)
            {
                Override(e, decision.Code);
                return;
            }
            if (decision.Action != LadderAction.Hold || command is null) return;

            _depth++;
            try
            {
                HoldOpened?.Invoke(command.TaskId, e.DialogId ?? string.Empty, message ?? string.Empty, decision.Hold);
                var code = DialogHold.Run(command.TaskId, e.DialogId ?? string.Empty, message ?? string.Empty, decision.Hold);
                HoldClosed?.Invoke(command.TaskId, code);
                if (code != 0) Override(e, code);
            }
            catch (Exception ex)
            {
                CliLogger.Error("dialog_hold_failed", ("task_id", command.TaskId), ("error", ex.Message));
            }
            finally
            {
                _depth--;
            }
        }

        private static void Override(DialogBoxShowingEventArgs e, int code)
        {
            try
            {
                e.OverrideResult(code);
            }
            catch (Exception ex)
            {
                CliLogger.Error("dialog_override_failed", ("code", code), ("error", ex.Message));
            }
        }
    }
}
