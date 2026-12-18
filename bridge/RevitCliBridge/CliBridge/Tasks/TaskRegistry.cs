using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.IO;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Models;

namespace RevitCliBridge.Tasks
{
    public static class TaskRegistry
    {
        public static ConcurrentDictionary<string, TaskInfo> Tasks { get; } = new();

        public static ConcurrentQueue<QueuedCommand> CommandQueue { get; } = new();

        public static ExternalEvent? RevitEvent { get; set; }

        /// <summary>
        /// The ledger every transition is written to. Swappable so tests
        /// can point it at a scratch folder.
        /// </summary>
        public static OperationLedger Ledger { get; set; } = OperationLedger.Default;

        /// <summary>
        /// Creates the task and writes its arrival to the ledger first.
        /// Throws <see cref="LedgerWriteException"/> and creates nothing
        /// when the line cannot be written, because nothing may run
        /// unrecorded.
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
        /// The task submitted with the request id, or null. After a restart
        /// the registry is empty, so the newest ledger line of the request
        /// answers: lost for a task the ledger left open, its recorded
        /// status otherwise.
        /// </summary>
        public static TaskInfo? FindByRequestId(string requestId)
        {
            if (string.IsNullOrEmpty(requestId)) return null;
            foreach (var kvp in Tasks)
            {
                if (kvp.Value.RequestId == requestId)
                    return kvp.Value;
            }
            return Ledger.RebuildTask(requestId);
        }

        public static TaskInfo? GetTask(string taskId)
        {
            Tasks.TryGetValue(taskId, out var task);
            return task;
        }

        public static bool SetRunning(string taskId)
        {
            return Tasks.TryGetValue(taskId, out var task) && TaskStateMachine.SetRunning(task);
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
        /// starts again. Each open task gets a lost line with outcome
        /// unknown, so the record on disk says what happened and a client
        /// that asks for the request reads lost.
        /// </summary>
        public static int MarkLostOnStartup()
        {
            int marked = 0;
            foreach (var line in Ledger.OpenOperations())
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
