using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionJournalTests : IDisposable
    {
        private readonly string _directory;
        private readonly DecisionJournal _journal;

        public DecisionJournalTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-decision-journal-" + Guid.NewGuid().ToString("N"));
            _journal = new DecisionJournal(_directory);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Fact]
        public void Append_RaisedDecidedExpiredCancelled_WritesOneLineEachInOrder_WithTheWireShape()
        {
            var raised = DecisionEvent.Of(DecisionEvent.Raised, Record("d_1"));
            var decided = DecisionEvent.Of(DecisionEvent.Decided, Record("d_1", DecisionState.Decided, "overwrite"));
            var expired = DecisionEvent.Of(DecisionEvent.Expired, Record("d_2", DecisionState.Expired));
            var cancelled = DecisionEvent.Of(DecisionEvent.Cancelled, Record("d_3", DecisionState.Cancelled));

            Assert.Same(raised, _journal.Append(raised));
            Assert.Same(decided, _journal.Append(decided));
            Assert.Same(expired, _journal.Append(expired));
            Assert.Same(cancelled, _journal.Append(cancelled));

            string[] lines = File.ReadAllLines(TheDayFile());
            Assert.Equal(4, lines.Length);
            Assert.Equal(new[] { "raised", "decided", "expired", "cancelled" },
                lines.Select(line => JsonConvert.DeserializeObject<DecisionEvent>(line)!.Event));
            Assert.All(lines, line => Assert.Matches(
                "\"timestamp\":\"\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}\\.\\d{3}[+-]\\d{2}:\\d{2}\"", line));
            Assert.All(lines, line => DateTimeOffset.TryParse(
                JsonConvert.DeserializeObject<DecisionEvent>(line)!.Timestamp, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _));

            string first = lines[0];
            Assert.StartsWith("{\"version\":\"1\",\"timestamp\":", first);
            Assert.Contains("\"event\":\"raised\",\"decision_id\":\"d_1\",\"task_id\":\"t1\",\"kind\":\"dialog\",\"state\":\"pending\"", first);
            Assert.Contains("\"choice\":null,\"decided_by\":null,\"channel\":null,\"grant\":\"none\"}", first);
            string second = lines[1];
            Assert.Contains("\"event\":\"decided\",\"decision_id\":\"d_1\",\"task_id\":\"t1\",\"kind\":\"dialog\",\"state\":\"decided\",\"choice\":\"overwrite\"", second);
            Assert.Contains("\"decided_by\":\"rule\",\"channel\":\"remote\",\"grant\":\"task\"", second);
        }

        [Fact]
        public void ALineWrittenWithoutVersion_ReadsBackWithVersionOne()
        {
            string legacy = "{\"timestamp\":\"2026-12-30T10:00:00.000+08:00\",\"event\":\"raised\","
                + "\"decision_id\":\"d_old\",\"task_id\":\"t1\",\"kind\":\"dialog\",\"state\":\"pending\"}";

            var read = JsonConvert.DeserializeObject<DecisionEvent>(legacy);

            Assert.NotNull(read);
            Assert.Equal("1", read!.Version);
            Assert.Equal("d_old", read.DecisionId);
        }

        [Fact]
        public void EventsOf_ReturnsOnlyThatDecisionsEvents_InTheOrderTheyHappened()
        {
            _journal.Append(DecisionEvent.Of(DecisionEvent.Raised, Record("d_1")));
            _journal.Append(DecisionEvent.Of(DecisionEvent.Raised, Record("d_2")));
            _journal.Append(DecisionEvent.Of(DecisionEvent.Decided, Record("d_1", DecisionState.Decided, "yes")));

            var events = _journal.EventsOf("d_1");

            Assert.Equal(new[] { "raised", "decided" }, events.Select(e => e.Event));
            Assert.Empty(_journal.EventsOf("d_9"));
            Assert.Empty(_journal.EventsOf(string.Empty));
        }

        [Fact]
        public void Recent_NewestFirst_SkipsAGarbageLineAndATornLastLine()
        {
            Directory.CreateDirectory(_directory);
            var lines = new[]
            {
                JsonConvert.SerializeObject(DecisionEvent.Of(DecisionEvent.Raised, Record("d_1"))),
                "this is not json",
                JsonConvert.SerializeObject(DecisionEvent.Of(DecisionEvent.Raised, Record("d_2"))),
                JsonConvert.SerializeObject(DecisionEvent.Of(DecisionEvent.TokenBurned, Record("d_3")))
            };
            File.WriteAllLines(TheDayFile(), new[] { lines[0], lines[1], lines[2], lines[3].Substring(0, 40) }, new UTF8Encoding(false));

            var recent = new DecisionJournal(_directory).Recent();

            Assert.Equal(new[] { "d_2", "d_1" }, recent.Select(e => e.DecisionId));
            Assert.Empty(new DecisionJournal(_directory).Recent(0));
        }

        [Fact]
        public void Append_AfterATornLastLine_StartsANewLineSoTheTornOneStaysAlone()
        {
            _journal.Append(DecisionEvent.Of(DecisionEvent.Raised, Record("d_1")));
            File.AppendAllText(TheDayFile(), "{\"event\":\"decided\",\"decision_id\":\"tor");

            _journal.Append(DecisionEvent.Of(DecisionEvent.Decided, Record("d_1", DecisionState.Decided, "yes")));

            Assert.Equal(3, File.ReadAllLines(TheDayFile()).Length);
            Assert.Equal(2, _journal.EventsOf("d_1").Count);
        }

        [Fact]
        public void PurgeOldDays_DeletesOnlyDayFilesOlderThanThirtyDays_AndIsIdempotent()
        {
            Directory.CreateDirectory(_directory);
            var today = new DateTime(2026, 12, 19);
            string[] kept = { "2026-11-19.jsonl", "2026-12-19.jsonl", "notes.jsonl", "readme.txt" };
            foreach (var name in kept.Append("2026-11-18.jsonl"))
                File.WriteAllText(Path.Combine(_directory, name), "x");

            Assert.Equal(1, _journal.PurgeOldDays(today));
            Assert.Equal(0, _journal.PurgeOldDays(today));
            Assert.Equal(kept.OrderBy(n => n, StringComparer.Ordinal),
                Directory.GetFiles(_directory).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void PurgeOldDays_WithoutAFolder_DeletesNothing()
        {
            Assert.Equal(0, _journal.PurgeOldDays(DateTime.Today));
            Assert.False(Directory.Exists(_directory));
        }

        private static DecisionRecord Record(string id, DecisionState state = DecisionState.Pending, string? choice = null) =>
            new()
            {
                DecisionId = id,
                TaskId = "t1",
                Kind = DecisionKind.Dialog,
                State = state,
                Choice = choice,
                DecidedBy = choice is null ? null : DecidedBy.Rule,
                Channel = choice is null ? null : Channel.Remote,
                Grant = choice is null ? DecisionGrant.None : DecisionGrant.Task
            };

        private string TheDayFile() =>
            Path.Combine(_directory, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
    }
}
