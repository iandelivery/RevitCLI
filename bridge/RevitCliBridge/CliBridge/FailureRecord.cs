using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge
{
    /// <summary>
    /// One line of a failure journal file: a command that produced warnings,
    /// resolved failures, a policy rollback, an exception or an error response.
    /// The property order is the wire order.
    /// </summary>
    public sealed class FailureRecord
    {
        public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

        /// <summary>Longest text kept in <see cref="Error"/>, <see cref="Warnings"/> and <see cref="ResolvedFailures"/>.</summary>
        public const int MaxTextLength = 500;

        /// <summary>Most texts kept in <see cref="Warnings"/> and <see cref="ResolvedFailures"/>.</summary>
        public const int MaxTextsPerList = 20;

        [JsonProperty("version")]
        public string Version { get; set; } = "1";

        [JsonProperty("timestamp")]
        public string Timestamp { get; set; } = string.Empty;

        [JsonProperty("seq")]
        public long Seq { get; set; }

        [JsonProperty("outcome")]
        public string Outcome { get; set; } = string.Empty;

        [JsonProperty("task_id")]
        public string TaskId { get; set; } = string.Empty;

        [JsonProperty("request_id", NullValueHandling = NullValueHandling.Ignore)]
        public string? RequestId { get; set; }

        [JsonProperty("command")]
        public string Command { get; set; } = string.Empty;

        [JsonProperty("policy")]
        public string Policy { get; set; } = string.Empty;

        [JsonProperty("document_title")]
        public string? DocumentTitle { get; set; }

        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
        public string? Error { get; set; }

        [JsonProperty("warnings")]
        public List<string> Warnings { get; set; } = new();

        [JsonProperty("resolved_failures")]
        public List<string> ResolvedFailures { get; set; } = new();

        /// <summary>
        /// Builds the record of one command. Each text, the error included,
        /// is sanitized before it is cut, so a path that straddles the cut
        /// cannot leave a name fragment behind. Each list keeps its order and
        /// at most its first <see cref="MaxTextsPerList"/> texts.
        /// <paramref name="error"/> is kept only for
        /// <see cref="FailureOutcome.Failed"/> and
        /// <see cref="FailureOutcome.Refused"/>; a null or empty
        /// <paramref name="requestId"/> is left out.
        /// </summary>
        public static FailureRecord Capture(DateTimeOffset timestamp, FailureOutcome outcome, string taskId,
            string? requestId, string command, string policy, string? documentTitle,
            IEnumerable<string> warnings, IEnumerable<string> resolvedFailures, string? error = null) =>
            new FailureRecord
            {
                Timestamp = timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture),
                Outcome = outcome.ToWireName(),
                TaskId = taskId,
                RequestId = string.IsNullOrEmpty(requestId) ? null : requestId,
                Command = command,
                Policy = policy,
                DocumentTitle = documentTitle,
                Error = outcome == FailureOutcome.Failed || outcome == FailureOutcome.Refused
                    ? ClampText(error)
                    : null,
                Warnings = Clamp(warnings),
                ResolvedFailures = Clamp(resolvedFailures)
            };

        private static List<string> Clamp(IEnumerable<string> texts) =>
            texts.Select(text => Cut(ErrorSanitizer.Sanitize(text))).Take(MaxTextsPerList).ToList();

        private static string? ClampText(string? text) =>
            text is null ? null : Cut(ErrorSanitizer.Sanitize(text));

        private static string Cut(string text) =>
            text.Length <= MaxTextLength ? text : text.Substring(0, MaxTextLength);
    }
}
