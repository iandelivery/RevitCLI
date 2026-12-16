using System;

namespace RevitCliBridge
{
    /// <summary>
    /// How a journaled command ended.
    /// </summary>
    public enum FailureOutcome
    {
        Committed,
        RolledBack,
        DryRun,
        Failed
    }

    /// <summary>
    /// The one place that knows the wire names of <see cref="FailureOutcome"/>.
    /// </summary>
    public static class FailureOutcomeExtensions
    {
        private const string Committed = "committed";
        private const string RolledBack = "rolled_back";
        private const string DryRun = "dry_run";
        private const string Failed = "failed";

        /// <summary>
        /// The <c>outcome</c> value of a journal record.
        /// </summary>
        public static string ToWireName(this FailureOutcome outcome) => outcome switch
        {
            FailureOutcome.Committed => Committed,
            FailureOutcome.RolledBack => RolledBack,
            FailureOutcome.DryRun => DryRun,
            FailureOutcome.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="outcome"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out FailureOutcome outcome)
        {
            switch (text)
            {
                case Committed: outcome = FailureOutcome.Committed; return true;
                case RolledBack: outcome = FailureOutcome.RolledBack; return true;
                case DryRun: outcome = FailureOutcome.DryRun; return true;
                case Failed: outcome = FailureOutcome.Failed; return true;
                default: outcome = default; return false;
            }
        }
    }
}
