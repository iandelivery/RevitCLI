using System;
using System.Collections.Generic;

namespace RevitCliBridge
{
    /// <summary>
    /// The write one command made to the model, gathered for its receipt.
    /// One scope per thread, because each command runs on the Revit thread.
    /// Without an open scope every record is a no-op.
    /// </summary>
    public static class WriteReceiptCapture
    {
        /// <summary>
        /// One command's receipt in the making. Ids accumulate across the
        /// command's transactions. The commit fields describe the last
        /// commit, and a rolled back commit clears the ids and the counts,
        /// because a rollback also raises DocumentChanged for the reverted
        /// elements and a receipt must never claim a change that did not
        /// stick.
        /// </summary>
        public sealed class Scope
        {
            public WriteReceipt Receipt { get; } = new();
            public bool AnyCommit { get; private set; }

            public void RecordCommit(string transactionName, bool dryRun, string status,
                string? documentTitle, string? documentPath)
            {
                AnyCommit = true;
                if (status == WriteReceipt.RolledBack)
                {
                    Receipt.Created.Clear();
                    Receipt.Deleted.Clear();
                    Receipt.Modified.Clear();
                    Receipt.CreatedCount = 0;
                    Receipt.DeletedCount = 0;
                    Receipt.ModifiedCount = 0;
                }
                Receipt.TransactionName = transactionName;
                Receipt.DryRun = dryRun;
                Receipt.CommitStatus = status;
                Receipt.DocumentTitle = documentTitle;
                Receipt.DocumentPath = documentPath;
            }
        }

        [ThreadStatic] private static Scope? _current;

        public static Scope? Current => _current;

        public static Scope Open() => _current = new Scope();

        public static void Restore(Scope? previous) => _current = previous;

        /// <summary>
        /// Adds the ids of one DocumentChanged event to the open scope.
        /// Every id counts, and each list keeps ids only up to
        /// <see cref="WriteReceipt.MaxIdsPerList"/>.
        /// </summary>
        public static void RecordChange(IEnumerable<long> added, IEnumerable<long> deleted,
            IEnumerable<long> modified)
        {
            var receipt = _current?.Receipt;
            if (receipt is null) return;
            receipt.CreatedCount += AppendCapped(receipt.Created, added);
            receipt.DeletedCount += AppendCapped(receipt.Deleted, deleted);
            receipt.ModifiedCount += AppendCapped(receipt.Modified, modified);
        }

        /// <summary>
        /// Appends to <paramref name="ids"/> while the list is under
        /// <see cref="WriteReceipt.MaxIdsPerList"/> and returns how many ids
        /// arrived.
        /// </summary>
        private static int AppendCapped(List<long> ids, IEnumerable<long> incoming)
        {
            int arrived = 0;
            foreach (var id in incoming)
            {
                arrived++;
                if (ids.Count < WriteReceipt.MaxIdsPerList) ids.Add(id);
            }
            return arrived;
        }

        /// <summary>
        /// Records how one transaction of the open scope ended.
        /// </summary>
        public static void RecordCommit(string transactionName, bool dryRun, string status,
            string? documentTitle, string? documentPath) =>
            _current?.RecordCommit(transactionName, dryRun, status, documentTitle, documentPath);
    }
}
