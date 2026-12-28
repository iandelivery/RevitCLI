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
        /// carries.
        /// </summary>
        public static CommandResponse RolledBack(string taskId, string name, int failedIndex,
            string failedCommand, JToken failedResult, object results)
        {
            string failedMessage = failedResult["message"]?.ToString() ?? "";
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

            return CommandResponse.Error(taskId,
                $"Operation {failedIndex} ('{failedCommand}') failed. Transaction group '{name}' rolled back. " +
                $"All {failedIndex} previously committed operations have been undone.",
                report);
        }
    }
}
