using System;
using System.Collections.Generic;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The doc_sync parameters that say what the sync writes to disk: whether
    /// to compact the central model and whether to save the local file before
    /// the sync. Pure logic, so the test project links this file directly.
    /// </summary>
    public sealed class DocSyncOptions
    {
        /// <summary>True when the sync compacts the central model. The schema default is false.</summary>
        public bool Compact { get; }

        /// <summary>
        /// True when the sync saves the local file before it reloads latest.
        /// The schema default is true.
        /// </summary>
        public bool SaveLocalBefore { get; }

        private DocSyncOptions(bool compact, bool saveLocalBefore)
        {
            Compact = compact;
            SaveLocalBefore = saveLocalBefore;
        }

        /// <summary>
        /// Reads the <c>compact</c> and <c>save_local_before</c> parameters. A
        /// parameter that is absent or null takes its schema default.
        /// </summary>
        public static DocSyncOptions FromParameters(Dictionary<string, object> parameters)
        {
            bool compact = false;
            if (parameters.TryGetValue("compact", out var compactObj) && compactObj is not null)
            {
                try { compact = Convert.ToBoolean(compactObj); }
                catch { }
            }

            bool saveLocalBefore = true;
            if (parameters.TryGetValue("save_local_before", out var beforeObj) && beforeObj is not null)
            {
                try { saveLocalBefore = Convert.ToBoolean(beforeObj); }
                catch { }
            }

            return new DocSyncOptions(compact, saveLocalBefore);
        }
    }
}
