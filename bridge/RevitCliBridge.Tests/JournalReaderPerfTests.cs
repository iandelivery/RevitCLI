using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Defined so xunit runs this class after every parallel test class,
    /// so the memory a measurement sees belongs to the reader under test.
    /// </summary>
    [CollectionDefinition("JournalReaderPerfSerial", DisableParallelization = true)]
    public sealed class JournalReaderPerfSerialDefinition { }

    /// <summary>
    /// The readers' cost on day files the size a busy bridge grows: a
    /// query that stops at its limit reads a few chunks of the newest day
    /// file, not every byte of every file, and the managed memory a full
    /// scan keeps after a collect is the records it answers, not the
    /// files they came from.
    /// </summary>
    [Collection("JournalReaderPerfSerial")]
    public sealed class JournalReaderPerfTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(),
            "revit-cli-journal-reader-perf-" + Guid.NewGuid().ToString("N"));

        public JournalReaderPerfTests()
        {
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            try { Directory.Delete(_folder, true); } catch { }
        }

        private static string FailureLine(int index) => JsonConvert.SerializeObject(
            new Dictionary<string, object>
            {
                ["seq"] = index,
                ["command"] = "delete_element",
                ["outcome"] = "refused",
                ["timestamp"] = "2026-12-30T10:00:00.000+08:00",
                ["task_id"] = "t" + index,
                ["reason"] = "element not found " + index
            });

        private static string LedgerLine(int index) => JsonConvert.SerializeObject(
            new Dictionary<string, object>
            {
                ["seq"] = index,
                ["task_id"] = "t" + index,
                ["request_id"] = "r" + (index / 1000),
                ["status"] = "completed",
                ["timestamp"] = "2026-12-30T10:00:00.000+08:00"
            });

        private void WriteDays(int files, int linesPerFile, Func<int, string> line)
        {
            for (int day = 0; day < files; day++)
            {
                var path = Path.Combine(_folder,
                    DateTime.Today.AddDays(-day).ToString("yyyy-MM-dd") + ".jsonl");
                using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                using var buffered = new StreamWriter(writer, new UTF8Encoding(false), 1 << 16);
                for (int i = 0; i < linesPerFile; i++)
                    buffered.WriteLine(line(day * linesPerFile + i));
            }
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_Recent50_OnA100MegabyteDayFile_AnswersWithin200Milliseconds()
        {
            WriteDays(1, 400_000, FailureLine);
            var journal = new FailureJournal(_folder);
            var samples = new List<double>(15);
            for (int i = 0; i < 15; i++)
            {
                var watch = Stopwatch.StartNew();
                var records = journal.Query(new FailureQuery { Limit = 50 });
                watch.Stop();
                Assert.Equal(50, records.Count);
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }

            samples.Sort();
            double median = samples[7];
            Assert.True(median < 200, $"Recent(50) median {median:F1} ms on a 100 MB day file.");
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_QueryByRequestIdOverThirtyTenMegabyteFiles_KeepsUnderTwentyMegabytes()
        {
            WriteDays(30, 130_000, LedgerLine);
            var ledger = new OperationLedger(_folder);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            long before = GC.GetTotalMemory(forceFullCollection: true);
            var watch = Stopwatch.StartNew();
            var lines = ledger.QueryByRequestId("r-absent");
            watch.Stop();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            long kept = GC.GetTotalMemory(forceFullCollection: true) - before;

            Assert.Empty(lines);
            Assert.True(kept < 20 * 1024 * 1024,
                $"the reader kept {kept / 1024 / 1024} MB of managed memory across 300 MB of day files.");
        }
    }
}
