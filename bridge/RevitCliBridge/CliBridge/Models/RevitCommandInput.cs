using Newtonsoft.Json;
using System.Collections.Generic;

namespace RevitCliBridge.Models
{
    /// <summary>
    /// Represents a command request from CLI to Revit.
    /// </summary>
    [JsonObject(MissingMemberHandling = MissingMemberHandling.Error)]
    public class RevitCommandInput
    {
        /// <summary>
        /// Unique task ID for tracking async execution.
        /// </summary>
        [JsonProperty("task_id")]
        public string TaskId { get; set; } = string.Empty;

        /// <summary>
        /// Command name to route to the appropriate handler.
        /// </summary>
        [JsonProperty("command")]
        public string Command { get; set; } = string.Empty;

        /// <summary>
        /// Command-specific parameters payload.
        /// </summary>
        [JsonProperty("parameters", NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, object>? Parameters { get; set; }

        /// <summary>
        /// Timeout override in seconds for one request. A null value uses
        /// the config `default_timeout_seconds`. Enforced on the task itself, so it
        /// applies to `async` submissions too: a timed-out task reports
        /// status `timeout` and any late Revit outcome arrives as
        /// `late_outcome`.
        /// </summary>
        [JsonProperty("timeout_seconds", NullValueHandling = NullValueHandling.Ignore)]
        public int? TimeoutSeconds { get; set; }

        [JsonProperty("async", NullValueHandling = NullValueHandling.Ignore)]
        public bool? Async { get; set; }

        /// <summary>
        /// When true, simulate execution and roll back transactions instead of committing.
        /// </summary>
        [JsonProperty("dry_run")]
        public bool DryRun { get; set; }

        /// <summary>
        /// Units-contract selection: a kind-to-unit map, the string
        /// "project", or null for canonical units. Carried onto the queued
        /// command and applied by the middleware.
        /// </summary>
        [JsonProperty("units", NullValueHandling = NullValueHandling.Ignore)]
        public object? Units { get; set; }

        /// <summary>
        /// Optional title or path of the document the request expects to act
        /// on (both come from document_info). When set and it matches neither
        /// the active document's title nor its path, the router refuses the
        /// command before any handler runs with a document_mismatch error.
        /// Absent or blank means no expectation.
        /// </summary>
        [JsonProperty("expected_document", NullValueHandling = NullValueHandling.Ignore)]
        public string? ExpectedDocument { get; set; }
    }
}
