using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The settings table must know every JSON key of the config, either as
    /// a row or as a hidden key, state the constructor default as its
    /// default, and round-trip a value through its own Read and Write.
    /// </summary>
    public class SettingsTests
    {
        [Fact]
        public void EveryConfigKey_IsARowOrHidden_ExactlyOnce()
        {
            var jsonNames = typeof(CliBridgeConfig).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Select(property => property.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName)
                .Where(name => name is not null)
                .Select(name => name!)
                .ToList();
            var known = Settings.All.Select(setting => setting.Key).Concat(Settings.Hidden).ToList();

            Assert.Equal(jsonNames.OrderBy(name => name), known.OrderBy(key => key));
            Assert.Equal(jsonNames.Count, known.Count);
            Assert.DoesNotContain(Settings.All, setting => Settings.Hidden.Contains(setting.Key));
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
        public void WriteSettings_KeepsOtherKeys_RenamesTheLegacyTimeout_RemovesNullValues_AndLeavesNoTempFile()
        {
            var dir = Path.Combine(Path.GetTempPath(), "revit-cli-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "cli_bridge_setting.json");
                File.WriteAllText(path, "{\"timeout_seconds\": 60, \"port\": 5011, \"custom\": 1, \"read_only\": true}");

                CliBridgeConfigLoader.WriteSettings(path, new Dictionary<string, JToken?>
                {
                    ["default_timeout_seconds"] = new JValue(2),
                    ["read_only"] = null
                });

                var json = JObject.Parse(File.ReadAllText(path));
                Assert.Equal(2, (int)json["default_timeout_seconds"]!);
                Assert.Null(json["timeout_seconds"]);
                Assert.Null(json["read_only"]);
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

    /// <summary>
    /// Every sentence of the window exists in every language with the same
    /// format placeholders, every row has its words, and the language
    /// choice falls back to English when nothing valid is stored.
    /// </summary>
    public class UiTextTests
    {
        [Fact]
        public void EveryEntry_HasNonEmptyTextInEveryLanguage()
        {
            foreach (var key in UiText.Keys)
                for (var language = 0; language < UiLanguage.All.Length; language++)
                    Assert.False(string.IsNullOrWhiteSpace(UiText.Get(key, language)), $"{key} language {language}");
        }

        [Fact]
        public void EveryEntry_HasTheSamePlaceholdersInEveryLanguage()
        {
            foreach (var key in UiText.Keys)
            {
                var expected = Placeholders(UiText.Get(key, 0));
                for (var language = 1; language < UiLanguage.All.Length; language++)
                    Assert.Equal(expected, Placeholders(UiText.Get(key, language)));
            }
        }

        [Fact]
        public void EveryRowAndCategory_HasWords_AndNothingRefersToAMissingRow()
        {
            foreach (var setting in Settings.All)
            {
                Assert.True(UiText.Keys.Contains("setting." + setting.Key + ".title"), setting.Key);
                Assert.True(UiText.Keys.Contains("setting." + setting.Key + ".desc"), setting.Key);
            }
            foreach (var category in Settings.CategoryKeys)
                Assert.True(UiText.Keys.Contains(category), category);

            var rowKeys = Settings.All.Select(setting => setting.Key).ToHashSet();
            foreach (var key in UiText.Keys.Where(key => key.StartsWith("setting.")))
                Assert.Contains(key.Split('.')[1], rowKeys);
        }

        [Fact]
        public void AnUnknownKey_IsShownAsTheKeyItself()
        {
            Assert.Equal("no.such.key", UiText.Get("no.such.key", 2));
        }

        [Fact]
        public void Language_FallsBackToEnglish_UnlessAStoredChoiceIsValid()
        {
            var path = Path.Combine(Path.GetTempPath(), "revit-cli-ui-" + Guid.NewGuid().ToString("N") + ".json");
            Assert.Equal("en", UiLanguage.Load(path));

            File.WriteAllText(path, "{\"language\":\"ja\"}");
            Assert.Equal("ja", UiLanguage.Load(path));

            File.WriteAllText(path, "{\"language\":\"fr\"}");
            Assert.Equal("en", UiLanguage.Load(path));

            File.Delete(path);
            Assert.Equal(2, UiLanguage.Index("zh-Hant"));
            Assert.Equal(0, UiLanguage.Index("xx"));
            Assert.Equal("繁體中文", UiLanguage.Display("zh-Hant"));
        }

        private static string Placeholders(string text) =>
            string.Join(",", Regex.Matches(text, @"\{\d+\}").Cast<Match>().Select(match => match.Value).OrderBy(value => value));
    }
}
