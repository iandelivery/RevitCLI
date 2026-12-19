using System;
using System.Diagnostics;
using System.Threading;

namespace RevitCliBridge.Host
{
    /// <summary>
    /// The bookkeeping of one asynchronous WM_NULL probe: whether a probe
    /// is waiting for its answer and when the last answer came. One
    /// instance belongs to one <see cref="HostProbe"/>. The answer is a
    /// callback delivered only on the thread that sent the probe, so when
    /// a monitor stops with a probe unanswered no callback will ever clear
    /// the slot: the slot must not outlive the probe that opened it, or
    /// the next monitor would never send again. Pure: the probe reports
    /// the send, a failed send and the answer.
    /// </summary>
    public sealed class PumpProbe
    {
        private long _startedTicks = Stopwatch.GetTimestamp();
        private long _lastAnswerTicks;
        private int _inFlight;

        /// <summary>
        /// Claims the single in-flight slot for a new probe. False while
        /// an earlier probe of this instance has not been answered.
        /// </summary>
        public bool TrySend() => Interlocked.CompareExchange(ref _inFlight, 1, 0) == 0;

        /// <summary>
        /// Gives the slot back when the send itself failed, because no
        /// answer will come for it.
        /// </summary>
        public void SendFailed() => Interlocked.Exchange(ref _inFlight, 0);

        /// <summary>
        /// Records the answer and frees the slot for the next probe.
        /// </summary>
        public void Answered()
        {
            Interlocked.Exchange(ref _lastAnswerTicks, Stopwatch.GetTimestamp());
            Interlocked.Exchange(ref _inFlight, 0);
        }

        /// <summary>
        /// Milliseconds since the last answer, or since this instance was
        /// created when none has come.
        /// </summary>
        public long SinceAnswerMs()
        {
            long last = Interlocked.Read(ref _lastAnswerTicks);
            return (long)((Stopwatch.GetTimestamp() - (last == 0 ? _startedTicks : last)) * 1000.0 / Stopwatch.Frequency);
        }
    }
}
