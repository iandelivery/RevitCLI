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
        public const string Committed = "committed";
        public const string RolledBack = "rolled_back";

        /// <summary>
        /// How many ids <see cref="Created"/>, <see cref="Deleted"/> and
        /// <see cref="Modified"/> keep. The counts carry the full numbers,
        /// so a ledger line stays inside the 64 KB tail the next append
        /// reads.
        /// </summary>
        public const int MaxIdsPerList = 200;

        [JsonProperty("commit_status")]
        public string CommitStatus { get; set; } = string.Empty;

        [JsonProperty("transaction_name", NullValueHandling = NullValueHandling.Ignore)]
        public string? TransactionName { get; set; }

        [JsonProperty("dry_run")]
        public bool DryRun { get; set; }

        [JsonProperty("document_title", NullValueHandling = NullValueHandling.Ignore)]
        public string? DocumentTitle { get; set; }

        [JsonProperty("document_path", NullValueHandling = NullValueHandling.Ignore)]
        public string? DocumentPath { get; set; }

        [JsonProperty("created")]
        public List<long> Created { get; set; } = new();

        [JsonProperty("deleted")]
        public List<long> Deleted { get; set; } = new();

        [JsonProperty("modified")]
        public List<long> Modified { get; set; } = new();

        /// <summary>
        /// How many elements the write created. Complete, while
        /// <see cref="Created"/> keeps the first <see cref="MaxIdsPerList"/>
        /// ids.
        /// </summary>
        [JsonProperty("created_count")]
        public long CreatedCount { get; set; }

        /// <summary>
        /// How many elements the write deleted.
        /// </summary>
        [JsonProperty("deleted_count")]
        public long DeletedCount { get; set; }

        /// <summary>
        /// How many elements the write modified.
        /// </summary>
        [JsonProperty("modified_count")]
        public long ModifiedCount { get; set; }

        /// <summary>
        /// True when no count and no list names an element. A receipt the
        /// capture filled decides by its counts. A ledger line written
        /// before the counts existed has only its lists.
        /// </summary>
        [JsonIgnore]
        public bool IsEmpty =>
            CreatedCount == 0 && DeletedCount == 0 && ModifiedCount == 0
            && Created.Count == 0 && Deleted.Count == 0 && Modified.Count == 0;
    }
}
