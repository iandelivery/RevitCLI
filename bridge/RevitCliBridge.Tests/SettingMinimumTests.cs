using System;
using RevitCliBridge.Models;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class SettingMinimumTests
    {
        [Fact]
        public void EveryMinimumSetting_IsDeclaredInTheTable()
        {
            foreach (var row in CliBridgeConfigLoader.Minimums)
                Assert.Equal(row.Minimum, Settings.Find(row.Key)?.Minimum ?? long.MinValue);
        }

        [Theory]
        [InlineData("default_timeout_seconds", 1L)]
        [InlineData("max_command_queue_size", 1L)]
        [InlineData("task_retention_seconds", 1L)]
        [InlineData("hang_threshold_seconds", 1L)]
        [InlineData("dialog_wait_seconds", 0L)]
        [InlineData("decision_ttl_seconds", 1L)]
        [InlineData("port", 1L)]
        public void EachSetting_CarriesItsMinimum(string key, long minimum)
        {
            Assert.Equal(minimum, Settings.Find(key)?.Minimum);
        }

        [Fact]
        public void Loader_RefusesAValueOneBelowTheMinimum_WithANamedError()
        {
            foreach (var row in CliBridgeConfigLoader.Minimums)
            {
                var config = new CliBridgeConfig();
                row.Set(config, row.Minimum - 1);

                var error = Assert.Throws<ArgumentException>(
                    () => CliBridgeConfigLoader.RefuseBelowMinimum(config));

                Assert.Contains($"'{row.Key}'", error.Message);
                Assert.Contains($"{row.Minimum - 1}", error.Message);
                Assert.Equal(row.Key, error.ParamName);
            }
        }

        [Fact]
        public void Loader_AcceptsValuesAtTheirMinimums()
        {
            var config = new CliBridgeConfig();
            foreach (var row in CliBridgeConfigLoader.Minimums)
                row.Set(config, row.Minimum);
            CliBridgeConfigLoader.RefuseBelowMinimum(config);
        }
    }
}
