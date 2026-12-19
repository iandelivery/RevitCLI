using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Represents a command response returned to the CLI client.
    /// </summary>
    public class CommandResponse
    {
        [JsonProperty("task_id")]
        public string TaskId { get; set; } = string.Empty;

        [JsonProperty("status")]
        public string Status { get; set; } = string.Empty;

        [JsonProperty("message")]
        public string Message { get; set; } = string.Empty;

        [JsonProperty("data", NullValueHandling = NullValueHandling.Ignore)]
        public object? Data { get; set; }

        [JsonProperty("error_details", NullValueHandling = NullValueHandling.Ignore)]
        public string? ErrorDetails { get; set; }

        /// <summary>
        /// What happened to the model for an error, in the task's naming:
        /// <see cref="OutcomeRolledBack"/> when warning_policy=rollback rolled
        /// the transaction back, <see cref="OutcomeNotStarted"/> when the bridge
        /// refused before the handler ran. Absent when the bridge cannot tell.
        /// </summary>
        [JsonProperty("outcome", NullValueHandling = NullValueHandling.Ignore)]
        public string? Outcome { get; set; }

        public const string OutcomeRolledBack = "rolled_back";
        public const string OutcomeNotStarted = "not_started";

        /// <summary>
        /// A machine-readable reason for a refusal the bridge made before
        /// the handler ran, such as <c>declined_by_human</c> or
        /// <c>decision_expired</c>. Absent for every other response.
        /// </summary>
        [JsonProperty("error_code", NullValueHandling = NullValueHandling.Ignore)]
        public string? ErrorCode { get; set; }

        /// <summary>
        /// Descriptions of the Revit errors the failure preprocessor
        /// resolved during the transaction. Serialized only when at least
        /// one error was resolved, so clean responses keep their shape.
        /// </summary>
        [JsonProperty("resolved_failures", NullValueHandling = NullValueHandling.Ignore)]
        public IReadOnlyList<string>? ResolvedFailures { get; set; }

        /// <summary>
        /// Present only when a view guard refused the command's view; carries
        /// the rejection kind, the policy, the refused view, and the view types
        /// the command does accept.
        /// </summary>
        [JsonProperty("rejection", NullValueHandling = NullValueHandling.Ignore)]
        public ViewRejectionInfo? Rejection { get; set; }

        /// <summary>
        /// Present only when the request named a document
        /// (<c>expected_document</c>) that is neither the active document's
        /// title nor its path; carries the expectation and the active
        /// document's identity. Paths are kept verbatim so the caller can see
        /// which file is open.
        /// </summary>
        [JsonProperty("document_mismatch", NullValueHandling = NullValueHandling.Ignore)]
        public DocumentMismatchInfo? DocumentMismatch { get; set; }

        public static CommandResponse Success(string taskId, object? data, string message = "Success",
            IReadOnlyList<string>? resolvedFailures = null) =>
            new CommandResponse { TaskId = taskId, Status = "success", Message = message, Data = data,
                ResolvedFailures = resolvedFailures };

        /// <summary>
        /// Success for a transaction that ran with failure collection.
        /// When <paramref name="resolvedFailures"/> is non-empty, the
        /// message gains a summary suffix and the response carries the
        /// top-level <c>resolved_failures</c> field; otherwise this is
        /// identical to <see cref="Success"/> and the data shape stays
        /// unchanged.
        /// </summary>
        public static CommandResponse SuccessWithResolvedFailures(
            string taskId, object? data, string message, IReadOnlyList<string>? resolvedFailures)
        {
            if (resolvedFailures is null || resolvedFailures.Count == 0)
                return Success(taskId, data, message);
            return Success(taskId, data, ResolvedSuffix(message, resolvedFailures.Count), resolvedFailures);
        }

        /// <summary>
        /// Adds the top-level <c>resolved_failures</c> field and the message
        /// suffix of <see cref="SuccessWithResolvedFailures"/> to a serialized
        /// success response that names none yet. An error response, a response
        /// that already carries the field, an empty list, and text that is not
        /// JSON come back unchanged.
        /// </summary>
        public static string WithResolvedFailures(string json, IReadOnlyList<string>? resolvedFailures)
        {
            if (resolvedFailures is null || resolvedFailures.Count == 0)
                return json;
            try
            {
                var obj = JObject.Parse(json);
                if ((string?)obj["status"] != "success" || obj["resolved_failures"] is not null)
                    return json;
                obj["message"] = ResolvedSuffix((string?)obj["message"] ?? string.Empty, resolvedFailures.Count);
                obj["resolved_failures"] = new JArray(resolvedFailures.Select(text => (JToken)text).ToArray());
                return obj.ToString(Formatting.None);
            }
            catch
            {
                return json;
            }
        }

        private static string ResolvedSuffix(string message, int count) =>
            message.Length == 0
                ? $"Revit auto-resolved {count} error(s), see resolved_failures."
                : $"{message} Revit auto-resolved {count} error(s), see resolved_failures.";

        /// <summary>
        /// The refusal for a transaction that warning_policy=rollback rolled
        /// back. <paramref name="failures"/> are the descriptions the
        /// preprocessor recorded; a repeated text is listed once and the
        /// count in the message is that distinct count.
        /// </summary>
        public static CommandResponse RolledBackByPolicy(string taskId, IReadOnlyList<string> failures)
        {
            var texts = failures.Distinct().ToList();
            var response = Error(taskId,
                $"Rolled back by warning_policy=rollback: {texts.Count} warning(s): {string.Join(" | ", texts)}");
            response.Outcome = OutcomeRolledBack;
            return response;
        }

        /// <summary>
        /// Turns a success response into the <see cref="RolledBackByPolicy"/>
        /// error when the command's capture holds failures the policy rolled
        /// a transaction back for. An error response (the handler noticed
        /// the rollback and said so itself), a null or empty list, and text
        /// that is not JSON come back unchanged.
        /// </summary>
        public static string ApplyWarningPolicy(string json, IReadOnlyList<string>? rollbackFailures)
        {
            if (rollbackFailures is null || rollbackFailures.Count == 0)
                return json;
            try
            {
                var obj = JObject.Parse(json);
                if ((string?)obj["status"] != "success")
                    return json;
                return RolledBackByPolicy((string?)obj["task_id"] ?? string.Empty, rollbackFailures).ToJson();
            }
            catch
            {
                return json;
            }
        }

        public static CommandResponse Error(string taskId, string message, string? errorDetails = null) =>
            new CommandResponse
            {
                TaskId = taskId, Status = "error",
                Message = ErrorSanitizer.Sanitize(message),
                ErrorDetails = errorDetails is null ? null : ErrorSanitizer.Sanitize(errorDetails)
            };

        /// <summary>
        /// Refusal for a command whose view the policy rejected. The message
        /// passes through <see cref="ErrorSanitizer"/> like <see cref="Error"/>;
        /// the <c>rejection</c> object carries no free text.
        /// </summary>
        public static CommandResponse ViewRejected(string taskId, string message, ViewRejectionInfo rejection) =>
            new CommandResponse
            {
                TaskId = taskId, Status = "error",
                Message = ErrorSanitizer.Sanitize(message),
                Rejection = rejection,
                Outcome = OutcomeNotStarted
            };

        /// <summary>
        /// Refusal for a request whose expected_document matches neither the
        /// active document's title nor its path. Built directly rather than
        /// via <see cref="Error"/> so the expected and actual paths stay
        /// verbatim: the whole point of the mismatch report is to show the
        /// caller which file is open.
        /// </summary>
        public static CommandResponse DocumentMismatched(string taskId, string expected, string? title, string? path) =>
            new CommandResponse
            {
                TaskId = taskId, Status = "error",
                Message = title is null
                    ? $"Document mismatch: expected '{expected}', but no document is open."
                    : $"Document mismatch: expected '{expected}', but the active document is '{title}' ({path}). Pass the title or path from document_info.",
                Outcome = OutcomeNotStarted,
                DocumentMismatch = new DocumentMismatchInfo(expected, title, path)
            };

        /// <summary>
        /// Reports whether serialized response text is an error: its top-level
        /// <c>status</c> is <c>error</c>. Text that is null or not a JSON
        /// object is not an error, so a handler's plain-text result counts as
        /// a success. The task registry and the metrics use this one rule.
        /// </summary>
        public static bool IsError(string? json)
        {
            try
            {
                return json is not null && JObject.Parse(json)?["status"]?.ToString() == "error";
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// The top-level <c>message</c> of serialized response text, or null
        /// when the text is not a JSON object, names no <c>message</c>, or
        /// holds a JSON null there. Never throws.
        /// </summary>
        public static string? MessageOf(string json)
        {
            try
            {
                return (string?)JObject.Parse(json)?["message"];
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// The top-level <c>outcome</c> of serialized response text, or null
        /// when the text is not a JSON object, names no <c>outcome</c>, or
        /// holds a JSON null there. Never throws.
        /// </summary>
        public static string? OutcomeOf(string json)
        {
            try
            {
                return (string?)JObject.Parse(json)?["outcome"];
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Marks a successful response as the result of a dry run by
        /// setting <c>data.dry_run</c> to true. A response without
        /// <c>data</c> gains <c>data</c> with that one key. An error
        /// response, a response whose <c>data</c> is not an object, and
        /// text that is not JSON come back unchanged.
        /// </summary>
        public static string MarkDryRun(string json)
        {
            try
            {
                var obj = JObject.Parse(json);
                if ((string?)obj["status"] != "success")
                    return json;

                var data = obj["data"];
                if (data is JObject bag)
                    bag["dry_run"] = true;
                else if (data is null || data.Type == JTokenType.Null)
                    obj["data"] = new JObject { ["dry_run"] = true };
                else
                    return json;

                return obj.ToString(Formatting.None);
            }
            catch
            {
                return json;
            }
        }

        public string ToJson() => JsonConvert.SerializeObject(this);
    }

    /// <summary>
    /// Facts of a document mismatch: what the request expected (a title or a
    /// path) and the active document's title and path when one is open.
    /// </summary>
    public sealed class DocumentMismatchInfo
    {
        [JsonProperty("expected")] public string Expected { get; }
        [JsonProperty("actual_title")] public string? ActualTitle { get; }
        [JsonProperty("actual_path", NullValueHandling = NullValueHandling.Ignore)] public string? ActualPath { get; }

        public DocumentMismatchInfo(string expected, string? title, string? path)
        {
            Expected = expected; ActualTitle = title; ActualPath = path;
        }
    }
}
