using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers
{
    /// <summary>
    /// Transaction wrapper that automatically rolls back on Commit when dry-run mode is active.
    /// Use this in command handlers that support --dry-run instead of raw <see cref="Transaction"/>.
    /// <para>
    /// Usage:
    /// <code>
    /// using (var tx = new DryRunTransaction(doc, "Create Wall", cmd.DryRun))
    /// {
    ///     // ... modify the document ...
    ///     tx.Commit(); // rolls back if DryRun is true
    /// }
    /// </code>
    /// </para>
    /// </summary>
    public class DryRunTransaction : IDisposable
    {
        private readonly Transaction _transaction;
        private readonly Document _document;
        private readonly bool _dryRun;

        /// <summary>
        /// Whether this transaction is in dry-run mode.
        /// </summary>
        public bool IsDryRun => _dryRun;

        /// <summary>
        /// Creates a new transaction that will auto-rollback on Commit if dryRun is true.
        /// </summary>
        public DryRunTransaction(Document doc, string name, bool dryRun)
        {
            _dryRun = dryRun;
            _document = doc;
            var txName = dryRun ? $"[DRY-RUN] {name}" : name;
            _transaction = new Transaction(doc, txName);
            _transaction.Start();
            _transaction.ConfigureFailureHandling(ResolvedFailures);
        }

        /// <summary>
        /// Commits the transaction. In dry-run mode, rolls back instead.
        /// Throws <see cref="InvalidOperationException"/> naming the status
        /// when Revit reports anything other than Committed, so a handler
        /// cannot answer with success over an unchanged model. A rollback
        /// that warning_policy=rollback asked for is the one exception: the
        /// preprocessor recorded its failures, and the router reports it.
        /// Each ending is recorded in the command's write receipt.
        /// </summary>
        public void Commit()
        {
            if (_dryRun)
            {
                _transaction.RollBack();
                Record(WriteReceipt.RolledBack);
                return;
            }

            _transaction.Commit();
            var status = _transaction.GetStatus();
            if (status == TransactionStatus.Committed)
            {
                Record(WriteReceipt.Committed);
                return;
            }

            var capture = WarningCapture.Current;
            if (status == TransactionStatus.RolledBack && capture != null && capture.RollbackFailures.Count > 0)
            {
                Record(WriteReceipt.RolledBack);
                return;
            }

            throw new InvalidOperationException(
                $"Revit reports transaction '{_transaction.GetName()}' as {status} after Commit, so nothing was committed.");
        }

        private void Record(string commitStatus) =>
            WriteReceiptCapture.RecordCommit(_transaction.GetName(), _dryRun, commitStatus,
                _document.Title, _document.PathName);

        /// <summary>
        /// Commits (or rolls back in dry-run mode) AFTER evaluating
        /// <paramref name="resultSnapshot"/>, so handlers can safely read
        /// element state (Id, Name, parameters) that becomes invalid after
        /// a dry-run rollback. The evaluation order — snapshot first, then
        /// commit — is enforced by this API, removing the temporal hazard
        /// from every call site:
        /// <code>
        /// var wall = Wall.Create(doc, line, levelId, false);
        /// var result = tx.Commit(() => new { element_id = ElementIdCompat.ValueOf(wall.Id) });
        /// </code>
        /// </summary>
        public TResult Commit<TResult>(Func<TResult> resultSnapshot)
        {
            if (resultSnapshot is null)
                throw new ArgumentNullException(nameof(resultSnapshot));

            TResult result = resultSnapshot();
            Commit();
            return result;
        }

        /// <summary>
        /// Returns <paramref name="dryRunMessage"/> in dry-run mode,
        /// otherwise <paramref name="message"/> — for response text that
        /// reflects what actually happened to the transaction.
        /// </summary>
        public string Describe(string dryRunMessage, string message)
        {
            return _dryRun ? dryRunMessage : message;
        }

        /// <summary>
        /// Rolls back the transaction unconditionally (handler error paths).
        /// </summary>
        public void RollBack()
        {
            _transaction.RollBack();
        }

        /// <summary>
        /// Returns the transaction status.
        /// </summary>
        public TransactionStatus GetStatus()
        {
            return _transaction.GetStatus();
        }

        /// <summary>
        /// Descriptions of the Revit errors the failure preprocessor
        /// resolved during this transaction. Populated by
        /// <see cref="ConfigureFailureHandling"/>; read after Commit.
        /// </summary>
        public List<string> ResolvedFailures { get; } = new List<string>();

        /// <summary>
        /// Applies the CLI failure-handling options (CliFailurePreprocessor)
        /// to the wrapped transaction, collecting every resolved error into
        /// <see cref="ResolvedFailures"/>.
        /// </summary>
        public void ConfigureFailureHandling()
        {
            _transaction.ConfigureFailureHandling(ResolvedFailures);
        }

        /// <summary>
        /// Rolls back a transaction the handler left open, then disposes it.
        /// A rollback that throws is logged and swallowed, so it cannot
        /// replace the exception that unwound the handler.
        /// </summary>
        public void Dispose()
        {
            try
            {
                if (_transaction.HasStarted() && !_transaction.HasEnded())
                {
                    _transaction.RollBack();
                    Record(WriteReceipt.RolledBack);
                }
            }
            catch (Exception ex)
            {
                CliLogger.Warn("dry_run_transaction_rollback_failed", ("error", ex.Message));
            }
            finally
            {
                _transaction.Dispose();
            }
        }
    }
}
