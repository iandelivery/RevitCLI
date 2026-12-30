using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using RevitCliBridge.Hosting;

namespace RevitCliBridge
{
    /// <summary>
    /// Simple structured logger for CLI bridge operations. Writes to daily
    /// log files under %LOCALAPPDATA%/RevitCliBridge/Logs. Log lines use a
    /// key=value structured format so they can be grep-filtered by field.
    /// Every caller formats its line, hands it to a bounded queue and
    /// returns; one background thread takes the lines and owns the file, so
    /// no Revit thread waits on the disk. A line that does not fit the
    /// queue is dropped and counted, never waited for. Multiple Revit
    /// processes share one daily file, so the writer holds a named mutex
    /// around the whole seek, write and flush sequence; without it,
    /// concurrent bridges interleave buffered chunks and garble each
    /// other's lines (observed 2026-11-12 with 2019 and 2022 bridges
    /// running side by side). The seek inside the mutex is what makes the
    /// shared file safe: an Append-mode FileStream positions its own handle
    /// once at open and other processes' writes never move it, so writing
    /// without seeking overwrites whatever was appended in between
    /// (measured on .NET Framework 4.8.1 with four processes: the mutex
    /// alone lost about three quarters of the lines, seek plus write plus
    /// flush inside the mutex kept all 8000). The writer waits for the
    /// mutex without a bound, since nobody waits for the writer, and a
    /// mutex another process abandoned is adopted.
    /// A value that contains a space, a quote, a backslash or a control
    /// character is quoted with backslash, quote, carriage return, line
    /// feed and tab escaped as their two-character forms, and the message
    /// region escapes carriage return, line feed and tab, so one event is
    /// one physical line that a line-based reader or grep sees whole.
    /// A failed open, write or flush drops the writer and counts the lost
    /// line in <c>MetricsCollector.log_write_failures</c>. The next line
    /// opens the file again. The first failure after a written line also
    /// goes to <see cref="System.Diagnostics.Trace"/>, because the log
    /// file itself is the path that failed, and the first line written
    /// after a loss states how many were lost, so a gap in the day file
    /// explains itself. On open, a file that does not end in a line break
    /// gets one first, so a line torn by a crash or a failed write stays
    /// alone on its line, and the day files older than 30 days are purged.
    /// <see cref="Shutdown"/> waits up to 2 s for every queued line to be
    /// written and the file closed.
    /// </summary>
    public static class CliLogger
    {
        /// <summary>How many lines wait for the writer before a new one is dropped.</summary>
        internal const int QueueCapacity = 10_000;

        /// <summary>How many days of day files the log folder keeps.</summary>
        public const int RetentionDays = 30;

        private const string DayFilePrefix = "cli_bridge_";
        private const string DayFormat = "yyyy-MM-dd";
        private static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(2);
        private static readonly object _lock = new object();
        private static readonly BlockingCollection<Entry> _entries = new(QueueCapacity);
        private static string? _logDirectory;
        private static StreamWriter? _writer;
        private static string? _currentLogFile;
        private static Mutex? _fileMutex;
        private static string? _fileMutexName;
        private static int _consecutiveFailures;
        private static int _lostSinceLastWritten;
        private static Thread? _writerThread;

        private sealed class DrainRequest
        {
            public volatile bool Done;
        }

        private readonly struct Entry
        {
            public Entry(string? line, DrainRequest? drain = null)
            {
                Line = line;
                Drain = drain;
            }

            public string? Line { get; }

            public DrainRequest? Drain { get; }
        }

        /// <summary>
        /// The mutex of the day file under <see cref="LogDirectory"/>,
        /// named through <see cref="JournalFile.MutexNameFor"/>.
        /// </summary>
        internal static string MutexName => JournalFile.MutexNameFor("Log", LogDirectory);

        public static string LogDirectory
        {
            get
            {
                if (_logDirectory == null)
                {
                    _logDirectory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "RevitCliBridge", "Logs");
                    Directory.CreateDirectory(_logDirectory);
                }
                return _logDirectory;
            }
        }

        public static void Info(string message, params (string key, object value)[] fields)
            => Log("INFO", message, fields);

        public static void Error(string message, params (string key, object value)[] fields)
            => Log("ERROR", message, fields);

        public static void Warn(string message, params (string key, object value)[] fields)
            => Log("WARN", message, fields);

        /// <summary>
        /// Backward-compatible overloads for callers that don't have structured
        /// fields. Equivalent to passing an empty fields array.
        /// </summary>
        public static void Info(string message) => Log("INFO", message, null);
        public static void Error(string message) => Log("ERROR", message, null);
        public static void Warn(string message) => Log("WARN", message, null);

        private static void Log(string level, string message, (string key, object value)[]? fields)
        {
            string logLine = FormatLine(level, message, fields);
            System.Diagnostics.Debug.WriteLine(logLine);

            lock (_lock)
            {
                EnsureWriterThread();
            }
            if (!_entries.TryAdd(new Entry(logLine)))
                DropLine("the log queue is full");
        }

        private static void EnsureWriterThread()
        {
            if (_writerThread is { IsAlive: true }) return;
            _writerThread = new Thread(WriteLoop) { IsBackground = true, Name = "RevitCliBridge.LogWriter" };
            _writerThread.Start();
        }

        private static void WriteLoop()
        {
            while (true)
            {
                var entry = _entries.Take();
                if (entry.Line is null)
                {
                    UnderFileMutex(CloseWriter);
                    entry.Drain!.Done = true;
                    continue;
                }
                if (!Write(entry.Line)) continue;
                int lost = Interlocked.Exchange(ref _lostSinceLastWritten, 0);
                if (lost > 0)
                    Write(FormatLine("WARN", "log_lines_dropped", new[] { ("count", (object)lost) }));
            }
        }

        /// <summary>
        /// Writes one line under the log mutex and closes the writer on a
        /// failed open, write or flush, so no byte ever leaves this process
        /// outside the mutex. Returns whether the line was written.
        /// </summary>
        private static bool Write(string logLine)
        {
            bool written = false;
            UnderFileMutex(() =>
            {
                EnsureWriter();
                _writer?.BaseStream?.Seek(0, SeekOrigin.End);
                _writer?.WriteLine(logLine);
                _writer?.Flush();
                written = true;
            });
            if (written)
                Interlocked.Exchange(ref _consecutiveFailures, 0);
            return written;
        }

        /// <summary>
        /// Runs one file operation under the log mutex, which the writer
        /// thread waits for without a bound and adopts when another process
        /// abandoned it. A failed operation closes the writer inside the
        /// mutex and counts the lost line.
        /// </summary>
        private static void UnderFileMutex(Action operation)
        {
            Mutex? mutex = FileMutexFor(MutexName);
            if (mutex == null)
            {
                DropLine("the log mutex could not be opened");
                return;
            }
            bool held = false;
            try
            {
                try { mutex.WaitOne(); }
                catch (AbandonedMutexException) { }
                held = true;
                operation();
            }
            catch (Exception ex)
            {
                CloseWriter();
                DropLine(ex.Message);
            }
            finally
            {
                if (held) mutex.ReleaseMutex();
            }
        }

        private static void DropLine(string reason)
        {
            MetricsCollector.RecordLogWriteFailure();
            Interlocked.Increment(ref _lostSinceLastWritten);
            if (Interlocked.Increment(ref _consecutiveFailures) == 1)
                System.Diagnostics.Trace.WriteLine(
                    FormatLine("WARN", "log_write_failed error=" + reason, null));
        }

        /// <summary>
        /// The cached mutex of the log folder, reopened when the folder the
        /// caller names differs from the one the cached mutex was opened
        /// for, or again when the open failed before. Called by the writer
        /// thread only.
        /// </summary>
        private static Mutex? FileMutexFor(string name)
        {
            if (_fileMutex != null && _fileMutexName == name)
                return _fileMutex;
            _fileMutex?.Dispose();
            _fileMutex = OpenFileMutex(name);
            _fileMutexName = _fileMutex == null ? null : name;
            return _fileMutex;
        }

        private static Mutex? OpenFileMutex(string name)
        {
            try
            {
                return new Mutex(false, name);
            }
            catch
            {
                return null;
            }
        }

        private static string FormatLine(string level, string message, (string key, object value)[]? fields)
        {
            if (fields == null || fields.Length == 0)
                return $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {EscapeLineBreaks(message)}";

            var sb = new StringBuilder(256);
            sb.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {EscapeLineBreaks(message)}");
            foreach (var (key, value) in fields)
            {
                sb.Append(' ').Append(key).Append('=');
                AppendValue(sb, value);
            }
            return sb.ToString();
        }

        private static void AppendValue(StringBuilder sb, object value)
        {
            string text = (value as string) ?? value?.ToString() ?? "";
            if (NeedsQuotes(text))
                sb.Append('"').Append(Escape(text)).Append('"');
            else
                sb.Append(text);
        }

        /// <summary>Whether the value must be quoted, because a space, a
        /// quote, a backslash or a control character would otherwise end
        /// the token or break the line.</summary>
        private static bool NeedsQuotes(string text) =>
            text.IndexOfAny(SpacesAndControls) >= 0;

        private static readonly char[] SpacesAndControls = { ' ', '"', '\\', '\r', '\n', '\t' };

        /// <summary>Escapes backslash, quote, carriage return, line feed
        /// and tab as their two-character forms.</summary>
        private static string Escape(string text) => text
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t");

        /// <summary>Escapes carriage return, line feed and tab in the
        /// message region, which stays unquoted, so one event stays one
        /// physical line.</summary>
        private static string EscapeLineBreaks(string text) => text
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t");

        /// <summary>
        /// Opens the StreamWriter for today's log file as UTF-8 without a
        /// byte order mark. If the date has rolled over since the last
        /// write, flushes and closes the old writer before opening the new
        /// one, closes a torn last line and purges the expired day files.
        /// </summary>
        private static void EnsureWriter()
        {
            string targetFile = Path.Combine(LogDirectory, DayFilePrefix + DateTime.Now.ToString(DayFormat, CultureInfo.InvariantCulture) + ".log");

            if (_writer != null && _currentLogFile == targetFile)
                return;

            CloseWriter();

            var stream = new FileStream(targetFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            if (stream.Length > 0)
            {
                stream.Position = stream.Length - 1;
                if (stream.ReadByte() != '\n')
                {
                    stream.WriteByte((byte)'\n');
                    stream.Flush();
                }
            }
            _writer = new StreamWriter(stream, new UTF8Encoding(false))
            {
                AutoFlush = true
            };
            _currentLogFile = targetFile;
            PurgeOldDayFiles();
        }

        private static void PurgeOldDayFiles()
        {
            try
            {
                var oldestDay = DateTime.Today.AddDays(-RetentionDays);
                foreach (var path in Directory.GetFiles(LogDirectory, DayFilePrefix + "*.log"))
                {
                    if (DayOf(path) is { } day && day < oldestDay)
                        File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(
                    FormatLine("WARN", "log_purge_failed error=" + ex.Message, null));
            }
        }

        private static DateTime? DayOf(string path) =>
            DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path).Substring(DayFilePrefix.Length), DayFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : null;

        /// <summary>
        /// Queues a close behind every line already waiting, then waits up
        /// to 2 s for the writer to write them and close the file. Returns
        /// early when the queue stays full or the writer stays blocked;
        /// the lines then queued are written by the writer until the
        /// process ends. A line logged after this call opens the file
        /// again. Call on bridge shutdown so no log line is lost.
        /// </summary>
        public static void Shutdown()
        {
            lock (_lock)
            {
                EnsureWriterThread();
            }

            var request = new DrainRequest();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!_entries.TryAdd(new Entry(null, request)))
            {
                var left = ShutdownWait - watch.Elapsed;
                if (left <= TimeSpan.Zero) return;
                Thread.Sleep(10);
            }
            while (!request.Done && watch.Elapsed < ShutdownWait)
                Thread.Sleep(10);
        }

        private static void CloseWriter()
        {
            try
            {
                _writer?.Flush();
                _writer?.Dispose();
            }
            catch { }
            _writer = null;
            _currentLogFile = null;
        }
    }
}
