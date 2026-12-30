using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Hosting;
using RevitCliBridge.Transport;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    [Collection("StaticStateSerial")]
    public sealed class HealthPayloadTests
    {
        private const int Samples = 15;
        private static readonly string DataDir = Path.Combine(Path.GetTempPath(), "revit-cli-health-data");
        private static readonly string LogDir = Path.Combine(Path.GetTempPath(), "revit-cli-health-logs");

        private readonly ITestOutputHelper _output;

        public HealthPayloadTests(ITestOutputHelper output) => _output = output;

        [Fact]
        public void Liveness_CarriesStatusTimestampAndTheLock_Alone()
        {
            var payload = JObject.FromObject(HealthPayload.Liveness(readOnly: true));

            Assert.Equal(new[] { "status", "timestamp", "read_only" }, payload.Properties().Select(p => p.Name));
            Assert.Equal("ok", (string)payload["status"]!);
            Assert.True((bool)payload["read_only"]!);
        }

        [Fact]
        public void WithHost_AddsTheHostTheCountAndTheOldestDecision_InThatOrder()
        {
            var host = new Dictionary<string, object?> { ["ui_state"] = "waiting_for_user" };
            var decision = new { decision_id = "d_1", kind = "dialog", task_id = "t1", expires_at = "2026-12-21T00:05:00.0000000+08:00" };

            var payload = JObject.FromObject(HealthPayload.WithHost(host, 1, decision, DataDir, LogDir, (0, 0, 0, 0), readOnly: false));

            Assert.Equal(new[] { "status", "timestamp", "read_only", "host", "pending_decisions", "decision", "journals" },
                payload.Properties().Select(p => p.Name));
            Assert.False((bool)payload["read_only"]!);
            Assert.Equal("waiting_for_user", (string)payload["host"]!["ui_state"]!);
            Assert.Equal(1, (int)payload["pending_decisions"]!);
            Assert.Equal("d_1", (string)payload["decision"]!["decision_id"]!);
        }

        [Fact]
        public void WithHost_KeepsAStoppingBridgeAsNullHost_AndStillNamesTheCount()
        {
            var payload = JObject.FromObject(HealthPayload.WithHost(null, 0, null, DataDir, LogDir, (0, 0, 0, 0), readOnly: false));

            Assert.Equal(7, payload.Count);
            Assert.Equal(JTokenType.Null, payload["host"]!.Type);
            Assert.Equal(0, (int)payload["pending_decisions"]!);
            Assert.Equal(JTokenType.Null, payload["decision"]!.Type);
        }

        [Fact]
        public void WithHost_CarriesJournalsWithTheFoldersAndTheFourCounters_AndLivenessCarriesNone()
        {
            var host = new Dictionary<string, object?> { ["ui_state"] = "idle" };

            var payload = JObject.FromObject(HealthPayload.WithHost(host, 0, null, DataDir, LogDir, (0, 0, 0, 0), readOnly: false));
            var journals = (JObject?)payload["journals"];

            Assert.NotNull(journals);
            Assert.Equal(new[] { "data_dir", "log_dir", "write_failures" }, journals!.Properties().Select(p => p.Name));
            Assert.Equal(DataDir, (string)journals["data_dir"]!);
            Assert.Equal(LogDir, (string)journals["log_dir"]!);
            var writeFailures = (JObject?)journals["write_failures"];
            Assert.NotNull(writeFailures);
            Assert.Equal(new[] { "decisions", "failures", "operations", "log" },
                writeFailures!.Properties().Select(p => p.Name));
            Assert.Null(JObject.FromObject(HealthPayload.Liveness(readOnly: false))["journals"]);
        }

        [Fact]
        public void WithHost_CountsOneJournalLossAndOneLogLoss_WithTheOtherCountersAtZero()
        {
            MetricsCollector.Reset();
            MetricsCollector.RecordJournalWriteFailure("Failures");
            MetricsCollector.RecordLogWriteFailure();

            var payload = JObject.FromObject(HealthPayload.WithHost(null, 0, null, DataDir, LogDir,
                MetricsCollector.WriteFailureCounts(), readOnly: false));
            var writeFailures = (JObject?)payload["journals"]?["write_failures"];

            Assert.NotNull(writeFailures);
            Assert.Equal(0, (int)writeFailures!["decisions"]!);
            Assert.Equal(1, (int)writeFailures["failures"]!);
            Assert.Equal(0, (int)writeFailures["operations"]!);
            Assert.Equal(1, (int)writeFailures["log"]!);
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_WithHost_MedianUnderAMillisecond()
        {
            var host = new Dictionary<string, object?> { ["ui_state"] = "waiting_for_user" };
            var decision = new { decision_id = "d_1", kind = "dialog", task_id = "t1", expires_at = "2026-12-21T00:05:00.0000000+08:00" };
            var samples = new List<double>(Samples);
            for (int i = 0; i < Samples; i++)
            {
                var watch = Stopwatch.StartNew();
                var payload = HealthPayload.WithHost(host, 1, decision, DataDir, LogDir,
                    MetricsCollector.WriteFailureCounts(), readOnly: false);
                watch.Stop();
                Assert.Equal(7, payload.Count);
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }

            samples.Sort();
            double median = samples[Samples / 2];
            _output.WriteLine($"P8-a WithHost: median {median:F3} ms; min {samples[0]:F3}; max {samples[Samples - 1]:F3}");
            Assert.True(median < 1.0, $"WithHost median {median:F3} ms is not under 1 ms.");
        }
    }
}
