# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>讓 Autodesk Revit 進入 AI Agent 與自動化的世界。</strong> </p>

<p align="center"> 從終端機、腳本或 AI 編程 Agent 直接控制 Revit、自動化 BIM 工作流程並執行 Revit API 操作。<br/>支援 Revit 2019、2020、2021、2022、2023 和 2024</p>

<p align="center"> <a href="#功能特性">功能特性</a> • <a href="#架構">架構</a> • <a href="#快速開始">快速開始</a> • <a href="#範例">範例</a> • <a href="#ai-agent-整合">AI Agent</a> • <a href="#解除安裝">解除安裝</a> • <a href="#文件">文件</a> </p>

---

## 什麼是 Revit CLI

**Revit CLI 是一個透過命令列介面和 HTTP 服務暴露 Autodesk Revit API 的自動化橋接。**

它將外部應用程式、自動化腳本和 AI Agent 直接連接到執行中的 Revit 工作階段。

無需手動操作 Revit 介面，你可以程式化地：

- 建立和修改 BIM 元素。
- 查詢模型資料並檢查元素屬性。
- 建置建築和 MEP 系統。
- 管理文件、視圖和參數。
- 對 Revit API 執行自訂 C# 程式碼。
- 使用 AI Agent 自動化複雜工作流程。

Revit CLI 基於 **Go 和 C#** 建置，組合了輕量級命令列用戶端與原生 Revit 外掛程式。

**你的 Revit 模型變得可程式化。你的 AI Agent 成為 BIM 操作員。**

## 功能特性

### AI 原生 BIM 自動化

使用內建的 Open Skill 相容 `SKILL.md`，將 Revit 連接到現代 AI 編程 Agent。

支援的整合包括：

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- CodeBuddy
- WorkBuddy
- Kimi

讓你的 AI Agent 探索可用命令、理解 Revit API，並透過自然語言指令執行模型操作。

### 112 個內建命令

涵蓋日常 Revit 操作和進階 BIM 自動化的完整命令庫。

|類別|能力|
|---|---|
|元素|查詢、檢查、建立和修改元素|
|建築|牆、門、窗、房間等|
|機電|風管、管道、電纜線架、配件和連接|
|參數|讀取和修改元素參數|
|視圖|匯出視圖並管理視覺化設定|
|文件|檢查和管理作用中文件|
|幾何|包圍盒、剖面框和空間操作|
|API|對 Revit API 執行自訂 C#|

### 直接存取 Revit API

超越預定義命令。

使用 `execute_raw` 直接對 Revit API 執行自訂 C# 程式碼。

- 從檔案、標準輸入或命令列引數執行指令碼。
- 存取內建命令未涵蓋的 Revit API 功能。
- 在執行期啟用或停用 raw 執行。
- 無需修改橋接器本身即可擴充自動化。

### 即時串流傳輸

長時間執行的 Revit 操作不再是黑盒。

Revit CLI 支援伺服器傳送事件（SSE），提供即時執行更新：

- 請求已接受
- 操作進度
- 操作完成
- 執行錯誤

建置回應式自動化工作流程，在操作發生時監控它們。

### 多實例支援

同時處理多個 Revit 工作階段。

- 支援不同 Revit 版本並行執行。
- 為每個實例自動分配連接埠。
- 使用 `revit-cli list` 探索執行中的實例。
- 定位特定的 Revit 版本或處理程序 ID。
- 維護獨立的實例登錄。

### 智慧單位契約

永遠不讓你的 AI Agent 猜測 Revit 的內部單位。

Revit CLI 提供一致的單位契約：

- 使用 `--units` 按次指定單位。
- 使用 `--units project` 跟隨專案顯示單位。
- 查詢作用中專案的單位組態。
- 自動轉換單位輸入和輸出。
- 在每個回應中回顯有效單位。

支援的單位類型包括長度、面積、體積和角度。

### 更安全的自動化

內建能力讓自動化操作更加可預測：

- **試執行模式：** 在執行前預覽受支援的操作。
- **文件驗證：** 使用 `--expect-document` 確保目標文件處於作用中狀態。
- **請求 ID：** 重試請求時避免重複執行。
- **逾時控制：** 組態執行預算。
- **結構化輸出：** 機器可讀的 JSON 結果。
- **實例定位：** 明確選擇目標 Revit 處理程序。

### 可擴充的外掛程式系統

建置你自己的 Revit CLI 命令。

橋接器提供 `IBridgeCommand` 介面，用於實作第三方命令處理器。

基於 NuGet 的抽象 SDK 讓你無需修改橋接器核心即可擴充命令庫。

### 自動化安裝

無需手動複製外掛程式檔案即可開始使用。

```powershell
revit-cli.exe configure setup
```

安裝程式偵測可用的 Revit 版本，並自動部署對應的橋接組件。

---

Revit CLI 由兩個主要組件組成：

|組件|技術|職責|
|---|---|---|
|CLI 用戶端|Go|命令執行、HTTP 通訊和 SSE 串流傳輸|
|Revit 橋接器|C# / .NET|HTTP 伺服器和 Revit API 執行|

### 運作方式

```mermaid
flowchart LR
    A["AI Agent / 腳本 / 終端機"] --> B["Revit CLI 用戶端<br/>Go"]
    B -->|"HTTP 請求"| C["Revit 橋接器<br/>C# 外掛程式"]
    C --> D["Revit API"]
    D --> E["Autodesk Revit"]
    C -->|"SSE 進度事件"| B
    B -->|"JSON 結果"| A
```

### 多實例架構

每個執行中的 Revit 實例都會向橋接器探索系統註冊自身。

```mermaid
flowchart TB
    CLI["Revit CLI"]

    REG["實例登錄"]

    CLI <--> REG

    subgraph INSTANCES["執行中的 Revit 實例"]
        direction LR

        subgraph R20["Revit 2020"]
            A["Revit 橋接器"]
            A1["連接埠: 5021"]
            A2["PID: 1234"]
            A --- A1
            A --- A2
        end

        subgraph R22A["Revit 2022 - 實例 1"]
            B["Revit 橋接器"]
            B1["連接埠: 5041"]
            B2["PID: 5678"]
            B --- B1
            B --- B2
        end

        subgraph R22B["Revit 2022 - 實例 2"]
            C["Revit 橋接器"]
            C1["連接埠: 5042"]
            C2["PID: 9012"]
            C --- C1
            C --- C2
        end
    end

    REG <--> A
    REG <--> B
    REG <--> C

    CLI -.->|"按版本或 PID 定位"| REG
```

每個實例都有自己的 HTTP 端點，可以獨立探索和定位。

---

## 快速開始

### 1. 下載

下載最新版本：

[**⬇️ 下載 Revit CLI**](https://github.com/iandelivery/RevitCLI/releases/latest)

將發行壓縮包解壓縮到你選擇的位置：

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

在解壓縮目錄中開啟 PowerShell：

```powershell
.\revit-cli.exe configure setup
```

安裝程式自動偵測已安裝的 Revit 版本，並部署對應的橋接器。

### 3. 啟動 Revit

啟動 Autodesk Revit。

橋接器在組態中啟用時以 AI 模式自動啟動。需要關閉橋接器時，點擊 **Revit CLI Bridge** 功能區索引標籤中的 **Setting** 按鈕開啟設定對話框。

### 4. 驗證連線

```powershell
.\revit-cli.exe ping
```

列出可用的 Revit 實例：

```powershell
.\revit-cli.exe list
```

### 5. 執行第一個命令

```powershell
.\revit-cli.exe commands
```

恭喜！你的 Revit 環境現在可以透過命令列存取了。

## 範例

以下是一些你可以用 Revit CLI 做的事情。

### 探索執行中的 Revit 實例

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### 查詢模型元素

```
# 尋找所有牆
revit-cli.exe elements -c OST_Walls

# 檢查專案單位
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
  -l 3001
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
  -l 3001
```

```
# 建立一段管道
revit-cli.exe create_pipe `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  -l 3001 `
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
# 使用英呎作為長度單位
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# 跟隨作用中專案的單位
revit-cli.exe --units project get_rooms
```

## AI Agent 整合

Revit CLI 專為 AI 編程 Agent 設計。

每個發行版本都包含一個 `SKILL.md` 檔案，教導相容的 Agent 如何透過 CLI 與 Revit 互動。

### 支援的 Agent

|Agent|整合|
|---|---|
|Claude Code|支援|
|Cursor|支援|
|OpenAI Codex|支援|
|Trae|支援|
|Trae CN|支援|
|CodeBuddy|支援|
|WorkBuddy|支援|
|Kimi|支援|

### 安裝 Agent skill

為 Claude Code 和 CodeBuddy 安裝 skill：

```powershell
.\revit-cli.exe skill install --agent claude,codebuddy
```

為所有偵測到的 Agent 安裝：

```powershell
.\revit-cli.exe skill install --all
```

安裝到目前儲存庫而不是使用者目錄：

```powershell
.\revit-cli.exe skill install --agent claude --project
```

該命令會把 `SKILL.md` 和用戶端二進位檔案複製到 Agent 的 skill 目錄，對所有支援的 Agent 做法一致。升級 Revit CLI 後重新執行一次即可重新整理已安裝的副本。

### 管理 Agent skill

```powershell
# 顯示每個偵測到的 Agent 以及 skill 是否已安裝
.\revit-cli.exe skill show

# 升級後重新整理已安裝的副本
.\revit-cli.exe skill update

# 從指定 Agent 移除 skill
.\revit-cli.exe skill uninstall --agent cursor

# 從所有已安裝位置移除
.\revit-cli.exe skill uninstall --all
```

### AI Agent 能做什麼？

連線之後，你可以讓 AI Agent 執行以下任務：

- 建立牆、門、窗和其他建築元素。
- 檢查現有 BIM 模型並擷取元素資訊。
- 建置和修改 MEP 系統。
- 分析參數和模型屬性。
- 產生自訂 Revit API 指令碼。
- 自動化重複性的建模操作。
- 當內建命令不夠用時，探索可用的 Revit API 功能。

Agent 使用可用的命令 schema 和 API 參考來決定如何與 Revit 互動。

**從自然語言到實際的 BIM 操作。**

### 探索可能性

只需描述你想要的。你的 AI Agent 會弄清楚如何與 Revit 互動。

**建築設計**

`設計一棟現代雙層別墅，帶挑高客廳、落地玻璃、懸浮樓梯和開放式廚房。直接在 Revit 中建立建築元素。`

**模型檢查**

`分析這個模型，彙總所有牆、房間、門及其關鍵參數。`

**機電自動化**

`沿主走廊在 3 米高程建立一條電纜線架路由。`

**視圖管理**

`建立一個 3D 協調視圖，隔離 MEP 元素，並設定合適的剖面框。`

**模型稽核**

`找出缺少名稱、編號重複或面積為零的房間。`

**自訂 API**

`撰寫並執行一個 C# 指令碼，找出所有基準面偏移大於 200 mm 的牆。`

**多實例**

`比較我執行中的 Revit 2022 和 2024 專案的房間面積和牆數量。`

---

## 解除安裝

### 1. 移除 Agent skill

如果你把 `SKILL.md` 安裝到了 AI 編程 Agent，先移除它：

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. 移除橋接器外掛程式

關閉所有執行中的 Revit 實例，然後：

```powershell
.\revit-cli.exe configure teardown
```

解除安裝程式掃描每個偵測到的 Revit 版本，並從各 `Addins` 資料夾移除橋接器外掛程式檔案。下次啟動 Revit 時將不再載入任何橋接器程式碼。

### 3. 移除用戶端資料（可選）

上面的解除安裝不會觸碰用戶端側狀態。刪除以下資料夾即可移除：

|資料夾|內容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|實例登錄、schema 快取、API key 檔案|
|`%LOCALAPPDATA%\RevitCliBridge\`|橋接器記錄檔和設定視窗狀態|

### 檢查剩餘內容

```powershell
.\revit-cli.exe configure check
```

報告執行中的實例、每個 Revit 版本已安裝的外掛程式，以及用戶端資料路徑。

---

## 從原始碼建置

Revit CLI 使用 Go 和 C# 建置。

### 前置條件

|依賴|版本|
|---|---|
|.NET SDK|6.0.x 和 7.0.x|
|Go|1.26.11+（固定於 `client/go.mod` 和 CI）|

### 建置全部

複製儲存庫：

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

執行統一建置腳本：

```powershell
.\build.ps1
```

建置腳本會：

1. 為受支援的 Revit 版本建置 Revit 橋接器。
2. 編譯 Go CLI 用戶端。
3. 產生 API 文件。
4. 封裝可直接發行的發行包和 NuGet SDK 產物。

建置輸出產生在 `dist/` 目錄。

### 建置單一組件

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

|資源|描述|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|下載最新二進位檔案|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit 外掛程式原始碼與文件|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI 用戶端原始碼與文件|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|版本歷史與變更|

---

## 授權條款

MIT — 見 [LICENSE](LICENSE)
