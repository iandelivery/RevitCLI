using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RevitCliBridge
{
    /// <summary>
    /// Append-only JSON Lines journal of command failures, one file per local
    /// day. Writers append under a named mutex and never rewrite a file, so a
    /// crash leaves at most a torn last line, which readers skip. No write
    /// reaches the journaled command's own result.
    /// </summary>
    public sealed class FailureJournal
    {
        public const int RetentionDays = 30;
        public const int DefaultLimit = 50;
        public const int MaxLimit = 500;

        private const string Kind = "Failures";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Lazy<FailureJournal> DefaultValue = new Lazy<FailureJournal>(
            () => new FailureJournal(Path.Combine(CliDataDirectory.Resolve(), "failures")));

        /// <summary>
        /// The journal under the shared revit-cli data root, resolved on
        /// first use so a journal built for another folder never touches it.
        /// </summary>
        public static FailureJournal Default => DefaultValue.Value;

        public string DirectoryPath { get; }

        internal string MutexName { get; }

        public FailureJournal(string directory)
        {
            DirectoryPath = directory;
            MutexName = JournalFile.MutexNameFor(Kind, directory);
        }

        /// <summary>
        /// Appends <paramref name="record"/> to today's file with the next
        /// sequence number and returns it. The file is never rewritten: a
        /// file that does not end in a line break gets one first, so a torn
        /// line stays alone on its line. Returns null when the mutex could
        /// not be taken within <see cref="JournalFile.MutexWait"/> or the
        /// write failed; either is logged as
        /// <c>failure_journal_write_failed</c>.
        /// </summary>
        public FailureRecord? Append(FailureRecord record)
        {
            try
            {
                JournalFile.Append(DirectoryPath, Kind, JournalFile.MutexWait, durable: false, seq =>
                {
                    record.Seq = seq + 1;
                    return JsonConvert.SerializeObject(record);
                });
                return record;
            }
            catch (Exception ex)
            {
                CliLogger.Warn("failure_journal_write_failed",
                    ("command", record.Command), ("task_id", record.TaskId), ("error", ex.Message));
                return null;
            }
        }

        /// <summary>
        /// The records that match <paramref name="query"/>, newest first.
        /// Blank and unparsable lines are skipped, and so is a last line that
        /// has no line break yet.
        /// </summary>
        public IReadOnlyList<FailureRecord> Query(FailureQuery query)
        {
            var since = query.Since;
            var oldestDay = since?.LocalDateTime.Date;
            var files = JournalFile.DayFiles(DirectoryPath)
                .Where(day => oldestDay is null || day.Date >= oldestDay)
                .OrderByDescending(day => day.Date)
                .Select(day => day.Path);

            var records = new List<FailureRecord>();
            foreach (var file in files)
            {
                foreach (var record in ReadCompleteLinesLastToFirst(file))
                {
                    if (since is not null && ParseTimestamp(record.Timestamp) < since.Value) continue;
                    if (query.Command is not null && record.Command != query.Command) continue;
                    if (query.Outcome is not null && record.Outcome != query.Outcome.Value.ToWireName()) continue;
                    records.Add(record);
                    if (records.Count >= query.Limit) return records;
                }
            }
            return records;
        }

        /// <summary>
        /// Deletes the day files more than <see cref="RetentionDays"/> days
        /// older than <paramref name="today"/> and returns how many it
        /// deleted. Nothing else in the folder is touched.
        /// </summary>
        public int PurgeOldDays(DateTime today) =>
            JournalFile.PurgeOldDays(DirectoryPath, today, RetentionDays);

        private static DateTimeOffset ParseTimestamp(string timestamp) =>
            DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None);

        private static IEnumerable<FailureRecord> ReadCompleteLinesLastToFirst(string file)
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
                var record = TryParse(line);
                if (record is not null) yield return record;
            }
        }

        private static FailureRecord? TryParse(string line)
        {
            try
            {
                var record = JsonConvert.DeserializeObject<FailureRecord>(line);
                return record is not null
                    && DateTimeOffset.TryParse(record.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? record
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
