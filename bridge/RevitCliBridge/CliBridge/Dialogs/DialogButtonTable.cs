using System;
using System.Collections.Generic;

namespace RevitCliBridge.Dialogs
{
    /// <summary>
    /// The result codes a task dialog answers with. A common button is
    /// named by its caption, a command link by its position, and any code
    /// may also be written as a number. The codes are the ones
    /// <c>TaskDialog.Show</c> returns and <c>OverrideResult</c> accepts.
    /// </summary>
    public static class DialogButtonTable
    {
        public static readonly IReadOnlyDictionary<string, int> Common =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["ok"] = 1,
                ["cancel"] = 2,
                ["abort"] = 3,
                ["retry"] = 4,
                ["ignore"] = 5,
                ["yes"] = 6,
                ["no"] = 7,
                ["close"] = 8,
                ["help"] = 9,
                ["tryagain"] = 10,
                ["try again"] = 10,
                ["continue"] = 11,
                ["commandlink1"] = 1001,
                ["commandlink2"] = 1002,
                ["commandlink3"] = 1003,
                ["commandlink4"] = 1004
            };

        /// <summary>
        /// The caption without its accelerator marker, trimmed and lower
        /// case.
        /// </summary>
        public static string Normalize(string? caption) =>
            (caption ?? string.Empty).Replace("&", string.Empty).Trim().ToLowerInvariant();

        /// <summary>
        /// The code a button names, by caption or as a number. False for a
        /// blank or unknown button.
        /// </summary>
        public static bool TryCode(string? button, out int code)
        {
            var text = Normalize(button);
            if (text.Length == 0)
            {
                code = 0;
                return false;
            }
            if (Common.TryGetValue(text, out code)) return true;
            return int.TryParse(text, out code) && code > 0;
        }

        /// <summary>
        /// The first common caption that names <paramref name="code"/> in
        /// the table's order, or null when none does.
        /// </summary>
        public static string? CaptionOf(int code)
        {
            foreach (var pair in Common)
            {
                if (pair.Value == code) return pair.Key;
            }
            return null;
        }

        /// <summary>
        /// The rejection for the dialog keys of a request, or null when
        /// they are accepted. <paramref name="waitSeconds"/> null means the
        /// config default, zero means no hold, and a negative value is
        /// refused. Every declared answer must name a known button.
        /// </summary>
        public static string? RequestError(IDictionary<string, string>? answers, int? waitSeconds)
        {
            if (waitSeconds is < 0)
                return "Invalid request: 'dialog_wait_seconds' must be 0 or greater.";
            if (answers is null) return null;
            foreach (var pair in answers)
            {
                if (string.IsNullOrWhiteSpace(pair.Key))
                    return "Invalid request: 'dialog_answers' has an empty dialog key.";
                if (!TryCode(pair.Value, out _))
                    return $"Invalid request: 'dialog_answers' names an unknown button '{pair.Value}' for '{pair.Key}'. Use a common caption such as ok, cancel, yes, no or close, commandlink1 to commandlink4, or a result code.";
            }
            return null;
        }
    }
}
