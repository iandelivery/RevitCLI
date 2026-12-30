using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using RevitCliBridge.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Wall time of one journal write behind a held mutex and with a free
    /// mutex, per journal, as the bridge's threads pay it. The class runs
    /// in the <c>StaticStateSerial</c> collection so no other test loads
    /// the disk or the CPU during a sample, and it redirects the
    /// <see cref="CliLogger"/> folder to itself for the lines the held
    /// mutex makes the journals log.
    /// </summary>
    [Collection("StaticStateSerial")]
    public sealed class JournalPerfTests : IDisposable
    {
        private const int Samples = 15;
        private static readonly TimeSpan ArrivalFloor = TimeSpan.FromMilliseconds(4500);
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly ITestOutputHelper _output;
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "revit-cli-journal-perf-" + Guid.NewGuid().ToString("N"));

        public JournalPerfTests(ITestOutputHelper output)
        {
            _output = output;
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, _directory);
            CliLogger.Info("journal perf test warm-up");
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            LogDirectoryField.SetValue(null, null);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Trait("Category", "Perf")]
        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void Perf_Append_BehindAHeldMutex_MedianUnderHalfASecond(Journal journal)
        {
            string folder = Path.Combine(_directory, journal.ToString());
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
                samples.Add(Journals.HoldBehind(Journals.MutexName(journal, folder), () => Journals.Write(journal, folder, "t" + i)).Elapsed.TotalMilliseconds);

            double median = Report("P1-a", journal.ToString(), samples);
            Assert.True(median < Journals.HalfASecond.TotalMilliseconds, $"{journal} Append median {median:F0} ms behind a held mutex.");
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_ArrivalLine_BehindAHeldMutex_MedianAtLeastFourAndAHalfSeconds()
        {
            var ledger = new OperationLedger(Path.Combine(_directory, "Operations"));
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
                samples.Add(Journals.HoldBehind(ledger.MutexName, () => ledger.Append(OperationLine.Accepted("t" + i, null, "ping"))).Elapsed.TotalMilliseconds);

            double median = Report("P1-a", "Operations arrival line", samples);
            Assert.True(median >= ArrivalFloor.TotalMilliseconds, $"The arrival line median {median:F0} ms behind a held mutex is under {ArrivalFloor.TotalMilliseconds:F0} ms.");
        }

        [Trait("Category", "Perf")]
        [Theory]
        [InlineData(Journal.Decisions)]
        [InlineData(Journal.Failures)]
        [InlineData(Journal.Operations)]
        public void Perf_Append_WithAFreeMutex_MedianPerJournal(Journal journal)
        {
            string folder = Path.Combine(_directory, journal.ToString());
            Journals.Write(journal, folder, "warm");
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
            {
                var watch = Stopwatch.StartNew();
                Journals.Write(journal, folder, "t" + i);
                watch.Stop();
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }

            Report("P1-b", journal.ToString(), samples);
        }

        private double Report(string box, string series, List<double> samples)
        {
            samples.Sort();
            double median = samples[Samples / 2];
            _output.WriteLine($"{box} {series}: median {median:F1} ms; min {samples[0]:F1}; max {samples[Samples - 1]:F1}");
            return median;
        }
    }
}
