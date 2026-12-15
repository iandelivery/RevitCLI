using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Models;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The settings table must know every JSON key of the config exactly
    /// once, state the constructor default as its default, and round-trip a
    /// value through its own Read and Write. A key added to the config
    /// without a table row fails here before any UI shows it.
    /// </summary>
    public class SettingsTests
    {
        [Fact]
        public void EveryConfigKey_HasExactlyOneRow()
        {
            var jsonNames = typeof(CliBridgeConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName)
                .Where(name => name is not null)
                .Select(name => name!)
                .ToList();

            Assert.Equal(jsonNames.OrderBy(name => name), Settings.All.Select(setting => setting.Key).OrderBy(key => key));
            Assert.Equal(jsonNames.Count, Settings.All.Count);
        }

        [Fact]
        public void EveryDefault_MatchesTheNormalizedConstructorDefault()
        {
            var config = new CliBridgeConfig();
            CliBridgeConfigLoader.ValidateSizeLimits(config);
            CliBridgeConfigLoader.ValidateWarningPolicy(config);

            foreach (var setting in Settings.All)
                Assert.Equal(setting.DefaultValue, setting.Read(config));
        }

        [Fact]
        public void EveryRow_RoundTripsASampleValue()
        {
            foreach (var setting in Settings.All)
            {
                var config = new CliBridgeConfig();
                var sample = setting.Kind switch
                {
                    SettingKind.Bool => "true",
                    SettingKind.Int => "77",
                    SettingKind.Long => "1234567",
                    SettingKind.Choice => setting.Options!.Last(),
                    SettingKind.StringList => "CN=A, CN=B",
                    _ => "sample"
                };
                setting.Write(config, sample);
                Assert.Equal(sample, setting.Read(config));
            }
        }

        [Fact]
        public void OnlyTheTwoToggleKeys_CanBeOverriddenAtRuntime()
        {
            Assert.Equal(
                new[] { "allow_raw_execution", "read_only" },
                Settings.All.Where(setting => setting.CanBeOverriddenAtRuntime).Select(setting => setting.Key).OrderBy(key => key).ToList());
        }

        [Fact]
        public void WriteSetting_KeepsTheOtherKeys_RenamesTheLegacyTimeout_AndLeavesNoTempFile()
        {
            var dir = Path.Combine(Path.GetTempPath(), "revit-cli-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "cli_bridge_setting.json");
                File.WriteAllText(path, "{\"timeout_seconds\": 60, \"port\": 5011, \"custom\": 1}");

                CliBridgeConfigLoader.WriteSetting(path, "default_timeout_seconds", new JValue(2));

                var json = JObject.Parse(File.ReadAllText(path));
                Assert.Equal(2, (int)json["default_timeout_seconds"]!);
                Assert.Null(json["timeout_seconds"]);
                Assert.Equal(5011, (int)json["port"]!);
                Assert.Equal(1, (int)json["custom"]!);
                Assert.False(File.Exists(path + ".tmp"));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void WithoutRuntimeOverride_DropsOnlyThatKey_AndKeepsTheValues()
        {
            var config = new CliBridgeConfig { ReadOnly = true, AllowRawExecution = false };
            var snapshot = new ConfigSnapshot(config, 3, new[] { "read_only", "allow_raw_execution" });

            var next = snapshot.WithoutRuntimeOverride("read_only");

            Assert.Equal(new[] { "allow_raw_execution" }, next.RuntimeOverrides);
            Assert.Equal(3, next.Generation);
            Assert.True(next.Config.ReadOnly);
            Assert.Same(snapshot, snapshot.WithoutRuntimeOverride("port"));
        }
    }
}
