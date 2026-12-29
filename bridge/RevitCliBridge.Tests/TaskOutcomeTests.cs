using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Decisions;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class TaskOutcomeTests
    {
        private static TaskInfo NewTask(string id = "task-1") => new() { TaskId = id, Command = "ping" };

        [Fact]
        public void SetWaitingForUser_FromRunning_ParksTheTaskAndResumes()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            string? last = null;
            string? json = null;
            task.OnSseEvent += (name, data) => { last = name; json = data; };

            Assert.True(TaskStateMachine.SetWaitingForUser(task, null));

            Assert.Equal(CliTaskStatus.WaitingForUser, task.Status);
            Assert.Null(task.Outcome);
            Assert.Equal("waiting", last);
            Assert.Equal(JTokenType.Null, JObject.Parse(json!)["decision"]!.Type);

            Assert.True(TaskStateMachine.SetRunning(task));
            Assert.Equal(CliTaskStatus.Running, task.Status);
        }

        [Fact]
        public void SetWaitingForUser_BroadcastsTheDecisionWithItsPublicFieldsAndNothingElse()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            var created = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
            var ttl = TimeSpan.FromSeconds(300);
            var (record, _) = new DecisionRegistry(() => created).Raise(DecisionKind.Destructive, task.TaskId, null,
                "Overwrite?", DecisionGate.DestructiveOptions(0, true), ttl, null);
            string? json = null;
            task.OnSseEvent += (name, data) => { if (name == "waiting") json = data; };

            Assert.True(TaskStateMachine.SetWaitingForUser(task, record));

            var payload = JObject.Parse(json!);
            Assert.Equal("waiting", (string)payload["event"]!);
            Assert.Equal("task-1", (string)payload["task_id"]!);
            Assert.Equal("waiting_for_user", (string)payload["status"]!);
            var decision = (JObject)payload["decision"]!;
            Assert.Equal(new[] { "decision_id", "kind", "question", "options", "created_at", "expires_at", "ttl_seconds" },
                decision.Properties().Select(property => property.Name));
            Assert.Equal(record.DecisionId, (string)decision["decision_id"]!);
            Assert.Equal("destructive", (string)decision["kind"]!);
            Assert.Equal("Overwrite?", (string)decision["question"]!);
            Assert.Equal(new[] { DecisionGate.AllowOnce, DecisionGate.AllowForTask, DecisionGate.Decline },
                decision["options"]!.Select(option => (string)option["id"]!));
            Assert.Equal(new[] { true, true, false }, decision["options"]!.Select(option => (bool)option["destructive"]!));
            Assert.Equal(created, (DateTimeOffset)decision["created_at"]!);
            Assert.Equal(created.Add(ttl), (DateTimeOffset)decision["expires_at"]!);
            Assert.Equal(300, (int)decision["ttl_seconds"]!);
        }

        [Fact]
        public void SetTimeout_FromWaitingForUser_IsRefused()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            TaskStateMachine.SetWaitingForUser(task, null);

            TaskStateMachine.SetTimeout(task, "{\"message\":\"timed out\"}");

            Assert.Equal(CliTaskStatus.WaitingForUser, task.Status);
            Assert.Null(task.Outcome);
            Assert.False(task.Tcs.Task.IsCompleted);
        }

        [Fact]
        public void SetTimeout_WhilePending_AnswersNotStartedAndReleasesTheRequestId()
        {
            var task = NewTask();
            task.RequestId = "req-7";

            TaskStateMachine.SetTimeout(task, "{\"message\":\"timed out\"}");

            Assert.Equal(TaskOutcome.NotStarted, task.Outcome);
            Assert.Null(task.RequestId);
        }

        [Fact]
        public void SetTimeout_WhileRunning_AnswersUnknown()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);

            TaskStateMachine.SetTimeout(task, "{}");

            Assert.Equal(TaskOutcome.Unknown, task.Outcome);
        }

        [Fact]
        public void SetCompleted_SetsApplied()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);

            TaskStateMachine.SetCompleted(task, "{}");

            Assert.Equal(TaskOutcome.Applied, task.Outcome);
        }

        [Fact]
        public void SetFailed_TakesItsOutcomeFromTheCaller()
        {
            var rolledBack = NewTask("a");
            TaskStateMachine.SetRunning(rolledBack);
            TaskStateMachine.SetFailed(rolledBack, "{}", TaskOutcome.RolledBack);
            var refused = NewTask("b");

            TaskStateMachine.SetFailed(refused, "{}", TaskOutcome.NotStarted);

            Assert.Equal(TaskOutcome.RolledBack, rolledBack.Outcome);
            Assert.Equal(TaskOutcome.NotStarted, refused.Outcome);
        }

        [Theory]
        [InlineData(CliTaskStatus.Pending)]
        [InlineData(CliTaskStatus.Running)]
        [InlineData(CliTaskStatus.WaitingForUser)]
        public void SetLost_FromAnyOpenState_AnswersUnknownAndEndsTheTask(CliTaskStatus open)
        {
            var task = NewTask();
            if (open != CliTaskStatus.Pending) TaskStateMachine.SetRunning(task);
            if (open == CliTaskStatus.WaitingForUser) TaskStateMachine.SetWaitingForUser(task, null);
            string? last = null;
            task.OnSseEvent += (name, _) => last = name;

            TaskStateMachine.SetLost(task);

            Assert.Equal(CliTaskStatus.Lost, task.Status);
            Assert.Equal(TaskOutcome.Unknown, task.Outcome);
            Assert.True(task.Tcs.Task.IsCompleted);
            Assert.Equal("failed", last);
            TaskStateMachine.SetCompleted(task, "{}");
            Assert.Equal(CliTaskStatus.Lost, task.Status);
            Assert.Null(task.LateOutcomeJson);
        }

        [Theory]
        [InlineData(CliTaskStatus.Pending, "pending")]
        [InlineData(CliTaskStatus.Running, "running")]
        [InlineData(CliTaskStatus.Completed, "completed")]
        [InlineData(CliTaskStatus.Failed, "failed")]
        [InlineData(CliTaskStatus.Timeout, "timeout")]
        [InlineData(CliTaskStatus.WaitingForUser, "waiting_for_user")]
        [InlineData(CliTaskStatus.Lost, "lost")]
        public void ToWire_MatchesTheClientContract(CliTaskStatus status, string wire)
        {
            Assert.Equal(wire, status.ToWire());
        }

        [Fact]
        public void LateOutcomes_CarryAnOutcome()
        {
            var lateCompleted = NewTask("a");
            TaskStateMachine.SetRunning(lateCompleted);
            TaskStateMachine.SetTimeout(lateCompleted, "{}");
            TaskStateMachine.SetCompleted(lateCompleted, "{}");
            var skipped = NewTask("b");
            TaskStateMachine.SetTimeout(skipped, "{}");
            TaskStateMachine.SetSkipped(skipped);
            var lateRolledBack = NewTask("c");
            TaskStateMachine.SetRunning(lateRolledBack);
            TaskStateMachine.SetTimeout(lateRolledBack, "{}");
            TaskStateMachine.SetFailed(lateRolledBack, "{}", TaskOutcome.RolledBack);

            Assert.Contains("\"outcome\":\"applied\"", lateCompleted.LateOutcomeJson);
            Assert.Contains("\"outcome\":\"not_started\"", skipped.LateOutcomeJson);
            Assert.Contains("\"outcome\":\"rolled_back\"", lateRolledBack.LateOutcomeJson);
            Assert.Equal(TaskOutcome.NotStarted, skipped.Outcome);
        }

        [Fact]
        public void Outcome_IsSerializedInSnakeCaseAndOmittedWhenNull()
        {
            var pending = NewTask();
            var completed = NewTask("b");
            TaskStateMachine.SetRunning(completed);
            TaskStateMachine.SetCompleted(completed, "{}");

            Assert.DoesNotContain("\"outcome\"", JsonConvert.SerializeObject(pending));
            Assert.Contains("\"outcome\":\"applied\"", JsonConvert.SerializeObject(completed));
        }

        [Theory]
        [InlineData("rolled_back", TaskOutcome.RolledBack)]
        [InlineData("not_started", TaskOutcome.NotStarted)]
        [InlineData(null, TaskOutcome.Unknown)]
        [InlineData("something else", TaskOutcome.Unknown)]
        public void ToTaskOutcome_MapsTheWireName_OrAnswersUnknown(string? wire, TaskOutcome expected)
        {
            Assert.Equal(expected, wire.ToTaskOutcome());
        }

        [Fact]
        public void RefinedByReceipt_ACommittedReceiptWithIds_TurnsUnknownIntoApplied()
        {
            var receipt = new WriteReceipt { CommitStatus = WriteReceipt.Committed, Created = { 7 } };

            Assert.Equal(TaskOutcome.Applied, TaskOutcome.Unknown.RefinedByReceipt(receipt));
            Assert.Equal(TaskOutcome.NotStarted, TaskOutcome.NotStarted.RefinedByReceipt(receipt));
        }

        [Fact]
        public void RefinedByReceipt_ARolledBackOrEmptyReceipt_KeepsUnknown()
        {
            Assert.Equal(TaskOutcome.Unknown, TaskOutcome.Unknown.RefinedByReceipt(null));
            Assert.Equal(TaskOutcome.Unknown, TaskOutcome.Unknown.RefinedByReceipt(
                new WriteReceipt { CommitStatus = WriteReceipt.Committed }));
            Assert.Equal(TaskOutcome.Unknown, TaskOutcome.Unknown.RefinedByReceipt(
                new WriteReceipt { CommitStatus = WriteReceipt.RolledBack, Created = { 7 } }));
        }
    }
}
