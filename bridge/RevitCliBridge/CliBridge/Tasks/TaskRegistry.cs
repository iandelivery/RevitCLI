using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.IO;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Dialogs;
using RevitCliBridge.Models;

namespace RevitCliBridge.Tasks
{
    public static class TaskRegistry
    {
        public static ConcurrentDictionary<string, TaskInfo> Tasks { get; } = new();

        public static ConcurrentQueue<QueuedCommand> CommandQueue { get; } = new();

        public static ExternalEvent? RevitEvent { get; set; }

        /// <summary>
        /// The ledger every transition is written to.
        /// </summary>
        public static OperationLedger Ledger { get; set; } = OperationLedger.Default;

        /// <summary>
        /// Every request id the ledger names, filled by the startup scan
        /// and by every arrival line since. Read only once
        /// <see cref="RequestIdsLoaded"/> is true.
        /// </summary>
        private static readonly ConcurrentDictionary<string, byte> LedgerRequestIds = new();

        /// <summary>
        /// True once <see cref="MarkLostOnStartup"/> has read the ledger.
        /// Until then every lookup of an id no live task holds reads the
        /// ledger, as it did before the scan.
        /// </summary>
        private static volatile bool RequestIdsLoaded;

        private static readonly object SubmitLock = new();

        /// <summary>
        /// Reserves <paramref name="requestId"/> and creates the task under
        /// one lock, or returns the task that already holds the id with
        /// created false, so two requests with the same id that arrive
        /// together run once. Throws <see cref="LedgerWriteException"/>
        /// when the arrival line cannot be written.
        /// </summary>
        public static (TaskInfo Task, bool Created) Submit(string taskId, string command, string? requestId, bool dryRun)
        {
            lock (SubmitLock)
            {
                var existing = FindByRequestId(requestId ?? string.Empty);
                if (existing is not null) return (existing, false);
                return (CreateTask(taskId, command, requestId, dryRun), true);
            }
        }

        /// <summary>
        /// Ends a task that has not started with outcome not started and a
        /// result that says the client skipped it, and releases its request
        /// id. The main thread then skips the queued command as it does for
        /// a task that timed out while pending. Returns false when the task
        /// is missing or no longer pending, because a running call cannot
        /// be stopped.
        /// </summary>
        public static bool Skip(string taskId) =>
            Tasks.TryGetValue(taskId, out var task)
            && TaskStateMachine.SkipPending(task,
                CommandResponse.Error(taskId, "Skipped by the client before it started.").ToJson());

        /// <summary>
        /// Creates the task and writes its arrival to the ledger first.
        /// Throws <see cref="LedgerWriteException"/> when the line cannot
        /// be written.
        /// </summary>
        public static TaskInfo CreateTask(string taskId, string command, string? requestId = null, bool dryRun = false)
        {
            try
            {
                Ledger.Append(OperationLine.Accepted(taskId, requestId, command));
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                throw new LedgerWriteException(taskId, ex);
            }

            if (requestId is { Length: > 0 }) LedgerRequestIds[requestId] = 0;

            var taskInfo = new TaskInfo
            {
                TaskId = taskId,
                Command = command,
                RequestId = requestId,
                DryRun = dryRun,
                Ledger = Ledger,
                CreatedAt = DateTime.Now
            };

            Tasks[taskId] = taskInfo;
            return taskInfo;
        }

        /// <summary>
        /// The task submitted with the request id, or null. A live task
        /// answers first. After a restart the registry is empty, so the
        /// newest ledger line of the request answers: lost for a task the
        /// ledger left open, its recorded status otherwise, and the rebuilt
        /// task stays in the registry for the next lookup. Once the startup
        /// scan has run, an id the ledger never named answers null without
        /// reading a day file.
        /// </summary>
        public static TaskInfo? FindByRequestId(string requestId)
        {
            if (string.IsNullOrEmpty(requestId)) return null;
            foreach (var kvp in Tasks)
            {
                if (kvp.Value.RequestId == requestId)
                    return kvp.Value;
            }
            if (RequestIdsLoaded && !LedgerRequestIds.ContainsKey(requestId)) return null;
            var rebuilt = Ledger.RebuildTask(requestId);
            if (rebuilt is not null) Tasks.TryAdd(rebuilt.TaskId, rebuilt);
            return rebuilt;
        }

        public static TaskInfo? GetTask(string taskId)
        {
            Tasks.TryGetValue(taskId, out var task);
            return task;
        }

        /// <summary>
        /// The id of the task the main thread is running, or null.
        /// </summary>
        public static string? ActiveTaskId()
        {
            foreach (var kvp in Tasks)
            {
                if (kvp.Value.Status == CliTaskStatus.Running) return kvp.Value.TaskId;
            }
            return null;
        }

        /// <summary>
        /// How many tasks wait for the main thread.
        /// </summary>
        public static int PendingCount()
        {
            int pending = 0;
            foreach (var kvp in Tasks)
            {
                if (kvp.Value.Status == CliTaskStatus.Pending) pending++;
            }
            return pending;
        }

        /// <summary>
        /// How many tasks the main thread runs.
        /// </summary>
        public static int RunningCount()
        {
            int running = 0;
            foreach (var kvp in Tasks)
            {
                if (kvp.Value.Status == CliTaskStatus.Running) running++;
            }
            return running;
        }

        /// <summary>
        /// How many tasks are ahead of <paramref name="taskId"/>: the one
        /// running plus every other pending one.
        /// </summary>
        public static int PositionBehind(string taskId)
        {
            int ahead = 0;
            foreach (var kvp in Tasks)
            {
                if (kvp.Key == taskId) continue;
                if (kvp.Value.Status == CliTaskStatus.Pending || kvp.Value.Status == CliTaskStatus.Running) ahead++;
            }
            return ahead;
        }

        public static bool SetRunning(string taskId)
        {
            return Tasks.TryGetValue(taskId, out var task) && TaskStateMachine.SetRunning(task);
        }

        /// <summary>
        /// Answers the dialog hold of a task from any thread. The UI
        /// thread applies the code when the hold's frame leaves.
        /// </summary>
        public static DialogHold.AnswerOutcome Answer(string taskId, string? button) => DialogHold.Answer(taskId, button);

        /// <summary>
        /// The task parked on a person, or null.
        /// </summary>
        public static string? WaitingTaskId()
        {
            foreach (var kvp in Tasks)
            {
                if (kvp.Value.Status == CliTaskStatus.WaitingForUser) return kvp.Value.TaskId;
            }
            return null;
        }

        /// <summary>
        /// Resumes a task parked on a person once its dialog is gone.
        /// Returns false when the task is missing or not waiting.
        /// </summary>
        public static bool ResumeWaiting(string taskId)
        {
            if (!Tasks.TryGetValue(taskId, out var task)) return false;
            return task.Status == CliTaskStatus.WaitingForUser && TaskStateMachine.SetRunning(task);
        }

        public static void SetProgress(string taskId, int progress, string? message = null)
        {
            if (Tasks.TryGetValue(taskId, out var task))
            {
                TaskStateMachine.SetProgress(task, progress, message);
            }
        }

        public static void SetCompleted(string taskId, string resultJson)
        {
            if (Tasks.TryGetValue(taskId, out var task))
            {
                TaskStateMachine.SetCompleted(task, resultJson);
            }
        }

        public static void SetFailed(string taskId, string errorJson, TaskOutcome outcome)
        {
            if (Tasks.TryGetValue(taskId, out var task))
            {
                TaskStateMachine.SetFailed(task, errorJson, outcome);
            }
        }

        public static void SetTimeout(string taskId, string errorJson)
        {
            if (Tasks.TryGetValue(taskId, out var task))
            {
                TaskStateMachine.SetTimeout(task, errorJson);
            }
        }

        /// <summary>
        /// Ends every task the ledger left open as lost, for a bridge that
        /// starts again, and reads the ledger once for every request id it
        /// names. Each open task gets a lost line with outcome unknown, so
        /// the record on disk says what happened and a client that asks for
        /// the request reads lost. From here on a submit with an id the
        /// ledger never named opens no day file.
        /// </summary>
        public static int MarkLostOnStartup()
        {
            var (open, requestIds) = Ledger.StartupScan();
            foreach (var requestId in requestIds) LedgerRequestIds[requestId] = 0;
            RequestIdsLoaded = true;

            int marked = 0;
            foreach (var line in open)
            {
                try
                {
                    Ledger.Append(OperationLine.Transition(line.TaskId, line.RequestId, line.Command,
                        CliTaskStatus.Lost, TaskOutcome.Unknown, line.DryRun, line.DocumentTitle));
                    marked++;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException)
                {
                    CliLogger.Warn("operation_ledger_mark_lost_failed",
                        ("task_id", line.TaskId), ("error", ex.Message));
                }
            }
            return marked;
        }

        /// <summary>
        /// Thrown when a task's arrival cannot be written to the ledger.
        /// The caller refuses the task, because nothing may run unrecorded.
        /// </summary>
        public sealed class LedgerWriteException : Exception
        {
            public string TaskId { get; }

            public LedgerWriteException(string taskId, Exception inner)
                : base($"The operation ledger could not record task '{taskId}'.", inner)
            {
                TaskId = taskId;
            }
        }

        /// <summary>
        /// How long failed and timed-out tasks are kept after completion.
        /// Longer than the finished-task retention because agents poll late
        /// exactly when something went wrong.
        /// </summary>
        public const int FailedTaskRetentionSeconds = 3600;

        /// <summary>
        /// Removes finished tasks past their retention window. Completed tasks
        /// use task_retention_seconds from the bridge config; failed and
        /// timed-out tasks use <see cref="FailedTaskRetentionSeconds"/>.
        /// </summary>
        public static void CleanupOldTasks()
        {
            int completedAge = CliBridgeConfigLoader.Config.TaskRetentionSeconds;
            var cutoffCompleted = DateTime.Now.AddSeconds(-completedAge);
            var cutoffFailed = DateTime.Now.AddSeconds(-FailedTaskRetentionSeconds);

            foreach (var kvp in Tasks)
            {
                if (!kvp.Value.CompletedAt.HasValue) continue;
                var cutoff = kvp.Value.Status == CliTaskStatus.Failed || kvp.Value.Status == CliTaskStatus.Timeout
                    ? cutoffFailed
                    : cutoffCompleted;
                if (kvp.Value.CompletedAt.Value < cutoff)
                {
                    Tasks.TryRemove(kvp.Key, out _);
                }
            }
        }
    }
}
