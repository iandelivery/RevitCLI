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
            ["ui.aiMode"] = E("AI Mode", "AI 模式", "AI 模式", "AIモード"),
            ["ui.enabled"] = E("Enabled", "已启用", "已啟用", "有効"),
            ["ui.disabled"] = E("Disabled", "已禁用", "已停用", "無効"),
            ["ui.detailOn"] = E("Revit {0} · port {1} · AI agents can communicate with Revit",
                "Revit {0} · 端口 {1} · AI 代理可以与 Revit 通信",
                "Revit {0} · 連接埠 {1} · AI 代理程式可與 Revit 通訊",
                "Revit {0} · ポート {1} · AIエージェントはRevitとの通信が可能です。"),
            ["ui.detailOff"] = E("AI agents cannot communicate with Revit",
                "AI 代理无法与 Revit 通信", "AI 代理程式無法與 Revit 通訊", "AIエージェントはRevitとの通信はできません。"),
            ["ui.disable"] = E("Disable AI Mode", "禁用 AI 模式", "停用 AI 模式", "AIモードを無効化"),
            ["ui.enable"] = E("Enable AI Mode", "启用 AI 模式", "啟用 AI 模式", "AIモードを有効にする"),
            ["ui.search"] = E("Search settings", "搜索设置", "搜尋設定", "設定を検索..."),
            ["ui.language"] = E("Language", "语言", "語言", "言語"),
            ["ui.resetAll"] = E("Reset to default", "恢复默认设置", "重設為預設值", "既定値に戻す"),
            ["ui.resetConfirm"] = E(
                "Return every setting to its default value? {0} of {1} differ from the default. The file is rewritten and every instance value is dropped.",
                "将所有设置恢复为默认值？{1} 项中有 {0} 项与默认值不同。文件将被重写，所有实例值将被清除。",
                "將所有設定重設為預設值？{1} 項中有 {0} 項與預設值不同。系統會重寫檔案，並捨棄所有執行個體值。",
                "すべての設定を既定値に戻しますか？{1} 項のうち {0} 項が既定値と異なります。ファイルは書き換えられ、すべてのインスタンス値は破棄されます。"),
            ["ui.resetNone"] = E("Every setting is already at its default.", "所有设置都已是默认值。", "所有設定都已是預設值。", "すべての設定は既に既定値です。"),
            ["ui.resetDone"] = E("Settings returned to their defaults.", "设置已恢复为默认值。", "設定已重設為預設值。", "設定を既定値に戻しました。"),
            ["ui.yes"] = E("Yes", "是", "是", "はい"),
            ["ui.no"] = E("No", "否", "否", "いいえ"),
            ["ui.footerWaiting"] = E("{0} waiting for a restart.", "{0} 项等待重启后生效。", "{0} 項設定將在重新啟動後套用。", "{0} 件の設定は再起動後に反映されます。"),
            ["ui.savedLive"] = E("Saved {0}. Applies within a second.", "已保存 {0}。一秒内生效。", "已儲存 {0}。將在一秒內套用。", "{0} を保存しました。1 秒以内に反映されます。"),
            ["ui.savedBridge"] = E("Saved {0}. Applies when the bridge is next started.", "已保存 {0}。下次启动桥接时生效。", "已儲存 {0}。將在下次啟動橋接器時套用。", "{0} を保存しました。次回ブリッジ起動時に反映されます。"),
            ["ui.savedRevit"] = E("Saved {0}. Applies when Revit is next started.", "已保存 {0}。下次启动 Revit 时生效。", "已儲存 {0}。將在下次啟動 Revit 時套用。", "{0} を保存しました。次回 Revit 起動時に反映されます。"),
            ["ui.badgeOverride"] = E("instance value", "实例值", "執行個體值", "インスタンス値"),
            ["ui.badgeBridge"] = E("restart bridge", "重启桥接后生效", "重新啟動橋接器後套用", "ブリッジ再起動で反映"),
            ["ui.badgeRevit"] = E("restart Revit", "重启 Revit 后生效", "重新啟動 Revit 後套用", "Revit 再起動で反映"),
            ["ui.errorNumber"] = E("{0}: expected a whole number.", "{0}：请输入整数。", "{0}：請輸入整數。", "{0}: 整数を入力してください。"),
            ["ui.errorValue"] = E("{0}: not a valid value.", "{0}：值无效。", "{0}：不是有效的值。", "{0}: 有効な値を入力してください。"),
            ["ui.errorSave"] = E("Could not save {0}: {1}", "无法保存 {0}：{1}", "無法儲存 {0}：{1}", "{0} を保存できませんでした: {1}"),
            ["ui.errorReset"] = E("Could not reset: {0}", "恢复默认设置失败：{0}", "無法重設：{0}", "既定値に戻せませんでした: {0}"),
            ["ui.tab.plugin"] = E("Plugin", "插件", "外掛程式", "プラグイン"),
            ["ui.tab.instance"] = E("Instance", "实例", "執行個體", "インスタンス"),
            ["ui.tab.plugin.hint"] = E("Defaults every Revit instance starts from. Saved to cli_bridge_setting.json.",
                "每个 Revit 实例启动时的默认值。保存到 cli_bridge_setting.json。",
                "每個 Revit 執行個體啟動時的預設值。儲存至 cli_bridge_setting.json。",
                "すべての Revit インスタンスが起動時に使う既定値です。cli_bridge_setting.json に保存されます。"),
            ["ui.tab.instance.hint"] = E("The values of this Revit instance. A change applies to this instance only and lasts until Revit exits. The Plugin tab holds the values an instance starts from.",
                "此 Revit 实例的值。更改仅应用于本实例，持续到 Revit 退出为止。实例启动时的值位于“插件”选项卡。",
                "此 Revit 執行個體的值。變更僅套用至本執行個體，並持續到 Revit 結束為止。執行個體啟動時的值位於「外掛程式」索引標籤。",
                "この Revit インスタンスの値です。変更はこのインスタンスのみに適用され、Revit が終了するまで続きます。インスタンスが起動時に使う値はプラグインタブにあります。"),
            ["ui.instanceSavedLive"] = E("{0} set for this instance. Applies within a second.",
                "已为本实例设置 {0}。一秒内生效。", "已為此執行個體設定 {0}。將在一秒內套用。",
                "{0} をこのインスタンスに設定しました。1 秒以内に反映されます。"),
            ["ui.instanceSavedBridge"] = E("{0} set for this instance. Applies when the bridge is next started.",
                "已为本实例设置 {0}。下次启动桥接时生效。", "已為此執行個體設定 {0}。將在下次啟動橋接器時套用。",
                "{0} をこのインスタンスに設定しました。次回ブリッジ起動時に反映されます。"),
            ["ui.instanceResetAll"] = E("Reset to Plugin tab values", "恢复为“插件”选项卡的值", "重設為「外掛程式」索引標籤的值", "プラグインタブの値に戻す"),
            ["ui.instanceResetConfirm"] = E("Return every value on this tab to the value it has on the Plugin tab? {0} of {1} differ. The plugin file is not touched.",
                "将此选项卡上的所有值恢复为“插件”选项卡中的值？{1} 项中有 {0} 项不同。不会改动插件文件。",
                "將此索引標籤中的所有值重設為「外掛程式」索引標籤中的值？{1} 項中有 {0} 項不同。不會變更外掛程式檔案。",
                "このタブのすべての値をプラグインタブの値に戻しますか？{1} 項のうち {0} 項が異なります。プラグインファイルは変更されません。"),
            ["ui.instanceResetDone"] = E("Instance values returned to the Plugin tab values.",
                "实例值已恢复为“插件”选项卡的值。", "執行個體值已重設為「外掛程式」索引標籤的值。", "インスタンス値をプラグインタブの値に戻しました。"),

            ["decision.headline.dialog"] = E("A dialog is waiting for an answer", "对话框等待回答", "對話方塊等待回答", "ダイアログが応答を待っています"),
            ["decision.headline.destructive"] = E("A destructive command needs your permission", "破坏性命令需要您的许可", "破壞性命令需要您的許可", "破壊的なコマンドに許可が必要です"),
            ["decision.headline.unknown_outcome"] = E("An outcome is unknown and needs a person", "结果未知，需要人工判断", "結果未知，需要人工判斷", "結果が不明なため、人の判断が必要です"),
            ["decision.headline.review"] = E("A change is ready for review", "有一处改动等待审阅", "有一處變更等待檢閱", "変更がレビュー待ちです"),
            ["decision.headline.task.dialog"] = E("A dialog of task {0} is waiting for an answer", "任务 {0} 的对话框等待回答", "工作 {0} 的對話方塊等待回答", "タスク {0} のダイアログが応答を待っています"),
            ["decision.headline.task.destructive"] = E("A destructive command of task {0} needs your permission", "任务 {0} 的破坏性命令需要您的许可", "工作 {0} 的破壞性命令需要您的許可", "タスク {0} の破壊的なコマンドに許可が必要です"),
            ["decision.headline.task.unknown_outcome"] = E("The outcome of task {0} is unknown and needs a person", "任务 {0} 的结果未知，需要人工判断", "工作 {0} 的結果未知，需要人工判斷", "タスク {0} の結果が不明なため、人の判断が必要です"),
            ["decision.headline.task.review"] = E("A change of task {0} is ready for review", "任务 {0} 的一处改动等待审阅", "工作 {0} 的一處變更等待檢閱", "タスク {0} の変更がレビュー待ちです"),
            ["decision.option.allow_once"] = E("Allow once", "允许一次", "允許一次", "一度だけ許可"),
            ["decision.option.allow_for_task"] = E("Allow for this task", "本任务内允许", "本工作內允許", "このタスクでは許可"),
            ["decision.option.decline"] = E("Decline", "拒绝", "拒絕", "拒否"),
            ["decision.expiresIn"] = E("{0} s left", "剩余 {0} 秒", "剩餘 {0} 秒", "残り {0} 秒"),
            ["decision.answered"] = E("Answered: {0}", "已回答：{0}", "已回答：{0}", "回答: {0}"),
            ["decision.refused"] = E("Refused: {0}", "已拒绝：{0}", "已拒絕：{0}", "拒否されました: {0}"),
            ["decision.closeRefused"] = E("Closing this window is not an answer. It closes by itself once the decision is answered or expires.",
                "关闭此窗口不构成回答。决定被回答或到期后，窗口会自行关闭。",
                "關閉此視窗不構成回答。決定被回答或到期後，視窗會自行關閉。",
                "このウィンドウを閉じても回答にはなりません。決定が回答されるか期限が切れると、自動的に閉じます。"),

            ["category.commands"] = E("Commands", "命令", "命令", "コマンド"),
            ["category.limits"] = E("Limits", "限制", "限制", "制限"),
            ["category.safety"] = E("Security", "安全", "安全", "セキュリティ"),
            ["category.connection"] = E("Connection", "连接", "連線", "接続"),
            ["category.plugins"] = E("Plugins", "插件", "外掛程式", "プラグイン"),

            ["setting.default_timeout_seconds.title"] = E("Command timeout", "命令超时", "命令逾時", "コマンドのタイムアウト時間"),
            ["setting.default_timeout_seconds.desc"] = E(
                "Default budget of a command whose request names none, in seconds. The report does not stop the command.",
                "请求未指定时命令的默认时限，单位为秒。超时报告不会停止命令。",
                "要求中未指定時，命令的預設時間預算，單位為秒。逾時回報不會停止命令。",
                "要求時にタイムアウトが指定されていない場合に使用する、コマンドの実行時間上限（秒）です。タイムアウトしても、コマンドは自動的に停止されません。"),
            ["setting.max_command_queue_size.title"] = E("Max pending commands", "最大待处理命令数", "佇列命令數上限", "コマンドキューの最大数"),
            ["setting.max_command_queue_size.desc"] = E(
                "A request that finds this many commands queued answers 429. Unit: commands.",
                "排队命令达到此数量时，新请求返回 429。单位：个。",
                "佇列中的命令達到此數量時，新要求會傳回 429。單位：個。",
                "キュー内のコマンド数が上限に達すると、新しいリクエストはHTTP 429エラーを返します。単位：件"),
            ["setting.task_retention_seconds.title"] = E("Keep finished tasks", "保留已完成任务", "保留已完成的工作", "完了済みタスクの保持期間"),
            ["setting.task_retention_seconds.desc"] = E(
                "How long completed tasks stay queryable, in seconds. Failed and timed-out tasks stay an hour.",
                "已完成任务可查询的时长，单位为秒。失败和超时的任务保留一小时。",
                "已完成的工作可查詢的時間長度，單位為秒。失敗和逾時的工作會保留一小時。",
                "完了したタスクの情報を保持する期間（秒）です。失敗またはタイムアウトしたタスクは、1時間保持されます。"),
            ["setting.hang_threshold_seconds.title"] = E("Hang threshold", "无响应阈值", "無回應門檻", "応答なしのしきい値"),
            ["setting.hang_threshold_seconds.desc"] = E(
                "Seconds of window silence behind a running task before the host state reads unresponsive. Advisory only: no task is changed. Unit: seconds (60 is one minute). Zero or less means the default.",
                "任务运行期间主窗口停止响应达到该秒数后，主机状态显示 unresponsive。仅作提示：不改变任何任务。单位：秒（60 即一分钟）。0 或负数表示默认值。",
                "工作執行期間主視窗停止回應達到此秒數後，主機狀態顯示 unresponsive。僅作提示：不變更任何工作。單位：秒（60 即一分鐘）。0 或負數表示預設值。",
                "実行中のタスクがあるときにウィンドウが応答しない状態がこの秒数続くと、ホストの状態は unresponsive になります。参考情報であり、タスクは変更されません。単位：秒（60は1分）。0以下の場合は既定値が使用されます。"),
            ["setting.dialog_wait_seconds.title"] = E("Dialog hold", "对话框等待", "對話方塊保留", "ダイアログの保持時間"),
            ["setting.dialog_wait_seconds.desc"] = E(
                "How long a dialog nobody has answered is held for an answer through the task answer endpoint, in seconds. After that Revit shows it. A request's dialog_wait_seconds overrides it; 0 holds nothing. Unit: seconds.",
                "无人应答的对话框为此秒数保留等待应答，通过任务应答接口回答；超时后由 Revit 显示。请求中的 dialog_wait_seconds 可覆盖；0 表示不保留。单位：秒。",
                "無人應答的對話方塊會保留此秒數等待應答，透過工作應答介面回答；逾時後由 Revit 顯示。要求中的 dialog_wait_seconds 可覆寫；0 表示不保留。單位：秒。",
                "誰も応答しないダイアログを、タスク応答エンドポイントからの応答を待つために保持する秒数です。経過後は Revit がダイアログを表示します。要求の dialog_wait_seconds が優先され、0 は保持しません。単位：秒。"),
            ["setting.decision_ttl_seconds.title"] = E("Decision time to live", "决定有效期", "決定有效期", "決定の有効期間"),
            ["setting.decision_ttl_seconds.desc"] = E(
                "How long a raised decision waits for an answer when the caller names none, in seconds; a destructive command waits this long for a person before it fails not started. Unit: seconds (300 is five minutes). Zero or less means the default.",
                "调用方未指定时，决定等待回答的时长，单位为秒；破坏性命令在失败为未开始之前最多等待人工回答这么久。单位：秒（300 即五分钟）。0 或负数表示默认值。",
                "呼叫端未指定時，決定等待回答的時長，單位為秒；破壞性命令在失敗為未開始之前最多等待人工回答這麼久。單位：秒（300 即五分鐘）。0 或負數表示預設值。",
                "呼び出し元が指定しない場合に決定が回答を待つ時間（秒）です。破壊的なコマンドは、開始されずに失敗するまでこの時間だけ人の回答を待ちます。単位：秒（300は5分）。0以下の場合は既定値が使用されます。"),
            ["setting.max_request_body_size_bytes.title"] = E("Max request body", "最大请求体", "要求本文大小上限", "リクエスト本文の最大サイズ"),
            ["setting.max_request_body_size_bytes.desc"] = E(
                "A larger request body answers 413. Unit: bytes (10485760 is 10 MiB). Zero or less means the default.",
                "超过此大小的请求返回 413。单位：字节（10485760 即 10 MiB）。0 或负数表示默认值。",
                "較大的要求本文會傳回 413。單位：位元組（10485760 即 10 MiB）。0 或負數表示預設值。",
                "リクエスト本文のサイズが上限を超えると、HTTP 413エラーを返します。単位：バイト（10,485,760バイト＝10 MiB）。0以下の場合は既定値が使用されます。"),
            ["setting.max_page_size_bytes.title"] = E("Max page weight", "最大分页大小", "頁面大小上限", "ページサイズの最大値"),
            ["setting.max_page_size_bytes.desc"] = E(
                "Rows are dropped from the end of a page heavier than this and the response says more rows follow. Unit: bytes (4194304 is 4 MiB). Zero or less means the default.",
                "分页超过此大小时从末尾丢弃行，并在响应中标示还有更多行。单位：字节（4194304 即 4 MiB）。0 或负数表示默认值。",
                "頁面超過此大小時，會從結尾捨棄資料列，並在回應中標示還有更多資料列。單位：位元組（4194304 即 4 MiB）。0 或負數表示預設值。",
                "このサイズを超えるページは末尾の行が切り捨てられ、レスポンスに続きの行があることが示されます。単位：バイト（4,194,304バイト＝4 MiB）。0以下の場合は既定値が使用されます。"),
            ["setting.warning_policy.title"] = E("Warning policy", "警告策略", "警告原則", "警告の処理方法"),
            ["setting.warning_policy.desc"] = E(
                "What a transaction does when Revit posts a warning: suppress the warnings and commit, or roll back.",
                "Revit 在事务提交时发出警告的处理方式：suppress 忽略警告并提交，rollback 回滚。",
                "Revit 在交易認可時張貼警告的處理方式：suppress 會抑制警告並認可，rollback 會復原。",
                "Revitのトランザクションのコミット時に警告が発生した場合の処理方法です。suppress は警告を抑制してコミットし、rollback はトランザクションをロールバックします。"),
            ["setting.read_only.title"] = E("Read-only lock", "只读锁定", "唯讀鎖定", "読み取り専用モード"),
            ["setting.read_only.desc"] = E("Refuse every command that is not marked read-only.",
                "拒绝所有未标记为只读的命令。", "拒絕所有未標示為唯讀的命令。", "読み取り専用として定義されていないコマンドをすべて拒否します。"),
            ["setting.require_expected_document.title"] = E("Require expected document", "要求指定文档", "需要預期的文件", "対象ドキュメントの指定を必須にする"),
            ["setting.require_expected_document.desc"] = E("Refuse a modifying command unless the request names the active document. doc_open is exempt.",
                "修改类命令必须在请求中指明活动文档，否则拒绝。doc_open 除外。",
                "除非要求中指名作用中的文件，否則拒絕修改類命令。doc_open 除外。",
                "変更を伴うコマンドは、リクエストで対象ドキュメントが指定されていない場合、実行を拒否します。doc_open は対象外です。"),
            ["setting.allow_raw_execution.title"] = E("Allow raw execution", "允许原始执行", "允許原始執行", "Rawコードの実行を許可"),
            ["setting.allow_raw_execution.desc"] = E("Let execute_raw run ad-hoc C# against the Revit API.",
                "允许 execute_raw 运行针对 Revit API 的临时 C# 代码。",
                "允許 execute_raw 對 Revit API 執行臨機操作的 C# 程式碼。",
                "execute_raw による、Revit APIを使用した任意のC#コードの実行を許可します。"),
            ["setting.notify_command.title"] = E("Notify command", "通知命令", "通知命令", "通知コマンド"),
            ["setting.notify_command.desc"] = E(
                "A command run once for every raised decision, with the decision on its stdin and REVIT_CLI_DECISION_ID in its environment. Off when empty. Killed after 10 seconds; never retried.",
                "每提出一个决定运行一次的命令，决定内容通过标准输入传入，环境变量 REVIT_CLI_DECISION_ID 提供其编号。留空则关闭。10 秒后终止；不重试。",
                "每提出一個決定執行一次的命令，決定內容透過標準輸入傳入，環境變數 REVIT_CLI_DECISION_ID 提供其識別碼。留空則關閉。10 秒後終止；不重試。",
                "決定が作成されるたびに1回実行されるコマンドです。決定の内容は標準入力、識別子は環境変数 REVIT_CLI_DECISION_ID で渡されます。空欄なら無効。10秒後に強制終了し、再試行はしません。"),
            ["setting.port.title"] = E("Port", "端口", "連接埠", "ポート番号"),
            ["setting.port.desc"] = E("Fallback TCP port number when ports are not allocated by Revit version, or when the Revit version is unknown. Unit: port number.",
                "未按 Revit 版本分配端口，或 Revit 版本未知时使用的 TCP 端口。单位：端口号。",
                "未依 Revit 版本配置連接埠，或 Revit 版本未知時，使用的後備 TCP 連接埠。單位：連接埠號。",
                "Revitのバージョンごとのポート割り当てがオフ、またはRevitのバージョンが不明な場合に使用するフォールバックTCPポート番号です。単位：ポート番号"),
            ["setting.auto_port.title"] = E("Allocate the port by Revit version", "按 Revit 版本分配端口", "依 Revit 版本配置連接埠", "Revitのバージョンごとにポートを割り当てる"),
            ["setting.auto_port.desc"] = E("Pick a free port from the version's range instead of using port.",
                "从该版本的端口范围中选取空闲端口，而不使用上面的端口。",
                "從該版本的連接埠範圍中挑選可用的連接埠，而不使用上面的連接埠。",
                "上のポート番号ではなく、バージョンの範囲から空きポートを選びます。"),
            ["setting.trusted_publishers.title"] = E("Trusted publishers", "受信任的发布者", "信任的發行者", "信頼済みの発行元"),
            ["setting.trusted_publishers.desc"] = E("Certificate subject CNs a signed plugin must match, separated by commas. Empty accepts any valid signature.",
                "已签名插件必须匹配的证书主题 CN，多个用逗号分隔。留空则接受任何有效签名。",
                "已簽署的外掛程式必須符合的憑證主體 CN，以逗號分隔。空白則接受任何有效的簽章。",
                "署名付きプラグインが一致する必要がある証明書のサブジェクトCN。カンマ区切り。空の場合は有効な署名をすべて受け入れます。"),
            ["setting.allow_unsigned_plugins.title"] = E("Allow unsigned plugins", "允许未签名插件", "允許未簽署的外掛程式", "署名なしのプラグインを許可"),
            ["setting.allow_unsigned_plugins.desc"] = E("Load plugin DLLs that carry no Authenticode signature. Development only.",
                "加载没有 Authenticode 签名的插件 DLL。仅用于开发。",
                "載入沒有 Authenticode 簽章的外掛程式 DLL。僅供開發使用。",
                "Authenticode署名のないプラグインDLLを読み込みます。開発用のみ。"),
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
