using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;
using RevitCliBridge.Tasks;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// A skip ends a pending task only. The pending check and the
    /// transition are one step under the task lock: two separate reads let
    /// the Revit thread start the command between them, and the skip then
    /// ends the running task as timeout with an unknown outcome (#350).
    /// </summary>
    public class TaskSkipTests
    {
        private const string SkipJson = "{\"status\":\"error\",\"message\":\"Skipped by the client before it started.\"}";
        private const int Trials = 20000;

        private static TaskInfo NewTask() =>
            new TaskInfo { TaskId = "skip-1", Command = "create_wall", RequestId = "req-1" };

        private static string? TcsJson(TaskInfo task)
            => task.Tcs.Task.IsCompleted ? task.Tcs.Task.Result : null;

        [Fact]
        public void SkipPending_EndsAPendingTaskAsNotStartedAndReleasesTheRequestId()
        {
            var task = NewTask();

            var skipped = TaskStateMachine.SkipPending(task, SkipJson);

            Assert.True(skipped);
            Assert.Equal(CliTaskStatus.Timeout, task.Status);
            Assert.Equal(TaskOutcome.NotStarted, task.Outcome);
            Assert.Null(task.RequestId);
            Assert.Equal(SkipJson, task.ResultJson);
            Assert.True(task.Tcs.Task.IsCompleted);
            Assert.Equal(SkipJson, TcsJson(task));
        }

        [Fact]
        public void SkipPending_BroadcastsOneFailedFrame()
        {
            var task = NewTask();
            var frames = new List<string>();
            task.OnSseEvent += (name, _) => frames.Add(name);

            TaskStateMachine.SkipPending(task, SkipJson);

            Assert.Equal(new[] { "failed" }, frames);
        }

        [Fact]
        public void SkipPending_LeavesARunningTaskAlone()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);

            var skipped = TaskStateMachine.SkipPending(task, SkipJson);

            Assert.False(skipped);
            Assert.Equal(CliTaskStatus.Running, task.Status);
            Assert.Null(task.Outcome);
            Assert.Equal("req-1", task.RequestId);
            Assert.False(task.Tcs.Task.IsCompleted);
        }

        [Fact]
        public void SkipPending_LeavesATaskWaitingForAUserAlone()
        {
            var task = NewTask();
            TaskStateMachine.SetRunning(task);
            TaskStateMachine.SetWaitingForUser(task, null);

            var skipped = TaskStateMachine.SkipPending(task, SkipJson);

            Assert.False(skipped);
            Assert.Equal(CliTaskStatus.WaitingForUser, task.Status);
        }

        [Fact]
        public void SkipPending_NoOpOnNullTask()
        {
            Assert.False(TaskStateMachine.SkipPending(null, SkipJson));
        }

        [Fact]
        public void SkipPending_RacingTheStartEndsOnlyATaskThatNeverRan()
        {
            var violations = new List<string>();
            for (var i = 0; i < Trials; i++)
            {
                var task = NewTask();
                var start = new ManualResetEventSlim(false);
                bool skipped = false;
                var starter = new Thread(() => { start.Wait(); TaskStateMachine.SetRunning(task); });
                var skipper = new Thread(() => { start.Wait(); skipped = TaskStateMachine.SkipPending(task, SkipJson); });
                starter.Start();
                skipper.Start();
                start.Set();
                starter.Join();
                skipper.Join();

                bool ended = skipped
                    && task.Status == CliTaskStatus.Timeout
                    && task.Outcome == TaskOutcome.NotStarted
                    && task.RequestId == null
                    && task.Tcs.Task.IsCompleted;
                bool running = !skipped
                    && task.Status == CliTaskStatus.Running
                    && task.Outcome == null
                    && task.RequestId == "req-1"
                    && !task.Tcs.Task.IsCompleted;
                if (!ended && !running)
                    violations.Add($"trial {i}: skipped={skipped} status={task.Status} outcome={task.Outcome?.ToWire() ?? "none"} request_id={task.RequestId ?? "none"}");
            }

            Assert.True(violations.Count == 0,
                $"{violations.Count} of {Trials} trials ended something other than a pending task:" + Environment.NewLine
                + string.Join(Environment.NewLine, violations.Take(10)));
        }
    }
}
