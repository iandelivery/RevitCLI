using System;
using System.Threading.Tasks;
using Xunit;
using RevitCliBridge.Tasks;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for the task-owned deadline on TaskInfo: the watcher fires
    /// Timeout independent of any HTTP waiter, first-terminal-wins disarms
    /// it, and it composes with late outcomes, queue skips, and OutcomeSignal.
    /// </summary>
    public class TaskInfoDeadlineTests
    {
        private const string TimeoutJson =
            "{\"status\":\"error\",\"message\":\"Revit API execution timed out.\",\"task_id\":\"task-1\"}";

        private static TaskInfo NewTask(string id = "task-1")
            => new TaskInfo { TaskId = id, Command = "execute_raw" };

        private static async Task AwaitDeadlineFired(TaskInfo task)
        {
            var winner = await Task.WhenAny(task.Tcs.Task, Task.Delay(5000));
            Assert.Equal(task.Tcs.Task, winner);
        }

        [Fact]
        public async Task ArmDeadline_FiresAndMarksTimeoutWhenNothingEndsTheTask()
        {
            var task = NewTask();
            task.ArmDeadline(0, TimeoutJson);

            await AwaitDeadlineFired(task);

            Assert.Equal(CliTaskStatus.Timeout, task.Status);
            Assert.NotNull(task.CompletedAt);
            Assert.Contains("timed out", task.ResultJson);
        }

        [Fact]
        public async Task ArmDeadline_RevitCompletesFirst_StaysCompletedAndDisarms()
        {
            var task = NewTask();
            task.ArmDeadline(TimeSpan.FromMilliseconds(200), TimeoutJson);

            TaskStateMachine.SetCompleted(task, "{\"ok\":true}");
            await Task.Delay(400);

            Assert.Equal(CliTaskStatus.Completed, task.Status);
            Assert.True(task.DeadlineCancel.Task.IsCompleted);
            Assert.Null(task.LateOutcomeJson);
        }

        [Fact]
        public async Task ArmDeadline_RevitFailsFirst_StaysFailed()
        {
            var task = NewTask();
            task.ArmDeadline(TimeSpan.FromMilliseconds(200), TimeoutJson);

            TaskStateMachine.SetFailed(task, "{\"status\":\"error\"}", TaskOutcome.Unknown);
            await Task.Delay(400);

            Assert.Equal(CliTaskStatus.Failed, task.Status);
            Assert.Null(task.LateOutcomeJson);
        }

        [Fact]
        public async Task Timeout_ThenRevitCompletes_RecordsLateOutcomeAndStaysTimeout()
        {
            var task = NewTask();
            task.ArmDeadline(0, TimeoutJson);
            await AwaitDeadlineFired(task);

            TaskStateMachine.SetCompleted(task, "{\"ok\":true}");

            Assert.Equal(CliTaskStatus.Timeout, task.Status);
            Assert.NotNull(task.LateOutcomeJson);
            Assert.Contains("\"status\":\"completed\"", task.LateOutcomeJson);
            Assert.True(task.LateOutcomeTcs.Task.IsCompleted);
        }

        [Fact]
        public async Task Timeout_WhileStillQueued_SkipRecordsNeverStarted()
        {
            var task = NewTask();
            task.ArmDeadline(0, TimeoutJson);
            await AwaitDeadlineFired(task);

            Assert.False(TaskStateMachine.SetRunning(task));
            TaskStateMachine.SetSkipped(task);

            Assert.Equal(CliTaskStatus.Timeout, task.Status);
            Assert.Contains("skipped, never started", task.LateOutcomeJson);
        }

        [Fact]
        public async Task Timeout_BeforeLateOutcome_OutcomeSignalWaitsOnLateOutcome()
        {
            var task = NewTask();
            task.ArmDeadline(0, TimeoutJson);
            await AwaitDeadlineFired(task);

            Assert.NotNull(TaskStateMachine.OutcomeSignal(task));

            TaskStateMachine.SetCompleted(task, "{\"ok\":true}");
            Assert.Null(TaskStateMachine.OutcomeSignal(task));
        }
    }
}
