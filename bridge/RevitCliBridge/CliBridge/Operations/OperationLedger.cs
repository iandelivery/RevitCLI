using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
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

        private const string Kind = "Operations";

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
            MutexName = JournalFile.MutexNameFor(Kind, directory);
        }

        /// <summary>
        /// Appends <paramref name="line"/> to today's file with the next
        /// sequence number, flushes it, and returns the line as written. A
        /// file that does not end in a line break gets one first, so a torn
        /// line stays alone on its line. This is the arrival line and the
        /// lost lines of a startup, which no lock holds, so the write waits
        /// <see cref="JournalFile.ArrivalWait"/> for the mutex. Throws
        /// <see cref="IOException"/> when the line cannot be written, or
        /// <see cref="TimeoutException"/> when the mutex cannot be taken in
        /// that time. Nothing is returned silently.
        /// </summary>
        public OperationLine Append(OperationLine line) => Append(line, JournalFile.ArrivalWait);

        internal OperationLine Append(OperationLine line, TimeSpan wait)
        {
            JournalFile.Append(DirectoryPath, Kind, wait, durable: true, seq =>
            {
                line.Seq = seq + 1;
                line.Timestamp = DateTimeOffset.Now.ToString(OperationLine.TimestampFormat, CultureInfo.InvariantCulture);
                return JsonConvert.SerializeObject(line);
            });
            return line;
        }

        /// <summary>
        /// Writes the line of a transition the task just accepted, before
        /// the task reports it. Called on the thread that holds the task's
        /// lock, so the write waits at most <see cref="JournalFile.MutexWait"/>
        /// for the mutex. The command already ran, so a failed write is
        /// logged and the task still reports. Only the arrival line refuses
        /// the task.
        /// </summary>
        public void RecordTransition(TaskInfo task, CliTaskStatus status, TaskOutcome? outcome)
        {
            try
            {
                Append(OperationLine.Transition(task.TaskId, task.RequestId, task.Command,
                    status, outcome, task.DryRun, task.DocumentTitle, task.Receipt), JournalFile.MutexWait);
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
        public int PurgeOldDays(DateTime today) =>
            JournalFile.PurgeOldDays(DirectoryPath, today, RetentionDays);

        private IEnumerable<OperationLine> ReadCompleteLinesLastToFirst()
        {
            foreach (var file in JournalFile.DayFiles(DirectoryPath).OrderByDescending(day => day.Date).Select(day => day.Path))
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
