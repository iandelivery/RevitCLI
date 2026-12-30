using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The model's invariants replayed against the real registry, one test
    /// per invariant, each driving a real DecisionJournal on disk. The
    /// invariants and their names come from bridge/models/DecisionRegistry.tla,
    /// which TLC checks on a two-record model; the last test replays the
    /// journal order TLC found to break the drained-file invariant.
    /// </summary>
    public sealed class DecisionRegistryModelReplayTests : IDisposable
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
        private static readonly DecisionOption Allow = new("allow", "Allow", true);
        private static readonly DecisionOption Decline = new("decline", "Decline");
        private static readonly System.Collections.Generic.List<DecisionOption> Options = new() { Allow, Decline };

        private readonly string _directory = Path.Combine(Path.GetTempPath(), "decisions-replay-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            foreach (var file in Directory.Exists(_directory) ? Directory.GetFiles(_directory) : Array.Empty<string>()) File.Delete(file);
            if (Directory.Exists(_directory)) Directory.Delete(_directory);
        }

        private sealed class Clock
        {
            public DateTimeOffset Now = T0;
            public void Advance(int seconds) => Now = Now.AddSeconds(seconds);
        }

        private DecisionRegistry Registry(Clock clock) => new(() => clock.Now, new DecisionJournal(_directory));

        private (DecisionRegistry Registry, Clock Clock, DecisionRecord Record, string Token) Raised(string? taskId = "t1")
        {
            var clock = new Clock();
            var registry = Registry(clock);
            var (record, token) = registry.Raise(DecisionKind.Destructive, taskId, "run-1", "Overwrite the file?", Options, Ttl);
            return (registry, clock, record, token);
        }

        private string[] TheLines() =>
            File.ReadAllLines(Path.Combine(_directory, T0.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl"));

        private string[] TheEvents() => TheLines()
            .Select(line => JsonConvert.DeserializeObject<DecisionEvent>(line)!.Event)
            .ToArray();

        private static DecisionEvent LineOf(string json) => JsonConvert.DeserializeObject<DecisionEvent>(json)!;

        [Fact]
        public void FirstAnswerWins_TheSecondAnswerIsRefused_AndTheJournalHoldsOneDecidedLine()
        {
            var (registry, _, record, _) = Raised();

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit));
            Assert.Equal(DecideOutcome.Conflict, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Revit));

            Assert.Equal(DecisionState.Decided, registry.Get(record.DecisionId)!.State);
            Assert.Equal("allow", registry.Get(record.DecisionId)!.Choice);
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Decided }, TheEvents());
            Assert.Equal(1, TheLines().Count(line => LineOf(line).Event == DecisionEvent.Decided));
        }

        [Fact]
        public void BurnedTokenNeverDecides_TheFifthFailureRefusesEveryLaterTokenAnswer()
        {
            var (registry, _, record, token) = Raised();

            for (int i = 1; i <= DecisionToken.FailureLimit; i++)
                Assert.Equal(DecideOutcome.TokenRejected, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Remote, token: "wrong"));

            Assert.Equal(DecideOutcome.TokenBurned, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Remote, token: token));

            Assert.True(registry.Get(record.DecisionId)!.TokenBurned);
            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.TokenBurned }, TheEvents());
        }

        [Fact]
        public void BadChoiceNeverBurns_AnUnknownChoiceLeavesTheTokenUsable()
        {
            var (registry, _, record, token) = Raised();

            Assert.Equal(DecideOutcome.UnknownChoice, registry.Decide(record.DecisionId, "maybe", null, DecidedBy.Human, Channel.Remote, token: token));
            Assert.False(registry.Get(record.DecisionId)!.TokenBurned);
            Assert.Equal(0, registry.Get(record.DecisionId)!.TokenFailures);

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: token));
            Assert.Equal(DecisionState.Decided, registry.Get(record.DecisionId)!.State);
        }

        [Fact]
        public void RuleNeedsGrant_ARuleAllowsDestructiveOnlyBehindAPersonsGrant()
        {
            var (registry, clock, record, _) = Raised();

            Assert.Equal(DecideOutcome.DestructiveNeedsHuman, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Rule, Channel.Remote, now: clock.Now));
            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);
            Assert.Equal(new[] { DecisionEvent.Raised }, TheEvents());

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit, grant: DecisionGrant.Task));
            Assert.True(registry.HasGrant(record.TaskId, record.DocumentFingerprint, clock.Now));

            clock.Advance((int)DecisionRegistry.TaskGrantLifetime.TotalSeconds - 1);
            var (second, _) = registry.Raise(DecisionKind.Destructive, record.TaskId, "run-2", "Overwrite again?", Options, Ttl, record.DocumentFingerprint);
            Assert.Equal(DecideOutcome.Decided, registry.Decide(second.DecisionId, "allow", null, DecidedBy.Rule, Channel.Remote, now: clock.Now));

            clock.Advance(2);
            var (third, _) = registry.Raise(DecisionKind.Destructive, record.TaskId, "run-3", "Overwrite once more?", Options, Ttl, record.DocumentFingerprint);
            Assert.Equal(DecideOutcome.DestructiveNeedsHuman, registry.Decide(third.DecisionId, "allow", null, DecidedBy.Rule, Channel.Remote, now: clock.Now));
        }

        [Fact]
        public void DrainedJournalMatchesState_ExpiredAndCancelledLinesNameTheirState()
        {
            var (registry, clock, record, _) = Raised(taskId: "t1");
            var (other, _) = registry.Raise(DecisionKind.Dialog, "t2", null, "Keep going?", Options, Ttl);

            Assert.Equal(1, registry.CancelForTask("t2"));
            clock.Advance((int)Ttl.TotalSeconds + 1);
            Assert.Equal(1, registry.Expire());

            Assert.Equal(DecisionState.Expired, registry.Get(record.DecisionId)!.State);
            Assert.Equal(DecisionState.Cancelled, registry.Get(other.DecisionId)!.State);

            var lines = TheLines().Select(LineOf).ToList();
            Assert.Equal(DecisionEvent.Expired, lines.Last(line => line.DecisionId == record.DecisionId).Event);
            Assert.Equal(DecisionState.Expired.ToWire(), lines.Last(line => line.DecisionId == record.DecisionId).State);
            Assert.Equal(DecisionEvent.Cancelled, lines.Last(line => line.DecisionId == other.DecisionId).Event);
            Assert.Equal(DecisionState.Cancelled.ToWire(), lines.Last(line => line.DecisionId == other.DecisionId).State);
        }

        /// <summary>
        /// The order TLC found to break DrainedJournalMatchesState: the
        /// token's burned line lands in the file after the person's decided
        /// line, so the file's newest event for the record is
        /// <c>token_burned</c> while the registry holds Decided. A restart
        /// keys on the terminal line, not on which line is newest, so the
        /// person's decision survives.
        /// </summary>
        [Fact]
        public void MarkLostOnStartup_WhenTheBurnedLineLandsAfterTheDecidedLine_TheDecisionSurvives()
        {
            var (registry, clock, record, _) = Raised();
            for (int i = 1; i <= DecisionToken.FailureLimit; i++)
                Assert.Equal(DecideOutcome.TokenRejected, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Remote, token: "wrong"));
            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit));

            var path = Path.Combine(_directory, T0.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
            var lines = File.ReadAllLines(path).ToList();
            var decided = lines.Single(line => LineOf(line).Event == DecisionEvent.Decided);
            var burned = lines.Single(line => LineOf(line).Event == DecisionEvent.TokenBurned);
            lines.Remove(decided);
            lines.Remove(burned);
            File.WriteAllLines(path, lines.Append(decided).Append(burned));

            Assert.Equal(DecisionState.Decided, registry.Get(record.DecisionId)!.State);
            Assert.Equal(DecisionEvent.TokenBurned, TheLines().Select(LineOf).Last(line => line.DecisionId == record.DecisionId).Event);

            Assert.Equal(0, registry.MarkLostOnStartup());
            var events = TheLines().Select(LineOf).Where(line => line.DecisionId == record.DecisionId).Select(line => line.Event);
            Assert.DoesNotContain(DecisionEvent.Cancelled, events);
        }

        [Fact]
        public void MarkLostOnStartup_ABurnedTokenWithoutADecidedLine_IsStillCancelled()
        {
            var (registry, _, record, _) = Raised();
            for (int i = 1; i <= DecisionToken.FailureLimit; i++)
                Assert.Equal(DecideOutcome.TokenRejected, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Remote, token: "wrong"));
            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);

            Assert.Equal(1, registry.MarkLostOnStartup());
            Assert.Equal(DecisionEvent.Cancelled, TheLines().Select(LineOf).Last(line => line.DecisionId == record.DecisionId).Event);
        }
    }
}
