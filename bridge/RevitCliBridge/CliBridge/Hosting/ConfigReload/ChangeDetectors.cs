using RevitCliBridge.Models;
using System;
using System.IO;
using System.Threading;

namespace RevitCliBridge.Hosting
{
    /// <summary>
    /// Detector 1: a <see cref="FileSystemWatcher"/> on the directory of the
    /// config file, raised for Created, Changed, Renamed and Deleted, filtered
    /// to the file's name. The loader's own temp-file-then-rename save shows
    /// up as a rename to the final name.
    /// </summary>
    public sealed class FileSystemWatcherDetector : IConfigChangeDetector
    {
        private readonly FileSystemWatcher _watcher;
        private readonly string _fileName;

        public string Name => "fsw";

        public event Action? Changed;

        public FileSystemWatcherDetector(string path)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path))
                ?? throw new ArgumentException("The config path has no directory.", nameof(path));
            _fileName = Path.GetFileName(path);
            _watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
            };
            _watcher.Created += (_, e) => Signal(e.Name);
            _watcher.Changed += (_, e) => Signal(e.Name);
            _watcher.Renamed += (_, e) => Signal(e.Name);
            _watcher.Deleted += (_, e) => Signal(e.Name);
            _watcher.Error += (_, e) =>
            {
                CliLogger.Warn("config_watch_error", ("error", e.GetException().Message));
                Changed?.Invoke();
            };
        }

        public void Start()
        {
            _watcher.EnableRaisingEvents = true;
        }

        private void Signal(string? name)
        {
            if (string.Equals(name, _fileName, StringComparison.OrdinalIgnoreCase))
                Changed?.Invoke();
        }

        public void Dispose() => _watcher.Dispose();
    }

    /// <summary>
    /// Detector 2: one <see cref="System.Threading.Timer"/> that compares the
    /// file's stamp every <see cref="Interval"/> and signals once per change.
    /// A change made and undone inside one interval is not seen.
    /// </summary>
    public sealed class PollingTimerDetector : IConfigChangeDetector
    {
        private readonly string _path;
        private System.Threading.Timer? _timer;
        private FileStamp _seen;

        public string Name => "timer";

        /// <summary>Time between two stamp checks.</summary>
        public TimeSpan Interval { get; }

        public event Action? Changed;

        public PollingTimerDetector(string path, TimeSpan interval)
        {
            _path = path;
            Interval = interval;
        }

        public void Start()
        {
            _seen = FileStamp.Capture(_path);
            _timer = new System.Threading.Timer(_ => Poll(), null, Interval, Interval);
        }

        private void Poll()
        {
            try
            {
                var now = FileStamp.Capture(_path);
                if (now.Equals(_seen))
                    return;
                _seen = now;
                Changed?.Invoke();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>
    /// Detector 3: no thread and no timer. Every <see cref="ConfigSnapshotStore.Current"/>
    /// read checks the clock; at most once per <see cref="Interval"/> the
    /// reader's thread stats the file and signals on a change. With no
    /// request there is no detection, and the stat runs on the read path.
    /// </summary>
    public sealed class LazyMtimeDetector : IConfigChangeDetector
    {
        private readonly string _path;
        private readonly ConfigSnapshotStore _store;
        private readonly long _intervalTicks;
        private long _nextCheckTicks;
        private FileStamp _seen;

        public string Name => "lazy";

        /// <summary>Minimum time between two stamp checks.</summary>
        public TimeSpan Interval { get; }

        public event Action? Changed;

        public LazyMtimeDetector(string path, ConfigSnapshotStore store, TimeSpan interval)
        {
            _path = path;
            _store = store;
            Interval = interval;
            _intervalTicks = interval.Ticks * (System.Diagnostics.Stopwatch.Frequency / TimeSpan.TicksPerSecond);
        }

        public void Start()
        {
            _seen = FileStamp.Capture(_path);
            Volatile.Write(ref _nextCheckTicks, 0);
            _store.SetReadHook(Observe);
        }

        private void Observe()
        {
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now < Volatile.Read(ref _nextCheckTicks))
                return;
            Volatile.Write(ref _nextCheckTicks, now + _intervalTicks);
            var stamp = FileStamp.Capture(_path);
            if (stamp.Equals(_seen))
                return;
            _seen = stamp;
            Changed?.Invoke();
        }

        public void Dispose()
        {
            _store.SetReadHook(null);
        }
    }
}
