using System;
using System.Threading.Tasks;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Tasks
{
    /// <summary>
    /// Pure-logic state machine for <see cref="TaskInfo"/> lifecycle transitions.
    /// <see cref="CanTransition"/> is the one table of legal moves and of
    /// the outcome each terminal status carries. Terminal states are final:
    /// the first terminal transition wins and later transitions are
    /// ignored, so a timed-out task cannot flip back to completed.
    /// </summary>
    /// <remarks>
    /// All methods operate on a <see cref="TaskInfo"/> instance passed in by
    /// the caller and perform no global side effects. The caller owns the
    /// task lookup (e.g. <see cref="TaskRegistry"/> keeps the dictionary).
    /// </remarks>
    public static class TaskStateMachine
    {
        /// <summary>
        /// Reports whether the status is terminal (no further transitions allowed).
        /// </summary>
        public static bool IsTerminal(CliTaskStatus status)
            => status is CliTaskStatus.Completed or CliTaskStatus.Failed or CliTaskStatus.Timeout or CliTaskStatus.Lost;

        /// <summary>
        /// Reports whether a task in <paramref name="from"/> may move to
        /// <paramref name="to"/> carrying <paramref name="outcome"/>. A
        /// terminal task moves nowhere. An open task may run, or wait for a
        /// user from pending or running. Completed means applied. Failed
        /// takes any outcome, because a command can fail before it runs,
        /// after a rollback, after its changes applied, or unknown. Timeout
        /// means not started while the task is still pending and unknown
        /// once it runs, and never ends a task that waits for a user. Lost
        /// means unknown.
        /// </summary>
        public static bool CanTransition(CliTaskStatus from, CliTaskStatus to, TaskOutcome? outcome) =>
            !IsTerminal(from) && (to, outcome) switch
            {
                (CliTaskStatus.Running, null) =>
                    from is CliTaskStatus.Pending or CliTaskStatus.Running or CliTaskStatus.WaitingForUser,
                (CliTaskStatus.WaitingForUser, null) => from is CliTaskStatus.Pending or CliTaskStatus.Running,
                (CliTaskStatus.Completed, TaskOutcome.Applied) => true,
                (CliTaskStatus.Failed, TaskOutcome.RolledBack or TaskOutcome.NotStarted
                    or TaskOutcome.Applied or TaskOutcome.Unknown) => true,
                (CliTaskStatus.Timeout, TaskOutcome.NotStarted) => from == CliTaskStatus.Pending,
                (CliTaskStatus.Timeout, TaskOutcome.Unknown) => from == CliTaskStatus.Running,
                (CliTaskStatus.Lost, TaskOutcome.Unknown) => true,
                _ => false
            };

        /// <summary>
        /// Transition a task to Running and broadcast a "progress" event. From
        /// pending it stamps StartedAt and reports progress 0. From
        /// waiting_for_user it keeps StartedAt and reports the progress it had.
        /// No-op if the task is null or already terminal.
        /// Returns false when the task is null or the transition was refused.
        /// </summary>
        public static bool SetRunning(TaskInfo? task)
        {
            if (task is null) return false;
            bool resumed = task.Status == CliTaskStatus.WaitingForUser;
            object payload = resumed
                ? new { task_id = task.TaskId, progress = task.Progress, message = "Execution resumed" }
                : new { task_id = task.TaskId, progress = 0, message = "Execution started" };
            if (!task.TrySetStatus(CliTaskStatus.Running, "progress", payload)) return false;

            if (!resumed) task.StartedAt = DateTime.Now;
            return true;
        }

        /// <summary>
        /// Park a running or pending task on a person and broadcast a
        /// "waiting" event with status waiting_for_user. The deadline never
        /// ends a task in this status. Returns false when the task is null
        /// or the transition was refused.
        /// </summary>
        public static bool SetWaitingForUser(TaskInfo? task)
        {
            if (task is null) return false;
            return task.TrySetStatus(CliTaskStatus.WaitingForUser, "waiting",
                new { task_id = task.TaskId, status = "waiting_for_user" });
        }

        /// <summary>
        /// Update progress (0-100) and optional message on a Running task,
        /// broadcasting a "progress" event.
        /// No-op if the task is null.
        /// </summary>
        public static void SetProgress(TaskInfo? task, int progress, string? message = null)
        {
            if (task is null) return;

            task.Progress = progress;
            if (message is not null)
                task.ProgressMessage = message;
            task.Broadcast("progress", new { task_id = task.TaskId, progress, message });
        }

        /// <summary>
        /// Transition a task to Completed with outcome applied, stamp
        /// CompletedAt, cache resultJson, broadcast a "completed" event, and
        /// complete the TaskCompletionSource. A timed-out task records the
        /// result as its late outcome instead. No-op for any other terminal
        /// task (the first terminal transition wins).
        /// </summary>
        public static void SetCompleted(TaskInfo? task, string resultJson)
        {
            if (task is null) return;
            if (!task.TrySetStatus(CliTaskStatus.Completed, "completed",
                    new { task_id = task.TaskId, status = "completed", result = SafeParseJson(resultJson) },
                    TaskOutcome.Applied))
            {
                task.SetLateOutcome(LateJson("completed", resultJson, TaskOutcome.Applied),
                    CliTaskStatus.Completed, TaskOutcome.Applied);
                return;
            }

            task.ResultJson = resultJson;
            task.CompletedAt = DateTime.Now;
            task.Tcs.TrySetResult(resultJson);
        }

        /// <summary>
        /// Transition a task to Failed with the outcome the caller names,
        /// stamp CompletedAt, cache errorJson, broadcast a "failed" event,
        /// and complete the TaskCompletionSource with the error payload. A
        /// timed-out task records the error as its late outcome. No-op for
        /// any other terminal task (the first terminal transition wins).
        /// </summary>
        public static void SetFailed(TaskInfo? task, string errorJson, TaskOutcome outcome)
        {
            if (task is null) return;
            if (!task.TrySetStatus(CliTaskStatus.Failed, "failed",
                    new { task_id = task.TaskId, status = "failed", result = SafeParseJson(errorJson) }, outcome))
            {
                task.SetLateOutcome(LateJson("failed", errorJson, outcome), CliTaskStatus.Failed, outcome);
                return;
            }

            task.ResultJson = errorJson;
            task.CompletedAt = DateTime.Now;
            task.Tcs.TrySetResult(errorJson);
        }

        /// <summary>
        /// Transition a task to Timeout, stamp CompletedAt, cache errorJson,
        /// broadcast a "failed" event (so SSE clients terminate promptly) with
        /// status "timeout", and complete the TaskCompletionSource with the
        /// error payload. The outcome is chosen under the task lock from the
        /// status found there: a pending task answers not started at once and
        /// releases its request id, so a resend runs as a new task; a running
        /// task answers unknown and keeps its request id, so a resend reads
        /// the late outcome. A task that starts between the deadline firing
        /// and the attempt still ends. A task waiting for a user is left alone.
        /// </summary>
        public static void SetTimeout(TaskInfo? task, string errorJson)
        {
            if (task is null) return;
            task.BeforeTimeoutAttempt?.Invoke();
            EndAsTimeout(task, errorJson, TaskOutcome.NotStarted, TaskOutcome.Unknown);
        }

        /// <summary>
        /// Ends a task the client skipped before it ran: a pending task
        /// answers not started at once and releases its request id. The
        /// check and the transition are one step under the task lock,
        /// because the transition table admits timeout with not started
        /// from pending alone. Returns false when the task is null or no
        /// longer pending, because a running call cannot be stopped.
        /// </summary>
        public static bool SkipPending(TaskInfo? task, string errorJson) =>
            EndAsTimeout(task, errorJson, TaskOutcome.NotStarted);

        /// <summary>
        /// Ends the task as Timeout with the first outcome in
        /// <paramref name="outcomes"/> the transition table admits under the
        /// task lock, then stamps, caches and completes. Returns false when
        /// the task is null or the table refuses every pair.
        /// </summary>
        private static bool EndAsTimeout(TaskInfo? task, string errorJson, params TaskOutcome[] outcomes)
        {
            if (task is null) return false;
            TaskOutcome? outcome = task.TrySetTimeout("failed",
                new { task_id = task.TaskId, status = "timeout", result = SafeParseJson(errorJson) }, outcomes);
            if (outcome is null) return false;

            task.ResultJson = errorJson;
            task.CompletedAt = DateTime.Now;
            if (outcome == TaskOutcome.NotStarted) task.RequestId = null;
            task.Tcs.TrySetResult(errorJson);
            return true;
        }

        /// <summary>
        /// Transition any open task to Lost with outcome unknown: the bridge
        /// started again while the command was open, so nobody can say what
        /// Revit did. Broadcasts a "failed" event with status "lost" and
        /// completes the TaskCompletionSource. No-op for a terminal task.
        /// </summary>
        public static void SetLost(TaskInfo? task)
        {
            if (task is null) return;
            var errorJson = CommandResponse.Error(task.TaskId,
                "Revit restarted while the command was open. Its outcome is unknown.").ToJson();
            if (!task.TrySetStatus(CliTaskStatus.Lost, "failed",
                    new { task_id = task.TaskId, status = "lost", result = SafeParseJson(errorJson) },
                    TaskOutcome.Unknown)) return;

            task.ResultJson = errorJson;
            task.CompletedAt = DateTime.Now;
            task.Tcs.TrySetResult(errorJson);
        }

        /// <summary>
        /// Record that a timed-out task never started, because the dequeue
        /// loop dropped it after the deadline, and release its request id so
        /// a resend does not read the same snapshot again.
        /// </summary>
        public static void SetSkipped(TaskInfo? task)
        {
            if (task is null) return;
            task.SetLateOutcome("{\"status\":\"skipped\",\"outcome\":\"not_started\",\"message\":\"skipped, never started\"}",
                null, null, releaseRequestId: true);
        }

        /// <summary>
        /// The task that completes when <paramref name="task"/> next records an
        /// outcome, or null when nothing is left to wait for. A pending,
        /// running or waiting task completes at its terminal transition. A
        /// timed-out task completes when a late outcome is recorded. A
        /// completed, failed or lost task, and a timed-out task that already
        /// holds a late outcome, return null.
        /// </summary>
        public static Task? OutcomeSignal(TaskInfo task)
        {
            if (task.Status is CliTaskStatus.Completed or CliTaskStatus.Failed or CliTaskStatus.Lost) return null;
            if (task.Status == CliTaskStatus.Timeout)
                return task.LateOutcomeJson is null ? task.LateOutcomeTcs.Task : null;
            return task.Tcs.Task;
        }

        private static string LateJson(string status, string json, TaskOutcome outcome)
            => Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                status,
                outcome = outcome.ToWire(),
                result = SafeParseJson(json)
            });

        /// <summary>
        /// Best-effort JSON parse for SSE broadcast payloads. Falls back to
        /// the raw string if parsing fails, so a non-JSON result doesn't
        /// break the event broadcast.
        /// </summary>
        private static object SafeParseJson(string json)
        {
            try { return Newtonsoft.Json.Linq.JObject.Parse(json); }
            catch { return json; }
        }
    }
}
