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
    /// Tests for <see cref="CliLogger"/> — the structured, daily-rotated,
    /// buffered file logger. CliLogger was previously untested despite being
    /// the bridge's sole observability surface; these tests cover log line
    /// formatting, structured field rendering, daily rollover, Shutdown
    /// flushing, the LogDirectory path contract, and recovery from a log
    /// file another process holds exclusive. A directory switch stands in
    /// for the day rolling over, the one path that drops a live writer and
    /// then opens the file.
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
            ResetCliLoggerState(null);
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
            JObject.Parse(JsonConvert.SerializeObject(MetricsCollector.GetSnapshot()))
                ["log_write_failures"]!.Value<long>();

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

            LogDirectoryField.SetValue(null, nextDir);
            using (var holder = new FileStream(TodayLogFile(), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None))
            {
                CliLogger.Info("locked line one");
                CliLogger.Info("locked line two");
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
                }

                CliLogger.Info("line after release");
                CliLogger.Shutdown();

                using (var holder = new FileStream(TodayLogFile(), FileMode.Open,
                    FileAccess.ReadWrite, FileShare.None))
                {
                    CliLogger.Info("locked line three");
                    CliLogger.Info("locked line four");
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
        public void Log_BehindAHeldMutex_DropsTheLineWithinHalfASecond()
        {
            MetricsCollector.Reset();
            using (var mutex = new Mutex(false, FileMutexName))
            {
                Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));

                var write = new Thread(() => CliLogger.Info("line behind a held mutex"));
                write.Start();
                Assert.True(write.Join(TimeSpan.FromMilliseconds(500)),
                    "the log call did not return within 500 ms behind a held mutex");
                mutex.ReleaseMutex();
            }
            CliLogger.Shutdown();

            if (File.Exists(TodayLogFile()))
                Assert.DoesNotContain("line behind a held mutex", File.ReadAllText(TodayLogFile()));
            Assert.Equal(1, LogWriteFailures());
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
        public void EnsureWriter_OnSameDay_ReusesExistingWriter()
        {
            CliLogger.Info("first line");
            var firstFile = (string?)CurrentLogFileField.GetValue(null);
            CliLogger.Info("second line");
            var secondFile = (string?)CurrentLogFileField.GetValue(null);

            Assert.NotNull(firstFile);
            Assert.Equal(firstFile, secondFile);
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
