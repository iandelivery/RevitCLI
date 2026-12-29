using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionRegistryServiceTests : IDisposable
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
        private static readonly DecisionOption Allow = new("allow", "Allow", true);
        private static readonly DecisionOption Decline = new("decline", "Decline");

        private readonly string _directory;

        public DecisionRegistryServiceTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-decision-registry-" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        private sealed class Clock
        {
            public DateTimeOffset Now = T0;
            public void Advance(TimeSpan by) => Now = Now.Add(by);
        }

        [Fact]
        public void PendingForTask_FirstPending_AndPendingCount_FollowTheRecords()
        {
            var clock = new Clock();
            var registry = new DecisionRegistry(() => clock.Now);
            var (first, _) = registry.Raise(DecisionKind.Review, "t1", null, "First", new[] { Allow }, Ttl);
            clock.Advance(TimeSpan.FromSeconds(1));
            var (second, _) = registry.Raise(DecisionKind.Destructive, "t1", null, "Second", new[] { Allow, Decline }, Ttl);
            clock.Advance(TimeSpan.FromSeconds(1));
            var (other, _) = registry.Raise(DecisionKind.Dialog, "t2", null, "Other", new[] { Decline }, Ttl);

            Assert.Equal(3, registry.PendingCount());
            Assert.Equal(first.DecisionId, registry.FirstPending()!.DecisionId);
            Assert.Equal(second.DecisionId, registry.PendingForTask("t1")!.DecisionId);
            Assert.Equal(other.DecisionId, registry.PendingForTask("t2")!.DecisionId);
            Assert.Null(registry.PendingForTask("t9"));
            Assert.Null(registry.PendingForTask(null));

            registry.Decide(second.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit, DecisionGrant.Once);

            Assert.Equal(first.DecisionId, registry.PendingForTask("t1")!.DecisionId);
            Assert.Equal(2, registry.PendingCount());
            registry.Decide(first.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit);
            Assert.Null(registry.PendingForTask("t1"));
            Assert.Equal(other.DecisionId, registry.FirstPending()!.DecisionId);
        }

        [Fact]
        public void Expire_AndCancelForTask_ChangeWhatIsPending()
        {
            var clock = new Clock();
            var registry = new DecisionRegistry(() => clock.Now);
            var (a, _) = registry.Raise(DecisionKind.Review, "t1", null, "A", new[] { Allow }, Ttl);
            var (b, _) = registry.Raise(DecisionKind.Review, "t2", null, "B", new[] { Allow }, Ttl);
            var (c, _) = registry.Raise(DecisionKind.Review, "t1", null, "C", new[] { Allow }, Ttl);

            Assert.Equal(2, registry.CancelForTask("t1"));
            Assert.Equal(DecisionState.Cancelled, registry.Get(a.DecisionId)!.State);
            Assert.Equal(DecisionState.Cancelled, registry.Get(c.DecisionId)!.State);
            Assert.Equal(0, registry.CancelForTask("t1"));

            clock.Advance(Ttl);
            Assert.Equal(1, registry.Expire());
            Assert.Equal(DecisionState.Expired, registry.Get(b.DecisionId)!.State);
            Assert.Equal(0, registry.PendingCount());
            Assert.Equal(0, registry.Expire());
        }

        [Fact]
        public void Expire_AppendsAnExpiredLinePerLapsedRecord_AndNoneForALiveOne()
        {
            var journal = new DecisionJournal(_directory);
            var clock = new Clock();
            var registry = new DecisionRegistry(() => clock.Now, journal);
            var (first, _) = registry.Raise(DecisionKind.Review, "t1", null, "First", new[] { Allow }, Ttl);
            var (second, _) = registry.Raise(DecisionKind.Review, "t1", null, "Second", new[] { Allow }, Ttl);
            var (live, _) = registry.Raise(DecisionKind.Review, "t2", null, "Live", new[] { Allow }, Ttl + TimeSpan.FromMinutes(1));
            clock.Advance(Ttl);

            Assert.Equal(2, registry.Expire());

            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Expired }, journal.EventsOf(first.DecisionId).Select(e => e.Event));
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Expired }, journal.EventsOf(second.DecisionId).Select(e => e.Event));
            Assert.Equal(new[] { DecisionEvent.Raised }, journal.EventsOf(live.DecisionId).Select(e => e.Event));
        }

        [Fact]
        public void CancelForTask_AppendsACancelledLinePerPendingRecordOfThatTask_AndNoneForOtherTasks()
        {
            var journal = new DecisionJournal(_directory);
            var registry = new DecisionRegistry(() => T0, journal);
            var (first, _) = registry.Raise(DecisionKind.Review, "t1", null, "First", new[] { Allow }, Ttl);
            var (second, _) = registry.Raise(DecisionKind.Review, "t1", null, "Second", new[] { Allow }, Ttl);
            var (other, _) = registry.Raise(DecisionKind.Review, "t2", null, "Other", new[] { Allow }, Ttl);
            var (decided, _) = registry.Raise(DecisionKind.Review, "t1", null, "Decided", new[] { Allow }, Ttl);
            registry.Decide(decided.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit);

            Assert.Equal(2, registry.CancelForTask("t1"));

            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Cancelled }, journal.EventsOf(first.DecisionId).Select(e => e.Event));
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Cancelled }, journal.EventsOf(second.DecisionId).Select(e => e.Event));
            Assert.Equal(new[] { DecisionEvent.Raised }, journal.EventsOf(other.DecisionId).Select(e => e.Event));
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Decided }, journal.EventsOf(decided.DecisionId).Select(e => e.Event));
        }

        [Fact]
        public void MarkLostOnStartup_CancelsInTheJournal_WhatACrashLeftOpen_AndNothingElse()
        {
            var journal = new DecisionJournal(_directory);
            var live = new DecisionRegistry(() => T0, journal);
            var (open, _) = live.Raise(DecisionKind.Dialog, "t1", null, "Held", new[] { Decline }, Ttl);
            var (burned, _) = live.Raise(DecisionKind.Destructive, "t1", null, "Burned", new[] { Allow }, Ttl);
            var (decided, _) = live.Raise(DecisionKind.Review, "t2", null, "Decided", new[] { Allow }, Ttl);
            live.Decide(decided.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit);
            for (int attempt = 0; attempt < DecisionToken.FailureLimit; attempt++)
                live.Decide(burned.DecisionId, "allow", null, DecidedBy.Rule, Channel.Remote, token: "nope-" + attempt);

            var restarted = new DecisionRegistry(() => T0, journal);
            int cancelled = restarted.MarkLostOnStartup();

            Assert.Equal(2, cancelled);
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.Cancelled }, journal.EventsOf(open.DecisionId).Select(e => e.Event));
            Assert.Equal(new[] { DecisionEvent.Raised, DecisionEvent.TokenBurned, DecisionEvent.Cancelled }, journal.EventsOf(burned.DecisionId).Select(e => e.Event));
            Assert.Equal(DecisionEvent.Decided, journal.EventsOf(decided.DecisionId).Last().Event);
            Assert.Equal(0, restarted.MarkLostOnStartup());
        }

        [Fact]
        public void MarkLostOnStartup_WithoutAJournal_DoesNothing()
        {
            Assert.Equal(0, new DecisionRegistry(() => T0).MarkLostOnStartup());
        }

        [Fact]
        public async Task WaitForPending_WakesForASecondWaiter_AndSeesThePendingRecord()
        {
            var registry = new DecisionRegistry(() => T0);
            var waiter = registry.WaitForPending(TimeSpan.FromSeconds(5));
            var (record, _) = registry.Raise(DecisionKind.Review, null, null, "Here", new[] { Allow }, Ttl);

            Assert.True(await waiter);
            Assert.Equal(record.DecisionId, registry.FirstPending()!.DecisionId);

            registry.Decide(record.DecisionId, "allow", null, DecidedBy.Human, Channel.Cli);
            var second = registry.WaitForPending(TimeSpan.FromMilliseconds(200));
            registry.Raise(DecisionKind.Review, null, null, "Again", new[] { Allow }, Ttl);
            Assert.True(await second);
        }

        [Fact]
        public void List_PrunesEndedRecordsAfterADay_AndKeepsPendingOnes()
        {
            var clock = new Clock();
            var registry = new DecisionRegistry(() => clock.Now);
            var (old, _) = registry.Raise(DecisionKind.Review, null, null, "Old", new[] { Allow }, Ttl);
            registry.Decide(old.DecisionId, "allow", null, DecidedBy.Human, Channel.Revit);
            clock.Advance(TimeSpan.FromHours(23));
            var (kept, _) = registry.Raise(DecisionKind.Review, null, null, "Kept", new[] { Allow }, Ttl);
            Assert.Equal(new[] { kept.DecisionId, old.DecisionId }, registry.List().Select(record => record.DecisionId));

            clock.Advance(TimeSpan.FromHours(2));
            var (pending, _) = registry.Raise(DecisionKind.Review, "t1", null, "Pending", new[] { Allow }, Ttl);
            clock.Advance(TimeSpan.FromHours(25));
            var (fresh, _) = registry.Raise(DecisionKind.Review, null, null, "New", new[] { Allow }, Ttl);

            Assert.Equal(new[] { fresh.DecisionId, pending.DecisionId, kept.DecisionId }, registry.List().Select(record => record.DecisionId));
            Assert.Null(registry.Get(old.DecisionId));
            Assert.Equal(3, registry.PendingCount());
        }
    }
}
