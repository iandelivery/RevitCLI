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
        public void InstanceLevel_IsEveryKeyExceptTheTwoInstallationKeys()
        {
            Assert.Equal(
                new[]
                {
                    "allow_raw_execution", "auto_port", "decision_ttl_seconds", "default_timeout_seconds",
                    "dialog_wait_seconds", "hang_threshold_seconds", "max_command_queue_size", "max_page_size_bytes",
                    "max_request_body_size_bytes", "notify_command", "port", "read_only", "require_expected_document",
                    "task_retention_seconds", "warning_policy"
                },
                Settings.All.Where(setting => setting.Level == SettingLevel.Instance).Select(setting => setting.Key).OrderBy(key => key).ToList());
        }

        [Fact]
        public void PluginLevel_IsTheTwoInstallationKeys()
        {
            Assert.Equal(
                new[] { "allow_unsigned_plugins", "trusted_publishers" },
                Settings.All.Where(setting => setting.Level == SettingLevel.Plugin).Select(setting => setting.Key).OrderBy(key => key).ToList());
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
        public void WithoutRuntimeOverride_ReturnsTheKeyToTheFileValue_KeepsTheRest_AndReturnsTheSameSnapshotWhenTheKeyWasNotOverridden()
        {
            var fileConfig = new CliBridgeConfig { ReadOnly = false, AllowRawExecution = false };
            var config = new CliBridgeConfig { ReadOnly = true, AllowRawExecution = false };
            var snapshot = new ConfigSnapshot(config, 3, new[] { "read_only", "allow_raw_execution" }, fileConfig);

            var next = snapshot.WithoutRuntimeOverride("read_only");

            Assert.False(next.Config.ReadOnly);
            Assert.False(next.Config.AllowRawExecution);
            Assert.Equal(new[] { "allow_raw_execution" }, next.RuntimeOverrides);
            Assert.Equal(3, next.Generation);
            Assert.Same(fileConfig, next.FileConfig);
            Assert.Same(snapshot, snapshot.WithoutRuntimeOverride("port"));

            var withoutFile = new ConfigSnapshot(new CliBridgeConfig { ReadOnly = true }, 1, new[] { "read_only" });
            Assert.True(withoutFile.WithoutRuntimeOverride("read_only").Config.ReadOnly);
        }

        [Fact]
        public void SetInstanceValue_RefusesAPluginLevelKey()
        {
            Assert.Throws<ArgumentException>(() => CliBridgeConfigLoader.SetInstanceValue(Settings.Find("allow_unsigned_plugins")!, "true"));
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

        /// <summary>
        /// Characters that exist only in the simplified set. A Traditional
        /// Chinese string that carries one is a missed conversion.
        /// </summary>
        [Fact]
        public void TraditionalChinese_HasNoSimplifiedOnlyCharacters()
        {
            const string simplifiedOnly = "设默认认连网档数据执续读写软启复时页丢务删选户单对话块码储闭开车门间问题请确让与为过还进运发现实际总标记准长优级别类态样围处错误滚签证书题颁号输无预将项锁盖败询个则绝须临仅于载没体击录团队关动驱";
            var offenders = new List<string>();
            foreach (var key in UiText.Keys)
            {
                var text = UiText.Get(key, 2);
                foreach (var c in text.Where(c => simplifiedOnly.Contains(c)).Distinct())
                    offenders.Add($"{key}: {c}");
            }
            Assert.Empty(offenders);
        }

        /// <summary>
        /// The term base: every Traditional Chinese and Japanese term the
        /// window uses for a concept, taken from the VS Code language packs
        /// (microsoft/vscode-loc, 31,973 keys each) and, for words VS Code
        /// does not have, from Microsoft terminology. A changed term must be
        /// changed here on purpose.
        /// </summary>
        [Theory]
        [InlineData("ui.resetAll", 2, "重設為預設值")]
        [InlineData("ui.resetAll", 3, "既定値に戻す")]
        [InlineData("ui.search", 2, "設定")]
        [InlineData("ui.search", 3, "設定")]
        [InlineData("ui.enabled", 2, "已啟用")]
        [InlineData("ui.enabled", 3, "有効")]
        [InlineData("ui.disabled", 2, "已停用")]
        [InlineData("ui.disabled", 3, "無効")]
        [InlineData("ui.disable", 2, "停用")]
        [InlineData("ui.disable", 3, "無効化")]
        [InlineData("ui.badgeOverride", 2, "執行個體值")]
        [InlineData("ui.badgeOverride", 3, "インスタンス値")]
        [InlineData("ui.badgeBridge", 2, "重新啟動")]
        [InlineData("ui.badgeBridge", 3, "再起動")]
        [InlineData("ui.savedLive", 2, "已儲存")]
        [InlineData("ui.savedLive", 2, "套用")]
        [InlineData("ui.savedLive", 3, "保存")]
        [InlineData("ui.detailOn", 2, "連接埠")]
        [InlineData("ui.detailOn", 2, "代理程式")]
        [InlineData("ui.detailOn", 2, "通訊")]
        [InlineData("ui.detailOn", 3, "ポート")]
        [InlineData("ui.detailOn", 3, "エージェント")]
        [InlineData("category.plugins", 2, "外掛程式")]
        [InlineData("category.plugins", 3, "プラグイン")]
        [InlineData("ui.tab.instance", 2, "執行個體")]
        [InlineData("ui.tab.instance", 3, "インスタンス")]
        [InlineData("ui.tab.plugin", 2, "外掛程式")]
        [InlineData("ui.tab.plugin", 3, "プラグイン")]
        [InlineData("ui.instanceResetAll", 2, "索引標籤")]
        [InlineData("ui.instanceResetAll", 3, "タブ")]
        [InlineData("category.limits", 3, "制限")]
        [InlineData("category.safety", 3, "セキュリティ")]
        [InlineData("setting.read_only.title", 3, "読み取り専用モード")]
        [InlineData("setting.warning_policy.title", 3, "警告の処理方法")]
        [InlineData("ui.resetConfirm", 3, "既定値に戻しますか")]
        [InlineData("setting.default_timeout_seconds.title", 2, "逾時")]
        [InlineData("setting.default_timeout_seconds.title", 3, "タイムアウト")]
        [InlineData("setting.max_command_queue_size.desc", 2, "佇列")]
        [InlineData("setting.max_command_queue_size.desc", 2, "傳回 429")]
        [InlineData("setting.max_command_queue_size.desc", 3, "キュー")]
        [InlineData("setting.max_command_queue_size.desc", 3, "リクエスト")]
        [InlineData("setting.max_request_body_size_bytes.title", 2, "要求本文")]
        [InlineData("setting.max_request_body_size_bytes.title", 3, "リクエスト本文")]
        [InlineData("setting.max_request_body_size_bytes.desc", 2, "位元組")]
        [InlineData("setting.max_request_body_size_bytes.desc", 3, "バイト")]
        [InlineData("setting.max_page_size_bytes.title", 2, "頁面")]
        [InlineData("setting.max_page_size_bytes.desc", 2, "資料列")]
        [InlineData("setting.max_page_size_bytes.desc", 2, "回應")]
        [InlineData("setting.max_page_size_bytes.desc", 3, "レスポンス")]
        [InlineData("setting.warning_policy.title", 2, "原則")]
        [InlineData("setting.warning_policy.desc", 2, "交易")]
        [InlineData("setting.warning_policy.desc", 2, "抑制")]
        [InlineData("setting.warning_policy.desc", 2, "認可")]
        [InlineData("setting.warning_policy.desc", 2, "復原")]
        [InlineData("setting.warning_policy.desc", 3, "トランザクション")]
        [InlineData("setting.warning_policy.desc", 3, "抑制")]
        [InlineData("setting.warning_policy.desc", 3, "コミット")]
        [InlineData("setting.warning_policy.desc", 3, "ロールバック")]
        [InlineData("setting.read_only.title", 2, "唯讀")]
        [InlineData("setting.read_only.desc", 2, "標示")]
        [InlineData("setting.read_only.title", 3, "読み取り専用")]
        [InlineData("setting.require_expected_document.desc", 2, "作用中的文件")]
        [InlineData("setting.require_expected_document.desc", 3, "対象ドキュメント")]
        [InlineData("setting.allow_raw_execution.desc", 2, "臨機操作")]
        [InlineData("setting.allow_raw_execution.desc", 2, "程式碼")]
        [InlineData("setting.allow_raw_execution.desc", 3, "任意のC#コード")]
        [InlineData("setting.port.desc", 2, "後備")]
        [InlineData("setting.port.desc", 2, "連接埠號")]
        [InlineData("setting.port.desc", 3, "フォールバック")]
        [InlineData("setting.auto_port.title", 2, "配置")]
        [InlineData("setting.auto_port.title", 3, "割り当て")]
        [InlineData("setting.trusted_publishers.title", 2, "發行者")]
        [InlineData("setting.trusted_publishers.title", 3, "発行元")]
        [InlineData("setting.trusted_publishers.desc", 2, "憑證")]
        [InlineData("setting.trusted_publishers.desc", 2, "簽章")]
        [InlineData("setting.trusted_publishers.desc", 3, "証明書")]
        [InlineData("setting.trusted_publishers.desc", 3, "署名")]
        [InlineData("setting.allow_unsigned_plugins.title", 2, "未簽署")]
        [InlineData("setting.allow_unsigned_plugins.title", 3, "署名なし")]
        [InlineData("setting.task_retention_seconds.title", 2, "工作")]
        [InlineData("setting.task_retention_seconds.title", 3, "タスク")]
        [InlineData("setting.task_retention_seconds.desc", 2, "查詢")]
        [InlineData("setting.task_retention_seconds.desc", 3, "情報を保持")]
        public void TermBase_EveryConceptUsesTheChosenTerm(string key, int language, string term)
        {
            Assert.Contains(term, UiText.Get(key, language));
        }

        /// <summary>
        /// Words the People's Republic uses where Taiwan and Hong Kong use
        /// another word. The Traditional Chinese column must not carry them.
        /// </summary>
        [Fact]
        public void TraditionalChinese_HasNoMainlandVocabulary()
        {
            string[] mainland = { "设置", "默认", "端口", "连接", "网络", "数据", "文档", "软件", "插件", "运行", "重启", "通信", "字节", "支持", "禁用", "对话框", "程序", "代码", "信息", "登录", "保存", "搜索", "选择", "用户", "打开", "关闭", "点击", "服务器", "客户端", "回滚", "分页", "代理 " };
            var offenders = new List<string>();
            foreach (var key in UiText.Keys)
            {
                var text = UiText.Get(key, 2);
                foreach (var word in mainland)
                    if (text.Contains(word))
                        offenders.Add($"{key}: {word}");
            }
            Assert.Empty(offenders);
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
