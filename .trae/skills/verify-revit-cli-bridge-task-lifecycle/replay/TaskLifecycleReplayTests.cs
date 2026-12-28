using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Replay of the TaskLifecycle.tla bug paths against the real
    /// <see cref="TaskStateMachine"/>: two threads end the same <see cref="TaskInfo"/>
    /// at once and the task record, its outcome, the TCS result and the SSE frames must still
    /// describe one outcome. Copied into the test project by run.ps1, never committed there.
    /// </summary>
    public class TaskLifecycleReplayTests
    {
        private const string OkJson = "{\"status\":\"success\",\"data\":{\"element_id\":12345}}";
        private const string TimeoutJson = "{\"status\":\"error\",\"message\":\"Revit API execution timed out.\"}";
        private const string RefusalJson = "{\"status\":\"error\",\"outcome\":\"not_started\",\"error_code\":\"invalid_parameter\",\"message\":\"Parameter 'limit' must be an integer.\"}";
        private const string LostText = "Revit restarted while the command was open";
        private const int Trials = 20000;

        private static TaskInfo NewTask(int id, List<string> wire, string? requestId = null)
        {
            var task = new TaskInfo { TaskId = $"replay-{id}", Command = "create_wall", RequestId = requestId };
            task.OnSseEvent += (name, _) => { lock (wire) wire.Add(name); };
            return task;
        }

        private static string? OutcomeOf(string? json)
        {
            if (json == null) return null;
            if (json == OkJson) return "completed";
            if (json == TimeoutJson) return "timeout";
            if (json.Contains(LostText)) return "lost";
            if (json.Contains("\"status\":\"error\"")) return "failed";
            return "other";
        }

        private static List<string> TerminalFrames(List<string> wire)
        {
            var frames = new List<string>();
            foreach (var name in wire)
            {
                if (name == "completed" || name == "failed") frames.Add(name);
            }
            return frames;
        }

        private static string? TcsJson(TaskInfo task)
            => task.Tcs.Task.IsCompleted ? task.Tcs.Task.Result : null;

        private static string Describe(TaskInfo task, List<string> wire)
        {
            return $"status={task.Status.ToWire()} outcome={task.Outcome?.ToWire() ?? "none"} request_id={task.RequestId ?? "none"} result={OutcomeOf(task.ResultJson) ?? "none"} tcs={OutcomeOf(TcsJson(task)) ?? "none"} wire=[{string.Join(",", wire)}]";
        }

        private static bool Consistent(TaskInfo task, List<string> wire)
        {
            string? tcs = TcsJson(task);
            string? statusOutcome = task.Status switch
            {
                CliTaskStatus.Completed => "completed",
                CliTaskStatus.Timeout => "timeout",
                CliTaskStatus.Lost => "lost",
                _ => "other",
            };
            if (statusOutcome == "other") return false;
            if (task.Outcome == null) return false;
            if (OutcomeOf(task.ResultJson) != statusOutcome) return false;
            if (OutcomeOf(tcs) != statusOutcome) return false;
            int firstTerminal = wire.FindIndex(f => f == "completed" || f == "failed");
            return firstTerminal >= 0 && firstTerminal == wire.Count - 1;
        }

        private static (int torn, long closestNs, List<string> samples) Race(
            Action<TaskInfo, int> a,
            Action<TaskInfo, int> b,
            Action<TaskInfo>? after = null,
            Func<TaskInfo, List<string>, bool>? consistent = null,
            bool settle = false)
        {
            var tasks = new TaskInfo[Trials];
            var wires = new List<string>[Trials];
            for (int i = 0; i < Trials; i++)
            {
                wires[i] = new List<string>();
                tasks[i] = NewTask(i, wires[i], $"req-{i}");
            }

            long[] gates = new long[Trials];
            long[] entryA = new long[Trials];
            long[] entryB = new long[Trials];
            long start = Stopwatch.GetTimestamp();
            long interval = Math.Max(1, (long)(Stopwatch.Frequency * 30e-6));
            for (int i = 0; i < Trials; i++) gates[i] = start + interval * (i + 50);

            using var ready = new CountdownEvent(2);
            using var done = new CountdownEvent(2);
            var threadA = new Thread(() =>
            {
                ready.Signal();
                for (int i = 0; i < Trials; i++)
                {
                    while (Stopwatch.GetTimestamp() < gates[i]) Thread.SpinWait(8);
                    entryA[i] = Stopwatch.GetTimestamp();
                    a(tasks[i], i);
                }
                done.Signal();
            }) { Priority = ThreadPriority.Highest, IsBackground = true };
            var threadB = new Thread(() =>
            {
                ready.Signal();
                for (int i = 0; i < Trials; i++)
                {
                    while (Stopwatch.GetTimestamp() < gates[i]) Thread.SpinWait(8);
                    entryB[i] = Stopwatch.GetTimestamp();
                    b(tasks[i], i);
                }
                done.Signal();
            }) { Priority = ThreadPriority.Highest, IsBackground = true };
            threadA.Start();
            threadB.Start();
            ready.Wait();
            done.Wait(TimeSpan.FromSeconds(60));

            if (settle)
            {
                var until = DateTime.UtcNow.AddSeconds(20);
                while (tasks.Any(t => !TaskStateMachine.IsTerminal(t.Status) && t.Status != CliTaskStatus.WaitingForUser)
                       && DateTime.UtcNow < until)
                {
                    Thread.Sleep(1);
                }
            }

            long best = long.MaxValue;
            int torn = 0;
            var samples = new List<string>();
            for (int i = 0; i < Trials; i++)
            {
                if (entryA[i] > 0 && entryB[i] > 0)
                {
                    long spread = Math.Abs(entryA[i] - entryB[i]);
                    if (spread < best) best = spread;
                }
                after?.Invoke(tasks[i]);
                if (!(consistent ?? Consistent)(tasks[i], wires[i]))
                {
                    torn++;
                    if (samples.Count < 5) samples.Add(Describe(tasks[i], wires[i]));
                }
            }
            return (torn, best == long.MaxValue ? -1 : best * 1_000_000_000 / Stopwatch.Frequency, samples);
        }

        private static void RequireOverlap(long closestNs)
        {
            Assert.True(closestNs >= 0 && closestNs < 2000,
                $"INCONCLUSIVE: the two calls never ran close together (closest approach {closestNs} ns over {Trials} trials); rerun on a machine with two or more idle cores");
        }

        private static TimeSpan Budget(int i) => i % 2 == 0 ? TimeSpan.FromMilliseconds(1) : TimeSpan.Zero;

        private static string DayFile(string dir) => Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd") + ".jsonl");

        private static string? LastLine(string dir) => File.ReadAllLines(DayFile(dir)).Last();

        private static OperationLine Line(string? json) => JsonConvert.DeserializeObject<OperationLine>(json!)!;

        /// <summary>
        /// The ledger line of every transition is on disk before the frame
        /// that announces it leaves, for each writer, and a refused
        /// transition adds no line. A late completion after a timeout writes
        /// its own line and a skip writes none. A ledger that cannot write is
        /// logged and the task still reports.
        /// </summary>
        [Fact]
        public void TestVerify_Sequential_LedgerLineIsOnDiskBeforeTheFrame_AFailingLedgerStillReports()
        {
            string dir = Path.Combine(Path.GetTempPath(), "revit-cli-lifecycle-replay-" + Guid.NewGuid().ToString("N"));
            string blocker = dir + "-blocked";
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(blocker, "not a directory");
                var ledger = new OperationLedger(dir);

                var wire1 = new List<string>();
                var linesAtFrame = new List<string?>();
                var task = NewTask(1, wire1, "req-l");
                task.Ledger = ledger;
                task.OnSseEvent += (_, _) => linesAtFrame.Add(LastLine(dir));
                TaskStateMachine.SetRunning(task);
                TaskStateMachine.SetWaitingForUser(task, null);
                TaskStateMachine.SetTimeout(task, TimeoutJson);
                Assert.Equal(2, File.ReadAllLines(DayFile(dir)).Length);
                TaskStateMachine.SetLost(task);
                TaskStateMachine.SetCompleted(task, OkJson);
                TaskStateMachine.SetSkipped(task);
                Assert.Equal(3, File.ReadAllLines(DayFile(dir)).Length);
                Assert.Equal(new[] { "progress", "waiting", "failed" }, wire1);
                Assert.Equal(new[] { "running", "waiting_for_user", "lost" }, linesAtFrame.Select(l => Line(l).Status).ToArray());
                Assert.Equal(new[] { null, null, "unknown" }, linesAtFrame.Select(l => Line(l).Outcome).ToArray());

                var late = NewTask(2, new List<string>(), "req-late");
                late.Ledger = ledger;
                TaskStateMachine.SetTimeout(late, TimeoutJson);
                string atTimeout = LastLine(dir)!;
                TaskStateMachine.SetCompleted(late, OkJson);
                string lateLine = LastLine(dir)!;
                int afterLate = File.ReadAllLines(DayFile(dir)).Length;
                TaskStateMachine.SetSkipped(late);
                Assert.Equal(afterLate, File.ReadAllLines(DayFile(dir)).Length);
                Assert.Equal(("timeout", "not_started"), (Line(atTimeout).Status, Line(atTimeout).Outcome));
                Assert.Equal(("completed", "applied"), (Line(lateLine).Status, Line(lateLine).Outcome));
                Assert.Null(late.RequestId);

                var wire3 = new List<string>();
                var deaf = NewTask(3, wire3, "req-deaf");
                deaf.Ledger = new OperationLedger(blocker);
                TaskStateMachine.SetRunning(deaf);
                TaskStateMachine.SetCompleted(deaf, OkJson);
                Assert.Equal(CliTaskStatus.Completed, deaf.Status);
                Assert.Equal(TaskOutcome.Applied, deaf.Outcome);
                Assert.Equal("completed", OutcomeOf(TcsJson(deaf)));
                Assert.Equal(new[] { "progress", "completed" }, wire3);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                if (File.Exists(blocker)) File.Delete(blocker);
            }
        }

        [Fact]
        public void TestVerify_Sequential_FirstTerminalWins()
        {
            var wire1 = new List<string>();
            var task1 = NewTask(1, wire1);
            TaskStateMachine.SetCompleted(task1, OkJson);
            TaskStateMachine.SetTimeout(task1, TimeoutJson);
            TaskStateMachine.SetFailed(task1, TimeoutJson, TaskOutcome.Unknown);
            TaskStateMachine.SetLost(task1);
            Assert.Equal(CliTaskStatus.Completed, task1.Status);
            Assert.Equal(TaskOutcome.Applied, task1.Outcome);
            Assert.Equal(OkJson, task1.ResultJson);
            Assert.Equal("completed", OutcomeOf(TcsJson(task1)));
            Assert.Equal(new[] { "completed" }, wire1);

            var wire2 = new List<string>();
            var task2 = NewTask(2, wire2, "req-2");
            TaskStateMachine.SetTimeout(task2, TimeoutJson);
            TaskStateMachine.SetCompleted(task2, OkJson);
            TaskStateMachine.SetRunning(task2);
            TaskStateMachine.SetLost(task2);
            Assert.Equal(CliTaskStatus.Timeout, task2.Status);
            Assert.Equal(TaskOutcome.NotStarted, task2.Outcome);
            Assert.Equal(TimeoutJson, task2.ResultJson);
            Assert.Equal("timeout", OutcomeOf(TcsJson(task2)));
            Assert.Equal(new[] { "failed" }, wire2);
            Assert.Null(task2.StartedAt);
            Assert.Contains("\"outcome\":\"applied\"", task2.LateOutcomeJson);
            Assert.Null(task2.RequestId);
        }

        /// <summary>
        /// Since PR #378 a command the router refused before Execute ends the task
        /// failed with outcome not_started: the table admits (Failed, NotStarted)
        /// from a running task, the id is NOT released (the release lives only in
        /// the pending-timeout path, so a resend reads the failed snapshot and
        /// plans fix_input), and the same refusal arriving after another writer
        /// won is a late outcome that carries not_started.
        /// </summary>
        [Fact]
        public void TestVerify_Sequential_Refusal_FailedCarriesNotStarted()
        {
            var wire1 = new List<string>();
            var task1 = NewTask(1, wire1, "req-r");
            TaskStateMachine.SetRunning(task1);
            TaskStateMachine.SetFailed(task1, RefusalJson, TaskOutcome.NotStarted);
            Assert.Equal(CliTaskStatus.Failed, task1.Status);
            Assert.Equal(TaskOutcome.NotStarted, task1.Outcome);
            Assert.Equal(RefusalJson, task1.ResultJson);
            Assert.Equal("failed", OutcomeOf(TcsJson(task1)));
            Assert.Equal(new[] { "progress", "failed" }, wire1);
            Assert.Equal("req-r", task1.RequestId);
            Assert.Null(task1.LateOutcomeJson);

            var wire2 = new List<string>();
            var task2 = NewTask(2, wire2, "req-2");
            TaskStateMachine.SetRunning(task2);
            TaskStateMachine.SetTimeout(task2, TimeoutJson);
            TaskStateMachine.SetFailed(task2, RefusalJson, TaskOutcome.NotStarted);
            Assert.Equal(CliTaskStatus.Timeout, task2.Status);
            Assert.Equal(TaskOutcome.Unknown, task2.Outcome);
            Assert.Equal(TimeoutJson, task2.ResultJson);
            Assert.Equal(new[] { "failed" }, TerminalFrames(wire2));
            Assert.Equal("req-2", task2.RequestId);
            Assert.Contains("\"outcome\":\"not_started\"", task2.LateOutcomeJson);

            var pendingRefusal = NewTask(3, new List<string>(), "req-3");
            TaskStateMachine.SetFailed(pendingRefusal, RefusalJson, TaskOutcome.NotStarted);
            Assert.Equal(CliTaskStatus.Failed, pendingRefusal.Status);
            Assert.Equal(TaskOutcome.NotStarted, pendingRefusal.Outcome);
            Assert.Equal("req-3", pendingRefusal.RequestId);

            var second = NewTask(4, new List<string>(), "req-4");
            TaskStateMachine.SetRunning(second);
            TaskStateMachine.SetFailed(second, TimeoutJson, TaskOutcome.Unknown);
            TaskStateMachine.SetFailed(second, RefusalJson, TaskOutcome.NotStarted);
            Assert.Equal(CliTaskStatus.Failed, second.Status);
            Assert.Equal(TaskOutcome.Unknown, second.Outcome);
            Assert.Equal(TimeoutJson, second.ResultJson);
            Assert.Null(second.LateOutcomeJson);
        }

        /// <summary>
        /// The timeout outcome and the request id: a pending task answers not started and
        /// releases its id at once, and the dequeue loop's skip keeps it released; a running
        /// task answers unknown and keeps its id, so a resend reads the late outcome; a
        /// completed task keeps its id, so a resend reads its result.
        /// </summary>
        [Fact]
        public void TestVerify_PendingTimeout_ReleasesRequestId_RunningTimeout_KeepsIt()
        {
            var pending = NewTask(1, new List<string>(), "req-p");
            pending.ArmDeadline(TimeSpan.Zero, TimeoutJson);
            Assert.True(SpinWait.SpinUntil(() => pending.Tcs.Task.IsCompleted, 5000), "the watcher did not fire");
            Assert.Equal("timeout", OutcomeOf(TcsJson(pending)));
            Assert.Equal(TaskOutcome.NotStarted, pending.Outcome);
            Assert.Null(pending.RequestId);
            TaskStateMachine.SetSkipped(pending);
            Assert.Contains("\"status\":\"skipped\"", pending.LateOutcomeJson);
            Assert.Contains("\"outcome\":\"not_started\"", pending.LateOutcomeJson);
            Assert.Null(pending.RequestId);

            var running = NewTask(2, new List<string>(), "req-r");
            TaskStateMachine.SetRunning(running);
            running.ArmDeadline(TimeSpan.Zero, TimeoutJson);
            Assert.True(SpinWait.SpinUntil(() => running.Tcs.Task.IsCompleted, 5000), "the watcher did not fire");
            Assert.Equal("timeout", OutcomeOf(TcsJson(running)));
            Assert.Equal(TaskOutcome.Unknown, running.Outcome);
            Assert.Equal("req-r", running.RequestId);
            TaskStateMachine.SetCompleted(running, OkJson);
            Assert.Contains("\"outcome\":\"applied\"", running.LateOutcomeJson);
            Assert.Equal("req-r", running.RequestId);

            var completed = NewTask(3, new List<string>(), "req-c");
            TaskStateMachine.SetCompleted(completed, OkJson);
            Assert.Equal("req-c", completed.RequestId);
        }

        /// <summary>
        /// Since PR #416 the deadline chooses its outcome under the task lock with
        /// the first pair the table admits (not_started, then unknown). A task the
        /// Revit thread starts in the window between the deadline firing and the
        /// attempt (<see cref="TaskInfo.BeforeTimeoutAttempt"/>) ends timeout /
        /// unknown and keeps its request id, progress before failed on the wire, and
        /// the completion Revit reports afterwards is its late outcome. A pending
        /// task ends timeout / not_started and releases its id; a waiting task is
        /// left alone with both pairs refused.
        /// </summary>
        [Fact]
        public void TestVerify_Sequential_TimeoutOutcomeChosenUnderLock_StartedTaskStillEnds()
        {
            var wire1 = new List<string>();
            var started = NewTask(1, wire1, "req-1");
            started.BeforeTimeoutAttempt = () => TaskStateMachine.SetRunning(started);
            TaskStateMachine.SetTimeout(started, TimeoutJson);
            Assert.Equal(CliTaskStatus.Timeout, started.Status);
            Assert.Equal(TaskOutcome.Unknown, started.Outcome);
            Assert.Equal("req-1", started.RequestId);
            Assert.Equal(TimeoutJson, started.ResultJson);
            Assert.Equal("timeout", OutcomeOf(TcsJson(started)));
            Assert.Equal(new[] { "progress", "failed" }, wire1);
            Assert.Null(started.LateOutcomeJson);
            TaskStateMachine.SetCompleted(started, OkJson);
            Assert.Equal(CliTaskStatus.Timeout, started.Status);
            Assert.Contains("\"outcome\":\"applied\"", started.LateOutcomeJson);
            Assert.Equal("req-1", started.RequestId);
            Assert.Equal(new[] { "progress", "failed" }, wire1);

            var wire2 = new List<string>();
            var pending = NewTask(2, wire2, "req-2");
            TaskStateMachine.SetTimeout(pending, TimeoutJson);
            Assert.Equal(CliTaskStatus.Timeout, pending.Status);
            Assert.Equal(TaskOutcome.NotStarted, pending.Outcome);
            Assert.Null(pending.RequestId);
            Assert.Equal(new[] { "failed" }, wire2);

            var wire3 = new List<string>();
            var waiting = NewTask(3, wire3, "req-3");
            TaskStateMachine.SetRunning(waiting);
            Assert.True(TaskStateMachine.SetWaitingForUser(waiting, null));
            TaskStateMachine.SetTimeout(waiting, TimeoutJson);
            Assert.Equal(CliTaskStatus.WaitingForUser, waiting.Status);
            Assert.Null(waiting.Outcome);
            Assert.Equal("req-3", waiting.RequestId);
            Assert.False(waiting.Tcs.Task.IsCompleted);
            Assert.Equal(new[] { "progress", "waiting" }, wire3);
        }

        /// <summary>
        /// The deadline never ends a task that waits for a user, and lost ends it with
        /// outcome unknown: the table refuses the first and allows the second.
        /// </summary>
        [Fact]
        public void TestVerify_Sequential_WaitingTask_SurvivesItsDeadline_And_LostEndsIt()
        {
            var wire = new List<string>();
            var task = NewTask(1, wire, "req-w");
            TaskStateMachine.SetRunning(task);
            Assert.True(TaskStateMachine.SetWaitingForUser(task, null));
            TaskStateMachine.SetTimeout(task, TimeoutJson);
            Assert.Equal(CliTaskStatus.WaitingForUser, task.Status);
            Assert.Null(task.Outcome);
            Assert.False(task.Tcs.Task.IsCompleted);
            Assert.Equal(new[] { "progress", "waiting" }, wire);
            Assert.Equal("req-w", task.RequestId);

            TaskStateMachine.SetLost(task);
            Assert.Equal(CliTaskStatus.Lost, task.Status);
            Assert.Equal(TaskOutcome.Unknown, task.Outcome);
            Assert.Equal("lost", OutcomeOf(TcsJson(task)));
            Assert.Equal(new[] { "progress", "waiting", "failed" }, wire);
            TaskStateMachine.SetCompleted(task, OkJson);
            Assert.Equal(CliTaskStatus.Lost, task.Status);
            Assert.Null(task.LateOutcomeJson);
            Assert.Equal("req-w", task.RequestId);
        }

        [Fact]
        public void TestVerify_Concurrent_CompletionVsTimeout_KeepFirstTerminal()
        {
            var (torn, closestNs, samples) = Race(
                (t, _) => TaskStateMachine.SetCompleted(t, OkJson),
                (t, _) => TaskStateMachine.SetTimeout(t, TimeoutJson));
            RequireOverlap(closestNs);
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        [Fact]
        public void TestVerify_Concurrent_StartVsTimeout_TimedOutTaskStaysEnded()
        {
            var (torn, closestNs, samples) = Race(
                (t, _) => TaskStateMachine.SetRunning(t),
                (t, _) => TaskStateMachine.SetTimeout(t, TimeoutJson),
                after: t => TaskStateMachine.SetCompleted(t, OkJson));
            RequireOverlap(closestNs);
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        private const string SkipJson = "{\"status\":\"error\",\"message\":\"Skipped by the client before it started.\"}";

        /// <summary>
        /// The client's skip (PR #365) races the Revit thread: thread A runs
        /// <see cref="TaskStateMachine.SetRunning"/>, thread B the one locked step
        /// <see cref="TaskStateMachine.SkipPending"/> (TaskRegistry.Skip's body).
        /// SkipEndsOnlyPending must hold on the real code: the skip either wins from
        /// pending (timeout / not_started, the skipped-by-the-client result, the
        /// request id released) or is refused while the task runs to completion.
        /// A task that has started is never ended by a skip as unknown.
        /// </summary>
        [Fact]
        public void TestVerify_Concurrent_StartVsSkip_TheSkipNeverEndsAStartedTask()
        {
            int skipWon = 0, startWon = 0;
            var (torn, closestNs, samples) = Race(
                (t, _) => TaskStateMachine.SetRunning(t),
                (t, _) => TaskStateMachine.SkipPending(t, SkipJson),
                after: t =>
                {
                    TaskStateMachine.SetCompleted(t, OkJson);
                    if (t.Status == CliTaskStatus.Timeout) skipWon++;
                    else if (t.Status == CliTaskStatus.Completed) startWon++;
                },
                consistent: (t, wire) =>
                {
                    string? tcs = TcsJson(t);
                    var frames = TerminalFrames(wire);
                    if (t.Status == CliTaskStatus.Timeout)
                    {
                        if (t.Outcome != TaskOutcome.NotStarted) return false;
                        if (t.ResultJson != SkipJson || tcs != SkipJson) return false;
                        if (t.RequestId != null) return false;
                        return frames.Count == 1 && frames[0] == "failed" && wire[wire.Count - 1] == "failed";
                    }
                    if (t.Status == CliTaskStatus.Completed)
                    {
                        if (t.Outcome != TaskOutcome.Applied) return false;
                        if (t.ResultJson != OkJson || tcs != OkJson) return false;
                        if (t.RequestId == null) return false;
                        return frames.Count == 1 && frames[0] == "completed" && wire[wire.Count - 1] == "completed";
                    }
                    return false;
                });
            RequireOverlap(closestNs);
            Assert.True(skipWon > 0 && startWon > 0,
                $"INCONCLUSIVE: only one order occurred (skip won {skipWon}, start won {startWon} of {Trials} trials); rerun on an idle machine");
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended with a skip that ended a started task or a record that disagrees (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        /// <summary>
        /// The deadline watcher (PR #314) races the Revit thread: thread A arms the real
        /// deadline (alternating 0 ms and 1 ms budgets so both orders occur), thread B posts
        /// the completion at the same gate. FirstTerminalWins must hold on the record, the
        /// outcome, the wire and the TCS, and the late_outcome rule must hold too: a
        /// completed task never records one, a timed-out task records at most the completion
        /// Revit reported.
        /// </summary>
        [Fact]
        public void TestVerify_Concurrent_DeadlineWatcherVsCompletion_KeepFirstTerminal()
        {
            int watcherWon = 0, completedWon = 0, badLate = 0;
            var lateSamples = new List<string>();
            var (torn, closestNs, samples) = Race(
                (t, i) => t.ArmDeadline(Budget(i), TimeoutJson),
                (t, _) => TaskStateMachine.SetCompleted(t, OkJson),
                after: t =>
                {
                    if (t.Status == CliTaskStatus.Timeout) watcherWon++;
                    else if (t.Status == CliTaskStatus.Completed) completedWon++;
                    string? late = t.LateOutcomeJson;
                    if (t.Status == CliTaskStatus.Completed && late != null) badLate++;
                    if (t.Status == CliTaskStatus.Timeout && late != null && !late.Contains("\"status\":\"completed\"")) badLate++;
                    if (t.Status == CliTaskStatus.Timeout && late != null && !late.Contains("\"outcome\":\"applied\"")) badLate++;
                },
                settle: true);
            RequireOverlap(closestNs);
            Assert.True(watcherWon > 0 && completedWon > 0,
                $"INCONCLUSIVE: the race produced only one order (watcher won {watcherWon}, completion won {completedWon} of {Trials}); rerun on an idle machine");
            Assert.True(badLate == 0,
                $"{badLate} of {Trials} trials broke the late_outcome rule (a completed task must not record one; a timed-out task records at most the completion with outcome applied): {string.Join(" | ", samples)}");
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        /// <summary>
        /// The real deadline watcher (PR #314) races the Revit thread starting the
        /// task: thread A runs <see cref="TaskStateMachine.SetRunning"/>, thread B
        /// arms the real deadline (alternating 0 ms and 1 ms budgets so both orders
        /// occur). DeadlineEndsOpenTask must hold on the real code since PR #416:
        /// the watcher's one locked attempt ends the task in every trial, not
        /// started with its id released and no progress frame when it found the
        /// task pending, unknown with its id kept and progress before failed when
        /// it found it running. A started task is never left running with its
        /// deadline spent (issue #371).
        /// </summary>
        [Fact]
        public void TestVerify_Concurrent_StartVsDeadline_TheDeadlineEndsAStartedTask()
        {
            int notStarted = 0, unknown = 0;
            var (torn, closestNs, samples) = Race(
                (t, _) => TaskStateMachine.SetRunning(t),
                (t, i) => t.ArmDeadline(Budget(i), TimeoutJson),
                after: t =>
                {
                    if (t.Outcome == TaskOutcome.NotStarted) notStarted++;
                    else if (t.Outcome == TaskOutcome.Unknown) unknown++;
                },
                consistent: (t, wire) => t.Status == CliTaskStatus.Timeout
                    && t.Tcs.Task.IsCompleted && TcsJson(t) == TimeoutJson && t.ResultJson == TimeoutJson
                    && TerminalFrames(wire).SequenceEqual(new[] { "failed" })
                    && wire.LastOrDefault() == "failed"
                    && (t.Outcome == TaskOutcome.NotStarted
                        ? t.RequestId == null && wire.SequenceEqual(new[] { "failed" })
                        : t.Outcome == TaskOutcome.Unknown && t.RequestId != null && wire.SequenceEqual(new[] { "progress", "failed" })),
                settle: true);
            RequireOverlap(closestNs);
            Assert.True(notStarted > 0 && unknown > 0,
                $"INCONCLUSIVE: the race produced only one order (not started {notStarted}, unknown {unknown} of {Trials}); rerun on an idle machine");
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended with a task still open after its deadline fired, or with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        /// <summary>
        /// The real deadline watcher races a task parking on a user (PR #333). The task
        /// either waits with no outcome, an open completion source and no end frame, or it
        /// timed out before it parked with not started or unknown and one end frame. A
        /// stream never carries a waiting frame before its end frame.
        /// </summary>
        [Fact]
        public void TestVerify_Concurrent_WaitingVsDeadline_TheDeadlineNeverEndsAWaitingTask()
        {
            int waiting = 0, timedOut = 0;
            var (torn, closestNs, samples) = Race(
                (t, _) => { TaskStateMachine.SetRunning(t); TaskStateMachine.SetWaitingForUser(t, null); },
                (t, i) => t.ArmDeadline(Budget(i), TimeoutJson),
                after: t =>
                {
                    if (t.Status == CliTaskStatus.WaitingForUser) waiting++;
                    else if (t.Status == CliTaskStatus.Timeout) timedOut++;
                },
                consistent: (task, wire) => task.Status switch
                {
                    CliTaskStatus.WaitingForUser => task.Outcome == null && !task.Tcs.Task.IsCompleted
                        && TerminalFrames(wire).Count == 0 && wire.LastOrDefault() == "waiting",
                    CliTaskStatus.Timeout => (task.Outcome == TaskOutcome.NotStarted || task.Outcome == TaskOutcome.Unknown)
                        && task.Tcs.Task.IsCompleted && !wire.Contains("waiting")
                        && TerminalFrames(wire).SequenceEqual(new[] { "failed" })
                        && wire.IndexOf("failed") == wire.Count - 1,
                    _ => false,
                },
                settle: true);
            RequireOverlap(closestNs);
            Assert.True(waiting > 0 && timedOut > 0,
                $"INCONCLUSIVE: the race produced only one order (waiting {waiting}, timed out {timedOut} of {Trials}); rerun on an idle machine");
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended waiting and timed out at once, or with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        /// <summary>
        /// Lost races the Revit completion: the task ends lost with outcome unknown or
        /// completed with applied, one end frame, nothing after it.
        /// </summary>
        [Fact]
        public void TestVerify_Concurrent_LostVsCompletion_KeepOneTerminalOutcome()
        {
            int lost = 0, completed = 0;
            var (torn, closestNs, samples) = Race(
                (t, _) => TaskStateMachine.SetLost(t),
                (t, _) => TaskStateMachine.SetCompleted(t, OkJson),
                after: t =>
                {
                    if (t.Status == CliTaskStatus.Lost) lost++;
                    else if (t.Status == CliTaskStatus.Completed) completed++;
                },
                consistent: (task, wire) => task.Status switch
                {
                    CliTaskStatus.Lost => task.Outcome == TaskOutcome.Unknown && task.Tcs.Task.IsCompleted
                        && OutcomeOf(TcsJson(task)) == "lost" && OutcomeOf(task.ResultJson) == "lost"
                        && TerminalFrames(wire).SequenceEqual(new[] { "failed" }),
                    CliTaskStatus.Completed => task.Outcome == TaskOutcome.Applied && TcsJson(task) == OkJson
                        && TerminalFrames(wire).SequenceEqual(new[] { "completed" }),
                    _ => false,
                });
            RequireOverlap(closestNs);
            Assert.True(lost > 0 && completed > 0,
                $"INCONCLUSIVE: the race produced only one order (lost {lost}, completed {completed} of {Trials}); rerun on an idle machine");
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended lost and completed at once, or with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }

        /// <summary>
        /// Lost races the real deadline watcher on a pending task: the task ends lost with
        /// unknown or timed out with not started, one end frame each.
        /// </summary>
        [Fact]
        public void TestVerify_Concurrent_LostVsDeadline_KeepOneTerminalOutcome()
        {
            int lost = 0, timedOut = 0;
            var (torn, closestNs, samples) = Race(
                (t, _) => TaskStateMachine.SetLost(t),
                (t, i) => t.ArmDeadline(Budget(i), TimeoutJson),
                after: t =>
                {
                    if (t.Status == CliTaskStatus.Lost) lost++;
                    else if (t.Status == CliTaskStatus.Timeout) timedOut++;
                },
                consistent: (task, wire) => task.Status switch
                {
                    CliTaskStatus.Lost => task.Outcome == TaskOutcome.Unknown && OutcomeOf(TcsJson(task)) == "lost"
                        && TerminalFrames(wire).SequenceEqual(new[] { "failed" }),
                    CliTaskStatus.Timeout => task.Outcome == TaskOutcome.NotStarted && OutcomeOf(TcsJson(task)) == "timeout"
                        && TerminalFrames(wire).SequenceEqual(new[] { "failed" }),
                    _ => false,
                },
                settle: true);
            RequireOverlap(closestNs);
            Assert.True(lost > 0 && timedOut > 0,
                $"INCONCLUSIVE: the race produced only one order (lost {lost}, timed out {timedOut} of {Trials}); rerun on an idle machine");
            Assert.True(torn == 0,
                $"{torn} of {Trials} trials ended lost and timed out at once, or with a task record, an outcome, a TCS result or SSE frames that disagree (closest approach {closestNs} ns): {string.Join(" | ", samples)}");
        }
    }
}
