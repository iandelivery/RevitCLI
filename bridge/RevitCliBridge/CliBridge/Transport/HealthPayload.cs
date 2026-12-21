using System;
using System.Collections.Generic;

namespace RevitCliBridge.Transport
{
    /// <summary>
    /// The payload of <c>GET /api/health</c>. Anyone who asks reads
    /// liveness: <c>status</c>, <c>timestamp</c> and <c>read_only</c>. The
    /// host state with the open dialog, the count of pending decisions and
    /// the oldest of them ride only with the API key, or while auth is
    /// off, because they name the work in progress and the person it
    /// waits for.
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
        /// Liveness plus the host state, the pending count and the oldest
        /// pending decision summary, for a caller the API key let through.
        /// </summary>
        public static Dictionary<string, object?> WithHost(Dictionary<string, object?>? host, int pendingDecisions,
            object? decision, bool readOnly)
        {
            var payload = Liveness(readOnly);
            payload["host"] = host;
            payload["pending_decisions"] = pendingDecisions;
            payload["decision"] = decision;
            return payload;
        }
    }
}
