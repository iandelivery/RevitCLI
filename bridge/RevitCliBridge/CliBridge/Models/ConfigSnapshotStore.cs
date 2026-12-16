using System;
using System.Threading;

namespace RevitCliBridge.Models
{
    /// <summary>
    /// Holds the one published <see cref="ConfigSnapshot"/>. Readers call
    /// <see cref="Current"/>, which is one volatile read and no I/O. Writers
    /// call <see cref="Apply"/>: the transform sees the current snapshot, and
    /// its result replaces that exact instance with a compare-and-swap, so a
    /// reload and a runtime setter cannot interleave their read-modify-write.
    /// </summary>
    public sealed class ConfigSnapshotStore
    {
        private ConfigSnapshot? _snapshot;
        private readonly object _gate = new();

        /// <summary>The published snapshot, or null before the first publication.</summary>
        public ConfigSnapshot? Current => Volatile.Read(ref _snapshot);

        /// <summary>First publication, before any reader or writer exists.</summary>
        public void Publish(ConfigSnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);

        /// <summary>
        /// Runs <paramref name="transform"/> under the write gate with the
        /// current snapshot and swaps its result in. A null result changes
        /// nothing. Returns the published snapshot, or null when the
        /// transform declined.
        /// </summary>
        public ConfigSnapshot? Apply(Func<ConfigSnapshot, ConfigSnapshot?> transform)
        {
            lock (_gate)
            {
                var current = Volatile.Read(ref _snapshot)
                    ?? throw new InvalidOperationException("No configuration snapshot has been published.");
                var next = transform(current);
                if (next is null)
                    return null;
                var original = Interlocked.CompareExchange(ref _snapshot, next, current);
                return ReferenceEquals(original, current) ? next : null;
            }
        }
    }
}
