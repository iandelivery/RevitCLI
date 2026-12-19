using System;
using System.Windows.Threading;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// The UI-thread wait of a decision: pushes a dispatcher frame until
    /// the decision is decided, expired or cancelled, or until
    /// <paramref name="ttl"/> passes, and returns the record as it stands.
    /// The frame pumps, so Revit stays responsive, the decision window
    /// renders and the host probe does not read the wait as a hang. The
    /// registry is polled on a short dispatcher timer instead of an event,
    /// so a decide from any thread is seen within one tick and no handler
    /// ever runs under the registry's lock.
    /// </summary>
    public static class DecisionWait
    {
        /// <summary>How often the registry is read while the frame pumps.</summary>
        public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

        /// <param name="registry">The registry that holds the decision.</param>
        /// <param name="decisionId">The decision to wait for.</param>
        /// <param name="ttl">The longest wait.</param>
        /// <returns>
        /// A copy of the record after the wait, pending when the wait ran
        /// out, or null when the registry lost it. A pending record at or
        /// past its expiry is expired first.
        /// </returns>
        public static DecisionRecord? Run(DecisionRegistry registry, string decisionId, TimeSpan ttl)
        {
            var frame = new DispatcherFrame();
            var deadline = new DispatcherTimer(DispatcherPriority.Background) { Interval = ttl };
            var poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = PollInterval };
            EventHandler leave = (_, _) => frame.Continue = false;
            EventHandler check = (_, _) =>
            {
                var current = registry.Get(decisionId);
                if (current is null || current.State != DecisionState.Pending) frame.Continue = false;
            };
            deadline.Tick += leave;
            poll.Tick += check;
            deadline.Start();
            poll.Start();
            try
            {
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                deadline.Stop();
                poll.Stop();
                deadline.Tick -= leave;
                poll.Tick -= check;
            }
            registry.Expire();
            return registry.Get(decisionId);
        }
    }
}
