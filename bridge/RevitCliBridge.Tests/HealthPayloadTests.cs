using System.Linq;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Transport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class HealthPayloadTests
    {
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
            var host = new System.Collections.Generic.Dictionary<string, object?> { ["ui_state"] = "waiting_for_user" };
            var decision = new { decision_id = "d_1", kind = "dialog", task_id = "t1", expires_at = "2026-12-21T00:05:00.0000000+08:00" };

            var payload = JObject.FromObject(HealthPayload.WithHost(host, 1, decision, readOnly: false));

            Assert.Equal(new[] { "status", "timestamp", "read_only", "host", "pending_decisions", "decision" },
                payload.Properties().Select(p => p.Name));
            Assert.False((bool)payload["read_only"]!);
            Assert.Equal("waiting_for_user", (string)payload["host"]!["ui_state"]!);
            Assert.Equal(1, (int)payload["pending_decisions"]!);
            Assert.Equal("d_1", (string)payload["decision"]!["decision_id"]!);
        }

        [Fact]
        public void WithHost_KeepsAStoppingBridgeAsNullHost_AndStillNamesTheCount()
        {
            var payload = JObject.FromObject(HealthPayload.WithHost(null, 0, null, readOnly: false));

            Assert.Equal(6, payload.Count);
            Assert.Equal(JTokenType.Null, payload["host"]!.Type);
            Assert.Equal(0, (int)payload["pending_decisions"]!);
            Assert.Equal(JTokenType.Null, payload["decision"]!.Type);
        }
    }
}
