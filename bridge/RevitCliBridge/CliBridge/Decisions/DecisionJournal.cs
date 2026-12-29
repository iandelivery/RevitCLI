using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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

        internal static readonly TimeSpan MutexWait = TimeSpan.FromMilliseconds(200);

        private const string MutexNamePrefix = "Global\\RevitCliBridge.Decisions.";
        private const string DayFormat = "yyyy-MM-dd";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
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
            MutexName = MutexNamePrefix + DecisionToken.HashOf(directory);
        }

        /// <summary>
        /// Appends <paramref name="line"/> to today's file and returns it.
        /// The file is never rewritten: a file that does not end in a line
        /// break gets one first, so a torn line stays alone on its line.
        /// Returns null when the mutex could not be taken within
        /// <see cref="MutexWait"/> or the write failed; either is logged
        /// as <c>decision_journal_write_failed</c> and the line is skipped.
        /// </summary>
        public DecisionEvent? Append(DecisionEvent line)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                string path = DayPath(DateTime.Now);
                using var mutex = new Mutex(false, MutexName);
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(MutexWait); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held)
                        throw new TimeoutException("The journal mutex stayed held for " + MutexWait.TotalMilliseconds + " ms.");

                    using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                        FileShare.ReadWrite | FileShare.Delete);
                    string torn = EndsInLineBreak(stream) ? string.Empty : "\n";
                    line.Timestamp = DateTimeOffset.Now.ToString(DecisionEvent.TimestampFormat, CultureInfo.InvariantCulture);
                    byte[] bytes = Utf8.GetBytes(torn + JsonConvert.SerializeObject(line) + "\n");
                    stream.Seek(0, SeekOrigin.End);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                    return line;
                }
                finally
                {
                    if (held) mutex.ReleaseMutex();
                }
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
            return ReadCompleteLinesFirstToLast()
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
            return ReadCompleteLinesLastToFirst().Take(limit).ToList();
        }

        /// <summary>
        /// Deletes the day files more than <see cref="RetentionDays"/> days
        /// older than <paramref name="today"/> and returns how many it
        /// deleted. Nothing else in the folder is touched.
        /// </summary>
        public int PurgeOldDays(DateTime today)
        {
            var oldestDay = today.Date.AddDays(-RetentionDays);
            int deleted = 0;
            foreach (var day in DayFiles().Where(day => day.Date < oldestDay).ToList())
            {
                File.Delete(day.Path);
                deleted++;
            }
            return deleted;
        }

        private string DayPath(DateTime localTime) =>
            Path.Combine(DirectoryPath, localTime.ToString(DayFormat, CultureInfo.InvariantCulture) + ".jsonl");

        private IEnumerable<(DateTime Date, string Path)> DayFiles()
        {
            if (!Directory.Exists(DirectoryPath))
                return Enumerable.Empty<(DateTime Date, string Path)>();

            return Directory.GetFiles(DirectoryPath, "*.jsonl")
                .Select(path => (Date: ParseDay(Path.GetFileNameWithoutExtension(path)), Path: path))
                .Where(day => day.Date.HasValue)
                .Select(day => (Date: day.Date!.Value, Path: day.Path));
        }

        private static DateTime? ParseDay(string name) =>
            DateTime.TryParseExact(name, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        private static bool EndsInLineBreak(FileStream stream)
        {
            if (stream.Length == 0) return true;

            var buffer = new byte[1];
            stream.Seek(stream.Length - 1, SeekOrigin.Begin);
            return stream.Read(buffer, 0, 1) == 1 && buffer[0] == '\n';
        }

        private IEnumerable<DecisionEvent> ReadCompleteLinesFirstToLast() =>
            ReadCompleteLinesLastToFirst().Reverse();

        private IEnumerable<DecisionEvent> ReadCompleteLinesLastToFirst()
        {
            foreach (var file in DayFiles().OrderByDescending(day => day.Date).Select(day => day.Path))
            {
                string text;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Utf8))
                    text = reader.ReadToEnd();

                int lineEnd = text.LastIndexOf('\n') + 1;
                while (lineEnd > 0)
                {
                    int lineStart = lineEnd > 1 ? text.LastIndexOf('\n', lineEnd - 2) + 1 : 0;
                    string line = text.Substring(lineStart, lineEnd - lineStart).Trim();
                    lineEnd = lineStart;
                    if (line.Length == 0) continue;
                    var parsed = TryParse(line);
                    if (parsed is not null) yield return parsed;
                }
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
