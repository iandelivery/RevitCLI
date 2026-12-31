# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>讓 Autodesk Revit 進入 AI Agent 與自動化的世界。</strong> </p>

<p align="center"> 直接從終端機、腳本或 AI 寫程式 Agent 控制 Revit、自動化 BIM 工作流程並執行 Revit API 操作。<br/>支援 Revit 2019、2020、2021、2022、2023 和 2024</p>

<p align="center"> <a href="#功能特色">功能特色</a> • <a href="#架構">架構</a> • <a href="#快速開始">快速開始</a> • <a href="#範例">範例</a> • <a href="#ai-agent-整合">AI Agent</a> • <a href="#解除安裝">解除安裝</a> • <a href="#文件">文件</a> </p>

---

## 什麼是 Revit CLI

**Revit CLI 是一座透過命令列介面與 HTTP 服務介接 Autodesk Revit API 的自動化橋接器。**

它把外部應用程式、自動化腳本和 AI Agent 直接連上執行中的 Revit 工作階段。

不用手動點選 Revit 介面，你就能透過程式：

- 建立與修改 BIM 元素。
- 查詢模型資料並檢查元素屬性。
- 建立建築與 MEP 系統。
- 管理圖面／文件、視圖與參數。
- 針對 Revit API 執行自訂 C# 程式碼。
- 搭配 AI Agent 自動化複雜的工作流程。

Revit CLI 以 **Go 與 C#** 打造，結合了輕量級命令列用戶端與原生 Revit 外掛程式。

**讓你的 Revit 模型變得可程式化，也讓 AI Agent 成為你的 BIM 操作員。**

## 功能特色

### AI 原生 BIM 自動化

透過內建且相容 Open Skill 的 `SKILL.md`，把 Revit 接進現代 AI 寫程式 Agent。

支援整合的 Agent 包括：

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- Trae CN
- CodeBuddy
- WorkBuddy
- Kimi

讓你的 AI Agent 自行探索可用指令、理解 Revit API，並用自然語言指令操作模型。

### 112 個內建指令

涵蓋日常 Revit 操作到進階 BIM 自動化的完整指令集。

|類別|能力|
|---|---|
|元素|查詢、檢查、建立與修改元素|
|建築|牆、門、窗、房間等|
|機電|風管、水管、電纜線架、配件與連接|
|參數|讀取與修改元素參數|
|視圖|匯出視圖並管理視覺化設定|
|文件|檢查與管理作用中文件|
|幾何|包圍盒、剖面框與空間操作|
|API|針對 Revit API 執行自訂 C#|

### 直接存取 Revit API

不只限於預設指令。

使用 `execute_raw` 直接對 Revit API 執行自訂 C# 程式碼。

- 從檔案、標準輸入或命令列參數執行腳本。
- 呼叫內建指令尚未涵蓋的 Revit API 功能。
- 在執行階段啟用或停用 raw 執行。
- 不用改動橋接器本身就能擴充自動化能力。

### 即時串流傳輸

耗時的 Revit 操作不再是黑箱。

Revit CLI 支援 Server-Sent Events（SSE），提供即時執行狀態：

- 請求已接受
- 操作進度
- 操作完成
- 執行錯誤

打造具即時回饋的自動化流程，在操作進行時隨時掌握狀況。

### 多實例支援

同時操作多個 Revit 工作階段。

- 支援不同 Revit 版本平行執行。
- 為每個實例自動分配連接埠。
- 使用 `revit-cli list` 尋找執行中的實例。
- 指定特定的 Revit 版本或行程 ID。
- 維護各自獨立的實例登錄。

### 智慧單位契約

別讓你的 AI Agent 盲猜 Revit 的內部單位。

Revit CLI 提供一致的單位契約：

- 使用 `--units` 針對單次呼叫指定單位。
- 使用 `--units project` 沿用專案顯示單位。
- 查詢作用中專案的單位設定。
- 自動轉換輸入與輸出的單位。
- 在每次回應中回傳實際生效的單位。

支援的單位類型包含長度、面積、體積與角度。

### 更安全的自動化

內建多項機制，讓自動化操作更穩健、可預期：

- **試執行模式：** 實際執行前先預覽支援的操作。
- **文件驗證：** 使用 `--expect-document` 確認目標文件處於作用中狀態。
- **請求 ID：** 重試請求時避免重複執行。
- **逾時控制：** 設定執行時間上限。
- **結構化輸出：** 方便程式解析的 JSON 結果。
- **實例指定：** 明確鎖定目標 Revit 行程。

### 無人值守 Agent

Agent 迴圈可以在沒有人看著螢幕的情況下執行數小時。橋接器發布它看到的狀態，用戶端把這些狀態變成一個動作：

- **宿主狀態：** `GET /api/host`、帶金鑰的 `GET /api/health` 以及每個 SSE 心跳都攜帶 `ui_state`（`idle`、`running`、`waiting_for_user`、`unresponsive`）、作用中工作、佇列深度、對話框，以及 UI 執行緒上次回應距今的時間；超過 `hang_threshold_seconds` 的卡頓讀作 `unresponsive`，它只是提示，永遠不會結束工作。對話框截圖在 `/api/host/dialog.png`。
- **對話框階梯：** 一份拒絕清單、revit-cli 資料目錄下 `dialog_rules.json` 中的使用者規則、請求裡宣告的回答（`dialog_answers`），以及一段等待（`dialog_wait_seconds`）。等待會提出一個決策，由人用 `revit-cli decide` 或 `revit-cli task answer <id> --button <b>` 回答；沒有人準時回答的對話框走 Revit 原生流程。
- **人工決策：** 沒有規則涵蓋的對話框、破壞性操作、未知結果或需要複核的變更都會變成一筆記錄，帶 TTL、允許的選項和可選的授權（`once` 或 `task`）。一次性權杖透過 `REVIT_CLI_DECISION_TOKEN` 傳遞，絕不作為參數；`revit-cli wait --human` 阻塞到第一個待決決策出現，`revit-cli decide <id> <choice>` 回答它。拒絕也是一個普通的選項。
- **工作真相：** 每個工作帶 `outcome`（`applied`、`rolled_back`、`not_started`、`unknown`），每次狀態變更在回報前先寫入只附加的操作帳本，重新啟動時仍開啟的工作讀作 `lost`，排在一個長工作之後的 pending 工作透過 `POST /api/task/{id}/skip` 結束（當這是解法時 `revit-cli next` 會給出該 skip），寫入的 `receipt` 列出它建立、刪除和修改的圖元。
- **唯一下一步動作：** `revit-cli next` 把橋接器回報的事實映射為 `next_action {do, run}` 並以它退出；每個以 2、3 或 4 退出的動態指令印出一行 `next_action:`。退出碼：0 成功，1 用法錯誤，2 無法連線或認證被拒，3 逾時且仍在執行，4 失敗、已回滾、結果未知，或在等人期間寫入被拒，5 等待人工（來自 `next`、`wait`、`decide`、`task answer` 和 `run resume`），6 未開始（用新的請求 id 重送），7 宿主無回應。
- **執行日誌：** `--run <id>` 在一個步驟送出時附加一行，在橋接器回答時再附加一行，位於 revit-cli 資料目錄下，所以用戶端在步驟中途被殺掉也不會丟失請求 id；`revit-cli run resume <id>` 唯讀並給出下一步，`revit-cli run continue <id>` 帶 `expected_document` 執行它，`--fingerprint <key>` 由鍵、指令及其參數推導請求 id，因此重試是重播而不是再跑一遍。

### 可擴充的外掛架構

打造屬於你自己的 Revit CLI 指令。

橋接器提供 `IBridgeCommand` 介面，方便實作第三方指令處理器。

基於 NuGet 的抽象 SDK ，不用修改橋接器核心，就能擴充指令集。

### 自動化安裝

不用手動複製外掛檔案就能快速上手。

```powershell
revit-cli.exe configure setup
```

安裝程式會自動偵測可用的 Revit 版本，並部署對應的橋接器元件。

---

## 架構

Revit CLI 由兩個主要元件組成：

|元件|技術|職責|
|---|---|---|
|CLI 用戶端|Go|指令執行、HTTP 通訊與 SSE 串流傳輸|
|Revit 橋接器|C# / .NET|HTTP 伺服器與 Revit API 執行|

### 運作方式

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI 用戶端  │   stream                 │     (Revit 外掛程式)         │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE 事件流             │  接收 HTTP 請求，在 Revit    │
│              │◄───────────────────────  │  主執行緒執行並串流輸出。    │
│              │   event: accepted        │                              │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### 多實例架構

每個執行中的 Revit 實例都會向橋接器探索機制註冊自己。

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
                   │  CLI Client     │
                   │  revit-cli list │
                   │  --revit 2022   │
                   │  --pid 5678     │
                   └─────────────────┘
```

每個實例都有各自的 HTTP 端點，可以獨立被探索與指定。

---

## 快速開始

### 1. 下載

下載最新版本：

[**下載 Revit CLI**](https://github.com/iandelivery/RevitCLI/releases/latest)

將下載的壓縮檔解壓縮到你指定的資料夾：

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

### 2. 安裝 Revit 橋接器

在解壓縮後的目錄開啟 PowerShell：

```powershell
.\revit-cli.exe configure setup
```

安裝程式會自動偵測已安裝的 Revit 版本，並部署對應的橋接器。

### 3. 啟動 Revit

啟動 Autodesk Revit。

當設定中已啟用時，橋接器會以 AI 模式自動啟動。若要關閉橋接器，請點選 **Revit CLI Bridge** 功能區頁籤上的 **Settings** 按鈕開啟設定視窗。

### 4. 驗證連線

```powershell
.\revit-cli.exe ping
```

列出目前可用的 Revit 實例：

```powershell
.\revit-cli.exe list
```

### 5. 執行第一個指令

```powershell
.\revit-cli.exe commands
```

恭喜！現在你可以直接從命令列操作 Revit 環境了。

## 範例

以下提供幾個常見的 Revit CLI 使用情境。

### 探索執行中的 Revit 實例

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### 查詢模型元素

```
# 找出所有牆
revit-cli.exe get_elements --category OST_Walls

# 查詢專案單位
revit-cli.exe get_units
```

### 建立建築元素

```
# 建立一面牆
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  --level_id 3001
```

### 自動化 MEP 系統

```
# 建立一段電纜線架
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
# 建立一段水管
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

# 停用剖面框
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 控制單位

```
# 以英呎作為長度單位
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# 沿用作用中專案的單位
revit-cli.exe --units project get_rooms
```

## AI Agent 整合

Revit CLI 專為 AI 寫程式 Agent 而設計。

每個發行版本都會附上 `SKILL.md`，引導相容的 Agent 透過 CLI 與 Revit 互動。

### 支援的 Agent

|Agent|整合狀態|
|---|---|
|Claude Code|支援|
|Cursor|支援|
|OpenAI Codex|支援|
|Trae|支援|
|Trae CN|支援|
|CodeBuddy|支援|
|WorkBuddy|支援|
|Kimi|支援|

### 安裝 Agent Skill

幫一個或多個 Agent 安裝 skill（逗號分隔的 id）：

```powershell
.\revit-cli.exe skill install --agent claude,cursor,codebuddy
```

幫所有偵測到的 Agent 安裝：

```powershell
.\revit-cli.exe skill install --all
```

安裝到目前的專案儲存庫，而不是使用者目錄：

```powershell
.\revit-cli.exe skill install --agent claude --project
```

這組指令會把用戶端執行檔一次性放到 `%LOCALAPPDATA%\revit-cli\bin\`，再把 `SKILL.md` 裝進每個 Agent 的 skill 目錄，並讓其中的路徑指向該執行檔。對已安裝的 Agent 重新執行不會改變任何東西；升級 Revit CLI 後執行 `skill update` 重新整理所有已安裝的副本。

### 管理 Agent Skill

```powershell
# 顯示偵測到的 Agent 與各自的 skill 安裝狀態
.\revit-cli.exe skill show

# 升級後更新已安裝的副本
.\revit-cli.exe skill update

# 從指定的 Agent 移除 skill
.\revit-cli.exe skill uninstall --agent cursor

# 從所有已安裝的位置移除
.\revit-cli.exe skill uninstall --all
```

### AI Agent 能做什麼？

連線完成後，你可以交辦 AI Agent 處理這些任務：

- 建立牆、門、窗等建築元素。
- 檢查既有 BIM 模型並擷取元素資訊。
- 建立與修改 MEP 系統。
- 分析參數和模型屬性。
- 產生自訂 Revit API 腳本。
- 自動化重複性的建模工作。
- 在內建指令不夠用時，探索可用的 Revit API 功能。

Agent 會依據可用的指令 schema 與 API 參考文件，決定如何與 Revit 互動。

**從自然語言直接轉化為實際的 BIM 操作。**

### 探索各種可能

只要說出你的需求，AI Agent 就會想辦法跟 Revit 協作。

**建築設計**

`設計一棟現代雙層別墅，包含挑高客廳、落地玻璃、懸浮樓梯與開放式廚房，並直接在 Revit 中建立建築元素。`

**模型檢查**

`分析這個模型，彙總所有牆、房間、門及其關鍵參數。`

**機電自動化**

`沿著主走廊在 3 公尺高程建立一條電纜線架路線。`

**視圖管理**

`建立一個 3D 協調視圖，隔離 MEP 元素，並設定合適的剖面框。`

**模型稽核**

`找出缺少名稱、編號重複或面積為零的房間。`

**自訂 API**

`撰寫並執行一段 C# 腳本，找出所有基準面偏移大於 200 mm 的牆。`

**多實例**

`比較目前執行中的 Revit 2022 與 2024 專案的房間面積與牆數量。`

---

## 解除安裝

### 1. 移除 Agent Skill

如果你曾把 `SKILL.md` 安裝到了 AI 寫程式 Agent，請先移除：

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. 移除橋接器外掛程式

先關閉所有執行中的 Revit 實例，接著執行：

```powershell
.\revit-cli.exe configure teardown
```

解除安裝程式會掃描每個偵測到的 Revit 版本，並從各自的 `Addins` 資料夾移除橋接器外掛檔案。下次啟動 Revit 時就不會再載入橋接器程式碼。

### 3. 移除用戶端資料（選用）

上述解除安裝步驟不會動到用戶端端的狀態資料。若要一併清除，可刪除以下資料夾：

|資料夾|內容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|實例登錄、schema 快取、API key 檔案|
|`%LOCALAPPDATA%\RevitCliBridge\`|橋接器日誌檔與設定視窗狀態|

### 檢查剩餘狀態

```powershell
.\revit-cli.exe configure check
```

這會列出目前執行中的實例、各 Revit 版本已安裝的外掛，以及用戶端資料路徑。

---

## 從原始碼建置

Revit CLI 是用 Go 和 C# 建置而成的。

### 前置需求

|依賴|版本|
|---|---|
|.NET SDK|6.0.x 和 7.0.x|
|Go|1.26.11+（固定於 `client/go.mod` 與 CI）|

### 建置完整專案

先複製儲存庫：

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

接著執行整合建置腳本：

```powershell
.\build.ps1
```

建置腳本會：

1. 預設為 Revit 2019 到 2022 建置 Revit 橋接器（`bridge\build.ps1` 會建置全部六個版本，2019 到 2024）。
2. 編譯 Go CLI 用戶端。
3. 打包可直接發佈的發行包和 NuGet SDK 產物。

建置輸出產生在 `dist/` 目錄。

### 建置單一元件

```powershell
# 建置橋接器
cd bridge
.\build.ps1

# 建置 CLI 用戶端
cd ..\client
.\build.ps1
```

---

## 文件

更多詳細資訊請瀏覽專案文件：

|資源|說明|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|下載最新執行檔／發行包|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit 外掛程式原始碼與文件|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI 用戶端原始碼與文件|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|版本紀錄與變更說明|

---

## 授權條款

MIT — 詳見 [LICENSE](LICENSE)
