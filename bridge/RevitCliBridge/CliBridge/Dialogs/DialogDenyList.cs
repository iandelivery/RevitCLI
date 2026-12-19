using System;

namespace RevitCliBridge.Dialogs
{
    /// <summary>
    /// Dialogs the bridge never answers, not even as a rule and not even
    /// when a request declares the answer. The data file, the save, the
    /// discard and the overwrite family end in a person. The key is matched
    /// against Revit's dialog id and against the message, without regard
    /// to case.
    /// </summary>
    public static class DialogDenyList
    {
        public static readonly string[] Fragments = { "DataFile", "Data_File", "Save", "Discard", "Overwrite" };

        public static bool IsDenied(string? dialogId, string? message)
        {
            var id = dialogId ?? string.Empty;
            var text = message ?? string.Empty;
            foreach (var fragment in Fragments)
            {
                if (id.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }
    }
}
