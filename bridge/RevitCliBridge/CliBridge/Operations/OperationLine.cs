using System;
using Newtonsoft.Json;
using RevitCliBridge.Tasks;

namespace RevitCliBridge
{
    /// <summary>
    /// One line of an operation ledger file: a task's arrival or one of its
    /// status transitions. The property order is the wire order.
    /// </summary>
    public sealed class OperationLine
    {
        public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

        [JsonProperty("version")]
        public string Version { get; set; } = "1";

        [JsonProperty("timestamp")]
        public string Timestamp { get; set; } = string.Empty;

        [JsonProperty("seq")]
        public long Seq { get; set; }

        [JsonProperty("task_id")]
        public string TaskId { get; set; } = string.Empty;

        [JsonProperty("request_id", NullValueHandling = NullValueHandling.Ignore)]
        public string? RequestId { get; set; }

        [JsonProperty("command")]
        public string Command { get; set; } = string.Empty;

        [JsonProperty("status")]
        public string Status { get; set; } = string.Empty;

        [JsonProperty("outcome", NullValueHandling = NullValueHandling.Ignore)]
        public string? Outcome { get; set; }

        [JsonProperty("dry_run")]
        public bool DryRun { get; set; }

        [JsonProperty("document_title", NullValueHandling = NullValueHandling.Ignore)]
        public string? DocumentTitle { get; set; }

        [JsonProperty("receipt", NullValueHandling = NullValueHandling.Ignore)]
        public WriteReceipt? Receipt { get; set; }

        /// <summary>
        /// The line of a task's arrival, before it is queued.
        /// </summary>
        public static OperationLine Accepted(string taskId, string? requestId, string command) =>
            new OperationLine
            {
                TaskId = taskId,
                RequestId = requestId,
                Command = command,
                Status = CliTaskStatus.Pending.ToWire()
            };

        /// <summary>
        /// The line of one status transition. <paramref name="outcome"/> is
        /// the outcome the transition wrote, null for an open task.
        /// <paramref name="receipt"/> is attached to the terminal line of a
        /// write.
        /// </summary>
        public static OperationLine Transition(string taskId, string? requestId, string command,
            CliTaskStatus status, TaskOutcome? outcome, bool dryRun, string? documentTitle,
            WriteReceipt? receipt = null) =>
            new OperationLine
            {
                TaskId = taskId,
                RequestId = requestId,
                Command = command,
                Status = status.ToWire(),
                Outcome = outcome?.ToWire(),
                DryRun = dryRun,
                DocumentTitle = documentTitle,
                Receipt = receipt
            };

        /// <summary>
        /// The status a reader reports for the operation this line belongs
        /// to, in the task's naming. <c>pending</c>, <c>running</c> and
        /// <c>waiting_for_user</c> read as <see cref="CliTaskStatus.Lost"/>
        /// after a restart, because the process that owned them is gone.
        /// <c>timeout</c> stays <see cref="CliTaskStatus.Timeout"/>, and the
        /// client reads the late outcome from the ledger or the model.
        /// </summary>
        public CliTaskStatus StatusAfterRestart() =>
            Status switch
            {
                "pending" or "running" or "waiting_for_user" => CliTaskStatus.Lost,
                "completed" => CliTaskStatus.Completed,
                "failed" => CliTaskStatus.Failed,
                "timeout" => CliTaskStatus.Timeout,
                "lost" => CliTaskStatus.Lost,
                _ => CliTaskStatus.Lost
            };

        /// <summary>
        /// The outcome a reader reports after a restart. An open task reads
        /// as unknown, a terminal one keeps its own.
        /// </summary>
        public TaskOutcome OutcomeAfterRestart() =>
            StatusAfterRestart() == CliTaskStatus.Lost ? TaskOutcome.Unknown
                : Outcome switch
                {
                    "applied" => TaskOutcome.Applied,
                    "rolled_back" => TaskOutcome.RolledBack,
                    "not_started" => TaskOutcome.NotStarted,
                    "unknown" => TaskOutcome.Unknown,
                    _ => TaskOutcome.Unknown
                };
    }
}
