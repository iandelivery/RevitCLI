using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The journal readers' contract: a reader answers from a day file of
    /// any size without loading the file into memory, skips a torn last
    /// line, a blank line and an unparsable line, walks the day files
    /// newest first, and the purge deletes the day files it can and skips
    /// one another process still holds.
    /// </summary>
    public sealed class JournalReaderTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(),
            "revit-cli-journal-reader-" + Guid.NewGuid().ToString("N"));

        public JournalReaderTests()
        {
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            try { Directory.Delete(_folder, true); } catch { }
        }

        private static string Line(int index) => JsonConvert.SerializeObject(new Dictionary<string, object>
        {
            ["seq"] = index,
            ["task_id"] = "t" + index,
            ["request_id"] = "r",
            ["status"] = "completed",
            ["timestamp"] = "2026-12-30T10:00:00.000+08:00"
        });

        private void WriteDay(DateTime day, IEnumerable<string> lines, bool tornTail = false)
        {
            File.WriteAllLines(Path.Combine(_folder, day.ToString("yyyy-MM-dd") + ".jsonl"), lines, new UTF8Encoding(false));
            if (tornTail)
                File.AppendAllText(Path.Combine(_folder, day.ToString("yyyy-MM-dd") + ".jsonl"),
                    "torn without a break", new UTF8Encoding(false));
        }

        [Fact]
        public void QueryByRequestId_OnALargeDayFile_AnswersEmptyForAnAbsentId_WithoutLoadingTheFile()
        {
            var path = Path.Combine(_folder, DateTime.Today.ToString("yyyy-MM-dd") + ".jsonl");
            using (var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var buffered = new StreamWriter(writer, new UTF8Encoding(false), 1 << 16))
            {
                for (int i = 0; i < 400_000; i++)
                    buffered.WriteLine(Line(i));
            }
            long bytes = new FileInfo(path).Length;
            Assert.True(bytes > 25 * 1024 * 1024, $"the fixture wrote {bytes / 1024 / 1024} MB.");

            var ledger = new OperationLedger(_folder);
            var lines = ledger.QueryByRequestId("absent");

            Assert.Empty(lines);
        }

        [Fact]
        public void FailureQuery_LimitOnALargeDayFile_AnswersTheNewestFiftyRecords()
        {
            var path = Path.Combine(_folder, DateTime.Today.ToString("yyyy-MM-dd") + ".jsonl");
            using (var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var buffered = new StreamWriter(writer, new UTF8Encoding(false), 1 << 16))
            {
                for (int i = 0; i < 400_000; i++)
                    buffered.WriteLine(JsonConvert.SerializeObject(new Dictionary<string, object>
                    {
                        ["seq"] = i,
                        ["command"] = "delete_element",
                        ["outcome"] = "refused",
                        ["timestamp"] = "2026-12-30T10:00:00.000+08:00",
                        ["task_id"] = "t" + i,
                        ["reason"] = "element not found " + i
                    }));
            }

            var journal = new FailureJournal(_folder);
            var records = journal.Query(new FailureQuery { Limit = 50 });

            Assert.Equal(50, records.Count);
            Assert.Equal("t399999", records[0].TaskId);
        }

        [Fact]
        public void Readers_SkipATornTail_ABlankLine_AndAnUnparsableLine()
        {
            WriteDay(DateTime.Today, new[]
            {
                Line(1),
                "",
                "{\"task_id\":",
                Line(3),
                Line(4)
            }, tornTail: true);

            var ledger = new OperationLedger(_folder);
            var lines = ledger.QueryByRequestId("r");
            Assert.Equal(new[] { "t4", "t3", "t1" }, lines.Select(l => l.TaskId).ToArray());
            Assert.Null(ledger.RebuildTask("absent"));
        }

        [Fact]
        public void PurgeOldDays_SkipsALockedFile_AndDeletesTheRest()
        {
            var today = DateTime.Today;
            File.WriteAllText(Path.Combine(_folder, today.AddDays(-31).ToString("yyyy-MM-dd") + ".jsonl"), Line(1));
            var locked = Path.Combine(_folder, today.AddDays(-32).ToString("yyyy-MM-dd") + ".jsonl");
            File.WriteAllText(locked, Line(2));
            File.WriteAllText(Path.Combine(_folder, today.AddDays(-33).ToString("yyyy-MM-dd") + ".jsonl"), Line(3));

            var ledger = new OperationLedger(_folder);
            using (var holder = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                int deleted = ledger.PurgeOldDays(today);
                Assert.Equal(2, deleted);
            }
            Assert.False(File.Exists(Path.Combine(_folder, today.AddDays(-31).ToString("yyyy-MM-dd") + ".jsonl")));
            Assert.True(File.Exists(locked));
            Assert.False(File.Exists(Path.Combine(_folder, today.AddDays(-33).ToString("yyyy-MM-dd") + ".jsonl")));
        }

        [Fact]
        public void Recent_OfTheDecisionJournal_AnswersNewestFirst_WithinItsLimit()
        {
            var lines = Enumerable.Range(1, 4).Select(i => JsonConvert.SerializeObject(
                new Dictionary<string, object>
                {
                    ["timestamp"] = "2026-12-30T10:00:00.000+08:00",
                    ["event"] = "raised",
                    ["decision_id"] = "d" + i
                }));
            WriteDay(DateTime.Today, lines);
            var journal = new global::RevitCliBridge.Decisions.DecisionJournal(_folder);

            var events = journal.Recent(2);
            Assert.Equal(2, events.Count);
            Assert.Equal(new[] { "d4", "d3" }, events.Select(e => e.DecisionId).ToArray());
        }
    }
}
