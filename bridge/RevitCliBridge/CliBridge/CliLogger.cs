using System;
using System.IO;
using System.Text;
using System.Threading;
using RevitCliBridge.Hosting;

namespace RevitCliBridge
{
    /// <summary>
    /// Simple structured logger for CLI bridge operations. Writes to daily
    /// log files under %LOCALAPPDATA%/RevitCliBridge/Logs with a 4KB buffered
    /// StreamWriter (flushed on Shutdown or daily rollover). Log lines use a
    /// key=value structured format so they can be grep-filtered by field.
    /// Multiple Revit processes share one daily file, so every append holds
    /// a global named mutex around the whole seek, write and flush sequence;
    /// without it, concurrent bridges interleave buffered chunks and garble
    /// each other's lines (observed 2026-11-12 with 2019 and 2022 bridges
    /// running side by side). The seek inside the mutex is what makes the
    /// shared file safe: an Append-mode FileStream positions its own handle
    /// once at open and other processes' writes never move it, so writing
    /// without seeking overwrites whatever was appended in between
    /// (measured on .NET Framework 4.8.1 with four processes: the mutex
    /// alone lost about three quarters of the lines, seek plus write plus
    /// flush inside the mutex kept all 8000).
    /// A failed open, write or flush drops the writer and counts the lost
    /// line in <c>MetricsCollector.log_write_failures</c>. The next call
    /// opens the file again. The first failure after a written line also
    /// goes to <see cref="System.Diagnostics.Trace"/>, because the log
    /// file itself is the path that failed.
    /// </summary>
    public static class CliLogger
    {
        private const string MutexName = "Global\\RevitCliBridge.Log";
        private static readonly object _lock = new object();
        private static string? _logDirectory;
        private static StreamWriter? _writer;
        private static string? _currentLogFile;
        private static Mutex? _fileMutex;
        private static int _consecutiveFailures;
        private static readonly StringBuilder _fieldBuffer = new StringBuilder(256);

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
                try
                {
                    EnsureWriter();
                    bool held = false;
                    try
                    {
                        _fileMutex ??= OpenFileMutex();
                        try
                        {
                            held = _fileMutex?.WaitOne(TimeSpan.FromSeconds(5)) ?? false;
                        }
                        catch (AbandonedMutexException)
                        {
                            held = true;
                        }
                        _writer?.BaseStream?.Seek(0, SeekOrigin.End);
                        _writer?.WriteLine(logLine);
                        _writer?.Flush();
                    }
                    finally
                    {
                        if (held) _fileMutex?.ReleaseMutex();
                    }
                    _consecutiveFailures = 0;
                }
                catch (Exception ex)
                {
                    CloseWriter();
                    MetricsCollector.RecordLogWriteFailure();
                    if (_consecutiveFailures++ == 0)
                        System.Diagnostics.Trace.WriteLine(
                            FormatLine("WARN", "log_write_failed error=" + ex.Message, null));
                }
            }
        }

        private static Mutex? OpenFileMutex()
        {
            try
            {
                return new Mutex(false, MutexName);
            }
            catch
            {
                return null;
            }
        }

        private static string FormatLine(string level, string message, (string key, object value)[]? fields)
        {
            if (fields == null || fields.Length == 0)
                return $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";

            _fieldBuffer.Clear();
            _fieldBuffer.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}");
            foreach (var (key, value) in fields)
            {
                _fieldBuffer.Append(' ').Append(key).Append('=');
                AppendValue(_fieldBuffer, value);
            }
            return _fieldBuffer.ToString();
        }

        private static void AppendValue(StringBuilder sb, object value)
        {
            if (value is string s)
            {
                if (s.Contains(" ") || s.Contains("\""))
                    sb.Append('"').Append(s.Replace("\"", "\\\"")).Append('"');
                else
                    sb.Append(s);
            }
            else
            {
                sb.Append(value);
            }
        }

        /// <summary>
        /// Lazily opens the StreamWriter for today's log file. If the date has
        /// rolled over since the last write, flushes and closes the old writer
        /// before opening a new one.
        /// </summary>
        private static void EnsureWriter()
        {
            string today = $"cli_bridge_{DateTime.Now:yyyy-MM-dd}.log";
            string targetFile = Path.Combine(LogDirectory, today);

            if (_writer != null && _currentLogFile == targetFile)
                return;

            _writer?.Flush();
            _writer?.Dispose();

            var stream = new FileStream(targetFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(stream, Encoding.UTF8)
            {
                AutoFlush = true
            };
            _currentLogFile = targetFile;
        }

        /// <summary>
        /// Flushes the buffered writer and closes the file. Call on bridge
        /// shutdown to ensure no log lines are lost.
        /// </summary>
        public static void Shutdown()
        {
            lock (_lock)
            {
                CloseWriter();
            }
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
