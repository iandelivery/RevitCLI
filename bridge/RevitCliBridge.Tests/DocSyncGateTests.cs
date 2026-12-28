using System.Collections.Generic;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DocSyncGateTests
    {
        private static QueuedCommand Sync(Dictionary<string, object> parameters) =>
            new() { TaskId = "t1", Command = "doc_sync", Parameters = parameters };

        private static bool Destructive(QueuedCommand command) =>
            ParameterReader.GetBoolOrNull(command.Parameters as Dictionary<string, object>, "compact") == true ||
            ParameterReader.GetBoolOrNull(command.Parameters as Dictionary<string, object>, "relinquish") == true;

        [Fact]
        public void Destructive_EmptyParameters_IsFalse()
        {
            Assert.False(Destructive(Sync(new Dictionary<string, object>())));
        }

        [Fact]
        public void Destructive_NullParameters_IsFalse()
        {
            var command = new QueuedCommand { TaskId = "t1", Command = "doc_sync" };
            Assert.False(Destructive(command));
        }

        [Fact]
        public void Destructive_Compact_IsTrue()
        {
            Assert.True(Destructive(Sync(new Dictionary<string, object> { ["compact"] = true })));
        }

        [Fact]
        public void Destructive_Relinquish_IsTrue()
        {
            Assert.True(Destructive(Sync(new Dictionary<string, object> { ["relinquish"] = true })));
        }

        [Fact]
        public void Destructive_CompactAndRelinquish_IsTrue()
        {
            Assert.True(Destructive(Sync(new Dictionary<string, object> { ["compact"] = true, ["relinquish"] = true })));
        }

        [Fact]
        public void Destructive_SaveLocalFlagsAlone_IsFalse()
        {
            Assert.False(Destructive(Sync(new Dictionary<string, object> { ["save_local_before"] = true })));
            Assert.False(Destructive(Sync(new Dictionary<string, object> { ["save_local_after"] = true })));
        }

        [Fact]
        public void Destructive_BothFlagsFalse_IsFalse()
        {
            Assert.False(Destructive(Sync(new Dictionary<string, object> { ["compact"] = false, ["relinquish"] = false })));
        }
    }
}
