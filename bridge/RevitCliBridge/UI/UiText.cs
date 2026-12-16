using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using RevitCliBridge.Models;

namespace RevitCliBridge
{
    /// <summary>
    /// The language the status window shows. English until the user picks
    /// another one; the Windows UI language is never consulted. The choice
    /// is kept in a small file under the user's local application data.
    /// </summary>
    public static class UiLanguage
    {
        public const string English = "en";

        /// <summary>Column order of every entry in <see cref="UiText"/>.</summary>
        public static readonly string[] All = { English, "zh-Hans", "zh-Hant", "ja" };

        private static string? _current;

        public static string Current => _current ??= Load(PreferencePath());

        public static string Display(string code) => code switch
        {
            "zh-Hans" => "简体中文",
            "zh-Hant" => "繁體中文",
            "ja" => "日本語",
            _ => "English"
        };

        public static int Index(string code)
        {
            var index = Array.IndexOf(All, code);
            return index < 0 ? 0 : index;
        }

        public static string PreferencePath() =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitCliBridge", "ui.json");

        public static void Set(string code)
        {
            _current = Array.IndexOf(All, code) >= 0 ? code : English;
            try
            {
                var path = PreferencePath();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "{\"language\":\"" + _current + "\"}");
            }
            catch (Exception)
            {
                CliLogger.Warn("ui_language_not_saved", ("language", _current));
            }
        }

        internal static string Load(string path)
        {
            try
            {
                var match = Regex.Match(File.ReadAllText(path), "\"language\"\\s*:\\s*\"([^\"]+)\"");
                return match.Success && Array.IndexOf(All, match.Groups[1].Value) >= 0 ? match.Groups[1].Value : English;
            }
            catch (Exception)
            {
                return English;
            }
        }
    }

    /// <summary>
    /// Every sentence the status window shows, in the languages of
    /// <see cref="UiLanguage.All"/>. A setting's words are keyed by its
    /// JSON key (<c>setting.&lt;key&gt;.title</c>, <c>.desc</c>); a
    /// category by <c>category.&lt;name&gt;</c>. The coverage test fails
    /// when a setting has no words in any language or when the format
    /// placeholders of one language differ from the others.
    /// </summary>
    public static class UiText
    {
        private static readonly Dictionary<string, string[]> Table = new()
        {
            ["ui.title"] = E("Revit CLI Bridge", "Revit CLI Bridge", "Revit CLI Bridge", "Revit CLI Bridge"),
            ["ui.aiMode"] = E("AI Mode", "AI 模式", "AI 模式", "AI モード"),
            ["ui.enabled"] = E("Enabled", "已启用", "已啟用", "有効"),
            ["ui.disabled"] = E("Disabled", "已禁用", "已停用", "無効"),
            ["ui.detailOn"] = E("Revit {0} · port {1} · AI agents can communicate with Revit",
                "Revit {0} · 端口 {1} · AI 代理可以与 Revit 通信",
                "Revit {0} · 連接埠 {1} · AI 代理可以與 Revit 通訊",
                "Revit {0} · ポート {1} · AI エージェントが Revit と通信できます"),
            ["ui.detailOff"] = E("AI agents cannot communicate with Revit",
                "AI 代理无法与 Revit 通信", "AI 代理無法與 Revit 通訊", "AI エージェントは Revit と通信できません"),
            ["ui.disable"] = E("Disable AI Mode", "禁用 AI 模式", "停用 AI 模式", "AI モードを無効にする"),
            ["ui.enable"] = E("Enable AI Mode", "启用 AI 模式", "啟用 AI 模式", "AI モードを有効にする"),
            ["ui.search"] = E("Search settings", "搜索设置", "搜尋設定", "設定を検索"),
            ["ui.language"] = E("Language", "语言", "語言", "言語"),
            ["ui.resetAll"] = E("Reset to default", "恢复默认设置", "重設為預設值", "既定値に戻す"),
            ["ui.resetConfirm"] = E(
                "Return every setting to its default value? {0} of {1} differ from the default. The file is rewritten and the running overrides of read-only lock and raw execution are dropped.",
                "将所有设置恢复为默认值？{1} 项中有 {0} 项与默认值不同。文件将被重写，只读锁定和原始执行的运行时覆盖将被清除。",
                "將所有設定重設為預設值？{1} 項中有 {0} 項與預設值不同。檔案將被重寫，唯讀鎖定和原始執行的執行階段覆寫將被清除。",
                "すべての設定を既定値に戻しますか？{1} 項のうち {0} 項が既定値と異なります。ファイルは書き換えられ、読み取り専用ロックと raw 実行の実行時オーバーライドは解除されます。"),
            ["ui.resetNone"] = E("Every setting is already at its default.", "所有设置都已是默认值。", "所有設定都已是預設值。", "すべての設定は既に既定値です。"),
            ["ui.yes"] = E("Yes", "是", "是", "はい"),
            ["ui.no"] = E("No", "否", "否", "いいえ"),
            ["ui.resetDone"] = E("Settings returned to their defaults.", "设置已恢复为默认值。", "設定已重設為預設值。", "設定を既定値に戻しました。"),
            ["ui.footer"] = E("Changes are written to {0} and applied within a second.",
                "更改会写入 {0}，并在一秒内生效。", "變更會寫入 {0}，並在一秒內生效。", "変更は {0} に書き込まれ、1 秒以内に反映されます。"),
            ["ui.footerOff"] = E("AI Mode is off. Changes are written to {0} and applied when the bridge is next started.",
                "AI 模式已关闭。更改会写入 {0}，并在下次启动桥接时生效。",
                "AI 模式已停用。變更會寫入 {0}，並在下次啟動橋接時生效。",
                "AI モードはオフです。変更は {0} に書き込まれ、次回ブリッジ起動時に反映されます。"),
            ["ui.footerWaiting"] = E("{0} waiting for a restart.", "{0} 项等待重启后生效。", "{0} 項等待重新啟動後生效。", "{0} 件は再起動待ちです。"),
            ["ui.savedLive"] = E("Saved {0}. Applies within a second.", "已保存 {0}。一秒内生效。", "已儲存 {0}。一秒內生效。", "{0} を保存しました。1 秒以内に反映されます。"),
            ["ui.savedBridge"] = E("Saved {0}. Applies when the bridge is next started.", "已保存 {0}。下次启动桥接时生效。", "已儲存 {0}。下次啟動橋接時生效。", "{0} を保存しました。次回ブリッジ起動時に反映されます。"),
            ["ui.savedRevit"] = E("Saved {0}. Applies when Revit is next started.", "已保存 {0}。下次启动 Revit 时生效。", "已儲存 {0}。下次啟動 Revit 時生效。", "{0} を保存しました。次回 Revit 起動時に反映されます。"),
            ["ui.badgeOverride"] = E("runtime override", "运行时覆盖", "執行階段覆寫", "実行時オーバーライド"),
            ["ui.badgeBridge"] = E("restart bridge", "重启桥接后生效", "重新啟動橋接後生效", "ブリッジ再起動で反映"),
            ["ui.badgeRevit"] = E("restart Revit", "重启 Revit 后生效", "重新啟動 Revit 後生效", "Revit 再起動で反映"),
            ["ui.errorNumber"] = E("{0}: expected a whole number.", "{0}：请输入整数。", "{0}：請輸入整數。", "{0}: 整数を入力してください。"),
            ["ui.errorValue"] = E("{0}: not a valid value.", "{0}：值无效。", "{0}：值無效。", "{0}: 値が正しくありません。"),
            ["ui.errorSave"] = E("Could not save {0}: {1}", "无法保存 {0}：{1}", "無法儲存 {0}：{1}", "{0} を保存できませんでした: {1}"),
            ["ui.errorReset"] = E("Could not reset: {0}", "恢复默认设置失败：{0}", "重設為預設值失敗：{0}", "リセットできませんでした: {0}"),

            ["category.commands"] = E("Commands", "命令", "命令", "コマンド"),
            ["category.limits"] = E("Limits", "限制", "限制", "上限"),
            ["category.safety"] = E("Safety", "安全", "安全", "安全"),
            ["category.connection"] = E("Connection", "连接", "連線", "接続"),
            ["category.plugins"] = E("Plugins", "插件", "外掛程式", "プラグイン"),

            ["setting.default_timeout_seconds.title"] = E("Command timeout", "命令超时", "命令逾時", "コマンドのタイムアウト"),
            ["setting.default_timeout_seconds.desc"] = E(
                "Default budget of a command whose request names none, in seconds. The report does not stop the command.",
                "请求未指定时命令的默认时限，单位为秒。超时报告不会停止命令。",
                "請求未指定時命令的預設時限，單位為秒。逾時報告不會停止命令。",
                "リクエストが指定しない場合のコマンドの既定時間（秒）。報告はコマンドを停止しません。"),
            ["setting.max_command_queue_size.title"] = E("Max pending commands", "最大待处理命令数", "最大待處理命令數", "待機コマンドの上限"),
            ["setting.max_command_queue_size.desc"] = E(
                "A request that finds this many commands queued answers 429. Unit: commands.",
                "排队命令达到此数量时，新请求返回 429。单位：个。",
                "排隊命令達到此數量時，新請求回應 429。單位：個。",
                "待機中のコマンドがこの数に達すると、新しいリクエストは 429 を返します。単位: 件。"),
            ["setting.task_retention_seconds.title"] = E("Keep finished tasks", "保留已完成任务", "保留已完成工作", "完了タスクの保持"),
            ["setting.task_retention_seconds.desc"] = E(
                "How long completed tasks stay queryable, in seconds. Failed and timed-out tasks stay an hour.",
                "已完成任务可查询的时长，单位为秒。失败和超时的任务保留一小时。",
                "已完成工作可查詢的時長，單位為秒。失敗和逾時的工作保留一小時。",
                "完了したタスクを照会できる期間（秒）。失敗およびタイムアウトしたタスクは 1 時間保持されます。"),
            ["setting.max_request_body_size_bytes.title"] = E("Max request body", "最大请求体", "最大請求主體", "リクエスト本文の上限"),
            ["setting.max_request_body_size_bytes.desc"] = E(
                "A larger request body answers 413. Unit: bytes (10485760 is 10 MiB). Zero or less means the default.",
                "超过此大小的请求返回 413。单位：字节（10485760 即 10 MiB）。0 或负数表示默认值。",
                "超過此大小的請求回應 413。單位：位元組（10485760 即 10 MiB）。0 或負數表示預設值。",
                "このサイズを超えるリクエスト本文は 413 を返します。単位: バイト（10485760 は 10 MiB）。0 以下は既定値です。"),
            ["setting.max_page_size_bytes.title"] = E("Max page weight", "最大分页大小", "最大分頁大小", "ページサイズの上限"),
            ["setting.max_page_size_bytes.desc"] = E(
                "Rows are dropped from the end of a page heavier than this and the response sets has_more. Unit: bytes (4194304 is 4 MiB). Zero or less means the default.",
                "分页超过此大小时从末尾丢弃行，并在响应中设置 has_more。单位：字节（4194304 即 4 MiB）。0 或负数表示默认值。",
                "分頁超過此大小時從結尾捨棄資料列，並在回應中設定 has_more。單位：位元組（4194304 即 4 MiB）。0 或負數表示預設值。",
                "このサイズを超えるページは末尾の行が切り捨てられ、レスポンスに has_more が立ちます。単位: バイト（4194304 は 4 MiB）。0 以下は既定値です。"),
            ["setting.warning_policy.title"] = E("Warning policy", "警告策略", "警告原則", "警告ポリシー"),
            ["setting.warning_policy.desc"] = E(
                "What a transaction does when Revit posts a warning: suppress the warnings and commit, or roll back.",
                "Revit 在事务提交时发出警告的处理方式：suppress 忽略警告并提交，rollback 回滚。",
                "Revit 在交易認可時發出警告的處理方式：suppress 忽略警告並認可，rollback 回復。",
                "Revit がトランザクションのコミット時に警告を出した場合の動作: suppress は警告を無視してコミット、rollback はロールバックします。"),
            ["setting.read_only.title"] = E("Read-only lock", "只读锁定", "唯讀鎖定", "読み取り専用ロック"),
            ["setting.read_only.desc"] = E("Refuse every command that is not marked read-only.",
                "拒绝所有未标记为只读的命令。", "拒絕所有未標記為唯讀的命令。", "読み取り専用とマークされていないコマンドをすべて拒否します。"),
            ["setting.require_expected_document.title"] = E("Require expected document", "要求指定文档", "要求指定文件", "対象ドキュメントの指定を必須にする"),
            ["setting.require_expected_document.desc"] = E("Refuse a modifying command unless the request names the active document. doc_open is exempt.",
                "修改类命令必须在请求中指明活动文档，否则拒绝。doc_open 除外。",
                "修改類命令必須在請求中指明作用中文件，否則拒絕。doc_open 除外。",
                "変更を伴うコマンドは、リクエストがアクティブなドキュメントを指名しないと拒否します。doc_open は除外。"),
            ["setting.allow_raw_execution.title"] = E("Allow raw execution", "允许原始执行", "允許原始執行", "raw 実行を許可"),
            ["setting.allow_raw_execution.desc"] = E("Let execute_raw run ad-hoc C# against the Revit API.",
                "允许 execute_raw 运行针对 Revit API 的临时 C# 代码。",
                "允許 execute_raw 執行針對 Revit API 的臨時 C# 程式碼。",
                "execute_raw が Revit API 向けの任意の C# を実行できるようにします。"),
            ["setting.port.title"] = E("Port", "端口", "連接埠", "ポート"),
            ["setting.port.desc"] = E("Fallback TCP port number when auto_port is off or the Revit version is unknown. Unit: port number.",
                "auto_port 关闭或 Revit 版本未知时使用的 TCP 端口。单位：端口号。",
                "auto_port 關閉或 Revit 版本未知時使用的 TCP 連接埠。單位：連接埠號。",
                "auto_port がオフ、または Revit のバージョンが不明なときに使う TCP ポート番号。単位: ポート番号。"),
            ["setting.auto_port.title"] = E("Allocate the port by Revit version", "按 Revit 版本分配端口", "依 Revit 版本配置連接埠", "Revit のバージョンごとにポートを割り当てる"),
            ["setting.auto_port.desc"] = E("Pick a free port from the version's range instead of using port.",
                "从该版本的端口范围中选取空闲端口，而不使用上面的端口。",
                "從該版本的連接埠範圍中選取空閒連接埠，而不使用上面的連接埠。",
                "上のポートではなく、バージョンの範囲から空きポートを選びます。"),
            ["setting.trusted_publishers.title"] = E("Trusted publishers", "受信任的发布者", "受信任的發行者", "信頼する発行元"),
            ["setting.trusted_publishers.desc"] = E("Certificate subject CNs a signed plugin must match, separated by commas. Empty accepts any valid signature.",
                "已签名插件必须匹配的证书主题 CN，多个用逗号分隔。留空则接受任何有效签名。",
                "已簽署外掛程式必須符合的憑證主體 CN，多個以逗號分隔。留空則接受任何有效簽章。",
                "署名付きプラグインが一致すべき証明書のサブジェクト CN。カンマ区切り。空の場合は有効な署名をすべて受け入れます。"),
            ["setting.allow_unsigned_plugins.title"] = E("Allow unsigned plugins", "允许未签名插件", "允許未簽署外掛程式", "未署名プラグインを許可"),
            ["setting.allow_unsigned_plugins.desc"] = E("Load plugin DLLs that carry no Authenticode signature. Development only.",
                "加载没有 Authenticode 签名的插件 DLL。仅用于开发。",
                "載入沒有 Authenticode 簽章的外掛程式 DLL。僅用於開發。",
                "Authenticode 署名のないプラグイン DLL を読み込みます。開発用のみ。"),
        };

        public static IEnumerable<string> Keys => Table.Keys;

        public static string Get(string key, int language) =>
            Table.TryGetValue(key, out var values) ? values[language] : key;

        public static string Get(string key) => Get(key, UiLanguage.Index(UiLanguage.Current));

        public static string Title(SettingDefinition setting) => Get("setting." + setting.Key + ".title");

        public static string Description(SettingDefinition setting) => Get("setting." + setting.Key + ".desc");

        public static string Format(string key, params object[] args) =>
            string.Format(CultureInfo.CurrentCulture, Get(key), args);

        private static string[] E(string en, string hans, string hant, string ja) => new[] { en, hans, hant, ja };
    }
}
