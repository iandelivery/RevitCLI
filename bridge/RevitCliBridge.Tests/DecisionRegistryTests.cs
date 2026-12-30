using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionRegistryTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
        private static readonly DecisionOption Allow = new("allow", "Allow", true);
        private static readonly DecisionOption Decline = new("decline", "Decline");
        private static readonly List<DecisionOption> Options = new() { Allow, Decline };

        private sealed class Clock
        {
            public DateTimeOffset Now = T0;
            public void Advance(int seconds) => Now = Now.AddSeconds(seconds);
        }

        private static DecisionRegistry Registry(Clock clock, DecisionJournal? journal = null) => new(() => clock.Now, journal);

        private static (DecisionRegistry Registry, Clock Clock, DecisionRecord Record, string Token) Raised(
            string? taskId = "t1", string? fingerprint = null, DecisionJournal? journal = null)
        {
            var clock = new Clock();
            var registry = Registry(clock, journal);
            var (record, token) = registry.Raise(DecisionKind.Destructive, taskId, "run-1", "Overwrite the file?", Options, Ttl, fingerprint);
            return (registry, clock, record, token);
        }

        [Fact]
        public void Raise_CreatesAPendingRecordWithATokenHash_AndCopiesTheOptions()
        {
            var (registry, _, record, token) = Raised();

            Assert.StartsWith("d_", record.DecisionId);
            Assert.Equal(DecisionState.Pending, record.State);
            Assert.Equal(DecisionKind.Destructive, record.Kind);
            Assert.Equal("run-1", record.RunId);
            Assert.Equal(T0, record.CreatedAt);
            Assert.Equal(T0.Add(Ttl), record.ExpiresAt);
            Assert.Equal(2, record.Options.Count);
            Assert.Equal(DecisionToken.HashOf(token), record.TokenHash);
            Assert.NotEqual(token, record.TokenHash);
            Assert.Equal(record.DecisionId, registry.Get(record.DecisionId)!.DecisionId);
        }

        [Fact]
        public void Raise_RefusesNoOptions_RepeatedIds_AndANonPositiveTtl()
        {
            var registry = Registry(new Clock());

            Assert.Throws<ArgumentException>(() => registry.Raise(DecisionKind.Dialog, null, null, "q", Array.Empty<DecisionOption>(), Ttl));
            Assert.Throws<ArgumentException>(() => registry.Raise(DecisionKind.Dialog, null, null, "q",
                new[] { new DecisionOption("a", "A"), new DecisionOption("a", "Again") }, Ttl));
            Assert.Throws<ArgumentException>(() => registry.Raise(DecisionKind.Dialog, null, null, "q", Options, TimeSpan.Zero));
            Assert.Empty(registry.List());
        }

        [Fact]
        public void Decide_TheFirstAnswerWins_AndTheSecondAnswersConflictWithTheRecordedChoice()
        {
            var (registry, _, record, _) = Raised();

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "decline", "not today", DecidedBy.Human, Channel.Cli));
            var second = registry.Decide(record.DecisionId, "allow", null, DecidedBy.Rule, Channel.Remote);

            Assert.Equal(DecideOutcome.Conflict, second);
            var stored = registry.Get(record.DecisionId)!;
            Assert.Equal("decline", stored.Choice);
            Assert.Equal("not today", stored.Note);
            Assert.Equal(DecidedBy.Human, stored.DecidedBy);
            Assert.Equal(Channel.Cli, stored.Channel);
            Assert.Equal(T0, stored.DecidedAt);
        }

        [Fact]
        public void Decide_AfterTheTtl_AnswersExpired_AndTheRecordExpires()
        {
            var (registry, clock, record, _) = Raised();
            clock.Advance((int)Ttl.TotalSeconds);

            Assert.Equal(DecideOutcome.Expired, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit));
            Assert.Equal(DecisionState.Expired, registry.Get(record.DecisionId)!.State);
            Assert.Equal(DecideOutcome.Expired, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit));
        }

        [Fact]
        public void Expire_MovesEveryPendingRecordPastItsTtl_AndNothingElse()
        {
            var (registry, clock, first, _) = Raised();
            var (second, _) = registry.Raise(DecisionKind.Review, "t2", null, "Look at this", Options, TimeSpan.FromMinutes(30));
            clock.Advance((int)Ttl.TotalSeconds + 1);

            Assert.Equal(1, registry.Expire());
            Assert.Equal(DecisionState.Expired, registry.Get(first.DecisionId)!.State);
            Assert.Equal(DecisionState.Pending, registry.Get(second.DecisionId)!.State);
            Assert.Equal(0, registry.Expire());
        }

        [Fact]
        public void CancelForTask_CancelsThePendingRecordsOfThatTaskOnly()
        {
            var (registry, _, first, _) = Raised(taskId: "t1");
            var (other, _) = registry.Raise(DecisionKind.Dialog, "t2", null, "Keep going?", Options, Ttl);
            var (decided, _) = registry.Raise(DecisionKind.Dialog, "t1", null, "Done?", Options, Ttl);
            registry.Decide(decided.DecisionId, "decline", null, DecidedBy.Human, Channel.Cli);

            Assert.Equal(1, registry.CancelForTask("t1"));

            Assert.Equal(DecisionState.Cancelled, registry.Get(first.DecisionId)!.State);
            Assert.Equal(DecisionState.Pending, registry.Get(other.DecisionId)!.State);
            Assert.Equal(DecisionState.Decided, registry.Get(decided.DecisionId)!.State);
            Assert.Equal(DecideOutcome.Cancelled, registry.Decide(first.DecisionId, "allow", null, DecidedBy.Human, Channel.Cli));
        }

        [Fact]
        public void Decide_AnUnknownIdOrAnUnknownChoiceChangesNothing()
        {
            var (registry, _, record, _) = Raised();

            Assert.Equal(DecideOutcome.UnknownDecision, registry.Decide("d_missing", "allow", null, DecidedBy.Human, Channel.Cli));
            Assert.Equal(DecideOutcome.UnknownChoice, registry.Decide(record.DecisionId, "maybe", null, DecidedBy.Human, Channel.Cli));
            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);
        }

        [Fact]
        public void Decide_AValidTokenIsAcceptedOnce_ThenTheTokenIsBurned()
        {
            var (registry, _, record, token) = Raised();

            Assert.Equal(DecideOutcome.TokenRejected, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: "not-the-token"));
            Assert.Equal(1, registry.Get(record.DecisionId)!.TokenFailures);
            Assert.False(registry.Get(record.DecisionId)!.TokenBurned);

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: token));
            Assert.True(registry.Get(record.DecisionId)!.TokenBurned);
            Assert.Equal(DecideOutcome.TokenBurned, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Remote, token: token));
        }

        [Fact]
        public void Decide_TheFifthWrongTokenBurnsIt_AndThenItIsRefusedWithoutCounting()
        {
            var (registry, _, record, token) = Raised();

            for (int i = 1; i < DecisionToken.FailureLimit; i++)
                Assert.Equal(DecideOutcome.TokenRejected, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: "wrong"));
            Assert.False(registry.Get(record.DecisionId)!.TokenBurned);
            Assert.Equal(DecideOutcome.TokenRejected, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: "wrong"));
            Assert.True(registry.Get(record.DecisionId)!.TokenBurned);

            Assert.Equal(DecideOutcome.TokenBurned, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: token));
            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);
        }

        [Fact]
        public void Decide_AnUnknownChoiceDoesNotBurnTheToken()
        {
            var (registry, _, record, token) = Raised();

            Assert.Equal(DecideOutcome.UnknownChoice, registry.Decide(record.DecisionId, "maybe", null, DecidedBy.Human, Channel.Remote, token: token));
            Assert.False(registry.Get(record.DecisionId)!.TokenBurned);
            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Remote, token: token));
            Assert.True(registry.Get(record.DecisionId)!.TokenBurned);
        }

        [Fact]
        public void Decide_WithoutAToken_SkipsTheCheck()
        {
            var (registry, clock, record, _) = Raised();

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Cli));
            Assert.False(registry.Get(record.DecisionId)!.TokenBurned);
            Assert.Equal(0, registry.Get(record.DecisionId)!.TokenFailures);
        }

        [Fact]
        public void Decide_ARuleCannotChooseADestructiveOptionWithoutAGrant_AndAPersonCan()
        {
            var (registry, _, record, _) = Raised(fingerprint: "doc-a");

            Assert.Equal(DecideOutcome.DestructiveNeedsHuman, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Rule, Channel.Cli));
            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);
            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit));
            Assert.False(registry.HasGrant("t1", "doc-a"));
        }

        [Fact]
        public void Decide_ATaskGrantFromAPerson_LetsARuleDecideTheSameTaskAndFingerprint_For300Seconds()
        {
            var (registry, clock, first, _) = Raised(fingerprint: "doc-a");
            Assert.Equal(DecideOutcome.Decided, registry.Decide(first.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit, DecisionGrant.Task));
            Assert.True(registry.HasGrant("t1", "doc-a"));
            Assert.False(registry.HasGrant("t1", "doc-b"));
            Assert.False(registry.HasGrant("t2", "doc-a"));

            var (second, _) = registry.Raise(DecisionKind.Destructive, "t1", null, "Overwrite again?", Options, Ttl, "doc-a");
            Assert.Equal(DecideOutcome.Decided, registry.Decide(second.DecisionId, "allow", null, DecidedBy.Rule, Channel.Cli));

            var (other, _) = registry.Raise(DecisionKind.Destructive, "t1", null, "Overwrite elsewhere?", Options, Ttl, "doc-b");
            Assert.Equal(DecideOutcome.DestructiveNeedsHuman, registry.Decide(other.DecisionId, "allow", null, DecidedBy.Rule, Channel.Cli));

            clock.Advance((int)DecisionRegistry.TaskGrantLifetime.TotalSeconds);
            Assert.False(registry.HasGrant("t1", "doc-a"));
            var (late, _) = registry.Raise(DecisionKind.Destructive, "t1", null, "Overwrite later?", Options, Ttl, "doc-a");
            Assert.Equal(DecideOutcome.DestructiveNeedsHuman, registry.Decide(late.DecisionId, "allow", null, DecidedBy.Rule, Channel.Cli));
        }

        [Fact]
        public void Decide_AOnceGrantIsNotStoredAsATaskGrant()
        {
            var (registry, _, record, _) = Raised(fingerprint: "doc-a");

            Assert.Equal(DecideOutcome.Decided, registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit, DecisionGrant.Once));

            Assert.False(registry.HasGrant("t1", "doc-a"));
            Assert.Equal(DecisionGrant.Once, registry.Get(record.DecisionId)!.Grant);
        }

        [Fact]
        public void List_FiltersByState_AndOrdersNewestFirst()
        {
            var clock = new Clock();
            var registry = Registry(clock);
            var (first, _) = registry.Raise(DecisionKind.Dialog, "t1", null, "One?", Options, Ttl);
            clock.Advance(1);
            var (second, _) = registry.Raise(DecisionKind.Dialog, "t1", null, "Two?", Options, Ttl);
            clock.Advance(1);
            var (third, _) = registry.Raise(DecisionKind.Dialog, "t1", null, "Three?", Options, Ttl);
            registry.Decide(second.DecisionId, "decline", null, DecidedBy.Human, Channel.Cli);

            Assert.Equal(new[] { third.DecisionId, second.DecisionId, first.DecisionId }, registry.List().Select(r => r.DecisionId));
            Assert.Equal(new[] { third.DecisionId, first.DecisionId }, registry.List(DecisionState.Pending).Select(r => r.DecisionId));
            Assert.Equal(second.DecisionId, Assert.Single(registry.List(DecisionState.Decided)).DecisionId);
            Assert.Equal(third.DecisionId, Assert.Single(registry.List(limit: 1)).DecisionId);
        }

        [Fact]
        public void Get_HandsOutACopy()
        {
            var (registry, _, record, _) = Raised();

            registry.Get(record.DecisionId)!.State = DecisionState.Cancelled;

            Assert.Equal(DecisionState.Pending, registry.Get(record.DecisionId)!.State);
        }

        [Fact]
        public void WithAJournal_RaiseAndDecideAppendTheirEventsInOrder()
        {
            var directory = Path.Combine(Path.GetTempPath(), "decisions_" + Guid.NewGuid().ToString("N"));
            try
            {
                var (registry, _, record, _) = Raised(journal: new DecisionJournal(directory));
                registry.Decide(record.DecisionId, "decline", null, DecidedBy.Human, Channel.Cli);

                var events = new DecisionJournal(directory).EventsOf(record.DecisionId);
                Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Decided }, events.Select(e => e.Event));
            }
            finally
            {
                foreach (var file in Directory.Exists(directory) ? Directory.GetFiles(directory) : Array.Empty<string>()) File.Delete(file);
                if (Directory.Exists(directory)) Directory.Delete(directory);
            }
        }

        [Fact]
        public void WithAJournal_ExpireAndCancelForTaskAppendTheirEventsToo()
        {
            var directory = Path.Combine(Path.GetTempPath(), "decisions_" + Guid.NewGuid().ToString("N"));
            try
            {
                var (registry, clock, record, _) = Raised(journal: new DecisionJournal(directory));
                var (otherTask, _) = registry.Raise(DecisionKind.Dialog, "t2", null, "Keep going?", Options, Ttl);
                var (cancelled, _) = registry.Raise(DecisionKind.Dialog, "t1", null, "Done?", Options, Ttl);

                Assert.Equal(1, registry.CancelForTask("t2"));
                clock.Advance((int)Ttl.TotalSeconds + 1);
                Assert.Equal(2, registry.Expire());

                var events = new DecisionJournal(directory).EventsOf(record.DecisionId)
                    .Concat(new DecisionJournal(directory).EventsOf(otherTask.DecisionId))
                    .Concat(new DecisionJournal(directory).EventsOf(cancelled.DecisionId))
                    .Select(e => e.Event);
                Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Expired,
                    DecisionEvent.Raised, DecisionEvent.Cancelled,
                    DecisionEvent.Raised, DecisionEvent.Expired }, events);
            }
            finally
            {
                foreach (var file in Directory.Exists(directory) ? Directory.GetFiles(directory) : Array.Empty<string>()) File.Delete(file);
                if (Directory.Exists(directory)) Directory.Delete(directory);
            }
        }
    }
}
