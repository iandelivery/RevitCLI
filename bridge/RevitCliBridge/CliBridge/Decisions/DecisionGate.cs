using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Models;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// The two decisions the bridge raises on its own and how their
    /// answers read. A dialog hold offers the buttons the bridge can apply;
    /// a destructive command offers allow once and decline, plus allow for
    /// this task when the task can ask again, the two allows being
    /// destructive options a rule may choose only under a live grant. The
    /// gate itself is pure: it raises the decision, parks the task through
    /// the callbacks, waits through the injected wait and reads the settled
    /// record.
    /// </summary>
    public static class DecisionGate
    {
        public const string AllowOnce = "allow_once";
        public const string AllowForTask = "allow_for_task";
        public const string Decline = "decline";

        /// <summary>
        /// The buttons a held dialog can be answered with: the common
        /// captions and the four command links of the bridge's button
        /// table. None is destructive.
        /// </summary>
        public static readonly IReadOnlyList<DecisionOption> HoldOptions = new[]
        {
            new DecisionOption("ok", "OK"),
            new DecisionOption("cancel", "Cancel"),
            new DecisionOption("yes", "Yes"),
            new DecisionOption("no", "No"),
            new DecisionOption("close", "Close"),
            new DecisionOption("commandlink1", "Command link 1"),
            new DecisionOption("commandlink2", "Command link 2"),
            new DecisionOption("commandlink3", "Command link 3"),
            new DecisionOption("commandlink4", "Command link 4")
        };

        /// <summary>
        /// The options of a destructive decision in the window's language:
        /// allow once, allow for this task when the task can ask again, and
        /// decline. A task that cannot ask again, a standalone command,
        /// would gain nothing from a grant, so its window offers two.
        /// </summary>
        public static IReadOnlyList<DecisionOption> DestructiveOptions(int language, bool canAskAgain)
        {
            var allowOnce = new DecisionOption(AllowOnce, UiText.Get("decision.option.allow_once", language), true);
            var decline = new DecisionOption(Decline, UiText.Get("decision.option.decline", language));
            return canAskAgain
                ? new[] { allowOnce, new DecisionOption(AllowForTask, UiText.Get("decision.option.allow_for_task", language), true), decline }
                : new[] { allowOnce, decline };
        }

        /// <summary>
        /// The grant an answer gives: allow for this task gives a task
        /// grant, allow once gives once, everything else none.
        /// </summary>
        public static DecisionGrant GrantOf(DecisionOption option) => option.Id switch
        {
            AllowForTask => DecisionGrant.Task,
            AllowOnce => DecisionGrant.Once,
            _ => DecisionGrant.None
        };

        /// <summary>
        /// What the gate ended with.
        /// </summary>
        public enum Verdict
        {
            /// <summary>The handler may run: a grant covered it or a person allowed it.</summary>
            Allowed,
            /// <summary>A person declined; the task fails not started.</summary>
            Declined,
            /// <summary>Nobody answered in time, or the decision was cancelled; the task fails not started.</summary>
            Expired
        }

        /// <summary>
        /// The question a destructive command asks.
        /// </summary>
        public static string Question(string command, string? documentTitle) =>
            documentTitle is null
                ? $"Command '{command}' can destroy or overwrite work. Allow it?"
                : $"Command '{command}' can destroy or overwrite work in '{documentTitle}'. Allow it?";

        /// <summary>
        /// The question a destructive command asks when it closes documents
        /// besides the active one: every one of them named, each marked
        /// whose unsaved changes that discards. The two-argument question
        /// when the list is empty.
        /// </summary>
        public static string Question(string command, string? documentTitle, IReadOnlyList<DocumentToClose>? documentsToClose)
        {
            if (documentsToClose is null || documentsToClose.Count == 0) return Question(command, documentTitle);
            string count = documentsToClose.Count == 1
                ? "1 other open document"
                : $"{documentsToClose.Count} other open documents";
            string names = string.Join(", ", documentsToClose.Select(document => document.ChangesDiscarded
                ? $"'{document.Title}' (modified; its unsaved changes will be discarded)"
                : $"'{document.Title}'"));
            return $"Command '{command}' will close {count}: {names}. Allow it?";
        }

        /// <summary>
        /// The question a held dialog asks: its message, or its id when the
        /// message is empty.
        /// </summary>
        public static string HoldQuestion(string? dialogId, string? message)
        {
            var text = (message ?? string.Empty).Trim();
            if (text.Length > 0) return text;
            var id = (dialogId ?? string.Empty).Trim();
            return id.Length > 0 ? id : "Revit shows a dialog.";
        }

        /// <param name="registry">The registry that holds the decision.</param>
        /// <param name="taskId">The task the command runs as, for the grant.</param>
        /// <param name="fingerprint">The document the grant is bound to.</param>
        /// <param name="question">What is asked.</param>
        /// <param name="ttl">How long the decision waits.</param>
        /// <param name="options">The answers offered, see
        /// <see cref="DestructiveOptions"/>.</param>
        /// <param name="wait">Blocks the caller until the decision settles
        /// or the time to live passes, and returns the record as it stands.</param>
        /// <param name="onWaiting">Called after the raise, before the wait:
        /// the caller parks the task on a person.</param>
        /// <param name="onResumed">Called after the wait, whatever came.</param>
        /// <param name="raised">Called with the new record before the task
        /// parks, so the caller can show it and run the notify hook.</param>
        public static (Verdict Verdict, DecisionRecord? Record) Authorize(DecisionRegistry registry, string taskId,
            string? fingerprint, string question, TimeSpan ttl, IReadOnlyList<DecisionOption> options, Func<string, DecisionRecord?> wait,
            Action? onWaiting, Action? onResumed, Action<DecisionRecord>? raised = null)
        {
            if (registry.HasGrant(taskId, fingerprint)) return (Verdict.Allowed, null);
            var (record, _) = registry.Raise(DecisionKind.Destructive, taskId, null, question,
                options, ttl, fingerprint);
            raised?.Invoke(record);
            onWaiting?.Invoke();
            DecisionRecord? settled;
            try
            {
                settled = wait(record.DecisionId);
            }
            finally
            {
                onResumed?.Invoke();
            }
            if (settled is null) return (Verdict.Expired, null);
            if (settled.State == DecisionState.Decided && settled.Choice is AllowOnce or AllowForTask)
                return (Verdict.Allowed, settled);
            return settled.State == DecisionState.Decided ? (Verdict.Declined, settled) : (Verdict.Expired, settled);
        }

        /// <summary>
        /// The error the task ends with when the gate refused: declined by a
        /// person, or expired unanswered. Both carry outcome not_started,
        /// since the handler never ran.
        /// </summary>
        public static CommandResponse Refusal(string taskId, string command, Verdict verdict, DecisionRecord? record)
        {
            string code = verdict == Verdict.Declined ? DecisionHttp.DeclinedByHuman : DecisionHttp.DecisionExpired;
            string reason = verdict == Verdict.Declined
                ? $"Command '{command}' was declined by a person."
                : $"Command '{command}' was not allowed in time: the decision expired unanswered.";
            if (record is not null) reason += $" Decision {record.DecisionId}.";
            var response = CommandResponse.Error(taskId, reason);
            response.Outcome = CommandResponse.OutcomeNotStarted;
            response.ErrorCode = code;
            return response;
        }
    }
}
