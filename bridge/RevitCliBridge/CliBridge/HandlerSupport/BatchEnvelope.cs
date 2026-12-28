using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The error envelope of a batch whose transaction group rolled back at
    /// the operation that failed. Pure logic, so the test project links this
    /// file directly.
    /// </summary>
    public static class BatchEnvelope
    {
        /// <summary>
        /// The envelope for the rollback at operation
        /// <paramref name="failedIndex"/>. <paramref name="failedResult"/> is
        /// the failing sub-operation's response and <paramref name="results"/>
        /// the per-operation results, serialized into the report the envelope
        /// carries. A sub-operation the bridge refused before it ran answers
        /// with outcome not_started and an error code. The envelope then
        /// carries both and the refusal's message, so the caller can fix that
        /// step's input without reading the task back. Any other failure keeps
        /// the envelope without an outcome and an error code.
        /// </summary>
        public static CommandResponse RolledBack(string taskId, string name, int failedIndex,
            string failedCommand, JToken failedResult, object results)
        {
            string failedMessage = failedResult["message"]?.ToString() ?? "";
            string? outcome = (string?)failedResult["outcome"];
            string? errorCode = (string?)failedResult["error_code"];
            bool refused = outcome == CommandResponse.OutcomeNotStarted && !string.IsNullOrEmpty(errorCode);
            string report = JsonConvert.SerializeObject(new
            {
                name,
                rollback = true,
                failed_at_index = failedIndex,
                failed_command = failedCommand,
                failed_message = failedMessage,
                rolled_back_count = failedIndex,
                results
            });

            string failure = refused
                ? $"Operation {failedIndex} ('{failedCommand}') was refused: {failedMessage}"
                : $"Operation {failedIndex} ('{failedCommand}') failed.";
            var envelope = CommandResponse.Error(taskId,
                $"{failure} Transaction group '{name}' rolled back. " +
                $"All {failedIndex} previously committed operations have been undone.",
                report);

            if (refused)
            {
                envelope.Outcome = outcome;
                envelope.ErrorCode = errorCode;
            }

            return envelope;
        }
    }
}
