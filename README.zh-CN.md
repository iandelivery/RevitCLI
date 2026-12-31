# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>让 Autodesk Revit 进入 AI Agent 与自动化的世界。</strong> </p>

<p align="center"> 从终端、脚本或 AI 编程 Agent 直接控制 Revit、自动化 BIM 工作流并执行 Revit API 操作。<br/>支持 Revit 2019、2020、2021、2022、2023 和 2024</p>

<p align="center"> <a href="#功能特性">功能特性</a> • <a href="#架构">架构</a> • <a href="#快速开始">快速开始</a> • <a href="#示例">示例</a> • <a href="#ai-agent-集成">AI Agent</a> • <a href="#卸载">卸载</a> • <a href="#文档">文档</a> </p>

---

## 什么是 Revit CLI

**Revit CLI 是一个通过命令行接口和 HTTP 服务暴露 Autodesk Revit API 的自动化桥接。**

它将外部应用程序、自动化脚本和 AI Agent 直接连接到运行中的 Revit 会话。

无需手动操作 Revit 界面，你可以编程化地：

- 创建和修改 BIM 元素。
- 查询模型数据并检查元素属性。
- 构建建筑和 MEP 系统。
- 管理文档、视图和参数。
- 针对 Revit API 执行自定义 C# 代码。
- 使用 AI Agent 自动化复杂工作流。

Revit CLI 基于 **Go 和 C#** 构建，组合了轻量级命令行客户端与原生 Revit 插件。

**你的 Revit 模型变得可编程。你的 AI Agent 成为 BIM 操作员。**

## 功能特性

### AI 原生 BIM 自动化

使用内置的 Open Skill 兼容 `SKILL.md`，将 Revit 连接到现代 AI 编程 Agent。

支持的集成包括：

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- Trae CN
- CodeBuddy
- WorkBuddy
- Kimi

让你的 AI Agent 发现可用命令、理解 Revit API，并通过自然语言指令执行模型操作。

### 112 个内置命令

覆盖日常 Revit 操作和高级 BIM 自动化的完整命令库。

|类别|能力|
|---|---|
|元素|查询、检查、创建和修改元素|
|建筑|墙、门、窗、房间等|
|机电|风管、水管、桥架、管件和连接|
|参数|读取和修改元素参数|
|视图|导出视图并管理可视化设置|
|文档|检查和管理活动文档|
|几何|包围盒、剖面框和空间操作|
|API|对 Revit API 执行自定义 C#|

### 直接访问 Revit API

超越预定义命令。

使用 `execute_raw` 直接对 Revit API 运行自定义 C# 代码。

- 从文件、标准输入或命令行参数执行脚本。
- 访问内置命令未覆盖的 Revit API 功能。
- 在运行时启用或禁用 raw 执行。
- 无需修改桥接器本身即可扩展自动化。

### 实时流式传输

长时间运行的 Revit 操作不再是黑盒。

Revit CLI 支持服务器发送事件（SSE），提供实时执行更新：

- 请求已接受
- 操作进度
- 操作完成
- 执行错误

构建响应式自动化工作流，在操作发生时监控它们。

### 多实例支持

同时处理多个 Revit 会话。

- 支持不同 Revit 版本并行运行。
- 为每个实例自动分配端口。
- 使用 `revit-cli list` 发现运行中的实例。
- 定位特定的 Revit 版本或进程 ID。
- 维护独立的实例注册。

### 智能单位契约

永远不让你的 AI Agent 猜测 Revit 的内部单位。

Revit CLI 提供一致的单位契约：

- 使用 `--units` 按次指定单位。
- 使用 `--units project` 跟随项目显示单位。
- 查询活动项目的单位配置。
- 自动转换单位输入和输出。
- 在每个响应中回显有效单位。

支持的单位类型包括长度、面积、体积和角度。

### 更安全的自动化

内置能力让自动化操作更加可预测：

- **试运行模式：** 在执行前预览受支持的操作。
- **文档验证：** 使用 `--expect-document` 确保目标文档处于活动状态。
- **请求 ID：** 重试请求时避免重复执行。
- **超时控制：** 配置执行预算。
- **结构化输出：** 机器可读的 JSON 结果。
- **实例定位：** 显式选择目标 Revit 进程。

### 无人值守 Agent

Agent 循环可以在无人看着屏幕的情况下运行数小时。桥接器发布它看到的状态，客户端把这些状态变成一个动作：

- **宿主状态：** `GET /api/host`、带密钥的 `GET /api/health` 以及每个 SSE 心跳都携带 `ui_state`（`idle`、`running`、`waiting_for_user`、`unresponsive`）、活动任务、队列深度、对话框以及 UI 线程上次响应距今的时间；超过 `hang_threshold_seconds` 的卡顿读作 `unresponsive`，它只是提示，永远不会结束任务。对话框截图在 `/api/host/dialog.png`。
- **对话框阶梯：** 一份拒绝列表、revit-cli 数据目录下 `dialog_rules.json` 中的用户规则、请求里声明的回答（`dialog_answers`），以及一段等待（`dialog_wait_seconds`）。等待会提出一个决策，由人用 `revit-cli decide` 或 `revit-cli task answer <id> --button <b>` 回答；无人按时回答的对话框走 Revit 原生流程。
- **人工决策：** 没有规则覆盖的对话框、破坏性操作、未知结果或需要复核的变更都会变成一条记录，带 TTL、允许的选项和可选的授权（`once` 或 `task`）。一次性令牌通过 `REVIT_CLI_DECISION_TOKEN` 传递，绝不作为参数；`revit-cli wait --human` 阻塞到第一个待决决策出现，`revit-cli decide <id> <choice>` 回答它。拒绝也是一个普通的选项。
- **任务真相：** 每个任务带 `outcome`（`applied`、`rolled_back`、`not_started`、`unknown`），每次状态变更在上报前先写入只追加的操作账本，重启时仍打开的任务读作 `lost`，排在一个长任务之后的 pending 任务通过 `POST /api/task/{id}/skip` 结束（当这是解法时 `revit-cli next` 会给出该 skip），写入的 `receipt` 列出它创建、删除和修改的图元。
- **唯一下一步动作：** `revit-cli next` 把桥接器报告的事实映射为 `next_action {do, run}` 并以它退出；每个以 2、3 或 4 退出的动态命令打印一行 `next_action:`。退出码：0 成功，1 用法错误，2 不可达或认证被拒，3 超时且仍在运行，4 失败、已回滚、结果未知，或在等人期间写入被拒，5 等待人工（来自 `next`、`wait`、`decide`、`task answer` 和 `run resume`），6 未开始（用新的请求 id 重发），7 宿主无响应。
- **运行日志：** `--run <id>` 在一个步骤发出时追加一行，在桥接器回答时再追加一行，位于 revit-cli 数据目录下，所以客户端在步骤中途被杀也不会丢失请求 id；`revit-cli run resume <id>` 只读并给出下一步，`revit-cli run continue <id>` 带 `expected_document` 执行它，`--fingerprint <key>` 由键、命令及其参数推导请求 id，因此重试是重放而不是再跑一遍。

### 可扩展的插件系统

构建你自己的 Revit CLI 命令。

桥接器提供 `IBridgeCommand` 接口，用于实现第三方命令处理器。

基于 NuGet 的抽象 SDK 让你无需修改桥接器核心即可扩展命令库。

### 自动化安装

无需手动复制插件文件即可开始使用。

```powershell
revit-cli.exe configure setup
```

安装程序检测可用的 Revit 版本，并自动部署对应的桥接组件。

---

## 架构

Revit CLI 由两个主要组件组成：

|组件|技术|职责|
|---|---|---|
|CLI 客户端|Go|命令执行、HTTP 通信和 SSE 流式传输|
|Revit 桥接器|C# / .NET|HTTP 服务器和 Revit API 执行|

### 工作原理

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI 客户端  │   stream                 │     (Revit 插件)             │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE 事件流             │  接收 HTTP 请求，在 Revit    │
│              │◄───────────────────────  │  主线程执行并流式输出。      │
│              │   event: accepted        │                              │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### 多实例架构

每个运行中的 Revit 实例都会向桥接器发现系统注册自身。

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

每个实例都有自己的 HTTP 端点，可以独立发现和定位。

---

## 快速开始

### 1. 下载

下载最新版本：

[**下载 Revit CLI**](https://github.com/iandelivery/RevitCLI/releases/latest)

将发布压缩包解压到你选择的位置：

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

### 2. 安装 Revit 桥接器

在解压目录中打开 PowerShell：

```powershell
.\revit-cli.exe configure setup
```

安装程序自动检测已安装的 Revit 版本，并部署相应的桥接器。

### 3. 启动 Revit

启动 Autodesk Revit。

桥接器在配置中启用时以 AI 模式自动启动。需要关闭桥接器时，点击 **Revit CLI Bridge** 功能区选项卡中的 **Settings** 按钮打开设置窗口。

### 4. 验证连接

```powershell
.\revit-cli.exe ping
```

列出可用的 Revit 实例：

```powershell
.\revit-cli.exe list
```

### 5. 运行第一个命令

```powershell
.\revit-cli.exe commands
```

恭喜！你的 Revit 环境现在可以通过命令行访问了。

## 示例

以下是一些你可以用 Revit CLI 做的事情。

### 发现运行中的 Revit 实例

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### 查询模型元素

```
# 查找所有墙
revit-cli.exe get_elements --category OST_Walls

# 检查项目单位
revit-cli.exe get_units
```

### 创建建筑元素

```
# 创建一面墙
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  --level_id 3001
```

### 自动化 MEP 系统

```
# 创建一段电缆桥架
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
# 创建一段水管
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

### 控制几何与视图

```
# 设置剖面框
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# 禁用剖面框
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 控制单位

```
# 使用英尺作为长度单位
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# 跟随活动项目的单位
revit-cli.exe --units project get_rooms
```

## AI Agent 集成

Revit CLI 专为 AI 编程 Agent 设计。

每个发布版本都包含一个 `SKILL.md` 文件，教会兼容的 Agent 如何通过 CLI 与 Revit 交互。

### 支持的 Agent

|Agent|集成|
|---|---|
|Claude Code|支持|
|Cursor|支持|
|OpenAI Codex|支持|
|Trae|支持|
|Trae CN|支持|
|CodeBuddy|支持|
|WorkBuddy|支持|
|Kimi|支持|

### 安装 Agent skill

为一个或多个 Agent 安装 skill（逗号分隔的 id）：

```powershell
.\revit-cli.exe skill install --agent claude,cursor,codebuddy
```

为所有检测到的 Agent 安装：

```powershell
.\revit-cli.exe skill install --all
```

安装到当前仓库而不是用户目录：

```powershell
.\revit-cli.exe skill install --agent claude --project
```

该命令把客户端二进制文件一次性放到 `%LOCALAPPDATA%\revit-cli\bin\`，再把 `SKILL.md` 装进每个 Agent 的 skill 目录，并让其中的路径指向该二进制文件。对已安装的 Agent 重新执行不会改变任何东西；升级 Revit CLI 后运行 `skill update` 刷新所有已安装的副本。

### 管理 Agent skill

```powershell
# 显示每个检测到的 Agent 以及 skill 是否已安装
.\revit-cli.exe skill show

# 升级后刷新已安装的副本
.\revit-cli.exe skill update

# 从指定 Agent 移除 skill
.\revit-cli.exe skill uninstall --agent cursor

# 从所有已安装位置移除
.\revit-cli.exe skill uninstall --all
```

### AI Agent 能做什么？

连接之后，你可以让 AI Agent 执行以下任务：

- 创建墙、门、窗和其他建筑元素。
- 检查现有 BIM 模型并检索元素信息。
- 构建和修改 MEP 系统。
- 分析参数和模型属性。
- 生成自定义 Revit API 脚本。
- 自动化重复性的建模操作。
- 当内置命令不够用时，探索可用的 Revit API 功能。

Agent 使用可用的命令 schema 和 API 参考来决定如何与 Revit 交互。

**从自然语言到实际的 BIM 操作。**

### 探索可能性

只需描述你想要的。你的 AI Agent 会弄清楚如何与 Revit 交互。

**建筑设计**

`设计一栋现代双层别墅，带挑高客厅、落地玻璃、悬浮楼梯和开放式厨房。直接在 Revit 中创建建筑元素。`

**模型检查**

`分析这个模型，汇总所有墙、房间、门及其关键参数。`

**MEP 自动化**

`沿主走廊在 3 米标高创建一条电缆桥架路由。`

**视图管理**

`创建一个 3D 协调视图，隔离 MEP 元素，并设置合适的剖面框。`

**模型审计**

`找出缺少名称、编号重复或面积为零的房间。`

**自定义 API**

`编写并执行一个 C# 脚本，找出所有基面偏移大于 200 mm 的墙。`

**多实例**

`比较我运行中的 Revit 2022 和 2024 项目的房间面积和墙数量。`

---

## 卸载

### 1. 移除 Agent skill

如果你把 `SKILL.md` 安装到了 AI 编程 Agent，先移除它：

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. 移除桥接器插件

关闭所有运行中的 Revit 实例，然后：

```powershell
.\revit-cli.exe configure teardown
```

卸载程序扫描每个检测到的 Revit 版本，并从各 `Addins` 文件夹移除桥接器插件文件。下次启动 Revit 时将不再加载任何桥接器代码。

### 3. 移除客户端数据（可选）

上面的卸载不会触碰客户端侧状态。删除以下文件夹即可移除：

|文件夹|内容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|实例注册表、schema 缓存、API key 文件|
|`%LOCALAPPDATA%\RevitCliBridge\`|桥接器日志和设置窗口状态|

### 检查剩余内容

```powershell
.\revit-cli.exe configure check
```

报告运行中的实例、每个 Revit 版本已安装的插件，以及客户端数据路径。

---

## 从源码构建

Revit CLI 使用 Go 和 C# 构建。

### 前置条件

|依赖|版本|
|---|---|
|.NET SDK|6.0.x 和 7.0.x|
|Go|1.26.11+（固定于 `client/go.mod` 和 CI）|

### 构建全部

克隆仓库：

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

运行统一构建脚本：

```powershell
.\build.ps1
```

构建脚本会：

1. 默认为 Revit 2019 到 2022 构建 Revit 桥接器（`bridge\build.ps1` 构建全部六个版本，2019 到 2024）。
2. 编译 Go CLI 客户端。
3. 打包可直接发布的发行包和 NuGet SDK 产物。

构建输出生成在 `dist/` 目录。

### 构建单个组件

```powershell
# 构建桥接器
cd bridge
.\build.ps1

# 构建 CLI 客户端
cd ..\client
.\build.ps1
```

---

## 文档

更多详细信息请浏览项目文档：

|资源|描述|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|下载最新二进制文件|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit 插件源码与文档|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI 客户端源码与文档|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|版本历史与变更|

---

## 许可证

MIT — 见 [LICENSE](LICENSE)
