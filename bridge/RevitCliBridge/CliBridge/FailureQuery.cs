using System;

namespace RevitCliBridge
{
    /// <summary>
    /// The filters of a failure journal read. A filter that is null matches
    /// every record.
    /// </summary>
    public sealed class FailureQuery
    {
        /// <summary>
        /// Only records whose timestamp is this instant or later. The
        /// comparison is between instants, whatever each offset says.
        /// </summary>
        public DateTimeOffset? Since { get; set; }

        /// <summary>
        /// Only records of this command name, compared exactly.
        /// </summary>
        public string? Command { get; set; }

        public FailureOutcome? Outcome { get; set; }

        /// <summary>
        /// How many records to return at most, from 1 to
        /// <see cref="FailureJournal.MaxLimit"/>. The default is
        /// <see cref="FailureJournal.DefaultLimit"/>.
        /// </summary>
        public int Limit { get; set; } = FailureJournal.DefaultLimit;
    }
}
