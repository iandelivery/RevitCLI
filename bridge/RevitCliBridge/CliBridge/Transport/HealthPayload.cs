using System;
using System.Collections.Generic;
using System.IO;

namespace RevitCliBridge.Transport
{
    /// <summary>
    /// The payload of <c>GET /api/health</c>. Anyone who asks reads
    /// liveness: <c>status</c>, <c>timestamp</c> and <c>read_only</c>. The
    /// host state with the open dialog, the count of pending decisions,
    /// the oldest of them and the journal folders with their write-failure
    /// counters ride only with the API key, or while auth is off, because
    /// they name the work in progress, the person it waits for and where
    /// the bridge keeps its files.
    /// </summary>
    public static class HealthPayload
    {
        /// <summary>
        /// Liveness alone, in the wire order the bridge always answered.
        /// </summary>
        public static Dictionary<string, object?> Liveness(bool readOnly) => new()
        {
            ["status"] = "ok",
            ["timestamp"] = DateTime.Now.ToString("o"),
            ["read_only"] = readOnly
        };

        /// <summary>
        /// Liveness plus the host state, the pending count, the oldest
        /// pending decision summary and the journal folders with their
        /// write-failure counters, for a caller the API key let through.
        /// The counters are one read of the metrics snapshot; both folders
        /// are made absolute so an operator can open them as printed.
        /// </summary>
        public static Dictionary<string, object?> WithHost(Dictionary<string, object?>? host, int pendingDecisions,
            object? decision, string dataDir, string logDir,
            (int decisions, int failures, int operations, long log) writeFailures, bool readOnly)
        {
            var payload = Liveness(readOnly);
            payload["host"] = host;
            payload["pending_decisions"] = pendingDecisions;
            payload["decision"] = decision;
            payload["journals"] = new
            {
                data_dir = Absolute(dataDir),
                log_dir = Absolute(logDir),
                write_failures = new
                {
                    decisions = writeFailures.decisions,
                    failures = writeFailures.failures,
                    operations = writeFailures.operations,
                    log = writeFailures.log
                }
            };
            return payload;
        }

        /// <summary>
        /// The folder as an absolute path, or the given value when the
        /// platform refuses to complete it.
        /// </summary>
        private static string Absolute(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }
    }
}
