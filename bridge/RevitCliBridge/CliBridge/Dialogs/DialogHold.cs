using System;
using System.Threading;
using System.Windows.Threading;

namespace RevitCliBridge.Dialogs
{
    /// <summary>
    /// One open hold: the dialog, the task it belongs to, the deadline
    /// and the answer. Set while the UI thread sits in the frame.
    /// </summary>
    public sealed class DialogHold
    {
        /// <summary>
        /// The hold that is open, or null. Read on HTTP threads.
        /// </summary>
        public static DialogHold? Current { get; private set; }

        public string TaskId { get; }
        public string DialogId { get; }
        public string Message { get; }
        public TimeSpan Length { get; }
        public DateTimeOffset OpenedAt { get; }
        private readonly Dispatcher _dispatcher;
        private readonly Action _leave;
        private int _answer;

        private DialogHold(string taskId, string dialogId, string message, TimeSpan length, Dispatcher dispatcher, Action leave)
        {
            TaskId = taskId;
            DialogId = dialogId ?? string.Empty;
            Message = message ?? string.Empty;
            Length = length;
            OpenedAt = DateTimeOffset.UtcNow;
            _dispatcher = dispatcher;
            _leave = leave;
        }

        /// <summary>
        /// The code the hold ends with, or 0 when nobody answered.
        /// </summary>
        public int AnswerCode => Volatile.Read(ref _answer);

        /// <summary>
        /// The outcome of an answer sent to a hold.
        /// </summary>
        public enum AnswerOutcome
        {
            /// <summary>The hold leaves the frame with the code.</summary>
            Answered,
            /// <summary>No hold is open for that task.</summary>
            NoHold,
            /// <summary>The button names no result code.</summary>
            UnknownButton,
            /// <summary>The hold already holds an answer.</summary>
            AlreadyAnswered
        }

        /// <summary>
        /// Runs on the UI thread inside <c>DialogBoxShowing</c>: pushes a
        /// dispatcher frame for <paramref name="hold"/>, or until an
        /// answer arrives, and returns the answer's code or 0. The frame
        /// pumps, so Revit stays responsive and the probe does not read
        /// the hold as a hang. External events do not run inside the
        /// frame, so a queued command waits for the held command.
        /// </summary>
        public static int Run(string taskId, string dialogId, string message, TimeSpan hold)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = hold };
            EventHandler leave = (_, _) => frame.Continue = false;
            timer.Tick += leave;
            var record = new DialogHold(taskId, dialogId, message, hold, Dispatcher.CurrentDispatcher,
                () => frame.Continue = false);
            Current = record;
            timer.Start();
            try
            {
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                timer.Stop();
                timer.Tick -= leave;
                Current = null;
            }
            return record.AnswerCode;
        }

        /// <summary>
        /// Answers the hold of <paramref name="taskId"/> from any thread.
        /// The frame leaves on the dispatcher, so the UI thread applies
        /// the code after this call returns.
        /// </summary>
        public static AnswerOutcome Answer(string taskId, string? button)
        {
            var hold = Current;
            if (hold is null || hold.TaskId != taskId) return AnswerOutcome.NoHold;
            if (!DialogButtonTable.TryCode(button, out int code)) return AnswerOutcome.UnknownButton;
            if (Interlocked.CompareExchange(ref hold._answer, code, 0) != 0) return AnswerOutcome.AlreadyAnswered;
            hold._dispatcher.BeginInvoke(DispatcherPriority.Normal, hold._leave);
            return AnswerOutcome.Answered;
        }
    }
}
