using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Hosting;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Wall time of one log call behind a held log mutex and with a free
    /// one, and the lines per second four logging threads sustain, as the
    /// bridge's threads pay them. The class runs in the
    /// <c>StaticStateSerial</c> collection and redirects the
    /// <see cref="CliLogger"/> folder to itself, so the mutex it holds is
    /// the one the writer waits for and no sibling test host derives it.
    /// </summary>
    [Collection("StaticStateSerial")]
    public sealed class CliLoggerPerfTests : IDisposable
    {
        private const int Samples = 15;
        private const int ThroughputRuns = 5;
        private const int Threads = 4;
        private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan FiveMilliseconds = TimeSpan.FromMilliseconds(5);
        private static readonly TimeSpan FifteenSeconds = TimeSpan.FromSeconds(15);
        private const double ThroughputFloor = 1000;
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly ITestOutputHelper _output;
        private readonly string _directory = Path.Combine(Path.GetTempPath(),
            "revit-cli-log-perf-" + Guid.NewGuid().ToString("N"));

        public CliLoggerPerfTests(ITestOutputHelper output)
        {
            _output = output;
            CliLogger.Shutdown();
            Directory.CreateDirectory(_directory);
            LogDirectoryField.SetValue(null, _directory);
            CliLogger.Info("log perf test warm-up");
            CliLogger.Shutdown();
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            TestLogFolder.Reset();
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_Log_BehindAHeldMutex_ReturnsAtOnce_MedianUnderFiveMilliseconds()
        {
            using var mutex = new Mutex(false, CliLogger.MutexName);
            Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
                samples.Add(Sample(() => CliLogger.Info("perf held line " + i)));
            mutex.ReleaseMutex();
            CliLogger.Shutdown();

            double median = Report("P3-a", samples);
            Assert.True(median < FiveMilliseconds.TotalMilliseconds, $"Log median {median:F2} ms behind a held mutex.");
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_Log_WithAFreeMutex_Median()
        {
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
            {
                var watch = Stopwatch.StartNew();
                CliLogger.Info("perf free line " + i);
                watch.Stop();
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }
            CliLogger.Shutdown();

            Report("P2-b", samples);
        }

        [Trait("Category", "Perf")]
        [Fact]
        public async Task Perf_FourThreads_WithAFreeMutex_SustainTheWrittenThroughputFloor()
        {
            MetricsCollector.Reset();
            var runs = new List<double>(ThroughputRuns);
            int writtenBefore = CountLines();
            long failuresBefore = LogWriteFailures();
            for (int run = 0; run < ThroughputRuns; run++)
            {
                long attempted = 0;
                var watch = Stopwatch.StartNew();
                var tasks = new Task[Threads];
                for (int t = 0; t < Threads; t++)
                {
                    tasks[t] = Task.Run(() =>
                    {
                        long mine = 0;
                        while (watch.Elapsed < Window)
                        {
                            CliLogger.Info("perf throughput line " + mine);
                            mine++;
                        }
                        Interlocked.Add(ref attempted, mine);
                    });
                }
                await Task.WhenAll(tasks);
                CliLogger.Shutdown();
                watch.Stop();

                int written = CountLines() - writtenBefore;
                writtenBefore += written;
                long failures = LogWriteFailures();
                Assert.Equal(attempted - written, failures - failuresBefore);
                failuresBefore = failures;
                runs.Add(written / watch.Elapsed.TotalSeconds);
            }

            runs.Sort();
            double median = runs[ThroughputRuns / 2];
            _output.WriteLine($"P3-b four threads, {Window.TotalMilliseconds:F0} ms windows plus the drain, {ThroughputRuns} runs: median {median:F0} written lines/s; min {runs[0]:F0}; max {runs[ThroughputRuns - 1]:F0}");
            Assert.True(median >= ThroughputFloor, $"{Threads} logging threads sustained {median:F0} written lines/s.");
        }

        private int CountLines() =>
            File.ReadAllLines(Directory.GetFiles(_directory, "cli_bridge_*.log").Single())
                .Count(l => !l.Contains("[WARN] log_lines_dropped"));

        private static long LogWriteFailures() =>
            JObject.Parse(JsonConvert.SerializeObject(MetricsCollector.GetSnapshot(0)))["log_write_failures"]!.Value<long>();

        private static double Sample(Action log)
        {
            var thread = new Thread(() => log());
            var watch = Stopwatch.StartNew();
            thread.Start();
            Assert.True(thread.Join(FifteenSeconds), "the log call did not return within 15 s");
            watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }

        private double Report(string box, List<double> samples)
        {
            samples.Sort();
            double median = samples[Samples / 2];
            _output.WriteLine($"{box} Log: median {median:F2} ms; min {samples[0]:F2}; max {samples[Samples - 1]:F2}");
            return median;
        }
    }
}
