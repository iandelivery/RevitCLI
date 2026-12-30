using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using RevitCliBridge.Tasks;

namespace RevitCliBridge
{
    /// <summary>
    /// Append-only JSON Lines ledger of task transitions, one file per local
    /// day. A line is flushed before the bridge reports the transition it
    /// records. Writers append under a named mutex and never rewrite a file,
    /// so a crash leaves at most a torn last line, which readers skip.
    /// </summary>
    public sealed class OperationLedger
    {
        public const int RetentionDays = 30;

        private const string DayFormat = "yyyy-MM-dd";
        private const int TailBytes = 64 * 1024;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Lazy<OperationLedger> DefaultValue = new Lazy<OperationLedger>(
            () => new OperationLedger(Path.Combine(CliDataDirectory.Resolve(), "operations")));

        /// <summary>
        /// The ledger under the shared revit-cli data root, resolved on
        /// first use.
        /// </summary>
        public static OperationLedger Default => DefaultValue.Value;

        public string DirectoryPath { get; }

        internal string MutexName { get; }

        public OperationLedger(string directory)
        {
            DirectoryPath = directory;
            MutexName = "Global\\RevitCliBridge.Operations";
        }

        /// <summary>
        /// Appends <paramref name="line"/> to today's file with the next
        /// sequence number, flushes it, and returns the line as written. A
        /// file that does not end in a line break gets one first, so a torn
        /// line stays alone on its line. Throws
        /// <see cref="IOException"/> when the line cannot be written, or
        /// <see cref="TimeoutException"/> when the writer lock cannot be
        /// taken within five seconds. Nothing is returned silently.
        /// </summary>
        public OperationLine Append(OperationLine line)
        {
            System.IO.Directory.CreateDirectory(DirectoryPath);
            string path = DayPath(DateTime.Now);
            using var mutex = new Mutex(false, MutexName);
            bool held = false;
            try
            {
                try { held = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
                catch (AbandonedMutexException) { held = true; }
                if (!held) throw new TimeoutException("Operation ledger writer lock timed out.");

                using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete);
                string? tail = ReadTail(stream);
                line.Seq = LastSeq(tail) + 1;
                line.Timestamp = DateTimeOffset.Now.ToString(OperationLine.TimestampFormat, CultureInfo.InvariantCulture);
                string torn = tail is not null && tail[tail.Length - 1] != '\n' ? "\n" : string.Empty;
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

        /// <summary>
        /// Writes the line of a transition the task just accepted, before
        /// the task reports it. Called on the thread that holds the task's
        /// lock. The command already ran, so a failed write is logged and
        /// the task still reports. Only the arrival line refuses the task.
        /// </summary>
        public void RecordTransition(TaskInfo task, CliTaskStatus status, TaskOutcome? outcome)
        {
            try
            {
                Append(OperationLine.Transition(task.TaskId, task.RequestId, task.Command,
                    status, outcome, task.DryRun, task.DocumentTitle, task.Receipt));
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                CliLogger.Error("operation_ledger_write_failed",
                    ("task_id", task.TaskId), ("status", status.ToWire()), ("error", ex.Message));
            }
        }

        /// <summary>
        /// Every line that carries <paramref name="requestId"/>, newest
        /// first. Blank and unparsable lines are skipped, and so is a last
        /// line that has no line break yet.
        /// </summary>
        public IReadOnlyList<OperationLine> QueryByRequestId(string requestId)
        {
            if (string.IsNullOrEmpty(requestId)) return Array.Empty<OperationLine>();
            return ReadCompleteLinesLastToFirst()
                .Where(line => line.RequestId == requestId)
                .ToList();
        }

        /// <summary>
        /// The task the newest line of <paramref name="requestId"/> describes,
        /// for a registry that lost it to a restart, or null when the ledger
        /// holds no line for the request or the request was released. A
        /// pending timeout releases its id, and a resend with that id must
        /// run as a new task, so that line answers null. A task the ledger
        /// left open reads as lost with outcome unknown and an error result
        /// that says so. A task that ended keeps its recorded status and
        /// outcome, and no late outcome, which the ledger does not record.
        /// </summary>
        public TaskInfo? RebuildTask(string requestId)
        {
            var lines = QueryByRequestId(requestId);
            if (lines.Count == 0) return null;
            var newest = lines[0];
            if (newest.Status == CliTaskStatus.Timeout.ToWire() && newest.Outcome == TaskOutcome.NotStarted.ToWire())
                return null;
            var status = newest.StatusAfterRestart();
            var outcome = newest.OutcomeAfterRestart();
            var result = status == CliTaskStatus.Lost
                ? Abstractions.CommandResponse.Error(newest.TaskId,
                    "Revit restarted while the command was open. Its outcome is unknown.").ToJson()
                : null;
            return TaskInfo.FromLedger(newest, status, outcome, result);
        }

        /// <summary>
        /// The newest line of every task whose last transition left it open,
        /// for the lost marking on startup. A task that ended is not
        /// returned.
        /// </summary>
        public IReadOnlyList<OperationLine> OpenOperations() =>
            ReadCompleteLinesLastToFirst()
                .GroupBy(line => line.TaskId)
                .Select(group => group.First())
                .Where(line => line.StatusAfterRestart() == CliTaskStatus.Lost
                    && line.Status != CliTaskStatus.Lost.ToWire())
                .ToList();

        /// <summary>
        /// One pass over the ledger for a bridge that starts again: the
        /// open lines <see cref="OpenOperations"/> answers, and every
        /// request id any complete line names. A request id the scan did
        /// not return was never written, so its task needs no rebuild.
        /// Lines arrive newest first, so the first line seen of a task is
        /// its newest, and only ids and open lines outlive the pass.
        /// </summary>
        public (IReadOnlyList<OperationLine> OpenLines, IReadOnlyCollection<string> RequestIds) StartupScan()
        {
            var requestIds = new HashSet<string>();
            var seenTasks = new HashSet<string>();
            var open = new List<OperationLine>();
            foreach (var line in ReadCompleteLinesLastToFirst())
            {
                var requestId = line.RequestId;
                if (requestId is { Length: > 0 }) requestIds.Add(requestId);
                if (seenTasks.Add(line.TaskId)
                    && line.StatusAfterRestart() == CliTaskStatus.Lost
                    && line.Status != CliTaskStatus.Lost.ToWire())
                    open.Add(line);
            }
            return (open, requestIds);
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

        private static long LastSeq(string? tail)
        {
            if (tail is null) return 0;
            int lineEnd = tail.LastIndexOf('\n');
            if (lineEnd <= 0) return 0;
            int lineStart = tail.LastIndexOf('\n', lineEnd - 1) + 1;
            return TryParse(tail.Substring(lineStart, lineEnd - lineStart))?.Seq ?? 0;
        }

        private IEnumerable<OperationLine> ReadCompleteLinesLastToFirst()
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

        private static OperationLine? TryParse(string line)
        {
            try
            {
                var parsed = JsonConvert.DeserializeObject<OperationLine>(line);
                return parsed is not null && !string.IsNullOrEmpty(parsed.TaskId) ? parsed : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
