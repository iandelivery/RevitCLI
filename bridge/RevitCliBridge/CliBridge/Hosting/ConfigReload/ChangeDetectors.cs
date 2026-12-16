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
}
