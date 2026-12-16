using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using RevitCliBridge.Abstractions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The failure journal, driven through its public interface against a
    /// temporary folder. The record format is pinned by the sample file:
    /// appending its five inputs must reproduce it byte for byte.
    /// </summary>
    public sealed class FailureJournalTests : IDisposable
    {
        private static readonly DateTimeOffset First = new DateTimeOffset(
            2026, 12, 16, 21, 46, 38, 109, TimeSpan.FromHours(8));

        private readonly string _directory;
        private readonly FailureJournal _journal;

        public FailureJournalTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-failure-journal-" + Guid.NewGuid().ToString("N"));
            _journal = new FailureJournal(_directory);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Fact]
        public void Append_OfTheFiveFixtureInputs_WritesTheSampleFileByteForByte()
        {
            AppendFixtureRecords(_journal);

            Assert.Equal(SampleBytes(), File.ReadAllBytes(TheDayFile()));
        }

        [Fact]
        public void Query_AfterTheFiveFixtureInputs_ReadsThemBackNewestFirstWithEveryFieldIntact()
        {
            AppendFixtureRecords(_journal);

            var records = _journal.Query(new FailureQuery());

            Assert.Equal(new long[] { 5, 4, 3, 2, 1 }, records.Select(r => r.Seq));
            var fifth = records[0];
            Assert.Equal("1", fifth.Version);
            Assert.Equal("2026-12-16T22:30:05.011+08:00", fifth.Timestamp);
            Assert.Equal("committed", fifth.Outcome);
            Assert.Equal("3c8a5e17-9d4b-4f6a-8b21-c7e0d3f4a596", fifth.TaskId);
            Assert.Equal("e01f8834", fifth.RequestId);
            Assert.Equal("rooms.create", fifth.Command);
            Assert.Equal("suppress", fifth.Policy);
            Assert.Equal("rac_basic_sample_project.rvt", fifth.DocumentTitle);
            Assert.Null(fifth.Error);
            Assert.Empty(fifth.Warnings);
            Assert.Equal(new[] { "Element id 1093199 is not in a properly enclosed region" }, fifth.ResolvedFailures);

            var fourth = records[1];
            Assert.Equal("failed", fourth.Outcome);
            Assert.Equal("System.FormatException: Input string was not in a correct format.", fourth.Error);
            Assert.Equal("get_parameters", fourth.Command);

            var third = records[2];
            Assert.Equal("dry_run", third.Outcome);
            Assert.Equal(new[] { "Highlighted walls overlap. One of them may be ignored when Revit finds room boundaries. Use Cut Geometry to embed one wall within the other." }, third.Warnings);

            var second = records[3];
            Assert.Equal("rolled_back", second.Outcome);
            Assert.Equal("rollback", second.Policy);
            Assert.Equal(new[] { "Room is not in a properly enclosed region" }, second.Warnings);

            var first = records[4];
            Assert.Equal("committed", first.Outcome);
            Assert.Equal(new[] { "Room is not in a properly enclosed region" }, first.Warnings);
        }

        [Fact]
        public void Capture_KeepsTheFirstTwentyTextsInOrder()
        {
            var texts = Enumerable.Range(1, 25).Select(i => "warning " + i);

            var record = FailureRecord.Capture(First, FailureOutcome.Committed, "t", "r", "execute_raw", "suppress",
                null, texts, texts);

            Assert.Equal(Enumerable.Range(1, 20).Select(i => "warning " + i), record.Warnings);
            Assert.Equal(Enumerable.Range(1, 20).Select(i => "warning " + i), record.ResolvedFailures);
        }

        [Fact]
        public void Capture_CutsATextToFiveHundredCharacters()
        {
            var text = new string('x', 600);

            var record = FailureRecord.Capture(First, FailureOutcome.Failed, "t", "r", "execute_raw", "suppress",
                null, new[] { text }, new[] { text }, text);

            Assert.Equal(500, record.Warnings[0].Length);
            Assert.Equal(500, record.ResolvedFailures[0].Length);
            Assert.Equal(500, record.Error!.Length);
        }

        [Fact]
        public void Capture_SanitizesBeforeItCuts()
        {
            var text = new string('a', 481) + @"C:\Users\alice.jones\Documents\p\levels\ground floor.rvt";
            Assert.True(text.Length > 500);

            var record = FailureRecord.Capture(First, FailureOutcome.Committed, "t", "r", "execute_raw", "suppress",
                null, new[] { text }, Array.Empty<string>());

            string sanitized = ErrorSanitizer.Sanitize(text);
            string expected = sanitized.Length > 500 ? sanitized.Substring(0, 500) : sanitized;
            Assert.Equal(expected, record.Warnings[0]);
            Assert.DoesNotContain("Users", record.Warnings[0]);
            Assert.DoesNotContain("alice", record.Warnings[0]);
        }

        [Fact]
        public void Capture_SetsErrorOnlyForFailed_AndLeavesOutANullRequestId()
        {
            var committed = FailureRecord.Capture(First, FailureOutcome.Committed, "t", null, "ping", "suppress",
                null, new[] { "w" }, Array.Empty<string>(), "boom");

            Assert.Null(committed.Error);
            Assert.Null(committed.RequestId);
            string json = JsonConvert.SerializeObject(committed);
            Assert.DoesNotContain("\"error\":", json, StringComparison.Ordinal);
            Assert.DoesNotContain("request_id", json, StringComparison.Ordinal);

            var failed = FailureRecord.Capture(First, FailureOutcome.Failed, "t", "req", "ping", "suppress",
                "doc", Array.Empty<string>(), Array.Empty<string>(), "System.Exception: boom");

            Assert.Equal("System.Exception: boom", failed.Error);
            Assert.Equal("req", failed.RequestId);
            Assert.Equal("doc", failed.DocumentTitle);
        }

        [Fact]
        public void Query_SinceIsInclusiveAndComparesInstants()
        {
            var ten = At(10, 0, 0);
            Append(_journal, ten, "execute_raw");
            Append(_journal, ten.AddMinutes(5), "execute_raw");
            Append(_journal, ten.AddMinutes(10), "execute_raw");

            var fromTenInUtc = _journal.Query(new FailureQuery { Since = ten.ToUniversalTime() });
            var fromTenAndOneMillisecond = _journal.Query(new FailureQuery { Since = ten.AddMilliseconds(1) });

            Assert.Equal(new long[] { 3, 2, 1 }, fromTenInUtc.Select(r => r.Seq));
            Assert.Equal(new long[] { 3, 2 }, fromTenAndOneMillisecond.Select(r => r.Seq));
        }

        [Fact]
        public void Query_CommandMatchesExactly()
        {
            Append(_journal, At(10, 0, 0), "walls.move");
            Append(_journal, At(10, 0, 1), "Walls.move");
            Append(_journal, At(10, 0, 2), "walls.move_all");
            Append(_journal, At(10, 0, 3), "rooms.create");

            var records = _journal.Query(new FailureQuery { Command = "walls.move" });

            Assert.Equal(new long[] { 1 }, records.Select(r => r.Seq));
            Assert.All(records, r => Assert.Equal("walls.move", r.Command));
        }

        [Fact]
        public void Query_OutcomeFilters()
        {
            Append(_journal, At(10, 0, 0), FailureOutcome.Committed);
            Append(_journal, At(10, 0, 1), FailureOutcome.RolledBack);
            Append(_journal, At(10, 0, 2), FailureOutcome.DryRun);
            Append(_journal, At(10, 0, 3), FailureOutcome.Failed);

            var rolledBack = _journal.Query(new FailureQuery { Outcome = FailureOutcome.RolledBack });
            var failed = _journal.Query(new FailureQuery { Outcome = FailureOutcome.Failed });

            Assert.Equal(new long[] { 2 }, rolledBack.Select(r => r.Seq));
            Assert.Equal(new long[] { 4 }, failed.Select(r => r.Seq));
        }

        [Fact]
        public void Query_LimitStopsAtTheNewestRecords()
        {
            for (int i = 0; i < 5; i++)
                Append(_journal, At(10, 0, i));

            var records = _journal.Query(new FailureQuery { Limit = 2 });

            Assert.Equal(new long[] { 5, 4 }, records.Select(r => r.Seq));
        }

        [Fact]
        public void Query_OverSeveralDays_ReadsTheNewestDayFirst()
        {
            var journal = new FailureJournal(_directory);
            string[] lines = SampleLines();
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Path.Combine(_directory, "2026-11-30.jsonl"), lines[0] + "\n" + lines[1] + "\n");
            File.WriteAllText(Path.Combine(_directory, "2026-12-01.jsonl"), lines[2] + "\n");

            var records = journal.Query(new FailureQuery());

            Assert.Equal(new long[] { 3, 2, 1 }, records.Select(r => r.Seq));
        }

        [Fact]
        public void Query_SkipsAGarbageLineAndATornLastLine()
        {
            string[] lines = SampleLines();
            Directory.CreateDirectory(_directory);
            File.WriteAllLines(TheDayFile(), new[]
            {
                lines[0],
                "this is not json",
                lines[2],
                lines[3].Substring(0, 40)
            });

            var records = _journal.Query(new FailureQuery());

            Assert.Equal(new long[] { 3, 1 }, records.Select(r => r.Seq));
        }

        [Fact]
        public void Append_AfterAFileThatEndsAtSeq7_ContinuesAtSeq8()
        {
            Directory.CreateDirectory(_directory);
            var seeded = FailureRecord.Capture(At(9, 0, 0), FailureOutcome.Committed, "seed", "s", "ping", "suppress",
                null, new[] { "seeded" }, Array.Empty<string>());
            seeded.Seq = 7;
            File.WriteAllText(TheDayFile(), JsonConvert.SerializeObject(seeded) + "\n");

            var appended = Append(_journal, At(10, 0, 0));

            Assert.Equal(8, appended!.Seq);
            Assert.Equal(new long[] { 8, 7 }, _journal.Query(new FailureQuery()).Select(r => r.Seq));
            Assert.Equal(2, File.ReadAllLines(TheDayFile()).Length);
        }

        [Fact]
        public void Append_AfterAFileWithOnlyATornLine_StartsAtSeq1()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(TheDayFile(), SampleLines()[0].Substring(0, 40));

            var appended = Append(_journal, At(10, 0, 0));

            Assert.Equal(1, appended!.Seq);
            Assert.Equal(new long[] { 1 }, _journal.Query(new FailureQuery()).Select(r => r.Seq));
        }

        [Fact]
        public void PurgeOldDays_DeletesOnlyDayFilesOlderThanThirtyDays_AndIsIdempotent()
        {
            Directory.CreateDirectory(_directory);
            var today = new DateTime(2026, 12, 16);
            string[] kept = { "2026-11-16.jsonl", "2026-12-16.jsonl", "notes.jsonl", "readme.txt" };
            foreach (var name in kept.Append("2026-11-15.jsonl"))
                File.WriteAllText(Path.Combine(_directory, name), "x");

            int firstRun = _journal.PurgeOldDays(today);
            int secondRun = _journal.PurgeOldDays(today);

            Assert.Equal(1, firstRun);
            Assert.Equal(0, secondRun);
            Assert.Equal(kept.OrderBy(n => n, StringComparer.Ordinal),
                Directory.GetFiles(_directory).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void PurgeOldDays_WithoutAFolder_DeletesNothing()
        {
            Assert.Equal(0, _journal.PurgeOldDays(DateTime.Today));
            Assert.False(Directory.Exists(_directory));
        }

        private static void AppendFixtureRecords(FailureJournal journal)
        {
            string[] lines = SampleLines();
            var inputs = new (DateTimeOffset At, FailureOutcome Outcome, string TaskId, string RequestId, string Command,
                string Policy, string? Error, string[] Warnings, string[] Resolved)[]
            {
                (new DateTimeOffset(2026, 12, 16, 21, 46, 38, 109, TimeSpan.FromHours(8)), FailureOutcome.Committed,
                    "6eb6dc81-87f5-455c-961f-1ab8c868840b", "9f3e21a7", "execute_raw", "suppress", null,
                    new[] { "Room is not in a properly enclosed region" }, Array.Empty<string>()),
                (new DateTimeOffset(2026, 12, 16, 22, 9, 12, 86, TimeSpan.FromHours(8)), FailureOutcome.RolledBack,
                    "386de2f8-d49f-4907-9059-f378cebd04b0", "c41d0b52", "execute_raw", "rollback", null,
                    new[] { "Room is not in a properly enclosed region" }, Array.Empty<string>()),
                (new DateTimeOffset(2026, 12, 16, 22, 15, 0, 402, TimeSpan.FromHours(8)), FailureOutcome.DryRun,
                    "0d4b7c33-6f2a-4b1e-9c58-2f1f5f0a9b21", "7a9e10c3", "walls.move", "suppress", null,
                    new[] { "Highlighted walls overlap. One of them may be ignored when Revit finds room boundaries. Use Cut Geometry to embed one wall within the other." },
                    Array.Empty<string>()),
                (new DateTimeOffset(2026, 12, 16, 22, 21, 47, 950, TimeSpan.FromHours(8)), FailureOutcome.Failed,
                    "e6b7412e-7888-48e9-ac23-1e8e678b8fb4", "5b2f8d41", "get_parameters", "suppress",
                    "System.FormatException: Input string was not in a correct format.", Array.Empty<string>(), Array.Empty<string>()),
                (new DateTimeOffset(2026, 12, 16, 22, 30, 5, 11, TimeSpan.FromHours(8)), FailureOutcome.Committed,
                    "3c8a5e17-9d4b-4f6a-8b21-c7e0d3f4a596", "e01f8834", "rooms.create", "suppress", null,
                    Array.Empty<string>(), new[] { "Element id 1093199 is not in a properly enclosed region" })
            };

            foreach (var input in inputs)
            {
                var record = FailureRecord.Capture(input.At, input.Outcome, input.TaskId, input.RequestId, input.Command,
                    input.Policy, "rac_basic_sample_project.rvt", input.Warnings, input.Resolved, input.Error);
                var appended = journal.Append(record);
                Assert.NotNull(appended);
                Assert.Equal(lines[(int)appended!.Seq - 1], JsonConvert.SerializeObject(appended));
            }
        }

        private static FailureRecord Append(FailureJournal journal, DateTimeOffset at) =>
            Append(journal, at, "execute_raw", FailureOutcome.Committed);

        private static void Append(FailureJournal journal, DateTimeOffset at, string command) =>
            Append(journal, at, command, FailureOutcome.Committed);

        private static void Append(FailureJournal journal, DateTimeOffset at, FailureOutcome outcome) =>
            Append(journal, at, "execute_raw", outcome);

        private static FailureRecord Append(FailureJournal journal, DateTimeOffset at, string command, FailureOutcome outcome)
        {
            var record = FailureRecord.Capture(at, outcome, "task-" + at.Ticks, "req", command, "suppress", null,
                new[] { "w" }, Array.Empty<string>());
            var appended = journal.Append(record);
            Assert.NotNull(appended);
            return appended;
        }

        private string TheDayFile() =>
            Path.Combine(_directory, DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");

        private static DateTimeOffset At(int hour, int minute, int second) =>
            new DateTimeOffset(DateTime.Today.AddHours(hour).AddMinutes(minute).AddSeconds(second));

        private static byte[] SampleBytes() =>
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "failures", "sample.jsonl"));

        private static string[] SampleLines() =>
            Encoding.UTF8.GetString(SampleBytes()).Split('\n').Where(l => l.Length > 0).ToArray();
    }
}
