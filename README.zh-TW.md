# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>讓 Autodesk Revit 接軌 AI 代理程式與自動化工作流程。</strong> </p>

<p align="center">透過終端機、指令碼或 AI 程式碼代理程式控制 Revit、自動化 BIM 工作流程，並執行 Revit API 操作。支援 Revit 2019、2020、2021、2022、2023 和 2024。</p>

<p align="center"> <a href="#features">功能特色</a> • <a href="#architecture">系統架構</a> • <a href="#quick-start">快速開始</a> • <a href="#examples">使用範例</a> • <a href="#ai-agent-integration">AI 代理程式整合</a> • <a href="#uninstall">解除安裝</a> • <a href="#documentation">文件</a> </p>

---

## Revit CLI 是什麼？

**Revit CLI 是一套自動化橋接工具，透過命令列介面與 HTTP 服務開放 Autodesk Revit API。**

它能將外部應用程式、自動化指令碼及 AI 代理程式，直接連接至正在執行的 Revit 工作階段。

不必再手動操作 Revit 介面，即可透過程式執行以下工作：

- 建立及修改 BIM 元件。
- 查詢模型資料並檢視元件屬性。
- 建置建築及機電（MEP）系統。
- 管理文件、視圖及參數。
- 執行直接呼叫 Revit API 的自訂 C# 程式碼。
- 利用 AI 代理程式自動化複雜工作流程。

Revit CLI 以 **Go 和 C#** 開發，結合輕量級命令列用戶端與原生 Revit 增益集。

**讓 Revit 模型變得可程式化，讓 AI 代理程式成為 BIM 操作員。**

<a id="features"></a>

## 功能特色

### AI 原生 BIM 自動化

透過隨附且相容 Open Skill 規範的 `SKILL.md`，將 Revit 連接至新一代 AI 程式碼代理程式。

支援的整合包括：

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- Trae CN
- CodeBuddy
- WorkBuddy
- Kimi

AI 代理程式可探索可用命令、理解 Revit API，並依照自然語言指示執行模型操作。

### 112 個內建命令

完整的命令庫，涵蓋日常 Revit 操作及進階 BIM 自動化需求。

|類別|功能|
|---|---|
|元件|查詢、檢視、建立及修改元件|
|建築|牆、門、窗、房間等|
|機電（MEP）|風管、管路、電纜架、管件及連接|
|參數|讀取及修改元件參數|
|視圖|匯出視圖並管理視覺化設定|
|文件|檢視及管理目前文件|
|幾何|邊界框、剖面框及空間運算|
|API|執行自訂 C# Revit API 程式碼|

### 直接存取 Revit API

不必受限於預先定義的命令。

使用 `execute_raw`，即可直接執行針對 Revit API 的自訂 C# 程式碼。

- 從檔案、標準輸入或命令列引數執行指令碼。
- 存取內建命令尚未涵蓋的 Revit API 功能。
- 在執行期間啟用或停用原始程式碼執行。
- 不必修改橋接程式本身，即可擴充自動化能力。

### 即時事件串流

長時間執行的 Revit 操作不必再像黑箱一樣無從掌握。

Revit CLI 支援伺服器傳送事件（SSE），可即時提供執行狀態：

- 已接受請求
- 操作進度
- 操作完成
- 執行錯誤

藉此建立能即時監控操作狀態並作出回應的自動化工作流程。

### 多執行個體支援

可同時使用多個 Revit 工作階段。

- 支援不同 Revit 版本同時執行。
- 自動為每個執行個體配置連接埠。
- 使用 `revit-cli list` 探索正在執行的執行個體。
- 指定目標 Revit 版本或處理程序 ID。
- 分別維護各執行個體的註冊資訊。

### 智慧單位規範

不必再讓 AI 代理程式猜測 Revit 的內部單位。

Revit CLI 提供一致的單位規範：

- 每次呼叫都可透過 `--units` 指定單位。
- 使用 `--units project` 時，採用專案顯示單位。
- 查詢目前專案的單位設定。
- 自動轉換輸入及輸出中的尺寸資料。
- 每個回應都會回報實際生效的單位。

支援的單位類型包括長度、面積、體積及角度。

### 更安全的自動化

內建功能可讓自動化操作更容易預測：

- **預演模式（Dry-run）：**執行前預覽支援的操作。
- **文件驗證：**使用 `--expect-document` 確認目前作用中的文件符合預期。
- **請求 ID：**重試請求時避免重複執行。
- **逾時控制：**設定執行時間上限。
- **結構化輸出：**提供機器可讀的 JSON 結果。
- **執行個體指定：**明確選取目標 Revit 程序。

### 無人值守的 AI Agent

即使 Revit 工作站前沒有人，也能讓 AI Agent 持續且安全地執行。Revit CLI 會回報主機狀態、處理對話框，在必要時要求人工核准，並提供明確的下一步操作。

- **即時主機狀態：**`GET /api/host`、帶金鑰的 `GET /api/health` 回應，以及每次 SSE 心跳，都會回報 `ui_state`（`idle`、`running`、`waiting_for_user` 或 `unresponsive`）、目前任務、佇列深度、目前對話框，以及 UI 執行緒上次回應至今的時間。超過 `hang_threshold_seconds` 後，主機會標記為 `unresponsive`。這只是狀態提示，不會終止任務。可透過 `/api/host/dialog.png` 取得目前對話框的截圖。
- **自動處理對話框：**系統依序處理對話框：拒絕清單、使用者規則（位於 revit-cli 資料目錄中的 `dialog_rules.json`）、要求中提供的 `dialog_answers`，最後是在 `dialog_wait_seconds` 等待後提出人工決策。使用者可透過 `revit-cli decide` 或 `revit-cli task answer <id> --button <b>` 回應。若逾時仍無人回應，則交由 Revit 原生機制處理。
- **重要操作由人工核准：**沒有相符規則的對話框、破壞性操作、結果不明的情況，以及需要審查的變更，都會建立待處理決策，並附上 TTL 與允許的選項。決策也可選擇授予 `once`（僅一次）或 `task`（整個任務期間）的權限。一次性權杖透過 `REVIT_CLI_DECISION_TOKEN` 傳遞，絕不會放在命令列參數中。使用 `revit-cli wait --human` 等待第一個待處理決策，再以 `revit-cli decide <id> <choice>` 回覆。拒絕也是有效選項。
- **可靠的任務結果紀錄：**每個任務都會回報 `outcome`：`applied`、`rolled_back`、`not_started` 或 `unknown`。每次狀態轉換都會先寫入僅附加的操作紀錄，再對外回報。主機重新啟動時仍未結束的任務會標記為 `lost`。遭長時間執行任務阻塞的佇列任務，可透過 `POST /api/task/{id}/skip` 結束；若跳過是適當的處理方式，`revit-cli next` 會明確提示。寫入操作的回執會列出已建立、刪除及修改的元素。
- **明確的下一步操作：**`revit-cli next` 會將橋接端狀態轉換為 `next_action {do, run}`，並以該操作對應的狀態結束。結束碼為 2、3 或 4 的動態命令也會輸出一行 `next_action:`。結束碼：`0` 成功；`1` 用法錯誤；`2` 無法連線或驗證遭拒；`3` 已逾時但任務仍在執行；`4` 執行失敗、已復原、結果不明，或因仍需人工處理而拒絕寫入；`5` 等待人工處理（適用於 `next`、`wait`、`decide`、`task answer` 或 `run resume`）；`6` 尚未開始（使用新的請求 ID 重新傳送）；`7` 主機沒有回應。
- **可恢復的 Agent 執行：**使用 `--run <id>` 記錄每個步驟的送出時間及橋接端回應。日誌儲存在 revit-cli 資料目錄，因此即使用戶端在步驟執行途中結束，仍會保留請求 ID。`revit-cli run resume <id>` 僅讀取狀態並指出下一個步驟；`revit-cli run continue <id>` 則透過 `expected_document` 執行該步驟。使用 `--fingerprint <key>`，可根據 key、命令及參數產生請求 ID；重試時會重播既有請求，而不會重複執行。

### 可擴充的外掛系統

建立自己的 Revit CLI 命令。

橋接程式提供 `IBridgeCommand` 介面，可用來實作第三方命令處理常式。

以 NuGet 為基礎的抽象層 SDK，讓你不必修改核心橋接程式，就能擴充命令庫。

### 自動安裝

不必手動複製增益集檔案即可開始使用。

```powershell
revit-cli.exe configure setup
```

安裝程式會偵測可用的 Revit 版本，並自動部署對應的橋接元件。

---

<a id="architecture"></a>

## 系統架構

Revit CLI 由兩個主要元件組成：

|元件|技術|職責|
|---|---|---|
|CLI 用戶端|Go|命令執行、HTTP 通訊及 SSE 串流|
|Revit Bridge|C# / .NET|HTTP 伺服器及 Revit API 執行|

### 運作方式

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI 用戶端  │   stream                 │     (Revit 增益集)            │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE 事件串流           │  接收 HTTP 請求，在 Revit     │
│              │◄───────────────────────  │  主執行緒上執行並串流進度。  │
│              │   event: accepted        │                              │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### 多執行個體架構

每個正在執行的 Revit 執行個體都會向橋接探索系統註冊。

```
┌──────────────┐     ┌──────────────┐     ┌──────────────┐
│ Revit 2020   │     │ Revit 2022   │     │ Revit 2022   │
│ :5021        │     │ :5041        │     │ :5042        │
│ PID 1234     │     │ PID 5678     │     │ PID 9012     │
└──────────────┘     └──────────────┘     └──────────────┘
       │                    │                     │
       └────────────────────┴─────────────────────┘
                           │
                   %LOCALAPPDATA%\revit-cli\instances\
                     ├── revit-2020-1234.json
                     ├── revit-2022-5678.json
                     └── revit-2022-9012.json
                           │
                   ┌────────┴────────┐
                   │  CLI 用戶端     │
                   │  revit-cli list │
                   │  --revit 2022   │
                   │  --pid 5678     │
                   └─────────────────┘
```

每個執行個體都有自己的 HTTP 端點，可個別探索並指定目標。

---

<a id="quick-start"></a>

## 快速開始

### 1. 下載

下載最新版本：

[**下載 Revit CLI**](https://github.com/iandelivery/RevitCLI/releases/latest)

將發行套件解壓縮至任意位置：

```powershell
revit-cli-release\
    ├── revit-cli.exe
    ├── SKILL.md
    └── bridge\
        ├── Revit2019\
        ├── Revit2020\
        ├── Revit2021\
        ├── Revit2022\
        ├── Revit2023\
        └── Revit2024\
```

### 2. 安裝 Revit Bridge

在解壓縮後的目錄中開啟 PowerShell：

```powershell
.\revit-cli.exe configure setup
```

安裝程式會自動偵測已安裝的 Revit 版本，並部署適當的橋接元件。

### 3. 啟動 Revit

啟動 Autodesk Revit。

若在設定中啟用 AI Mode，Revit CLI Bridge 增益集便會自動以 AI Mode 啟動。

### 4. 確認連線

```powershell
.\revit-cli.exe ping
```

列出可用的 Revit 執行個體：

```powershell
.\revit-cli.exe list
```

### 5. 執行第一個命令

```powershell
.\revit-cli.exe commands
```

恭喜！現在你已經可以透過命令列存取 Revit 環境。

<a id="examples"></a>

## 使用範例

以下列出 Revit CLI 的幾種使用方式。

### 探索正在執行的 Revit 執行個體

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### 查詢模型元件

```
# 找出所有牆
revit-cli.exe get_elements --category OST_Walls

# 檢查專案單位
revit-cli.exe get_units
```

### 建立建築元件

```
# 建立一面牆
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  --level_id 3001
```

### 自動化機電（MEP）系統

```
# 建立一段電纜架
revit-cli.exe create_cable_tray `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  --level_id 3001
```

```
# 建立一段管路
revit-cli.exe create_pipe `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  --level_id 3001 `
  --system-type-id 12345
```

### 控制幾何與視圖

```
# 設定剖面框
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# 關閉剖面框
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 控制單位

```
# 長度使用英尺
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# 依照目前專案的單位設定
revit-cli.exe --units project get_rooms
```

<a id="ai-agent-integration"></a>

## AI 代理程式整合

Revit CLI 專為搭配 AI 程式碼代理程式而設計。

每個版本都包含 `SKILL.md`，用來教導相容的代理程式如何透過 CLI 操作 Revit。

### 支援的代理程式

|代理程式|整合狀態|
|---|---|
|Claude Code|支援|
|Cursor|支援|
|OpenAI Codex|支援|
|Trae|支援|
|Trae CN|支援|
|CodeBuddy|支援|
|WorkBuddy|支援|
|Kimi|支援|

### 安裝代理程式 Skill

為一個或多個代理程式安裝（以逗號分隔 ID）：

```powershell
.\revit-cli.exe skill install --agent claude,cursor,codebuddy
```

為所有偵測到的代理程式安裝：

```powershell
.\revit-cli.exe skill install --all
```

安裝至目前的儲存庫，而非使用者設定檔：

```powershell
.\revit-cli.exe skill install --agent claude --project
```

此命令會先將用戶端執行檔放在 `%LOCALAPPDATA%\revit-cli\bin\`，再將 `SKILL.md` 安裝到各代理程式的 Skill 目錄，並在檔案中設定指向該執行檔的路徑。若代理程式已安裝 Skill，重複執行安裝命令不會造成任何變更；升級 Revit CLI 後，請執行 `skill update`，更新所有已安裝的副本。

### 管理代理程式 Skill

```powershell
# 顯示所有已偵測到的代理程式及 Skill 安裝狀態
.\revit-cli.exe skill show

# 升級後更新已安裝的副本
.\revit-cli.exe skill update

# 從指定代理程式移除 Skill
.\revit-cli.exe skill uninstall --agent cursor

# 從所有已安裝位置移除 Skill
.\revit-cli.exe skill uninstall --all
```

### AI 代理程式能做什麼？

連線後，你可以要求 AI 代理程式執行下列工作：

- 建立牆、門、窗及其他建築元件。
- 檢查現有 BIM 模型並擷取元件資訊。
- 建置及修改機電（MEP）系統。
- 分析參數及模型屬性。
- 產生自訂 Revit API 指令碼。
- 自動化重複性的建模操作。
- 當內建命令無法滿足需求時，探索可用的 Revit API 功能。

代理程式會利用可用的命令結構描述及 API 參考資料，判斷如何與 Revit 互動。

**從自然語言指示到實際 BIM 操作。**

### 探索更多可能

只要描述你的需求，AI 代理程式就會判斷如何操作 Revit。

**建築設計**

`設計一棟現代兩層樓別墅，包含挑高兩層的客廳、落地玻璃、懸浮樓梯及開放式廚房，並直接在 Revit 中建立相應的建築元件。`

**模型檢查**

`分析這個模型，並彙整所有牆、房間、門及其重要參數。`

**機電自動化**

`沿著主走廊建立一條高度為 3 公尺的電纜架路徑。`

**視圖管理**

`建立一個 3D 協調視圖，隔離顯示機電元件，並設定適當的剖面框。`

**模型稽核**

`找出名稱缺漏、編號重複或面積為零的房間。`

**自訂 API**

`撰寫並執行 C# 指令碼，找出所有底部偏移量大於 200 mm 的牆。`

**多執行個體**

`比較目前執行中的 Revit 2022 與 2024 專案，其房間面積及牆的數量。`

<a id="uninstall"></a>

## 解除安裝

### 1. 移除代理程式 Skill

如果你已將 `SKILL.md` 安裝至 AI 程式碼代理程式，請將它移除：

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. 移除橋接增益集

關閉所有正在執行的 Revit 執行個體，然後執行：

```powershell
.\revit-cli.exe configure teardown
```

解除安裝程式會掃描所有偵測到的 Revit 版本，並從各版本的 `Addins` 資料夾移除橋接增益集檔案。下次啟動 Revit 時，便不會再載入橋接程式碼。

### 3. 移除用戶端資料（選用）

上述 teardown 不會刪除用戶端端的狀態資料。如要移除，請刪除下列資料夾：

|資料夾|內容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|執行個體登錄資料、結構描述快取、API 金鑰檔案|
|`%LOCALAPPDATA%\RevitCliBridge\`|橋接記錄及設定視窗狀態|

### 檢查剩餘項目

```powershell
.\revit-cli.exe configure check
```

此命令會回報正在執行的執行個體、各 Revit 版本已安裝的增益集，以及用戶端資料路徑。

---

## 從原始碼建置

Revit CLI 使用 Go 和 C# 建置。

### 先決條件

|相依項目|版本|
|---|---|
|.NET SDK|6.0.x 和 7.0.x|
|Go|1.26.11+|

### 建置所有元件

複製儲存庫：

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

執行整合建置指令碼：

```powershell
.\build.ps1
```

建置指令碼會：

1. 建置適用於 Revit 2019 至 2024 的 Revit Bridge（使用 `-RevitVersions` 選取部分版本）。
2. 編譯 Go CLI 用戶端。
3. 封裝可供發行的套件及 NuGet SDK 產物。

建置輸出會產生在 `dist/` 目錄中。

### 個別建置元件

```powershell
# 建置橋接增益集
cd bridge
.\build.ps1

# 建置 CLI 用戶端
cd ..\client
.\build.ps1
```

---

<a id="documentation"></a>

## 文件

如需更多詳細資訊，請參閱專案文件：

|資源|說明|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|下載最新的執行檔|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit 增益集原始碼及文件|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI 用戶端原始碼及文件|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|版本歷程及變更記錄|

---

## 授權條款

MIT — 請參閱 [LICENSE](LICENSE)
