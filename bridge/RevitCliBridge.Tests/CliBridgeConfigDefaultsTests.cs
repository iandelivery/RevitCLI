using System;
using RevitCliBridge.Models;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for <see cref="CliBridgeConfig"/>'s constructor defaults and
    /// JSON-mapped field names. Defaults are a security- and
    /// resource-critical contract: the bridge relies on sane
    /// <c>TimeoutSeconds</c>, <c>MaxCommandQueueSize</c>,
    /// <c>MaxRequestBodySizeBytes</c>, and <c>AllowUnsignedPlugins</c>
    /// values when the config file omits them.
    /// </summary>
    public class CliBridgeConfigDefaultsTests
    {
        [Fact]
        public void Constructor_Enabled_DefaultsTrue()
        {
            Assert.True(new CliBridgeConfig().Enabled);
        }

        [Fact]
        public void Constructor_Port_DefaultsToFiveThousand()
        {
            Assert.Equal(5000, new CliBridgeConfig().Port);
        }

        [Fact]
        public void Constructor_TimeoutSeconds_DefaultsTo180()
        {
            Assert.Equal(180, new CliBridgeConfig().TimeoutSeconds);
        }

        [Fact]
        public void Constructor_MaxCommandQueueSize_DefaultsTo100()
        {
            Assert.Equal(100, new CliBridgeConfig().MaxCommandQueueSize);
        }

        [Fact]
        public void Constructor_AllowRawExecution_DefaultsToTrue()
        {
            Assert.True(new CliBridgeConfig().AllowRawExecution);
        }

        [Fact]
        public void Constructor_ReadOnly_DefaultsToFalse()
        {
            Assert.False(new CliBridgeConfig().ReadOnly);

            var round = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"read_only\": true}");
            Assert.NotNull(round);
            Assert.True(round!.ReadOnly);
        }

        [Fact]
        public void Constructor_RequireExpectedDocument_DefaultsToFalse()
        {
            Assert.False(new CliBridgeConfig().RequireExpectedDocument);

            var round = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"require_expected_document\": true}");
            Assert.NotNull(round);
            Assert.True(round!.RequireExpectedDocument);
        }

        [Fact]
        public void Constructor_AutoPort_DefaultsToTrue()
        {
            Assert.True(new CliBridgeConfig().AutoPort);
        }

        [Fact]
        public void Constructor_WarningPolicy_DefaultsToSuppress()
        {
            Assert.Equal("suppress", new CliBridgeConfig().WarningPolicy);
            Assert.False(new CliBridgeConfig().RollbackOnFailures);

            var round = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"warning_policy\": \"rollback\"}");
            Assert.NotNull(round);
            Assert.Equal("rollback", round!.WarningPolicy);
            Assert.True(round.RollbackOnFailures);
        }

        [Theory]
        [InlineData("rollback")]
        [InlineData("Rollback")]
        [InlineData("ROLLBACK")]
        public void ValidateWarningPolicy_KeepsRollbackInAnyCase(string policy)
        {
            var config = new CliBridgeConfig { WarningPolicy = policy };

            CliBridgeConfigLoader.ValidateWarningPolicy(config);

            Assert.Equal(policy, config.WarningPolicy);
            Assert.True(config.RollbackOnFailures);
        }

        [Theory]
        [InlineData("strict")]
        [InlineData(" roll back ")]
        [InlineData("rollbak")]
        public void ValidateWarningPolicy_MisspelledValue_ResolvesToRollback(string policy)
        {
            var config = new CliBridgeConfig { WarningPolicy = policy };

            CliBridgeConfigLoader.ValidateWarningPolicy(config);

            Assert.Equal("rollback", config.WarningPolicy);
            Assert.True(config.RollbackOnFailures);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void ValidateWarningPolicy_BlankValue_IsTheDefault(string? policy)
        {
            var config = new CliBridgeConfig { WarningPolicy = policy! };

            CliBridgeConfigLoader.ValidateWarningPolicy(config);

            Assert.Equal("suppress", config.WarningPolicy);
            Assert.False(config.RollbackOnFailures);
        }

        [Fact]
        public void ValidateWarningPolicy_KeepsSuppress()
        {
            var config = new CliBridgeConfig { WarningPolicy = "Suppress" };

            CliBridgeConfigLoader.ValidateWarningPolicy(config);

            Assert.Equal("Suppress", config.WarningPolicy);
            Assert.False(config.RollbackOnFailures);
        }

        [Fact]
        public void WarningPolicy_AbsentOrNullInJson_StaysSuppress()
        {
            var absent = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"port\": 5000}");
            var nullKey = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"warning_policy\": null}");
            Assert.NotNull(absent);
            Assert.NotNull(nullKey);

            CliBridgeConfigLoader.ValidateWarningPolicy(nullKey!);

            Assert.Equal("suppress", absent!.WarningPolicy);
            Assert.Equal("suppress", nullKey!.WarningPolicy);
        }

        [Fact]
        public void WarningPolicy_RoundTripsUnderItsJsonKeyWithoutTheDerivedFlag()
        {
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(
                new CliBridgeConfig { WarningPolicy = "rollback" });

            Assert.Contains("\"warning_policy\":\"rollback\"", json);
            Assert.DoesNotContain("RollbackOnFailures", json);
            Assert.DoesNotContain("rollback_on_failures", json);
        }

        [Fact]
        public void Constructor_MaxRequestBodySizeBytes_DefaultsToTenMiB()
        {
            Assert.Equal(10L * 1024 * 1024, new CliBridgeConfig().MaxRequestBodySizeBytes);
        }

        [Fact]
        public void Constructor_MaxPageSizeBytes_DefaultsToFourMiB()
        {
            Assert.Equal(4L * 1024 * 1024, new CliBridgeConfig().MaxPageSizeBytes);

            var round = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"max_page_size_bytes\": 2048}");
            Assert.NotNull(round);
            Assert.Equal(2048, round!.MaxPageSizeBytes);
        }

        [Theory]
        [InlineData("{\"max_page_size_bytes\": 0}")]
        [InlineData("{\"max_page_size_bytes\": -1}")]
        public void ValidateSizeLimits_NonPositiveMaxPageSizeBytes_FallsBackToFourMiB(string json)
        {
            var config = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>(json);
            Assert.NotNull(config);
            Assert.True(config!.MaxPageSizeBytes <= 0);

            CliBridgeConfigLoader.ValidateSizeLimits(config);

            Assert.Equal(4L * 1024 * 1024, config.MaxPageSizeBytes);
            Assert.Equal(10L * 1024 * 1024, config.MaxRequestBodySizeBytes);
        }

        [Theory]
        [InlineData("{\"max_request_body_size_bytes\": 0}")]
        [InlineData("{\"max_request_body_size_bytes\": -1}")]
        public void ValidateSizeLimits_NonPositiveMaxRequestBodySizeBytes_FallsBackToTenMiB(string json)
        {
            var config = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>(json);
            Assert.NotNull(config);
            Assert.True(config!.MaxRequestBodySizeBytes <= 0);

            CliBridgeConfigLoader.ValidateSizeLimits(config);

            Assert.Equal(10L * 1024 * 1024, config.MaxRequestBodySizeBytes);
            Assert.Equal(4L * 1024 * 1024, config.MaxPageSizeBytes);
        }

        [Fact]
        public void ValidateSizeLimits_KeepsAPositiveValueOfOne()
        {
            var config = new CliBridgeConfig { MaxPageSizeBytes = 1, MaxRequestBodySizeBytes = 1 };

            CliBridgeConfigLoader.ValidateSizeLimits(config);

            Assert.Equal(1, config.MaxPageSizeBytes);
            Assert.Equal(1, config.MaxRequestBodySizeBytes);
        }

        [Fact]
        public void Constructor_HangThresholdSeconds_DefaultsToOneMinute()
        {
            Assert.Equal(60, new CliBridgeConfig().HangThresholdSeconds);

            var round = Newtonsoft.Json.JsonConvert.DeserializeObject<CliBridgeConfig>("{\"hang_threshold_seconds\": 5}");
            Assert.NotNull(round);
            Assert.Equal(5, round!.HangThresholdSeconds);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void RefuseBelowMinimum_NonPositiveHangThreshold_ThrowsWithTheNamedError(int value)
        {
            var config = new CliBridgeConfig { HangThresholdSeconds = value };

            var error = Assert.Throws<ArgumentException>(() => CliBridgeConfigLoader.RefuseBelowMinimum(config));

            Assert.Contains("'hang_threshold_seconds'", error.Message);
            Assert.Equal("hang_threshold_seconds", error.ParamName);
        }

        [Fact]
        public void RefuseBelowMinimum_KeepsAPositiveHangThresholdOfOne()
        {
            var config = new CliBridgeConfig { HangThresholdSeconds = 1 };

            CliBridgeConfigLoader.RefuseBelowMinimum(config);

            Assert.Equal(1, config.HangThresholdSeconds);
        }

        [Fact]
        public void Constructor_ApiKey_DefaultsToNull()
        {
            Assert.Null(new CliBridgeConfig().ApiKey);
        }

        [Fact]
        public void Constructor_AllowUnsignedPlugins_DefaultsToFalse()
        {
            Assert.False(new CliBridgeConfig().AllowUnsignedPlugins);
        }

        [Fact]
        public void Constructor_TrustedPublishers_DefaultsToNull()
        {
            Assert.Null(new CliBridgeConfig().TrustedPublishers);
        }

        [Fact]
        public void Constructor_SchemaVersion_DefaultsToNull()
        {
            Assert.Null(new CliBridgeConfig().SchemaVersion);
        }

        [Fact]
        public void Constructor_AllProperties_CanBeOverridden()
        {
            var c = new CliBridgeConfig
            {
                Enabled = false,
                Port = 5041,
                TimeoutSeconds = 60,
                MaxCommandQueueSize = 50,
                AllowRawExecution = true,
                AutoPort = false,
                MaxRequestBodySizeBytes = 1024,
                ApiKey = "key-1",
                AllowUnsignedPlugins = true,
                TrustedPublishers = new[] { "CN=MyCorp" },
                SchemaVersion = "1",
                WarningPolicy = "rollback"
            };
            Assert.False(c.Enabled);
            Assert.Equal(5041, c.Port);
            Assert.Equal(60, c.TimeoutSeconds);
            Assert.Equal(50, c.MaxCommandQueueSize);
            Assert.True(c.AllowRawExecution);
            Assert.False(c.AutoPort);
            Assert.Equal(1024, c.MaxRequestBodySizeBytes);
            Assert.Equal("key-1", c.ApiKey);
            Assert.True(c.AllowUnsignedPlugins);
            Assert.Equal(new[] { "CN=MyCorp" }, c.TrustedPublishers);
            Assert.Equal("1", c.SchemaVersion);
            Assert.Equal("rollback", c.WarningPolicy);
        }
    }
}
