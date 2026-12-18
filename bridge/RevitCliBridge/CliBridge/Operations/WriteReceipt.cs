using System.Collections.Generic;
using Newtonsoft.Json;

namespace RevitCliBridge
{
    /// <summary>
    /// What one write did to the model, as the transaction itself reported
    /// it. Filled by <c>DryRunTransaction.Commit</c> and attached to the
    /// terminal ledger line and the task payload of the task that ran the
    /// write.
    /// </summary>
    public sealed class WriteReceipt
    {
        [JsonProperty("commit_status")]
        public string CommitStatus { get; set; } = string.Empty;

        [JsonProperty("transaction_name")]
        public string? TransactionName { get; set; }

        [JsonProperty("dry_run")]
        public bool DryRun { get; set; }

        [JsonProperty("document_title")]
        public string? DocumentTitle { get; set; }

        [JsonProperty("document_path")]
        public string? DocumentPath { get; set; }

        [JsonProperty("created")]
        public List<long> Created { get; set; } = new();

        [JsonProperty("deleted")]
        public List<long> Deleted { get; set; } = new();

        [JsonProperty("modified")]
        public List<long> Modified { get; set; } = new();

        /// <summary>
        /// True when no element was created, deleted or modified.
        /// </summary>
        [JsonIgnore]
        public bool IsEmpty => Created.Count == 0 && Deleted.Count == 0 && Modified.Count == 0;
    }
}
