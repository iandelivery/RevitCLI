using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Host;

namespace RevitCliBridge.Dialogs
{
    /// <summary>
    /// What the ladder decided for one dialog.
    /// </summary>
    public enum LadderAction
    {
        /// <summary>The deny list: a person decides, the bridge never answers.</summary>
        Deny,
        /// <summary>A rule or a declared answer names the button.</summary>
        Answer,
        /// <summary>Hold the dialog on the UI thread and wait for an answer.</summary>
        Hold,
        /// <summary>Let Revit show the dialog.</summary>
        Native
    }

    /// <summary>
    /// The ladder's decision: the action, the result code it answers with
    /// and the rung that decided.
    /// </summary>
    public sealed class LadderDecision
    {
        public LadderAction Action { get; }
        public int Code { get; }
        public string Source { get; }

        /// <summary>
        /// How long the hold waits, set for a hold only.
        /// </summary>
        public TimeSpan Hold { get; }

        public LadderDecision(LadderAction action, int code, string source, TimeSpan hold = default)
        {
            Action = action;
            Code = code;
            Source = source;
            Hold = hold;
        }
    }

    /// <summary>
    /// The dialog ladder, checked in order: the deny list, the user's
    /// rules, the answers the request declared, the hold, then Revit's own
    /// dialog. Destructive buttons are never answered by a rule or by a
    /// declared answer; they fall through to the hold, where a person
    /// decides. A second dialog inside a hold gets the deny list and the
    /// rules only. Pure: the gate hands it the facts and applies the
    /// result.
    /// </summary>
    public sealed class DialogLadder
    {
        private readonly Func<DialogRules> _rules;
        private readonly Func<TimeSpan> _defaultHold;

        /// <summary>
        /// The ladder of the running bridge, or null while it is stopped.
        /// </summary>
        public static DialogLadder? Active { get; set; }

        public DialogLadder(Func<DialogRules> rules, Func<TimeSpan> defaultHold)
        {
            _rules = rules;
            _defaultHold = defaultHold;
        }

        public LadderDecision Resolve(string? dialogId, string? message, IReadOnlyList<DialogRule>? declared,
            TimeSpan? requestedHold, bool nested)
        {
            if (DialogDenyList.IsDenied(dialogId, message)) return new LadderDecision(LadderAction.Deny, 0, "deny");

            var rule = _rules().Find(dialogId, message);
            if (rule is not null && Answerable(rule.Button, out int ruleCode))
                return new LadderDecision(LadderAction.Answer, ruleCode, "rule");

            if (!nested)
            {
                var declaredRule = Find(declared, dialogId, message);
                if (declaredRule is not null && Answerable(declaredRule.Button, out int declaredCode))
                    return new LadderDecision(LadderAction.Answer, declaredCode, "declared");

                var hold = requestedHold ?? _defaultHold();
                if (hold > TimeSpan.Zero) return new LadderDecision(LadderAction.Hold, 0, "hold", hold);
            }

            return new LadderDecision(LadderAction.Native, 0, "native");
        }

        /// <summary>
        /// The answers a request declared, as rules: the dialog key is
        /// Revit's dialog id or a fragment of the message, the button is a
        /// caption or a code.
        /// </summary>
        public static List<DialogRule> DeclaredAnswers(QueuedCommand? command) =>
            command?.DialogAnswers is { } answers
                ? answers.Select(pair => new DialogRule(pair.Key, pair.Value)).ToList()
                : new List<DialogRule>();

        private static bool Answerable(string button, out int code) =>
            DialogButtonTable.TryCode(button, out code) && !DialogTracker.IsDestructive(button);

        private static DialogRule? Find(IReadOnlyList<DialogRule>? declared, string? dialogId, string? message)
        {
            if (declared is null) return null;
            var id = dialogId ?? string.Empty;
            var text = message ?? string.Empty;
            foreach (var answer in declared)
            {
                if (string.Equals(answer.Dialog, id, StringComparison.OrdinalIgnoreCase)) return answer;
                if (answer.Dialog.Length > 0 && text.IndexOf(answer.Dialog, StringComparison.OrdinalIgnoreCase) >= 0) return answer;
            }
            return null;
        }
    }
}
