using Newtonsoft.Json;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RevitCliBridge.Tasks
{
    public class TaskInfo
    {
        private readonly object _lock = new();
        private CliTaskStatus _status = CliTaskStatus.Pending;
        private int _progress;
        private string? _progressMessage;
        private string? _resultJson;
        private DateTime? _startedAt;
        private DateTime? _completedAt;
        private string? _lateOutcomeJson;
        private TaskOutcome? _outcome;

        private string? _requestId;

        [JsonProperty("task_id")]
        public string TaskId { get; set; } = string.Empty;

        [JsonProperty("request_id")]
        public string? RequestId
        {
            get { lock (_lock) return _requestId; }
            set { lock (_lock) _requestId = value; }
        }

        [JsonProperty("command")]
        public string Command { get; set; } = string.Empty;

        /// <summary>
        /// Whether the request asked for a dry run, written to the ledger
        /// with every transition.
        /// </summary>
        [JsonIgnore]
        public bool DryRun { get; set; }

        /// <summary>
        /// The write the handler made, attached to the terminal ledger
        /// line. Null for a read, a refusal before the handler ran, or a
        /// command that has not ended. Set by the Revit thread before the
        /// task ends and read by the same thread when it writes the line,
        /// so it needs no lock.
        /// </summary>
        [JsonIgnore]
        public WriteReceipt? Receipt { get; set; }

        [JsonProperty("status")]
        public CliTaskStatus Status
        {
            get { lock (_lock) return _status; }
        }

        /// <summary>
        /// Moves the task to <paramref name="target"/> when the move is one
        /// of the legal pairs in <see cref="TaskStateMachine.CanTransition"/>,
        /// records <paramref name="outcome"/>, and sends
        /// <paramref name="eventName"/> with <paramref name="payload"/> to the
        /// open SSE stream under the same lock, so no later frame can arrive
        /// before this one. Returns false when the move is not legal.
        /// </summary>
        public bool TrySetStatus(CliTaskStatus target, string eventName, object payload, TaskOutcome? outcome = null)
        {
            lock (_lock)
            {
                if (!TaskStateMachine.CanTransition(_status, target, outcome)) return false;
                _status = target;
                _outcome = outcome;
                Ledger?.RecordTransition(this, target, outcome);
                Broadcast(eventName, payload);
                if (TaskStateMachine.IsTerminal(target))
                    DeadlineCancel.TrySetResult(true);
                return true;
            }
        }

        /// <summary>
        /// Ends the task as Timeout under one lock with the first outcome
        /// in <paramref name="outcomes"/> that
        /// <see cref="TaskStateMachine.CanTransition"/> admits from the
        /// status held under the lock, so a task that starts after the
        /// caller decided to end it still ends. Returns the outcome
        /// applied, or null when the table refuses every pair.
        /// </summary>
        public TaskOutcome? TrySetTimeout(string eventName, object payload, params TaskOutcome[] outcomes)
        {
            lock (_lock)
            {
                foreach (var outcome in outcomes)
                {
                    if (TrySetStatus(CliTaskStatus.Timeout, eventName, payload, outcome)) return outcome;
                }
                return null;
            }
        }

        /// <summary>
        /// The ledger this task's transitions are written to. Null for a
        /// task built outside the registry, which then records nothing.
        /// </summary>
        [JsonIgnore]
        public OperationLedger? Ledger { get; set; }

        /// <summary>
        /// The title of the document the command ran against, written to
        /// every transition line from the running one on.
        /// </summary>
        [JsonIgnore]
        public string? DocumentTitle { get; set; }

        internal static TaskInfo FromLedger(OperationLine line, CliTaskStatus status, TaskOutcome outcome,
            string? resultJson) =>
            new TaskInfo
            {
                TaskId = line.TaskId,
                Command = line.Command,
                RequestId = line.RequestId,
                DryRun = line.DryRun,
                CreatedAt = DateTime.Now,
                ResultJson = resultJson,
                _status = status,
                _outcome = outcome,
                _completedAt = DateTime.Now
            };

        /// <summary>
        /// What Revit did to the model, as far as the bridge can tell.
        /// </summary>
        [JsonIgnore]
        public TaskOutcome? Outcome
        {
            get { lock (_lock) return _outcome; }
        }

        /// <summary>
        /// <see cref="Outcome"/> in the client's naming, absent while null.
        /// </summary>
        [JsonProperty("outcome", NullValueHandling = NullValueHandling.Ignore)]
        public string? OutcomeJson => Outcome?.ToWire();

        [JsonProperty("progress")]
        public int Progress
        {
            get { lock (_lock) return _progress; }
            set { lock (_lock) _progress = value; }
        }

        [JsonProperty("progress_message")]
        public string? ProgressMessage
        {
            get { lock (_lock) return _progressMessage; }
            set { lock (_lock) _progressMessage = value; }
        }

        [JsonProperty("result")]
        public string? ResultJson
        {
            get { lock (_lock) return _resultJson; }
            set { lock (_lock) _resultJson = value; }
        }

        /// <summary>
        /// The outcome Revit reported after a timeout, as raw JSON. Null until
        /// a late completion, a late failure, or a skip records one.
        /// </summary>
        [JsonProperty("late_outcome")]
        public string? LateOutcomeJson
        {
            get { lock (_lock) return _lateOutcomeJson; }
        }

        /// <summary>
        /// Records <paramref name="json"/> as the late outcome of a timed-out
        /// task, and writes a ledger line with <paramref name="recordedStatus"/>
        /// and <paramref name="recordedOutcome"/> when the task ended, so a
        /// restart reads what the command did after the deadline. Null for
        /// both records nothing, for a skip whose timeout line already says
        /// not started. With <paramref name="releaseRequestId"/>, the request
        /// id is cleared under the same lock, so a retry that reuses the id
        /// runs as a new task instead of reading this task's snapshot for as
        /// long as the task is kept. A task that is not timed out is left
        /// alone, so a completed or failed task keeps its id and a retry
        /// reads its result.
        /// </summary>
        public void SetLateOutcome(string json, CliTaskStatus? recordedStatus, TaskOutcome? recordedOutcome,
            bool releaseRequestId = false)
        {
            lock (_lock)
            {
                if (_status != CliTaskStatus.Timeout) return;
                _lateOutcomeJson = json;
                if (recordedStatus is not null)
                    Ledger?.RecordTransition(this, recordedStatus.Value, recordedOutcome);
                if (releaseRequestId) _requestId = null;
            }
            LateOutcomeTcs.TrySetResult(true);
        }

        /// <summary>
        /// Completes once a timed-out task records its late outcome. A caller
        /// that waits on it holds no Revit object, so an HTTP thread may wait.
        /// Continuations run asynchronously, so no waiter runs on the Revit
        /// thread that records the outcome.
        /// </summary>
        [JsonIgnore]
        public TaskCompletionSource<bool> LateOutcomeTcs { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        [JsonProperty("created_at")]
        public DateTime CreatedAt { get; set; }

        [JsonProperty("started_at")]
        public DateTime? StartedAt
        {
            get { lock (_lock) return _startedAt; }
            set { lock (_lock) _startedAt = value; }
        }

        [JsonProperty("completed_at")]
        public DateTime? CompletedAt
        {
            get { lock (_lock) return _completedAt; }
            set { lock (_lock) _completedAt = value; }
        }

        [JsonIgnore]
        public TaskCompletionSource<string> Tcs { get; } = new();

        /// <summary>
        /// The task-owned deadline. Any first terminal transition completes it,
        /// which disarms a pending deadline watcher. Continuations run
        /// asynchronously, so no transition runs on a watcher thread.
        /// </summary>
        [JsonIgnore]
        public TaskCompletionSource<bool> DeadlineCancel { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Runs when a deadline fires, before the task lock is taken. Tests
        /// use it to start the task in that window.
        /// </summary>
        internal Action? BeforeTimeoutAttempt { get; set; }

        /// <summary>
        /// Arms the task-owned deadline for this task. When <paramref name="budget"/>
        /// elapses before any terminal transition, the task moves to Timeout with
        /// <paramref name="timeoutErrorJson"/> as its result, unless the task
        /// waits for a user. The watcher belongs to
        /// the task, not to a waiting HTTP request, so `async` submissions are
        /// covered too. A task that ends first disarms it at the terminal
        /// transition.
        /// </summary>
        public void ArmDeadline(int timeoutSeconds, string timeoutErrorJson)
            => ArmDeadline(TimeSpan.FromSeconds(timeoutSeconds), timeoutErrorJson);

        /// <summary>
        /// Arms the task-owned deadline with an explicit budget. See
        /// <see cref="ArmDeadline(int, string)"/>.
        /// </summary>
        public void ArmDeadline(TimeSpan budget, string timeoutErrorJson)
        {
            _ = Task.Run(async () =>
            {
                Task deadline = Task.Delay(budget);
                if (await Task.WhenAny(deadline, DeadlineCancel.Task) == deadline)
                {
                    TaskStateMachine.SetTimeout(this, timeoutErrorJson);
                }
            });
        }

        /// <summary>
        /// SSE event broadcast delegate.
        /// Sends updates to all open SSE connections.
        /// Parameters: event name, JSON data
        /// </summary>
        public event Action<string, string>? OnSseEvent;

        /// <summary>
        /// Broadcast SSE event to all subscribers.
        /// Thread-safe: captures delegate to local variable before invocation.
        /// </summary>
        public void Broadcast(string eventName, object payload)
        {
            var json = JsonConvert.SerializeObject(payload);
            var handler = OnSseEvent;
            handler?.Invoke(eventName, json);
        }

        /// <summary>
        /// Clear all SSE event subscribers.
        /// </summary>
        public void ClearSseSubscribers()
        {
            OnSseEvent = null;
        }
    }
}
