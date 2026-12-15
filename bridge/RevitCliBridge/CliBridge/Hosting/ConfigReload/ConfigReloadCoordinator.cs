using RevitCliBridge.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace RevitCliBridge.Hosting
{
    /// <summary>
    /// The sole writer of file reloads. One owned thread waits for the
    /// detector, sleeps the debounce window so a burst of writes coalesces
    /// into one reload, re-checks the file stamp, and reparses through the
    /// injected loader. Every parse carries a generation; the store rejects
    /// a parse whose generation is not newer than the published one, so a
    /// stale parse can never overwrite a newer snapshot. A parse or file
    /// failure keeps the last-good snapshot.
    /// </summary>
    public sealed class ConfigReloadCoordinator : IDisposable
    {
        /// <summary>Quiet window after the last signal before a reload; the host's reloadOnChange value.</summary>
        public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(250);

        private readonly string _path;
        private readonly ConfigSnapshotStore _store;
        private readonly Func<CliBridgeConfig> _loader;
        private readonly IConfigChangeDetector _detector;
        private readonly TimeSpan _debounce;
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly object _subscriberLock = new();
        private readonly List<Action<ConfigSnapshot, ConfigSnapshot>> _subscribers = new();
        private readonly int _revitThreadId;
        private Thread? _thread;
        private volatile bool _stopped;
        private int _generation;
        private int _reloads;
        private FileStamp _lastStamp;
        private CliBridgeConfig? _lastFile;

        /// <param name="path">The config file the detector watches.</param>
        /// <param name="store">The store the coordinator publishes into.</param>
        /// <param name="loader">Reads and normalizes the file; may be any source.</param>
        /// <param name="detector">Only signals; never reads the content.</param>
        /// <param name="debounce">Quiet window that coalesces a burst into one reload.</param>
        public ConfigReloadCoordinator(string path, ConfigSnapshotStore store, Func<CliBridgeConfig> loader,
            IConfigChangeDetector detector, TimeSpan debounce)
        {
            _path = path;
            _store = store;
            _loader = loader;
            _detector = detector;
            _debounce = debounce;
            _revitThreadId = Thread.CurrentThread.ManagedThreadId;
            _lastFile = store.Current?.Config.Clone();
        }

        /// <summary>How many reloads published a snapshot.</summary>
        public int Reloads => Volatile.Read(ref _reloads);

        /// <summary>The managed thread id of the thread that created the coordinator, which is the Revit main thread.</summary>
        public int RevitThreadId => _revitThreadId;

        /// <summary>
        /// Adds <paramref name="subscriber"/> to the ConfigChanged fan-out:
        /// it runs on the coordinator's thread after a snapshot was
        /// published. A subscriber that throws is logged and does not stop
        /// the others.
        /// </summary>
        public IDisposable Subscribe(Action<ConfigSnapshot, ConfigSnapshot> subscriber)
        {
            lock (_subscriberLock)
            {
                _subscribers.Add(subscriber);
            }
            return new Subscription(this, subscriber);
        }

        /// <summary>
        /// Starts the detector and the reload thread. The caller's thread does
        /// no file I/O here.
        /// </summary>
        public void Start()
        {
            _lastStamp = FileStamp.Capture(_path);
            _detector.Changed += OnSignal;
            _thread = new Thread(Run) { IsBackground = true, Name = "RevitCliBridge.ConfigReload" };
            _thread.Start();
            CliLogger.Info("config_watch_started",
                ("detector", _detector.Name),
                ("debounce_ms", _debounce.TotalMilliseconds),
                ("revit_thread", _revitThreadId),
                ("file", Path.GetFileName(_path)));
        }

        /// <summary>
        /// Parses once and publishes. Returns false when the parse failed, the
        /// file changed during the parse, or a newer generation is published.
        /// </summary>
        internal bool Reload(FileStamp stampBefore)
        {
            int generation = Interlocked.Increment(ref _generation);
            int threadId = Thread.CurrentThread.ManagedThreadId;
            CliBridgeConfig candidate;
            try
            {
                candidate = _loader();
            }
            catch (Exception ex)
            {
                CliLogger.Warn("config_reload_failed",
                    ("generation", generation),
                    ("thread", threadId),
                    ("reason", ex is FileNotFoundException || ex is DirectoryNotFoundException ? "file_missing" : "parse_failed"),
                    ("error", ex.Message));
                return false;
            }

            var stampAfter = FileStamp.Capture(_path);
            if (!stampAfter.Equals(stampBefore))
            {
                CliLogger.Info("config_reload_superseded",
                    ("generation", generation), ("reason", "file changed during the parse"));
                _signal.Set();
                return false;
            }

            var pristine = candidate.Clone();
            ConfigSnapshot? previous = null;
            var published = _store.Apply(current =>
            {
                previous = current;
                return Merge(current, candidate, generation, _lastFile);
            });
            if (published is null || previous is null)
            {
                CliLogger.Info("config_reload_discarded",
                    ("generation", generation), ("reason", "a newer generation is published"));
                return false;
            }

            _lastStamp = stampAfter;
            _lastFile = pristine;
            Interlocked.Increment(ref _reloads);
            CliLogger.Info("config_reloaded",
                ("generation", generation),
                ("thread", threadId),
                ("revit_thread", threadId == _revitThreadId),
                ("changed", DescribeChanged(previous.Config, published.Config)),
                ("overrides", published.RuntimeOverrides.Count == 0 ? "-" : string.Join(",", published.RuntimeOverrides)));
            Notify(previous, published);
            return true;
        }

        public void Dispose()
        {
            if (_stopped)
                return;
            _stopped = true;
            _detector.Changed -= OnSignal;
            _signal.Set();
            if (_thread is not null && _thread != Thread.CurrentThread)
                _thread.Join(TimeSpan.FromSeconds(2));
            _detector.Dispose();
            lock (_subscriberLock)
            {
                _subscribers.Clear();
            }
            CliLogger.Info("config_watch_stopped", ("reloads", Reloads));
        }

        private void OnSignal() => _signal.Set();

        private void Run()
        {
            try
            {
                _detector.Start();
            }
            catch (Exception ex)
            {
                CliLogger.Warn("config_watch_failed",
                    ("detector", _detector.Name), ("error", ex.Message));
            }

            while (!_stopped)
            {
                _signal.WaitOne();
                if (_stopped)
                    break;
                WaitForQuietWindow();
                if (_stopped)
                    break;
                var stamp = FileStamp.Capture(_path);
                if (stamp.Equals(_lastStamp))
                {
                    CliLogger.Info("config_reload_skipped", ("reason", "stamp unchanged"));
                    continue;
                }
                Reload(stamp);
            }
        }

        /// <summary>
        /// Trailing debounce: the window restarts on every signal, so the
        /// reload starts only after the file has been quiet for the whole
        /// debounce, however long the burst lasts.
        /// </summary>
        private void WaitForQuietWindow()
        {
            var quietUntil = DateTime.UtcNow + _debounce;
            while (true)
            {
                var remaining = quietUntil - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero || _stopped)
                    return;
                if (_signal.WaitOne(remaining))
                    quietUntil = DateTime.UtcNow + _debounce;
            }
        }

        /// <summary>
        /// Builds the next snapshot. A runtime override survives while the
        /// file keeps that key's value; a file that changes the key clears
        /// the override.
        /// </summary>
        private static ConfigSnapshot? Merge(ConfigSnapshot previous, CliBridgeConfig candidate, int generation, CliBridgeConfig? previousFile)
        {
            if (previous.Generation >= generation)
                return null;
            if (previous.RuntimeOverrides.Count == 0 || previousFile is null)
                return new ConfigSnapshot(candidate, generation);

            var overrides = new List<string>();
            foreach (var key in previous.RuntimeOverrides)
            {
                var fileBefore = ReadOverride(previousFile, key);
                var fileNow = ReadOverride(candidate, key);
                if (fileBefore is null || fileNow is null)
                    continue;
                if (fileBefore == fileNow)
                {
                    WriteOverride(candidate, key, ReadOverride(previous.Config, key)!.Value);
                    overrides.Add(key);
                    continue;
                }
                CliLogger.Info("config_override_cleared", ("key", key), ("reason", "file changed the key"));
            }
            return new ConfigSnapshot(candidate, generation, overrides);
        }

        private static bool? ReadOverride(CliBridgeConfig config, string key)
        {
            switch (key)
            {
                case CliBridgeConfigLoader.ReadOnlyKey: return config.ReadOnly;
                case CliBridgeConfigLoader.AllowRawExecutionKey: return config.AllowRawExecution;
                default: return null;
            }
        }

        private static void WriteOverride(CliBridgeConfig config, string key, bool value)
        {
            switch (key)
            {
                case CliBridgeConfigLoader.ReadOnlyKey: config.ReadOnly = value; break;
                case CliBridgeConfigLoader.AllowRawExecutionKey: config.AllowRawExecution = value; break;
            }
        }

        private static string DescribeChanged(CliBridgeConfig before, CliBridgeConfig after)
        {
            var keys = new List<string>();
            if (before.Enabled != after.Enabled) keys.Add("enabled");
            if (before.Port != after.Port) keys.Add("port");
            if (before.AutoPort != after.AutoPort) keys.Add("auto_port");
            if (before.TimeoutSeconds != after.TimeoutSeconds) keys.Add("default_timeout_seconds");
            if (before.MaxCommandQueueSize != after.MaxCommandQueueSize) keys.Add("max_command_queue_size");
            if (before.TaskRetentionSeconds != after.TaskRetentionSeconds) keys.Add("task_retention_seconds");
            if (before.AllowRawExecution != after.AllowRawExecution) keys.Add(CliBridgeConfigLoader.AllowRawExecutionKey);
            if (before.ReadOnly != after.ReadOnly) keys.Add(CliBridgeConfigLoader.ReadOnlyKey);
            if (before.RequireExpectedDocument != after.RequireExpectedDocument) keys.Add("require_expected_document");
            if (before.WarningPolicy != after.WarningPolicy) keys.Add("warning_policy");
            if (before.MaxRequestBodySizeBytes != after.MaxRequestBodySizeBytes) keys.Add("max_request_body_size_bytes");
            if (before.MaxPageSizeBytes != after.MaxPageSizeBytes) keys.Add("max_page_size_bytes");
            if (before.ApiKey != after.ApiKey) keys.Add("api_key");
            if (before.AllowUnsignedPlugins != after.AllowUnsignedPlugins) keys.Add("allow_unsigned_plugins");
            if (!SamePublishers(before.TrustedPublishers, after.TrustedPublishers)) keys.Add("trusted_publishers");
            if (before.SchemaVersion != after.SchemaVersion) keys.Add("schema_version");
            return keys.Count == 0 ? "-" : string.Join(",", keys);
        }

        private static bool SamePublishers(string[]? a, string[]? b)
        {
            if (a is null || b is null)
                return a is null && b is null;
            if (a.Length != b.Length)
                return false;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        private void Notify(ConfigSnapshot previous, ConfigSnapshot current)
        {
            Action<ConfigSnapshot, ConfigSnapshot>[] handlers;
            lock (_subscriberLock)
            {
                handlers = _subscribers.ToArray();
            }
            foreach (var handler in handlers)
            {
                try
                {
                    handler(previous, current);
                }
                catch (Exception ex)
                {
                    CliLogger.Warn("config_subscriber_failed", ("error", ex.Message));
                }
            }
        }

        private sealed class Subscription : IDisposable
        {
            private ConfigReloadCoordinator? _owner;
            private readonly Action<ConfigSnapshot, ConfigSnapshot> _subscriber;

            internal Subscription(ConfigReloadCoordinator owner, Action<ConfigSnapshot, ConfigSnapshot> subscriber)
            {
                _owner = owner;
                _subscriber = subscriber;
            }

            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _owner, null);
                if (owner is null)
                    return;
                lock (owner._subscriberLock)
                {
                    owner._subscribers.Remove(_subscriber);
                }
            }
        }
    }
}
