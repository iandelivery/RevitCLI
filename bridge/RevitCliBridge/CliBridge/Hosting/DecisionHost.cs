using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using RevitCliBridge.Decisions;
using RevitCliBridge.Dialogs;
using RevitCliBridge.Models;
using RevitCliBridge.Tasks;

namespace RevitCliBridge.Hosting
{
    /// <summary>
    /// The bridge's decision service: owns the registry, raises the
    /// decisions the bridge itself needs, shows the window on the Revit
    /// thread, runs the notify hook and applies an answer to the dialog
    /// hold it was raised for. The registry is pure and knows nothing of
    /// Revit; everything here runs on the UI thread or hands work to it.
    /// </summary>
    public sealed class DecisionHost
    {
        public DecisionRegistry Registry { get; }

        private readonly Dispatcher _dispatcher;
        private readonly Dictionary<string, DecisionWindow> _windows = new Dictionary<string, DecisionWindow>(StringComparer.Ordinal);
        private bool _stopped;

        /// <param name="registry">The registry the bridge answers through.</param>
        /// <param name="dispatcher">The Revit UI thread's dispatcher, which
        /// shows the windows.</param>
        public DecisionHost(DecisionRegistry registry, Dispatcher dispatcher)
        {
            Registry = registry;
            _dispatcher = dispatcher;
        }

        /// <summary>
        /// Raises a decision, runs the notify hook for it and, when asked,
        /// shows the window on the UI thread. Returns the record and the
        /// single-use token, which is shown here and nowhere else.
        /// </summary>
        /// <param name="window">True to show the decision window.</param>
        /// <param name="grantOf">The grant each option gives; none by default.</param>
        /// <param name="answered">Called on the UI thread when a click in
        /// the window settled the decision, to apply the answer.</param>
        public (DecisionRecord Record, string Token) Raise(DecisionKind kind, string? taskId, string? runId, string question,
            IReadOnlyList<DecisionOption> options, TimeSpan ttl, string? fingerprint, bool window,
            Func<DecisionOption, DecisionGrant>? grantOf = null, Action<DecisionRecord>? answered = null)
        {
            var (record, token) = Registry.Raise(kind, taskId, runId, question, options, ttl, fingerprint);
            Announce(record, window, grantOf ?? (_ => DecisionGrant.None), answered);
            return (record, token);
        }

        /// <summary>
        /// Logs a raised decision, runs the notify hook for it and, when
        /// asked, shows the window on the UI thread.
        /// </summary>
        private void Announce(DecisionRecord record, bool window, Func<DecisionOption, DecisionGrant> grantOf, Action<DecisionRecord>? answered)
        {
            CliLogger.Info("decision_raised",
                ("decision_id", record.DecisionId), ("kind", record.Kind.ToWire()), ("task_id", record.TaskId ?? "-"),
                ("ttl_seconds", (int)(record.ExpiresAt - record.CreatedAt).TotalSeconds));
            new DecisionNotifier(CliBridgeConfigLoader.Config.NotifyCommand).Notify(record);
            if (window) Show(record, grantOf, answered);
        }

        /// <summary>
        /// Shows the window for a pending record, on the UI thread. From
        /// another thread the window is shown through the dispatcher and
        /// this call returns at once.
        /// </summary>
        public void Show(DecisionRecord record, Func<DecisionOption, DecisionGrant> grantOf, Action<DecisionRecord>? answered = null)
        {
            if (_dispatcher.CheckAccess()) ShowNow(record, grantOf, answered);
            else _dispatcher.BeginInvoke(new Action(() => ShowNow(record, grantOf, answered)));
        }

        /// <summary>
        /// The gate of a destructive command, on the UI thread: raises the
        /// decision, parks the task on a person with the decision on its
        /// waiting event, waits in a dispatcher frame for the answer or the
        /// configured time to live, and resumes the task. A grant that
        /// covers the task and the document lets the command through
        /// without a decision. A batch routes its
        /// sub-commands under synthetic task ids the registry does not
        /// know, so the decision is bound to the running root task, and a
        /// grant given for it covers the whole batch. Only such a command
        /// can ask again, so only its window offers allow for this task.
        /// The question names the documents the command will close when it
        /// closes any besides the active one. The decision's window is
        /// closed here once the wait ends, whatever the verdict, so it is
        /// gone before the caller runs the handler.
        /// </summary>
        public (DecisionGate.Verdict Verdict, DecisionRecord? Record) AuthorizeDestructive(string taskId, string command, string? documentTitle, string? fingerprint,
            IReadOnlyList<DocumentToClose>? documentsToClose = null)
        {
            var root = TaskRegistry.GetTask(taskId) is null ? TaskRegistry.ActiveTaskId() ?? taskId : taskId;
            var ttl = TimeSpan.FromSeconds(CliBridgeConfigLoader.Config.DecisionTtlSeconds);
            var language = UiLanguage.Index(UiLanguage.Current);
            var question = DecisionGate.Question(command, documentTitle, documentsToClose);
            DecisionRecord? parked = null;
            var (verdict, record) = DecisionGate.Authorize(Registry, root, fingerprint, question, ttl,
                DecisionGate.DestructiveOptions(language, canAskAgain: root != taskId),
                id => DecisionWait.Run(Registry, id, ttl),
                () => TaskStateMachine.SetWaitingForUser(TaskRegistry.GetTask(root), parked),
                () => TaskRegistry.ResumeWaiting(root),
                raised =>
                {
                    parked = raised;
                    Announce(raised, true, DecisionGate.GrantOf, ApplyAnswer);
                });
            if (record is not null && _windows.TryGetValue(record.DecisionId, out var window)) window.ForceClose();
            CliLogger.Info("destructive_gate",
                ("task_id", root), ("command", command), ("verdict", verdict.ToString().ToLowerInvariant()),
                ("decision_id", record?.DecisionId ?? "-"), ("choice", record?.Choice ?? "-"));
            if (verdict != DecisionGate.Verdict.Allowed) Registry.CancelForTask(root);
            return (verdict, record);
        }

        /// <summary>
        /// Applies a settled dialog decision to the hold it was raised for:
        /// the frame leaves and Revit gets the button's code. Nothing
        /// happens for another kind of decision, a decision without a task,
        /// or a hold that is gone.
        /// </summary>
        public void ApplyAnswer(DecisionRecord record)
        {
            if (record.Kind != DecisionKind.Dialog || record.TaskId is null || record.Choice is null) return;
            var outcome = TaskRegistry.Answer(record.TaskId, record.Choice);
            CliLogger.Info("decision_applied",
                ("decision_id", record.DecisionId), ("task_id", record.TaskId), ("choice", record.Choice),
                ("hold", outcome.ToString().ToLowerInvariant()));
        }

        /// <summary>
        /// Folds an answer that came through the task answer endpoint into
        /// the pending dialog decision of the task, so the record says who
        /// answered and with what. An answer that names no option leaves
        /// the record as it is.
        /// </summary>
        public void RecordAnswer(string taskId, string choice)
        {
            var pending = Registry.PendingForTask(taskId);
            if (pending is null) return;
            var option = pending.Options.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, choice, StringComparison.OrdinalIgnoreCase));
            if (option is null) return;
            var outcome = Registry.Decide(pending.DecisionId, option.Id, null, DecidedBy.Human, Channel.Cli);
            CliLogger.Info("decision_answered_by_task_endpoint",
                ("decision_id", pending.DecisionId), ("task_id", taskId), ("choice", option.Id), ("outcome", outcome.ToString()));
        }

        /// <summary>
        /// Ends what a hold leaves behind: a decision still pending for the
        /// task expires or is cancelled, so nothing waits for a person
        /// over a dialog that is gone.
        /// </summary>
        public void HoldEnded(string taskId)
        {
            Registry.Expire();
            Registry.CancelForTask(taskId);
        }

        /// <summary>
        /// Closes every open window when the bridge stops. The closing
        /// guard is lifted first, so a window cannot keep the stop.
        /// </summary>
        public void CloseAll()
        {
            _stopped = true;
            foreach (var window in _windows.Values.ToList())
            {
                try { window.ForceClose(); }
                catch (Exception ex) { CliLogger.Warn("decision_window_close_failed", ("error", ex.Message)); }
            }
        }

        private void ShowNow(DecisionRecord record, Func<DecisionOption, DecisionGrant> grantOf, Action<DecisionRecord>? answered)
        {
            if (_stopped || _windows.ContainsKey(record.DecisionId)) return;
            if (Registry.Get(record.DecisionId) is not { State: DecisionState.Pending }) return;
            DecisionWindow window;
            try
            {
                window = new DecisionWindow(record, Registry, grantOf, answered);
            }
            catch (Exception ex)
            {
                CliLogger.Warn("decision_window_failed", ("decision_id", record.DecisionId), ("error", ex.Message));
                return;
            }
            window.Closed += (_, _) => _windows.Remove(record.DecisionId);
            _windows[record.DecisionId] = window;
            try
            {
                window.Show();
                CliLogger.Info("decision_window_shown", ("decision_id", record.DecisionId));
            }
            catch (Exception ex)
            {
                _windows.Remove(record.DecisionId);
                CliLogger.Warn("decision_window_failed", ("decision_id", record.DecisionId), ("error", ex.Message));
            }
        }
    }
}
