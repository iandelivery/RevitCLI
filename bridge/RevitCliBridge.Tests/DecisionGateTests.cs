using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Decisions;
using RevitCliBridge.Dialogs;
using RevitCliBridge.Host;
using RevitCliBridge.Models;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionGateTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(300);
        private static readonly string Fingerprint = DocumentFingerprint.Of("Project1", @"C:\work\Project1.rvt");

        private static DecisionRegistry Registry() => new(() => T0);

        /// <summary>
        /// A wait that answers the decision as a person would, lets it run
        /// out, or does nothing, and notes what the gate did around it.
        /// </summary>
        private sealed class FakeWait
        {
            public FakeWait(List<string> log) => Log = log;
            public List<string> Log { get; }
            public string? Choice;
            public bool Lost;
            public int Waited;

            public DecisionRecord? Wait(DecisionRegistry registry, string decisionId)
            {
                Waited++;
                Log.Add("wait");
                if (Lost) return null;
                if (Choice is not null) registry.Decide(decisionId, Choice, null, DecidedBy.Human, Channel.Revit, DecisionGate.GrantOf(
                    new DecisionOption(Choice, Choice)));
                return registry.Get(decisionId);
            }
        }

        private static (DecisionGate.Verdict Verdict, DecisionRecord? Record, FakeWait Wait, List<string> Log) Run(
            DecisionRegistry registry, string taskId = "t1", string? fingerprint = null, string? choice = null, bool lost = false,
            bool canAskAgain = false)
        {
            var log = new List<string>();
            var wait = new FakeWait(log) { Choice = choice, Lost = lost };
            var (verdict, record) = DecisionGate.Authorize(registry, taskId, fingerprint, "Overwrite?", Ttl,
                DecisionGate.DestructiveOptions(0, canAskAgain),
                id => wait.Wait(registry, id), () => log.Add("parked"), () => log.Add("resumed"));
            return (verdict, record, wait, log);
        }

        [Fact]
        public void Authorize_RaisesADestructiveDecision_ParksTheTask_AndAppliesThePersonsAnswer()
        {
            var registry = Registry();

            var (verdict, record, wait, log) = Run(registry, fingerprint: Fingerprint, choice: DecisionGate.AllowOnce);

            Assert.Equal(new[] { "parked", "wait", "resumed" }, log);
            Assert.Equal(1, wait.Waited);
            Assert.Equal(DecisionGate.Verdict.Allowed, verdict);
            Assert.Equal(DecisionKind.Destructive, record!.Kind);
            Assert.Equal(DecisionState.Decided, record.State);
            Assert.Equal(DecisionGate.AllowOnce, record.Choice);
            Assert.Equal("t1", record.TaskId);
            Assert.Equal(Fingerprint, record.DocumentFingerprint);
            Assert.Equal(DecisionGrant.Once, record.Grant);
            Assert.Equal(Channel.Revit, record.Channel);
            Assert.Equal(new[] { DecisionGate.AllowOnce, DecisionGate.Decline }, record.Options.Select(option => option.Id));
            Assert.Equal(new[] { true, false }, record.Options.Select(option => option.Destructive));
            Assert.Equal(T0.Add(Ttl), record.ExpiresAt);
        }

        [Fact]
        public void Authorize_WhenTheTaskCanAskAgain_OffersAllowForTask_AndItsGrantCoversTheNextAsk()
        {
            var registry = Registry();

            var (first, record, _, _) = Run(registry, fingerprint: Fingerprint, choice: DecisionGate.AllowForTask, canAskAgain: true);
            var (second, secondRecord, wait, _) = Run(registry, fingerprint: Fingerprint, canAskAgain: true);

            Assert.Equal(new[] { DecisionGate.AllowOnce, DecisionGate.AllowForTask, DecisionGate.Decline }, record!.Options.Select(option => option.Id));
            Assert.Equal(DecisionGate.Verdict.Allowed, first);
            Assert.Equal(DecisionGrant.Task, record.Grant);
            Assert.Equal(DecisionGate.Verdict.Allowed, second);
            Assert.Null(secondRecord);
            Assert.Equal(0, wait.Waited);
        }

        [Fact]
        public void Authorize_Decline_EndsDeclined_AndTheRefusalCarriesDeclinedByHuman()
        {
            var (verdict, record, _, _) = Run(Registry(), fingerprint: Fingerprint, choice: DecisionGate.Decline);

            Assert.Equal(DecisionGate.Verdict.Declined, verdict);
            var refusal = DecisionGate.Refusal("t1", "delete_element", verdict, record);
            var json = JObject.Parse(refusal.ToJson());
            Assert.Equal("error", json["status"]);
            Assert.Equal("declined_by_human", json["error_code"]);
            Assert.Equal("not_started", json["outcome"]);
            Assert.Contains(record!.DecisionId, refusal.Message);
        }

        [Fact]
        public void Authorize_AllowForTask_StoresAGrant_ThatLetsTheNextCommandThroughWithoutADecision()
        {
            var registry = Registry();
            var (first, record, _, _) = Run(registry, fingerprint: Fingerprint, choice: DecisionGate.AllowForTask, canAskAgain: true);
            Assert.Equal(DecisionGate.Verdict.Allowed, first);
            Assert.Equal(DecisionGrant.Task, record!.Grant);

            var (second, secondRecord, wait, log) = Run(registry, fingerprint: Fingerprint, canAskAgain: true);

            Assert.Equal(DecisionGate.Verdict.Allowed, second);
            Assert.Null(secondRecord);
            Assert.Equal(0, wait.Waited);
            Assert.Empty(log);
            Assert.Equal(record!.DecisionId, Assert.Single(registry.List(DecisionState.Decided)).DecisionId);
            Assert.Empty(registry.List(DecisionState.Pending));
        }

        [Fact]
        public void Authorize_AGrantCoversOnlyItsTaskAndItsDocument()
        {
            var registry = Registry();
            Run(registry, fingerprint: Fingerprint, choice: DecisionGate.AllowForTask, canAskAgain: true);

            var otherDocument = Run(registry, fingerprint: DocumentFingerprint.Of("Project1", @"C:\work\Project2.rvt"));
            Assert.Equal(1, otherDocument.Wait.Waited);
            Assert.Equal(DecisionGate.Verdict.Expired, otherDocument.Verdict);

            var otherTask = Run(registry, taskId: "t2", fingerprint: Fingerprint);
            Assert.Equal(1, otherTask.Wait.Waited);
            Assert.Equal(DecisionGate.Verdict.Expired, otherTask.Verdict);
            var openIds = registry.List(DecisionState.Pending).Select(pending => pending.DecisionId).ToHashSet();
            Assert.True(openIds.SetEquals(new[] { otherDocument.Record!.DecisionId, otherTask.Record!.DecisionId }),
                string.Join(", ", openIds));
        }

        [Fact]
        public void Authorize_NoAnswerInTime_EndsExpired_AndTheRefusalNamesTheDecision()
        {
            var (verdict, record, _, _) = Run(Registry(), fingerprint: Fingerprint);

            Assert.Equal(DecisionGate.Verdict.Expired, verdict);
            Assert.Equal(DecisionState.Pending, record!.State);
            var json = JObject.Parse(DecisionGate.Refusal("t1", "delete_element", verdict, record).ToJson());
            Assert.Equal("decision_expired", json["error_code"]);
            Assert.Equal("not_started", json["outcome"]);
        }

        [Fact]
        public void Authorize_ALostRecord_EndsExpired()
        {
            var (verdict, record, _, _) = Run(Registry(), fingerprint: Fingerprint, lost: true);

            Assert.Equal(DecisionGate.Verdict.Expired, verdict);
            Assert.Null(record);
        }

        [Fact]
        public void Authorize_TheWaitIsAskedEvenWhenTheTaskHasNoFingerprint()
        {
            var (verdict, record, wait, _) = Run(Registry(), choice: DecisionGate.AllowOnce);

            Assert.Equal(1, wait.Waited);
            Assert.Equal(DecisionGate.Verdict.Allowed, verdict);
            Assert.Null(record!.DocumentFingerprint);
        }

        [Fact]
        public void Question_NamesTheCommand_AndTheDocumentWhenThereIsOne()
        {
            Assert.Equal("Command 'delete_element' can destroy or overwrite work. Allow it?", DecisionGate.Question("delete_element", null));
            Assert.Equal("Command 'delete_element' can destroy or overwrite work in 'Project1'. Allow it?", DecisionGate.Question("delete_element", "Project1"));
        }

        [Fact]
        public void HoldQuestion_PrefersTheMessage_ThenTheDialogId_ThenASentence()
        {
            Assert.Equal("Save changes?", DecisionGate.HoldQuestion("TaskDialog_1", " Save changes? "));
            Assert.Equal("TaskDialog_1", DecisionGate.HoldQuestion("TaskDialog_1", "  "));
            Assert.Equal("Revit shows a dialog.", DecisionGate.HoldQuestion(null, null));
        }

        [Fact]
        public void GrantOf_AllowForTaskGivesTask_AllowOnceGivesOnce_TheRestNone()
        {
            Assert.Equal(DecisionGrant.Task, DecisionGate.GrantOf(new DecisionOption(DecisionGate.AllowForTask, "x", true)));
            Assert.Equal(DecisionGrant.Once, DecisionGate.GrantOf(new DecisionOption(DecisionGate.AllowOnce, "x", true)));
            Assert.Equal(DecisionGrant.None, DecisionGate.GrantOf(new DecisionOption(DecisionGate.Decline, "x")));
        }

        [Fact]
        public void HoldOptions_AreTheButtonsTheBridgeCanApply_AndNoneIsDestructive()
        {
            Assert.Equal(9, DecisionGate.HoldOptions.Count);
            foreach (var option in DecisionGate.HoldOptions)
            {
                Assert.True(DialogButtonTable.TryCode(option.Id, out _), option.Id);
                Assert.False(DialogTracker.IsDestructive(option.Id), option.Id);
            }
            Assert.Equal("Close", DecisionGate.HoldOptions.First(option => option.Id == "close").Label);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(2, false)]
        [InlineData(0, true)]
        [InlineData(2, true)]
        public void DestructiveOptions_OfferAllowForTaskOnlyWhenTheTaskCanAskAgain_AndAreLocalized(int language, bool canAskAgain)
        {
            var options = DecisionGate.DestructiveOptions(language, canAskAgain);

            string[] expected = canAskAgain
                ? new[] { DecisionGate.AllowOnce, DecisionGate.AllowForTask, DecisionGate.Decline }
                : new[] { DecisionGate.AllowOnce, DecisionGate.Decline };
            Assert.Equal(expected, options.Select(option => option.Id));
            Assert.Equal(expected.Select(id => id != DecisionGate.Decline), options.Select(option => option.Destructive));
            foreach (var option in options)
            {
                var text = UiText.Get("decision.option." + option.Id, language);
                Assert.Equal(text, option.Label);
                Assert.False(string.IsNullOrWhiteSpace(text));
            }
        }

        [Theory]
        [InlineData(DecisionKind.Dialog)]
        [InlineData(DecisionKind.Destructive)]
        [InlineData(DecisionKind.UnknownOutcome)]
        [InlineData(DecisionKind.Review)]
        public void UiText_HasAHeadlineForEveryKind_WithAndWithoutATask(DecisionKind kind)
        {
            Assert.Contains("decision.headline." + kind.ToWire(), UiText.Keys);
            Assert.Contains("decision.headline.task." + kind.ToWire(), UiText.Keys);
            foreach (var key in new[] { "decision.expiresIn", "decision.answered", "decision.refused", "decision.closeRefused" })
                Assert.Contains(key, UiText.Keys);
        }

        [Fact]
        public async Task WaitForPending_ReturnsAtOnceWhenAPersonIsNeeded_WakesOnARaise_AndTimesOutOtherwise()
        {
            var registry = Registry();

            Assert.False(await registry.WaitForPending(TimeSpan.FromMilliseconds(50)));

            var raise = Task.Run(async () =>
            {
                await Task.Delay(150);
                registry.Raise(DecisionKind.Review, null, null, "Look at this", new[] { new DecisionOption("ok", "OK") }, Ttl);
            });
            Assert.True(await registry.WaitForPending(TimeSpan.FromSeconds(5)));
            await raise;
            Assert.True(await registry.WaitForPending(TimeSpan.Zero));
        }
    }
}
