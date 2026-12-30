using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Decisions;
using RevitCliBridge.Hosting;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    public enum Journal { Decisions, Failures, Operations }

    /// <summary>
    /// The three journals behind one shape for the contention and the perf
    /// tests: the mutex name per folder, the write a caller makes, the log
    /// line a failed write leaves, and a run of a write behind a mutex the
    /// test thread holds.
    /// </summary>
    internal static class Journals
    {
        public static readonly TimeSpan HalfASecond = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan JoinLimit = TimeSpan.FromSeconds(10);

        public static string MutexName(Journal journal, string folder) => journal switch
        {
            Journal.Decisions => new DecisionJournal(folder).MutexName,
            Journal.Failures => new FailureJournal(folder).MutexName,
            _ => new OperationLedger(folder).MutexName,
        };

        public static string FailureKey(Journal journal) => journal switch
        {
            Journal.Decisions => "decision_journal_write_failed",
            Journal.Failures => "failure_journal_write_failed",
            _ => "operation_ledger_write_failed",
        };

        public static string IdField(Journal journal) => journal switch
        {
            Journal.Decisions => "decision_id",
            _ => "task_id",
        };

        public static object? Write(Journal journal, string folder, string id)
        {
            switch (journal)
            {
                case Journal.Decisions:
                    return new DecisionJournal(folder).Append(DecisionEvent.Of(DecisionEvent.Raised,
                        new DecisionRecord { DecisionId = id, Kind = DecisionKind.Review, State = DecisionState.Pending }));
                case Journal.Failures:
                    return new FailureJournal(folder).Append(FailureRecord.Capture(DateTimeOffset.Now, FailureOutcome.Failed,
                        id, null, "ping", "suppress", null, Array.Empty<string>(), Array.Empty<string>(), "boom"));
                default:
                    new OperationLedger(folder).RecordTransition(new TaskInfo { TaskId = id, Command = "ping" },
                        CliTaskStatus.Completed, TaskOutcome.Applied);
                    return null;
            }
        }

        public static (TimeSpan Elapsed, Exception? Thrown, object? Returned) HoldBehind(string mutexName, Func<object?> write)
        {
            using var mutex = new Mutex(false, mutexName);
            Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)), "The test could not take the mutex it means to hold.");
            Exception? thrown = null;
            object? returned = null;
            var watch = Stopwatch.StartNew();
            var writer = new Thread(() => { try { returned = write(); } catch (Exception ex) { thrown = ex; } });
            writer.Start();
            Assert.True(writer.Join(JoinLimit), "The journal write did not return within " + JoinLimit.TotalSeconds + " s.");
            watch.Stop();
            mutex.ReleaseMutex();
            return (watch.Elapsed, thrown, returned);
        }

        public static string DayFile(string folder) =>
            Path.Combine(folder, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
    }

    /// <summary>
    /// Holds a journal's named mutex from the test process the way a
    /// sibling bridge would, for each of the three journals. The name
    /// follows the journal's folder, a fresh temp folder here, so no
    /// sibling test or test host can hold the same mutex. The class runs
    /// in the <c>StaticStateSerial</c> collection because it redirects the
    /// <see cref="CliLogger"/> folder to itself.
    /// </summary>
    [Collection("StaticStateSerial")]
    public sealed class JournalContentionTests : IDisposable
    {
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly string _directory = Path.Combine(Path.GetTempPath(), "revit-cli-journal-contention-" + Guid.NewGuid().ToString("N"));

        public JournalContentionTests()
        {
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, _directory);
            CliLogger.Info("journal contention test warm-up");
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, null);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void Append_BehindItsOwnHeldMutex_GivesUpWithinHalfASecond_AndLogsTheSkippedLine(Journal journal)
        {
            var held = Journals.HoldBehind(Journals.MutexName(journal, _directory), () => Journals.Write(journal, _directory, "t_held"));
            CliLogger.Shutdown();

            Assert.True(held.Elapsed < Journals.HalfASecond, $"{journal} Append returned after {held.Elapsed.TotalMilliseconds:F0} ms behind its own held mutex.");
            Assert.Null(held.Thrown);
            Assert.Null(held.Returned);
            string log = File.ReadAllText(LogFile());
            Assert.Contains(Journals.FailureKey(journal), log);
            Assert.Contains(Journals.IdField(journal) + "=t_held", log);
        }

        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void Append_BehindAnotherFoldersMutex_WritesItsLineWithinHalfASecond(Journal journal)
        {
            string other = Path.Combine(_directory, "other");

            var written = Journals.HoldBehind(Journals.MutexName(journal, Path.Combine(_directory, "first")), () => Journals.Write(journal, other, "t_other"));

            Assert.True(written.Elapsed < Journals.HalfASecond, $"{journal} Append returned after {written.Elapsed.TotalMilliseconds:F0} ms behind another folder's mutex.");
            Assert.Null(written.Thrown);
            Assert.Contains("t_other", File.ReadAllText(Journals.DayFile(other)));
        }

        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void Append_BehindTheHeldMutex_CountsOneJournalWriteFailureForItsKind(Journal journal)
        {
            var before = JournalWriteFailures();

            Journals.HoldBehind(Journals.MutexName(journal, _directory), () => Journals.Write(journal, _directory, "t_counted"));

            var after = JournalWriteFailures();
            foreach (string kind in new[] { "decisions", "failures", "operations" })
                Assert.Equal(kind == journal.ToString().ToLowerInvariant() ? 1 : 0, after[kind] - before[kind]);
        }

        [Fact]
        public void TransitionLine_BehindTheHeldMutex_ThrowsTimeoutWithinHalfASecond()
        {
            var ledger = new OperationLedger(_directory);
            var line = OperationLine.Transition("t_held", null, "ping", CliTaskStatus.Completed, TaskOutcome.Applied, false, null);

            var held = Journals.HoldBehind(ledger.MutexName, () => ledger.Append(line, JournalFile.MutexWait));

            Assert.True(held.Elapsed < Journals.HalfASecond, $"The transition line returned after {held.Elapsed.TotalMilliseconds:F0} ms behind the held mutex.");
            Assert.IsType<TimeoutException>(held.Thrown);
        }

        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void MutexName_FoldsCaseSeparatorsAndDotSegments_ToOneName(Journal journal)
        {
            string forward = Journals.MutexName(journal, "d:/Data/Journal");

            Assert.Equal(forward, Journals.MutexName(journal, @"D:\Data\journal"));
            Assert.Equal(forward, Journals.MutexName(journal, @"D:\Data\.\Journal"));
            Assert.Equal(forward, Journals.MutexName(journal, @"D:\Data\Journal\"));
            Assert.StartsWith("Global\\RevitCliBridge." + journal + ".", forward);
        }

        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void MutexName_OfAFolderWithInvalidCharacters_HashesTheRawFolder(Journal journal)
        {
            const string bad = @"D:\Data<>\Journal";

            string name = Journals.MutexName(journal, bad);

            Assert.Equal("Global\\RevitCliBridge." + journal + "." + Sha256Hex(bad), name);
        }

        private static string Sha256Hex(string text)
        {
            using var sha = SHA256.Create();
            var hex = new StringBuilder(64);
            foreach (byte b in sha.ComputeHash(Encoding.UTF8.GetBytes(text)))
                hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }

        private static Dictionary<string, long> JournalWriteFailures() =>
            JObject.Parse(JsonConvert.SerializeObject(MetricsCollector.GetSnapshot()))["journal_write_failures"]!
                .ToObject<Dictionary<string, long>>()!;

        private string LogFile() => Path.Combine(_directory, "cli_bridge_" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");
    }
}
