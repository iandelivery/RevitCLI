using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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

        private const string MutexName = "Global\\RevitCliBridge.Failures";
        private const string DayFormat = "yyyy-MM-dd";
        private const int TailBytes = 64 * 1024;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Lazy<FailureJournal> DefaultValue = new Lazy<FailureJournal>(
            () => new FailureJournal(Path.Combine(CliDataDirectory.Resolve(), "failures")));

        /// <summary>
        /// The journal under the shared revit-cli data root, resolved on
        /// first use so a journal built for another folder never touches it.
        /// </summary>
        public static FailureJournal Default => DefaultValue.Value;

        public string DirectoryPath { get; }

        public FailureJournal(string directory)
        {
            DirectoryPath = directory;
        }

        /// <summary>
        /// Appends <paramref name="record"/> to today's file with the next
        /// sequence number and returns it. The file is never rewritten: a
        /// file that does not end in a line break gets one first, so a torn
        /// line stays alone on its line. Returns null when the write failed;
        /// the failure is logged as <c>failure_journal_write_failed</c> and a
        /// wait for the mutex longer than five seconds is given up silently.
        /// </summary>
        public FailureRecord? Append(FailureRecord record)
        {
            try
            {
                System.IO.Directory.CreateDirectory(DirectoryPath);
                string path = DayPath(DateTime.Now);
                using var mutex = new Mutex(false, MutexName);
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held)
                        return null;

                    using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                        FileShare.ReadWrite | FileShare.Delete);
                    string? tail = ReadTail(stream);
                    record.Seq = LastSeq(tail) + 1;
                    string torn = tail is not null && tail[tail.Length - 1] != '\n' ? "\n" : string.Empty;
                    byte[] line = Utf8.GetBytes(torn + JsonConvert.SerializeObject(record) + "\n");
                    stream.Seek(0, SeekOrigin.End);
                    stream.Write(line, 0, line.Length);
                    stream.Flush();
                    return record;
                }
                finally
                {
                    if (held) mutex.ReleaseMutex();
                }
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
            var files = DayFiles()
                .Where(day => oldestDay is null || day.Date >= oldestDay)
                .OrderByDescending(day => day.Date)
                .Select(day => day.Path);

            var records = new List<FailureRecord>();
            foreach (var file in files)
            {
                foreach (var record in ReadLinesLastToFirst(file))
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
            if (!System.IO.Directory.Exists(DirectoryPath))
                return Enumerable.Empty<(DateTime Date, string Path)>();

            return System.IO.Directory.GetFiles(DirectoryPath, "*.jsonl")
                .Select(path => (Date: ParseDay(Path.GetFileNameWithoutExtension(path)), Path: path))
                .Where(day => day.Date.HasValue)
                .Select(day => (Date: day.Date!.Value, day.Path));
        }

        private static DateTime? ParseDay(string name) =>
            DateTime.TryParseExact(name, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        private static DateTimeOffset ParseTimestamp(string timestamp) =>
            DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None);

        /// <summary>
        /// The last <see cref="TailBytes"/> of the file as text, or null for
        /// an empty file.
        /// </summary>
        private static string? ReadTail(FileStream stream)
        {
            long length = stream.Length;
            if (length == 0) return null;

            int tailLength = (int)Math.Min(length, TailBytes);
            var tail = new byte[tailLength];
            stream.Seek(length - tailLength, SeekOrigin.Begin);
            int read = 0;
            while (read < tailLength)
            {
                int chunk = stream.Read(tail, read, tailLength - read);
                if (chunk <= 0) break;
                read += chunk;
            }
            return Utf8.GetString(tail, 0, read);
        }

        /// <summary>
        /// The seq of the last complete line in <paramref name="tail"/>, or 0
        /// when there is none.
        /// </summary>
        private static long LastSeq(string? tail)
        {
            if (tail is null) return 0;
            int lineEnd = tail.LastIndexOf('\n');
            if (lineEnd <= 0) return 0;
            int lineStart = tail.LastIndexOf('\n', lineEnd - 1) + 1;
            return TryParse(tail.Substring(lineStart, lineEnd - lineStart))?.Seq ?? 0;
        }

        /// <summary>
        /// The complete lines of <paramref name="file"/> from the last to the
        /// first. A trailing line without a line break is a write in progress
        /// or a torn one and is left out.
        /// </summary>
        private static IEnumerable<FailureRecord> ReadLinesLastToFirst(string file)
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

        /// <summary>
        /// The record a line holds, or null when the line is not a record
        /// with a readable timestamp.
        /// </summary>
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
