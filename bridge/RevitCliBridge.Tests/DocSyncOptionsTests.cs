using System.Collections.Generic;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class DocSyncOptionsTests
    {
        [Fact]
        public void FromParameters_NoFlags_TakesTheSchemaDefaults()
        {
            var options = DocSyncOptions.FromParameters(new Dictionary<string, object>());

            Assert.False(options.Compact);
            Assert.True(options.SaveLocalBefore);
        }

        [Fact]
        public void FromParameters_CompactTrue_IsRead()
        {
            var options = DocSyncOptions.FromParameters(
                new Dictionary<string, object> { ["compact"] = true });

            Assert.True(options.Compact);
        }

        [Fact]
        public void FromParameters_SaveLocalBeforeFalse_IsRead()
        {
            var options = DocSyncOptions.FromParameters(
                new Dictionary<string, object> { ["save_local_before"] = false });

            Assert.False(options.SaveLocalBefore);
        }

        [Fact]
        public void FromParameters_NullFlags_TakeTheSchemaDefaults()
        {
            var options = DocSyncOptions.FromParameters(
                new Dictionary<string, object> { ["compact"] = null!, ["save_local_before"] = null! });

            Assert.False(options.Compact);
            Assert.True(options.SaveLocalBefore);
        }
    }
}
