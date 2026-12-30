using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Wall time of one log line behind a held log mutex and with a free
    /// one, as the bridge's threads pay it. The class runs in the
    /// <c>StaticStateSerial</c> collection and redirects the
    /// <see cref="CliLogger"/> folder to itself, so the mutex it holds is
    /// the one the logger waits for and no sibling test host derives it.
    /// </summary>
    [Collection("StaticStateSerial")]
    public sealed class CliLoggerPerfTests : IDisposable
    {
        private const int Samples = 15;
        private static readonly TimeSpan HalfASecond = TimeSpan.FromMilliseconds(500);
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
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, null);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_Log_BehindAHeldMutex_MedianUnderHalfASecond()
        {
            using var mutex = new Mutex(false, CliLogger.MutexName);
            Assert.True(mutex.WaitOne(TimeSpan.FromSeconds(5)));
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
                samples.Add(Sample(() => CliLogger.Info("perf held line " + i)));
            mutex.ReleaseMutex();

            double median = Report("P2-a", samples);
            Assert.True(median < HalfASecond.TotalMilliseconds, $"Log median {median:F0} ms behind a held mutex.");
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

            Report("P2-b", samples);
        }

        private static double Sample(Action log)
        {
            var thread = new Thread(() => log());
            var watch = Stopwatch.StartNew();
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "the log call did not return within 15 s");
            watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }

        private double Report(string box, List<double> samples)
        {
            samples.Sort();
            double median = samples[Samples / 2];
            _output.WriteLine($"{box} Log: median {median:F1} ms; min {samples[0]:F1}; max {samples[Samples - 1]:F1}");
            return median;
        }
    }
}
