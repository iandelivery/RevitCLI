using System.Linq;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Hosting;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class MetricsCollectorTests
    {
        private static JObject Snapshot(int activeTasks) =>
            JObject.FromObject(MetricsCollector.GetSnapshot(activeTasks));

        [Fact]
        public void Snapshot_ReportsTheRunningCountTheCallerPasses()
        {
            Assert.Equal(0, (int)Snapshot(0)["active_tasks"]!);
            Assert.Equal(1, (int)Snapshot(1)["active_tasks"]!);
        }

        [Fact]
        public void Snapshot_KeepsItsKeysInOrder()
        {
            var keys = Snapshot(0).Properties().Select(p => p.Name).ToArray();

            Assert.Equal(
                new[]
                {
                    "uptime_seconds", "total_commands", "total_errors", "avg_duration_ms", "active_tasks",
                    "finalization_failures", "log_write_failures", "journal_write_failures", "by_command"
                },
                keys);
        }
    }
}
