using System;
using System.IO;

namespace RevitCliBridge.Hosting
{
    /// <summary>
    /// Signals that the configuration file may have changed. A detector
    /// never reads the file content and never touches a snapshot; the reload
    /// coordinator decides what a signal means.
    /// </summary>
    public interface IConfigChangeDetector : IDisposable
    {
        /// <summary>Name of the detector, for the log line.</summary>
        string Name { get; }

        /// <summary>Raised when the file may have changed.</summary>
        event Action? Changed;

        /// <summary>Starts watching. Runs once, on the coordinator's thread.</summary>
        void Start();
    }

    /// <summary>
    /// The identity of a file content as the reload coordinator sees it:
    /// last write time and length. Two stamps equal means the content did
    /// not change between them for every write pattern an editor uses.
    /// </summary>
    internal readonly struct FileStamp : IEquatable<FileStamp>
    {
        internal static readonly FileStamp Missing = default;

        internal long LastWriteTimeUtcTicks { get; }
        internal long Length { get; }

        private FileStamp(long lastWriteTimeUtcTicks, long length)
        {
            LastWriteTimeUtcTicks = lastWriteTimeUtcTicks;
            Length = length;
        }

        internal bool IsMissing => LastWriteTimeUtcTicks == 0 && Length == 0;

        internal static FileStamp Capture(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return Missing;
            return new FileStamp(info.LastWriteTimeUtc.Ticks, info.Length);
        }

        public bool Equals(FileStamp other) =>
            LastWriteTimeUtcTicks == other.LastWriteTimeUtcTicks && Length == other.Length;

        public override bool Equals(object? obj) => obj is FileStamp other && Equals(other);

        public override int GetHashCode() => unchecked(LastWriteTimeUtcTicks.GetHashCode() * 397) ^ Length.GetHashCode();
    }
}
