using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Hosting;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for <see cref="CliLogger"/> — the structured, daily-rotated
    /// file logger behind one writer thread. Every caller hands its line to
    /// a bounded queue and returns; the writer owns the file, the mutex,
    /// the torn-line repair and the purge. These tests cover log line
    /// formatting, structured field rendering, daily rollover, the drain
    /// on Shutdown, the LogDirectory path contract, the queue's behavior
    /// behind a held mutex, and recovery from a log file another process
    /// holds exclusive. A directory switch stands in for the day rolling
    /// over, the one path that drops a live writer and then opens the file.
    ///
    /// Tests use reflection to redirect <c>_logDirectory</c> to a unique
    /// temp folder per test so the real LocalAppData log file is never
    /// touched and tests are deterministic &amp; independent. The class is in
    /// the <c>StaticStateSerial</c> collection so it never runs in parallel
    /// with another test class that calls CliLogger (e.g. PortAllocator).
    /// </summary>
    [Collection("StaticStateSerial")]
    public class CliLoggerTests : IDisposable
    {
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory",
                BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly FieldInfo WriterField =
            typeof(CliLogger).GetField("_writer",
                BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly FieldInfo CurrentLogFileField =
            typeof(CliLogger).GetField("_currentLogFile",
                BindingFlags.NonPublic | BindingFlags.Static)!;
        private static string FileMutexName => CliLogger.MutexName;
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

        private readonly string _tempDir;

        public CliLoggerTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(),
                "revit-cli-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            ResetCliLoggerState(_tempDir);
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            ResetCliLoggerState(TestLogFolder.Folder);
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }

        private static void ResetCliLoggerState(string? newDir)
        {
            WriterField.SetValue(null, null);
            CurrentLogFileField.SetValue(null, null);
            LogDirectoryField.SetValue(null, newDir);
        }

        private static string TodayLogFile() =>
            Path.Combine(
                (string)LogDirectoryField.GetValue(null)!,
                $"cli_bridge_{DateTime.Now:yyyy-MM-dd}.log");

        private static long LogWriteFailures() =>
            JObject.Parse(JsonConvert.SerializeObject(MetricsCollector.GetSnapshot(0)))
                ["log_write_failures"]!.Value<long>();

        /// <summary>
        /// The day file's complete lines, read while the writer may hold
        /// the file open for writing.
        /// </summary>
        private static string[] SharedLines()
        {
            using var stream = new FileStream(TodayLogFile(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool WaitUntil(Func<bool> condition, TimeSpan limit)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < limit)
            {
                if (condition()) return true;
                Thread.Sleep(10);
            }
            return condition();
        }

        private static void LogRepeatedly(string message, int count,
            params (string key, object value)[] fields)
        {
            for (var i = 0; i < count; i++)
                CliLogger.Info(message, fields);
        }

        [Fact]
        public void LogDirectory_ReturnsConfiguredPathAfterInjection()
        {
            Assert.Equal(_tempDir, CliLogger.LogDirectory);
            Assert.True(Directory.Exists(_tempDir));
        }

        [Fact]
        public void LogDirectory_IsStableAcrossCalls()
        {
            var first = CliLogger.LogDirectory;
            var second = CliLogger.LogDirectory;
            Assert.Equal(first, second);
        }

        [Fact]
        public void Info_PlainMessage_WritesLineWithInfoLevel()
        {
            CliLogger.Info("hello world");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("[INFO] hello world", content);
        }

        [Fact]
        public void Warn_PlainMessage_WritesLineWithWarnLevel()
        {
            CliLogger.Warn("careful");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("[WARN] careful", content);
        }

        [Fact]
        public void Error_PlainMessage_WritesLineWithErrorLevel()
        {
            CliLogger.Error("kaboom");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("[ERROR] kaboom", content);
        }

        [Fact]
        public void Info_StructuredFields_RendersKeyEqualsValuePairs()
        {
            CliLogger.Info("command_completed",
                ("request_id", "ab12cd34"),
                ("duration_ms", 42));
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("[INFO] command_completed", content);
            Assert.Contains("request_id=ab12cd34", content);
            Assert.Contains("duration_ms=42", content);
        }

        [Fact]
        public void Info_QuotedField_QuotesStringsWithSpaces()
        {
            CliLogger.Info("plugin_rejected",
                ("reason", "unsigned and disallowed"));
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("reason=\"unsigned and disallowed\"", content);
        }

        [Fact]
        public void Info_QuotedField_EscapesEmbeddedDoubleQuotes()
        {
            CliLogger.Info("parse_error",
                ("input", "bad \"value\""));
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("input=\"bad \\\"value\\\"\"", content);
        }

        [Fact]
        public void Info_BareStringWithoutSpaces_NotQuoted()
        {
            CliLogger.Info("server_started",
                ("host", "localhost"));
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("host=localhost", content);
            Assert.DoesNotContain("host=\"localhost\"", content);
        }

        [Fact]
        public void Info_BoolAndNumericFields_AreRenderedBare()
        {
            CliLogger.Info("dry_run",
                ("enabled", true),
                ("count", 0));
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("enabled=True", content);
            Assert.Contains("count=0", content);
        }

        [Fact]
        public void Info_EmptyFieldsArray_RendersPlainMessage()
        {
            CliLogger.Info("no fields", Array.Empty<(string, object)>());
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            var line = content.Split(new[] { Environment.NewLine },
                StringSplitOptions.RemoveEmptyEntries).Last();
            Assert.Contains("[INFO] no fields", line);
            var suffix = line.Substring(line.IndexOf("no fields") + "no fields".Length);
            Assert.Equal(string.Empty, suffix.Trim());
        }

        [Fact]
        public void Shutdown_FlushesBufferedLinesToDisk()
        {
            CliLogger.Info("buffered line 1");
            CliLogger.Info("buffered line 2");
            CliLogger.Info("buffered line 3");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("buffered line 1", content);
            Assert.Contains("buffered line 2", content);
            Assert.Contains("buffered line 3", content);
        }

        [Fact]
        public void Shutdown_CalledMultipleTimes_DoesNotThrow()
        {
            CliLogger.Info("x");
            CliLogger.Shutdown();
            CliLogger.Shutdown();
            CliLogger.Shutdown();
        }

        [Fact]
        public void Log_AfterShutdown_ReopensFileAndAppends()
        {
            CliLogger.Info("before shutdown");
            CliLogger.Shutdown();

            CliLogger.Info("after shutdown");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("before shutdown", content);
            Assert.Contains("after shutdown", content);
        }

        [Fact]
        public void Log_AfterAnotherWriterAppended_KeepsBothLinesIntact()
        {
            var foreignLine =
                "foreign process appended this line and padded it so any stale-position "
                + "overwrite would corrupt it xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx";
            CliLogger.Info("cli line one");
            CliLogger.Shutdown();

            using (var foreign = new FileStream(TodayLogFile(), FileMode.Append,
                FileAccess.Write, FileShare.ReadWrite))
            {
                var bytes = Encoding.UTF8.GetBytes(foreignLine + Environment.NewLine);
                foreign.Write(bytes, 0, bytes.Length);
                foreign.Flush();
            }

            CliLogger.Info("cli line two");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.True(
                content.IndexOf("cli line one") < content.IndexOf(foreignLine)
                && content.IndexOf(foreignLine) < content.IndexOf("cli line two"),
                "expected cli one, the foreign line and cli two in order; the foreign "
                + "line was overwritten when the second cli write reused a stale position");
        }

        [Fact]
        public void Log_AfterRolloverOpenFails_ResumesOnceTheLockIsReleased()
        {
            MetricsCollector.Reset();
            var nextDir = Path.Combine(_tempDir, "next");
            Directory.CreateDirectory(nextDir);
            CliLogger.Info("written through the first writer");
            CliLogger.Shutdown();

            LogDirectoryField.SetValue(null, nextDir);
            using (var holder = new FileStream(TodayLogFile(), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None))
            {
                CliLogger.Info("locked line one");
                CliLogger.Info("locked line two");
                Assert.True(WaitUntil(() => LogWriteFailures() >= 2, Settle),
                    "the two lines behind the exclusive holder were not counted as failed writes");
            }

            CliLogger.Info("line after release");
            CliLogger.Shutdown();

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("[INFO] line after release", content);
            Assert.Equal(2, LogWriteFailures());
        }

        [Fact]
        public void Log_ConsecutiveWriteFailures_ReportsOnlyTheFirstUntilAWriteSucceeds()
        {
            MetricsCollector.Reset();
            var listener = new CapturingListener();
            Trace.Listeners.Add(listener);
            try
            {
                CliLogger.Info("healthy line");
                CliLogger.Shutdown();

                using (var holder = new FileStream(TodayLogFile(), FileMode.Open,
                    FileAccess.ReadWrite, FileShare.None))
                {
                    CliLogger.Info("locked line one");
                    CliLogger.Info("locked line two");
                    Assert.True(WaitUntil(() => LogWriteFailures() >= 2, Settle),
                        "the first pair behind the exclusive holder was not counted");
                }

                CliLogger.Info("line after release");
                CliLogger.Shutdown();

                using (var holder = new FileStream(TodayLogFile(), FileMode.Open,
                    FileAccess.ReadWrite, FileShare.None))
                {
                    CliLogger.Info("locked line three");
                    CliLogger.Info("locked line four");
                    Assert.True(WaitUntil(() => LogWriteFailures() >= 4, Settle),
                        "the second pair behind the exclusive holder was not counted");
                }
                CliLogger.Shutdown();

                Assert.Equal(2, listener.Lines.Count(l => l.Contains("log_write_failed")));
                Assert.Equal(4, LogWriteFailures());
            }
            finally
            {
                Trace.Listeners.Remove(listener);
            }
        }

        [Fact]
        public void Log_AfterFileMutexAbandoned_AdoptsItAndWritesTheLine()
        {
            MetricsCollector.Reset();
            using (var fileMutex = new Mutex(false, FileMutexName))
            {
                var acquired = false;
                var holder = new Thread(() => acquired = fileMutex.WaitOne(TimeSpan.FromSeconds(5)));
                holder.Start();
                Assert.True(holder.Join(TimeSpan.FromSeconds(5)));
                Assert.True(acquired);

                var write = new Thread(() => CliLogger.Info("line after an abandoned mutex"));
                write.Start();
                Assert.True(write.Join(TimeSpan.FromSeconds(2)),
                    "the log call did not return within 2 s after the file mutex was abandoned");
                CliLogger.Shutdown();
            }

            var content = File.ReadAllText(TodayLogFile());
            Assert.Contains("[INFO] line after an abandoned mutex", content);
            Assert.Equal(0, LogWriteFailures());
        }

        [Fact]
        public void Log_BehindAHeldMutex_ReturnsAtOnce_AndTheLineLandsAfterRelease()
        {
            MetricsCollector.Reset();
            var caller = new Thread(() => CliLogger.Info("line behind a held mutex"));
            var watch = Stopwatch.StartNew();
            using (var mutex = new Mutex(false, FileMutexName))
            {
                Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
                caller.Start();
                Assert.True(caller.Join(TimeSpan.FromMilliseconds(500)),
                    "the log call did not return within 500 ms behind a held mutex");
                watch.Stop();
                mutex.ReleaseMutex();
            }
            CliLogger.Shutdown();

            Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(200),
                $"Log returned after {watch.Elapsed.TotalMilliseconds:F0} ms behind a held mutex.");
            Assert.Contains("[INFO] line behind a held mutex", File.ReadAllText(TodayLogFile()));
            Assert.Equal(0, LogWriteFailures());
        }

        [Fact]
        public void Log_WhenTheQueueIsFull_BehindAHeldMutex_DropsTheOverflowAndCountsIt()
        {
            MetricsCollector.Reset();
            const int extra = 2;
            int total = CliLogger.QueueCapacity + extra;
            var watch = Stopwatch.StartNew();
            using (var mutex = new Mutex(false, FileMutexName))
            {
                Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
                try
                {
                    for (int i = 0; i < total; i++)
                        CliLogger.Info("queued line " + i);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
            watch.Stop();
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2),
                $"{total} log calls took {watch.Elapsed.TotalMilliseconds:F0} ms while the writer was blocked.");
            Assert.True(WaitUntil(() => File.Exists(TodayLogFile()) && SharedLines().Length >= CliLogger.QueueCapacity, TimeSpan.FromSeconds(15)),
                "the queued lines did not reach the file after the mutex was released.");
            CliLogger.Shutdown();

            var lines = SharedLines();
            var summary = Assert.Single(lines, l => l.Contains("[WARN] log_lines_dropped count="));
            int dropped = int.Parse(summary.Substring(summary.IndexOf("count=", StringComparison.Ordinal) + "count=".Length));
            Assert.InRange(dropped, 1, extra);
            Assert.Equal(dropped, LogWriteFailures());
            Assert.Equal(total - dropped + 1, lines.Length);
            Assert.Contains(lines, l => l.Contains("[INFO] queued line 0"));
        }

        [Fact]
        public void Log_AValueWithALineBreak_StaysOnePhysicalLine()
        {
            CliLogger.Info("multiline_value", ("error", "line one\nline two\rline three"));
            CliLogger.Shutdown();

            var lines = SharedLines();
            var line = Assert.Single(lines, l => l.Contains("[INFO] multiline_value"));
            Assert.Contains("error=\"line one\\nline two\\rline three\"", line);
        }

        [Fact]
        public void Log_AMessageWithALineBreak_StaysOnePhysicalLine()
        {
            CliLogger.Info("event one\nevent two\tevent three");
            CliLogger.Shutdown();

            var lines = SharedLines();
            var line = Assert.Single(lines, l => l.Contains("event one"));
            Assert.Contains("[INFO] event one\\nevent two\\tevent three", line);
        }

        [Fact]
        public void Log_AValueWithQuoteOrBackslash_IsQuotedAndEscaped()
        {
            CliLogger.Info("escaping", ("path", "C:\\temp\\a \"quoted\" b"));
            CliLogger.Shutdown();

            var lines = SharedLines();
            var line = Assert.Single(lines, l => l.Contains("[INFO] escaping"));
            Assert.Contains("path=\"C:\\\\temp\\\\a \\\"quoted\\\" b\"", line);
        }

        [Fact]
        public void Log_APlainTokenValue_StaysUnquoted()
        {
            CliLogger.Info("plain", ("id", "abc123"), ("count", 7));
            CliLogger.Shutdown();

            var lines = SharedLines();
            var line = Assert.Single(lines, l => l.Contains("[INFO] plain"));
            Assert.Contains("id=abc123 count=7", line);
        }

        [Fact]
        public void Shutdown_FromTwoThreadsBehindAHeldMutex_BothReturnAfterTheRelease()
        {
            CliLogger.Info("queued before two shutdowns");
            using (var mutex = new Mutex(false, FileMutexName))
            {
                Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
                var first = new Thread(CliLogger.Shutdown);
                var second = new Thread(CliLogger.Shutdown);
                first.Start();
                second.Start();
                Thread.Sleep(100);
                mutex.ReleaseMutex();
                Assert.True(first.Join(Settle) && second.Join(Settle),
                    "a Shutdown call did not return after the mutex was released");
            }

            Assert.Contains("[INFO] queued before two shutdowns", File.ReadAllText(TodayLogFile()));
        }

        [Fact]
        public void Log_WithoutShutdown_TheWriterThreadWritesTheLine()
        {
            CliLogger.Info("written by the writer thread");

            Assert.True(WaitUntil(() => File.Exists(TodayLogFile())
                && SharedLines().Any(l => l.Contains("[INFO] written by the writer thread")), Settle),
                "the line did not reach the file without a Shutdown.");
        }

        [Fact]
        public void Log_AfterATornLastLine_StartsANewLine()
        {
            File.WriteAllBytes(TodayLogFile(), Encoding.UTF8.GetBytes("torn fragment without a line break"));

            CliLogger.Info("the line after the fragment");
            CliLogger.Shutdown();

            var lines = SharedLines();
            Assert.Equal("torn fragment without a line break", lines[0]);
            Assert.Contains("[INFO] the line after the fragment", lines[1]);
        }

        [Fact]
        public void Log_WritesNoByteOrderMark()
        {
            CliLogger.Info("the first line of a fresh file");
            CliLogger.Shutdown();

            var bytes = File.ReadAllBytes(TodayLogFile());
            Assert.Equal((byte)'[', bytes[0]);
        }

        [Fact]
        public void FirstWriteOfADay_PurgesDayFilesOlderThanThirtyDays()
        {
            var old = Path.Combine(_tempDir, "cli_bridge_" + DateTime.Today.AddDays(-31).ToString("yyyy-MM-dd") + ".log");
            var kept = Path.Combine(_tempDir, "cli_bridge_" + DateTime.Today.AddDays(-30).ToString("yyyy-MM-dd") + ".log");
            File.WriteAllText(old, "old");
            File.WriteAllText(kept, "kept");

            CliLogger.Info("the first line of today");
            CliLogger.Shutdown();

            Assert.False(File.Exists(old));
            Assert.True(File.Exists(kept));
            Assert.True(File.Exists(TodayLogFile()));
        }

        [Fact]
        public async Task Info_FromTwoThreads_KeepsEachLinesFieldsIntact()
        {
            const string message = "concurrent_fields";
            const string firstFields = "a_one=1 a_two=2 a_three=3";
            const string secondFields = "b_one=x b_two=y b_three=z";
            const int linesPerThread = 2000;

            await Task.WhenAll(
                Task.Run(() => LogRepeatedly(message, linesPerThread,
                    ("a_one", 1), ("a_two", 2), ("a_three", 3))),
                Task.Run(() => LogRepeatedly(message, linesPerThread,
                    ("b_one", "x"), ("b_two", "y"), ("b_three", "z"))));
            CliLogger.Shutdown();

            var lines = File.ReadAllLines(TodayLogFile());
            Assert.Equal(2 * linesPerThread, lines.Length);
            Assert.All(lines, line => Assert.Matches(
                @"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}\] \[INFO\] " + message + " ("
                + firstFields + "|" + secondFields + ")$", line));
            Assert.Equal(linesPerThread, lines.Count(l => l.EndsWith(" " + firstFields)));
        }

        [Fact]
        public void LogLine_PrefixedWithTimestampAndLevel()
        {
            CliLogger.Info("timestamped");
            CliLogger.Shutdown();

            var line = File.ReadAllLines(TodayLogFile())
                .First(l => l.Contains("timestamped"));
            Assert.StartsWith("[", line);
            Assert.Contains("] [INFO] ", line);
        }

        [Fact]
        public void EnsureWriter_OnTheSameDay_WritesEveryLineToTheOneDayFile()
        {
            CliLogger.Info("first line");
            CliLogger.Info("second line");
            CliLogger.Shutdown();

            var files = Directory.GetFiles(_tempDir, "cli_bridge_*.log");
            Assert.Single(files);
            var content = File.ReadAllText(files[0]);
            Assert.Contains("[INFO] first line", content);
            Assert.Contains("[INFO] second line", content);
        }

        [Fact]
        public void LogDirectory_IsolatedFromProductionPath()
        {
            var productionPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RevitCliBridge", "Logs");
            Assert.NotEqual(productionPath, CliLogger.LogDirectory);
        }

        private sealed class CapturingListener : TraceListener
        {
            public readonly List<string> Lines = new List<string>();

            public override void Write(string? message) { }

            public override void WriteLine(string? message) => Lines.Add(message ?? string.Empty);
        }
    }
}
