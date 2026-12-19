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

        /// <summary>
        /// The rejection for a <see cref="TimeoutSeconds"/> the bridge refuses,
        /// or null when the value is accepted. Null uses the config default and
        /// a positive value is the budget. Zero and negative values are
        /// refused, because a task with no budget times out before it starts.
        /// </summary>
        public string? TimeoutSecondsError()
            => TimeoutSeconds is null or > 0
                ? null
                : "Invalid request: 'timeout_seconds' must be greater than 0.";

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

        /// <summary>
        /// Answers declared for dialogs the command may raise: Revit's
        /// dialog id or a fragment of the message, to a button caption
        /// such as ok or cancel, commandlink1 to commandlink4, or a result
        /// code. Validated before the task is created. The deny list wins
        /// over a declared answer, and a destructive button is never
        /// declared.
        /// </summary>
        [JsonProperty("dialog_answers", NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string>? DialogAnswers { get; set; }

        /// <summary>
        /// How long the bridge holds a dialog nobody answers, in seconds.
        /// Null uses the config <c>dialog_wait_seconds</c> (15) and zero
        /// holds nothing, so the dialog goes native at once.
        /// </summary>
        [JsonProperty("dialog_wait_seconds", NullValueHandling = NullValueHandling.Ignore)]
        public int? DialogWaitSeconds { get; set; }

        /// <summary>
        /// The document the request believes it acts on, as the sha256 of
        /// the title and the path (64 lowercase hex characters) that
        /// <c>document_info</c> reports. A destructive grant the person
        /// gave for that fingerprint covers this request; a grant for
        /// another fingerprint, or for the document before a Save As, does
        /// not. Absent means the bridge computes it from the active
        /// document.
        /// </summary>
        [JsonProperty("document_fingerprint", NullValueHandling = NullValueHandling.Ignore)]
        public string? Fingerprint { get; set; }

        /// <summary>
        /// The rejection for a <see cref="Fingerprint"/> the bridge
        /// refuses, or null when it is absent or well formed.
        /// </summary>
        public string? FingerprintError() =>
            Fingerprint is null || DocumentFingerprint.IsValid(Fingerprint)
                ? null
                : "Invalid request: 'document_fingerprint' must be the sha256 of the document's title and path, 64 lowercase hex characters.";
    }
}
