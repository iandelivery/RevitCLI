using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests that hold the decision journal's named mutex from the test
    /// process to stall a journal write. The name is machine-wide, so the
    /// class runs in the <c>StaticStateSerial</c> collection and no other
    /// test appends to a journal while the mutex is held; the same
    /// collection keeps the <see cref="CliLogger"/> folder the warning
    /// test redirects to itself.
    /// </summary>
    [Collection("StaticStateSerial")]
    public sealed class DecisionJournalContentionTests : IDisposable
    {
        private const string MutexName = "Global\\RevitCliBridge.Decisions";
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
        private static readonly DecisionOption Allow = new("allow", "Allow");
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly string _directory = Path.Combine(Path.GetTempPath(), "revit-cli-decision-contention-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, null);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Fact]
        public async Task Raise_AppendsItsLineBeforeALongPollIsReleased()
        {
            var journal = new DecisionJournal(_directory);
            var registry = new DecisionRegistry(() => T0, journal);
            using var mutex = new Mutex(false, MutexName);
            Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
            Task<bool> waiter = registry.WaitForPending(TimeSpan.FromSeconds(10));
            var raise = Task.Run(() => registry.Raise(DecisionKind.Review, "t1", null, "Held", new[] { Allow }, Ttl));
            try
            {
                Thread.Sleep(50);
                Assert.False(waiter.IsCompleted);
                Assert.False(raise.IsCompleted);
            }
            finally
            {
                mutex.ReleaseMutex();
            }

            Assert.True(await waiter);
            var (record, _) = await raise;
            Assert.Equal(new[] { DecisionEvent.Raised }, journal.EventsOf(record.DecisionId).Select(e => e.Event));
        }

        [Fact]
        public void Append_BehindAHeldMutex_GivesUpWithinHalfASecond_AndLogsTheSkippedLine()
        {
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, _directory);
            var journal = new DecisionJournal(_directory);
            var raised = DecisionEvent.Of(DecisionEvent.Raised,
                new DecisionRecord { DecisionId = "d_held", Kind = DecisionKind.Review, State = DecisionState.Pending });
            DecisionEvent? appended = raised;
            using var mutex = new Mutex(false, MutexName);
            Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
            var watch = Stopwatch.StartNew();
            var append = new Thread(() => appended = journal.Append(raised));
            append.Start();
            Assert.True(append.Join(TimeSpan.FromSeconds(10)));
            watch.Stop();
            mutex.ReleaseMutex();
            CliLogger.Shutdown();

            Assert.Null(appended);
            Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(500), $"Append returned after {watch.ElapsedMilliseconds} ms behind a held mutex.");
            string log = File.ReadAllText(Path.Combine(_directory, "cli_bridge_" + DateTime.Now.ToString("yyyy-MM-dd") + ".log"));
            Assert.Contains("decision_journal_write_failed", log);
            Assert.Contains("decision_id=d_held", log);
        }
    }
}
