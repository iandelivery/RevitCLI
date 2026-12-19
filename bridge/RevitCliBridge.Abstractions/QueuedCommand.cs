using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Represents a queued command waiting for execution on the Revit main thread.
    /// </summary>
    public class QueuedCommand
    {
        /// <summary>
        /// Progress callback wired by the bridge just before dispatch.
        /// Null when the command executes outside the bridge (unit tests,
        /// standalone tools) — <see cref="ReportProgress"/> then no-ops.
        /// Never serialized.
        /// </summary>
        [JsonIgnore]
        public Action<int, string?>? ProgressReporter { get; set; }

        [JsonProperty("task_id")]
        public string TaskId { get; set; } = string.Empty;

        [JsonProperty("command")]
        public string Command { get; set; } = string.Empty;

        [JsonProperty("parameters")]
        public object? Parameters { get; set; }

        /// <summary>
        /// When true, the command handler should simulate execution and roll back
        /// any transactions instead of committing. The response will describe what
        /// would have happened without making permanent changes.
        /// </summary>
        [JsonProperty("dry_run")]
        public bool DryRun { get; set; }

        /// <summary>
        /// End-to-end request tracing ID propagated from the HTTP
        /// <c>X-Request-Id</c> header (or minted by the server). Carried
        /// through the queue so handlers and logs can correlate a command
        /// execution back to the originating HTTP request. Empty for
        /// internally generated commands (e.g. batch sub-commands that
        /// inherit the parent's ID).
        /// </summary>
        [JsonProperty("request_id", NullValueHandling = NullValueHandling.Ignore)]
        public string? RequestId { get; set; }

        /// <summary>
        /// The raw `units` field of the request: a kind-to-unit map, the
        /// string "project", or null for canonical units. Parsed and applied
        /// by the units middleware before the handler runs; see
        /// UnitsRequestParser. Kept raw so the queue and the task log stay
        /// JSON-faithful to what the caller sent.
        /// </summary>
        [JsonProperty("units", NullValueHandling = NullValueHandling.Ignore)]
        public object? Units { get; set; }

        /// <summary>
        /// Optional title or path of the document the request expects to act
        /// on; interpreted by <see cref="ExpectsDocument"/>. Null or blank
        /// means no expectation.
        /// </summary>
        [JsonProperty("expected_document", NullValueHandling = NullValueHandling.Ignore)]
        public string? ExpectedDocument { get; set; }

        /// <summary>
        /// Answers the request declared for dialogs the command may raise:
        /// Revit's dialog id or a fragment of the message, to a button
        /// caption or result code. Validated before the task is created.
        /// Null when the request declared none.
        /// </summary>
        [JsonProperty("dialog_answers", NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string>? DialogAnswers { get; set; }

        /// <summary>
        /// How long the bridge holds a dialog the ladder does not answer,
        /// in seconds. Null means the config default and zero means no
        /// hold, so the dialog goes native at once.
        /// </summary>
        [JsonProperty("dialog_wait_seconds", NullValueHandling = NullValueHandling.Ignore)]
        public int? DialogWaitSeconds { get; set; }

        /// <summary>
        /// The document the request believes it acts on, as the sha256 of
        /// its title and path, when the request named one. A destructive
        /// grant is bound to it. Null means the router computes it from
        /// the active document.
        /// </summary>
        [JsonProperty("document_fingerprint", NullValueHandling = NullValueHandling.Ignore)]
        public string? Fingerprint { get; set; }

        /// <summary>
        /// The effective unit per kind, resolved by the units middleware
        /// (explicit map, then project, then canonical) before the handler
        /// runs. Handlers that convert by element spec rather than schema,
        /// such as the parameter commands, read this instead of reparsing
        /// the raw field. Never serialized.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyDictionary<string, string>? ResolvedUnits { get; set; }

        /// <summary>
        /// Report execution progress (0-100) with an optional human-readable
        /// message. The bridge wires the reporter to the task's SSE
        /// "progress" event before dispatch — the same channel built-in
        /// commands use — so CLI clients observe live updates. Report only
        /// intermediate values: the bridge broadcasts 0 when the command
        /// starts and a terminal event on completion.
        /// Call from inside <see cref="IBridgeCommand.Handle"/> on the Revit
        /// main thread; no-ops when no reporter is wired.
        /// </summary>
        public void ReportProgress(int percent, string? message = null)
            => ProgressReporter?.Invoke(percent, message);

        /// <summary>
        /// True when this command may run against the document titled
        /// <paramref name="title"/> stored at <paramref name="path"/>. The
        /// check is opt-in: a null or blank <see cref="ExpectedDocument"/>
        /// matches everything; otherwise the expectation must equal the title
        /// or the path, without regard to case.
        /// </summary>
        public bool ExpectsDocument(string? title, string? path) =>
            string.IsNullOrWhiteSpace(ExpectedDocument)
            || string.Equals(ExpectedDocument, title, StringComparison.OrdinalIgnoreCase)
            || string.Equals(ExpectedDocument, path, StringComparison.OrdinalIgnoreCase);
    }
}
