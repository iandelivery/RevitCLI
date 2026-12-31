using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// One line of a decision journal file: a decision raised, decided,
    /// expired or cancelled, or its token burned. The property order is the
    /// wire order.
    /// </summary>
    public sealed class DecisionEvent
    {
        public const string Raised = "raised";
        public const string Decided = "decided";
        public const string Expired = "expired";
        public const string Cancelled = "cancelled";
        public const string TokenBurned = "token_burned";

        public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

        [JsonProperty("version")]
        public string Version { get; set; } = "1";

        [JsonProperty("timestamp")]
        public string Timestamp { get; set; } = string.Empty;

        [JsonProperty("event")]
        public string Event { get; set; } = string.Empty;

        [JsonProperty("decision_id")]
        public string DecisionId { get; set; } = string.Empty;

        [JsonProperty("task_id")]
        public string? TaskId { get; set; }

        [JsonProperty("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonProperty("state")]
        public string State { get; set; } = string.Empty;

        [JsonProperty("choice")]
        public string? Choice { get; set; }

        [JsonProperty("decided_by")]
        public string? DecidedBy { get; set; }

        [JsonProperty("channel")]
        public string? Channel { get; set; }

        [JsonProperty("grant")]
        public string Grant { get; set; } = DecisionGrant.None.ToWire();

        /// <summary>
        /// The line of one event on <paramref name="record"/>, carrying the
        /// record's fields as they stand.
        /// </summary>
        public static DecisionEvent Of(string @event, DecisionRecord record) => new DecisionEvent
        {
            Event = @event,
            DecisionId = record.DecisionId,
            TaskId = record.TaskId,
            Kind = record.Kind.ToWire(),
            State = record.State.ToWire(),
            Choice = record.Choice,
            DecidedBy = record.DecidedBy?.ToWire(),
            Channel = record.Channel?.ToWire(),
            Grant = record.Grant.ToWire()
        };
    }

    /// <summary>
    /// Append-only JSON Lines journal of decision events, one file per local
    /// day under the revit-cli data root. Writers append under a mutex named
    /// for the journal's folder, so journals on different folders never
    /// contend, and never rewrite a file, so a crash leaves at most a torn
    /// last line, which readers skip. No write reaches the decision's own
    /// answer.
    /// </summary>
    public sealed class DecisionJournal
    {
        public const int RetentionDays = 30;
        public const int DefaultLimit = 50;

        private const string Kind = "Decisions";

        private static readonly Lazy<DecisionJournal> DefaultValue = new Lazy<DecisionJournal>(
            () => new DecisionJournal(Path.Combine(CliDataDirectory.Resolve(), "decisions")));

        /// <summary>
        /// The journal under the shared revit-cli data root, resolved on
        /// first use so a journal built for another folder never touches it.
        /// </summary>
        public static DecisionJournal Default => DefaultValue.Value;

        public string DirectoryPath { get; }

        internal string MutexName { get; }

        public DecisionJournal(string directory)
        {
            DirectoryPath = directory;
            MutexName = JournalFile.MutexNameFor(Kind, directory);
        }

        /// <summary>
        /// Appends <paramref name="line"/> to today's day file, stamped
        /// with the current time. Returns the line, or null when the write
        /// was skipped.
        /// </summary>
        public DecisionEvent? Append(DecisionEvent line)
        {
            line.Timestamp = DateTimeOffset.Now.ToString(DecisionEvent.TimestampFormat, CultureInfo.InvariantCulture);
            return Append(line, DateTime.Now);
        }

        /// <summary>
        /// Appends <paramref name="line"/>, already stamped, to the day file
        /// of <paramref name="localTime"/> and returns it. The file is never
        /// rewritten: a file that does not end in a line break gets one
        /// first, so a torn line stays alone on its line. Returns null when
        /// the mutex could not be taken within
        /// <see cref="JournalFile.MutexWait"/> or the write failed; either
        /// is logged as <c>decision_journal_write_failed</c> and the line
        /// is skipped.
        /// </summary>
        public DecisionEvent? Append(DecisionEvent line, DateTime localTime)
        {
            try
            {
                JournalFile.Append(DirectoryPath, Kind, localTime, JournalFile.MutexWait, durable: true, _ =>
                    JsonConvert.SerializeObject(line));
                return line;
            }
            catch (Exception ex)
            {
                CliLogger.Warn("decision_journal_write_failed",
                    ("event", line.Event), ("decision_id", line.DecisionId), ("error", ex.Message));
                return null;
            }
        }

        /// <summary>
        /// The events of <paramref name="decisionId"/> in the order they
        /// happened. Blank and unparsable lines are skipped, and so is a
        /// last line that has no line break yet.
        /// </summary>
        public IReadOnlyList<DecisionEvent> EventsOf(string decisionId)
        {
            if (string.IsNullOrEmpty(decisionId)) return Array.Empty<DecisionEvent>();
            return Parsed(JournalFile.CompleteLinesOldestFirst(DirectoryPath))
                .Where(line => line.DecisionId == decisionId)
                .ToList();
        }

        /// <summary>
        /// The newest <paramref name="limit"/> events across every decision,
        /// newest first. Blank and unparsable lines are skipped, and so is a
        /// last line that has no line break yet.
        /// </summary>
        public IReadOnlyList<DecisionEvent> Recent(int limit = DefaultLimit)
        {
            if (limit <= 0) return Array.Empty<DecisionEvent>();
            return Parsed(JournalFile.CompleteLinesNewestFirst(DirectoryPath))
                .Take(limit)
                .ToList();
        }

        /// <summary>
        /// Deletes the day files more than <see cref="RetentionDays"/> days
        /// older than <paramref name="today"/> and returns how many it
        /// deleted. A day file another process still holds is logged and
        /// left for the next purge.
        /// </summary>
        public int PurgeOldDays(DateTime today) =>
            JournalFile.PurgeOldDays(DirectoryPath, today, RetentionDays);

        private static IEnumerable<DecisionEvent> Parsed(IEnumerable<string> lines)
        {
            foreach (var line in lines)
            {
                var parsed = TryParse(line);
                if (parsed is not null) yield return parsed;
            }
        }

        private static DecisionEvent? TryParse(string line)
        {
            try
            {
                var parsed = JsonConvert.DeserializeObject<DecisionEvent>(line);
                return parsed is not null && !string.IsNullOrEmpty(parsed.DecisionId) ? parsed : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
