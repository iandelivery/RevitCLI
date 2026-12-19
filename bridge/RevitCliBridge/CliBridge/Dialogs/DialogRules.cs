using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace RevitCliBridge.Dialogs
{
    /// <summary>
    /// One user rule: the dialog it names and the button the bridge
    /// answers it with.
    /// </summary>
    public sealed class DialogRule
    {
        public string Dialog { get; set; } = string.Empty;
        public string Button { get; set; } = string.Empty;

        [JsonConstructor]
        public DialogRule(string dialog, string button)
        {
            Dialog = dialog ?? string.Empty;
            Button = button ?? string.Empty;
        }
    }

    /// <summary>
    /// The user's <c>dialog_rules.json</c>: an array of
    /// <c>{"dialog": "&lt;id or text&gt;", "button": "&lt;caption or code&gt;"}</c>.
    /// A rule names a dialog by its Revit dialog id or by a fragment of
    /// its message, because a task dialog raised through the API has an
    /// empty id. A file that cannot be read or parsed yields no rules and
    /// a warning; a rule with an unknown button is dropped.
    /// </summary>
    public sealed class DialogRules
    {
        public static readonly DialogRules Empty = new(new List<DialogRule>());

        private readonly List<DialogRule> _rules;

        internal DialogRules(List<DialogRule> rules)
        {
            _rules = rules;
        }

        public IReadOnlyList<DialogRule> Rules => _rules;

        public static DialogRules Load(string? path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Empty;
            try
            {
                var rules = JsonConvert.DeserializeObject<List<DialogRule>>(File.ReadAllText(path)) ?? new List<DialogRule>();
                var kept = new List<DialogRule>();
                foreach (var rule in rules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Dialog) || !DialogButtonTable.TryCode(rule.Button, out _))
                    {
                        CliLogger.Warn("dialog_rule_dropped", ("dialog", rule.Dialog), ("button", rule.Button));
                        continue;
                    }
                    kept.Add(rule);
                }
                return new DialogRules(kept);
            }
            catch (Exception ex)
            {
                CliLogger.Warn("dialog_rules_unreadable", ("error", ex.Message));
                return Empty;
            }
        }

        /// <summary>
        /// The first rule that names the dialog: its key equals the dialog
        /// id, or the message contains the key, without regard to case.
        /// </summary>
        public DialogRule? Find(string? dialogId, string? message)
        {
            var id = dialogId ?? string.Empty;
            var text = message ?? string.Empty;
            foreach (var rule in _rules)
            {
                if (rule.Dialog.Length == 0) continue;
                if (string.Equals(rule.Dialog, id, StringComparison.OrdinalIgnoreCase)) return rule;
                if (text.IndexOf(rule.Dialog, StringComparison.OrdinalIgnoreCase) >= 0) return rule;
            }
            return null;
        }
    }
}
