using System;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RevitCliBridge.Transport
{
    /// <summary>
    /// Turns the query string of GET /api/failures into a
    /// <see cref="FailureQuery"/>, or names the first invalid parameter.
    /// </summary>
    public static class FailureQueryParser
    {
        public const string InvalidSince =
            "Invalid request: since must be an RFC 3339 timestamp with a UTC offset, such as 2026-12-16T00:00:00+08:00.";

        public const string InvalidOutcome =
            "Invalid request: outcome must be one of committed, rolled_back, dry_run, failed, refused.";

        private static readonly Regex UtcOffsetSuffix = new Regex(@"(?:[Zz]|[+-][0-9]{2}:[0-9]{2})$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// The query described by <paramref name="query"/>. A parameter that
        /// is absent keeps its default. The first invalid parameter, in the
        /// order since, limit, outcome, sets <paramref name="error"/> to the
        /// reason and returns null. A timestamp has to end in <c>Z</c> or a
        /// UTC offset, because a value without one would be read in the
        /// server's own zone.
        /// </summary>
        public static FailureQuery? Parse(NameValueCollection query, out string? error)
        {
            error = null;
            var result = new FailureQuery();

            string? since = query["since"];
            if (since is not null)
            {
                if (!UtcOffsetSuffix.IsMatch(since)
                    || !DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.None, out var sinceValue))
                {
                    error = InvalidSince;
                    return null;
                }
                result.Since = sinceValue;
            }

            string? limit = query["limit"];
            if (limit is not null)
            {
                if (!int.TryParse(limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limitValue)
                    || limitValue < 1
                    || limitValue > FailureJournal.MaxLimit)
                {
                    error = $"Invalid request: limit must be an integer from 1 to {FailureJournal.MaxLimit}.";
                    return null;
                }
                result.Limit = limitValue;
            }

            string? outcome = query["outcome"];
            if (outcome is not null)
            {
                if (!FailureOutcomeExtensions.Parse(outcome, out var outcomeValue))
                {
                    error = InvalidOutcome;
                    return null;
                }
                result.Outcome = outcomeValue;
            }

            string? command = query["command"];
            if (!string.IsNullOrEmpty(command))
                result.Command = command;

            return result;
        }
    }
}
