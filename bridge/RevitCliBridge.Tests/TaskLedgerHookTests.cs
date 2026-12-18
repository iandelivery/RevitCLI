using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class TaskLedgerHookTests : IDisposable
    {
        private readonly string _directory;
        private readonly OperationLedger _ledger;

        public TaskLedgerHookTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-task-ledger-" + Guid.NewGuid().ToString("N"));
            _ledger = new OperationLedger(_directory);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Fact]
        public void TrySetStatus_WritesTheLineBeforeTheFrameLeaves()
        {
            var task = NewTask();
            string? lineOnDiskAtBroadcast = null;
            task.OnSseEvent += (_, _) => lineOnDiskAtBroadcast = LastLine();

            TaskStateMachine.SetRunning(task);

            Assert.Contains("\"status\":\"running\"", lineOnDiskAtBroadcast);
        }

        [Fact]
        public void TerminalTransition_LineCarriesStatusOutcomeDryRunAndDocument()
        {
            var task = NewTask();
            task.DryRun = true;
            task.DocumentTitle = "rac_basic";
            TaskStateMachine.SetRunning(task);

            TaskStateMachine.SetCompleted(task, "{}");

            var line = JsonConvert.DeserializeObject<OperationLine>(LastLine())!;
            Assert.Equal("completed", line.Status);
            Assert.Equal("applied", line.Outcome);
            Assert.True(line.DryRun);
            Assert.Equal("rac_basic", line.DocumentTitle);
            Assert.Equal("r-1", line.RequestId);
        }

        [Fact]
        public void RefusedTransition_WritesNothing()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            TaskStateMachine.SetCompleted(task, "{}");
            int before = File.ReadAllLines(TheDayFile()).Length;

            TaskStateMachine.SetFailed(task, "{}", TaskOutcome.RolledBack);

            Assert.Equal(before, File.ReadAllLines(TheDayFile()).Length);
        }

        [Fact]
        public void TaskWithoutALedger_TransitionsAndWritesNothing()
        {
            var task = new TaskInfo { TaskId = "t", Command = "ping" };

            TaskStateMachine.SetRunning(task);

            Assert.Equal(CliTaskStatus.Running, task.Status);
            Assert.False(Directory.Exists(_directory));
        }

        [Fact]
        public void RebuildTask_OfAnOpenOperation_AnswersLostUnknownWithTheErrorResult()
        {
            _ledger.Append(OperationLine.Transition("t1", "r1", "create_wall", CliTaskStatus.Running, null, false, "rac_basic"));

            var rebuilt = _ledger.RebuildTask("r1");

            Assert.NotNull(rebuilt);
            Assert.Equal(CliTaskStatus.Lost, rebuilt!.Status);
            Assert.Equal(TaskOutcome.Unknown, rebuilt.Outcome);
            Assert.Equal("create_wall", rebuilt.Command);
            Assert.Contains("Revit restarted", rebuilt.ResultJson);
        }

        [Fact]
        public void RebuildTask_OfAnEndedOperation_KeepsTheRecordedPair()
        {
            _ledger.Append(OperationLine.Transition("t1", "r1", "create_wall", CliTaskStatus.Completed, TaskOutcome.Applied, false, null));

            var rebuilt = _ledger.RebuildTask("r1");

            Assert.Equal(CliTaskStatus.Completed, rebuilt!.Status);
            Assert.Equal(TaskOutcome.Applied, rebuilt.Outcome);
            Assert.Null(rebuilt.ResultJson);
        }

        [Fact]
        public void RebuildTask_OfAnUnknownRequest_IsNull()
        {
            Assert.Null(_ledger.RebuildTask("nope"));
        }

        [Fact]
        public void RebuildTask_OfAPendingTimeout_IsNull_SoAResendRunsAsANewTask()
        {
            var task = NewTask();
            TaskStateMachine.SetTimeout(task, "{}");

            Assert.Null(_ledger.RebuildTask("r-1"));
            Assert.Null(task.RequestId);
        }

        [Fact]
        public void RebuildTask_OfARunningTimeout_KeepsUnknown_SoAResendReadsTheLateOutcome()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            TaskStateMachine.SetTimeout(task, "{}");

            var rebuilt = _ledger.RebuildTask("r-1");

            Assert.Equal(CliTaskStatus.Timeout, rebuilt!.Status);
            Assert.Equal(TaskOutcome.Unknown, rebuilt.Outcome);
            Assert.Equal("r-1", task.RequestId);
        }

        [Fact]
        public void LateCompletion_AfterATimeout_WritesACompletedLine_AndARebuildReadsApplied()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            TaskStateMachine.SetTimeout(task, "{}");
            int before = File.ReadAllLines(TheDayFile()).Length;

            TaskStateMachine.SetCompleted(task, "{}");

            Assert.Equal(before + 1, File.ReadAllLines(TheDayFile()).Length);
            var line = JsonConvert.DeserializeObject<OperationLine>(LastLine())!;
            Assert.Equal("completed", line.Status);
            Assert.Equal("applied", line.Outcome);
            var rebuilt = _ledger.RebuildTask("r-1")!;
            Assert.Equal(CliTaskStatus.Completed, rebuilt.Status);
            Assert.Equal(TaskOutcome.Applied, rebuilt.Outcome);
        }

        [Fact]
        public void Skip_OfATimedOutTask_WritesNoSecondLine()
        {
            var task = NewTask();
            TaskStateMachine.SetTimeout(task, "{}");
            int before = File.ReadAllLines(TheDayFile()).Length;

            TaskStateMachine.SetSkipped(task);

            Assert.Equal(before, File.ReadAllLines(TheDayFile()).Length);
            Assert.Contains("skipped", task.LateOutcomeJson);
        }

        private TaskInfo NewTask() =>
            new TaskInfo { TaskId = "t-" + Guid.NewGuid().ToString("N"), Command = "ping", RequestId = "r-1", Ledger = _ledger };

        private string LastLine() => File.ReadAllLines(TheDayFile()).Last();

        private string TheDayFile() =>
            Path.Combine(_directory, DateTime.Now.ToString("yyyy-MM-dd") + ".jsonl");
    }
}
