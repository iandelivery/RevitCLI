# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>让 Autodesk Revit 接入 AI 智能体与自动化工作流。</strong> </p>

<p align="center">通过终端、脚本或 AI 编程智能体控制 Revit、自动化 BIM 工作流并执行 Revit API 操作。支持 Revit 2019、2020、2021、2022、2023 和 2024。</p>

<p align="center"> <a href="#features">功能特性</a> • <a href="#architecture">系统架构</a> • <a href="#quick-start">快速开始</a> • <a href="#examples">使用示例</a> • <a href="#ai-agent-integration">AI 智能体集成</a> • <a href="#uninstall">卸载</a> • <a href="#documentation">文档</a> </p>

---

## 什么是 Revit CLI？

**Revit CLI 是一座自动化桥梁，通过命令行界面和 HTTP 服务开放 Autodesk Revit API。**

它可以将外部应用程序、自动化脚本和 AI 智能体直接连接到正在运行的 Revit 会话。

无需再手动操作 Revit 界面，你可以通过程序完成以下工作：

- 创建和修改 BIM 构件。
- 查询模型数据并检查构件属性。
- 构建建筑及机电（MEP）系统。
- 管理文档、视图和参数。
- 执行直接调用 Revit API 的自定义 C# 代码。
- 借助 AI 智能体自动化复杂工作流。

Revit CLI 由 **Go 和 C#** 构建，将轻量级命令行客户端与原生 Revit 插件结合起来。

**让 Revit 模型变得可编程，让 AI 智能体成为 BIM 操作员。**

<a id="features"></a>

## 功能特性

### 面向 AI 的 BIM 自动化

通过随附的、兼容 Open Skill 规范的 `SKILL.md`，将 Revit 接入新一代 AI 编程智能体。

支持的集成包括：

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- Trae CN
- CodeBuddy
- WorkBuddy
- Kimi

AI 智能体可以发现可用命令、理解 Revit API，并根据自然语言指令执行模型操作。

### 内置 112 条命令

全面的命令库，覆盖日常 Revit 操作和高级 BIM 自动化需求。

|类别|功能|
|---|---|
|构件|查询、检查、创建和修改构件|
|建筑|墙、门、窗、房间等|
|机电（MEP）|风管、管道、电缆桥架、管件及连接|
|参数|读取和修改构件参数|
|视图|导出视图并管理可视化设置|
|文档|检查和管理当前文档|
|几何|包围盒、剖面框及空间运算|
|API|执行自定义 C# Revit API 代码|

### 直接访问 Revit API

不必局限于预定义命令。

使用 `execute_raw`，即可直接执行针对 Revit API 的自定义 C# 代码。

- 从文件、标准输入或命令行参数执行脚本。
- 访问内置命令尚未覆盖的 Revit API 功能。
- 在运行时启用或禁用原始代码执行。
- 无需修改桥接程序本身即可扩展自动化能力。

### 实时事件流

长时间运行的 Revit 操作不必再像黑盒一样难以观察。

Revit CLI 支持服务器发送事件（SSE），可实时推送执行状态：

- 请求已接受
- 操作进度
- 操作已完成
- 执行错误

据此构建能够实时监控操作过程、及时响应的自动化工作流。

### 多实例支持

可同时连接和操作多个 Revit 会话。

- 支持不同 Revit 版本并行运行。
- 为每个实例自动分配端口。
- 使用 `revit-cli list` 发现正在运行的实例。
- 指定目标 Revit 版本或进程 ID。
- 为各个实例维护独立的注册信息。

### 智能单位约定

不必再让 AI 智能体猜测 Revit 的内部单位。

Revit CLI 提供一致的单位约定：

- 每次调用都可以通过 `--units` 指定单位。
- 使用 `--units project` 时，采用项目显示单位。
- 查询当前项目的单位配置。
- 自动转换输入和输出中的长度、面积等量纲数据。
- 在每个响应中回显实际生效的单位。

支持的单位类型包括长度、面积、体积和角度。

### 更安全的自动化

内置机制让自动化操作更可预测：

- **试运行模式（Dry-run）：**执行前预览受支持的操作。
- **文档校验：**使用 `--expect-document` 确认当前激活的是预期文档。
- **请求 ID：**重试请求时避免重复执行。
- **超时控制：**配置执行时限。
- **结构化输出：**返回机器可读的 JSON 结果。
- **实例指定：**明确选择目标 Revit 进程。

### 无人值守的 AI Agent

即使 Revit 工作站前无人值守，也能让 AI Agent 持续、安全地运行。Revit CLI 会报告主机状态、处理弹窗，在需要时请求人工批准，并为 Agent 提供明确的下一步操作。

- **实时主机状态：**`GET /api/host`、带密钥的 `GET /api/health` 响应以及每次 SSE 心跳，都会报告 `ui_state`（`idle`、`running`、`waiting_for_user` 或 `unresponsive`）、当前任务、队列深度、当前对话框，以及 UI 线程上次响应至今的时间。超过 `hang_threshold_seconds` 后，主机会标记为 `unresponsive`。这只是状态提示，不会终止任务。可通过 `/api/host/dialog.png` 获取当前对话框截图。
- **自动处理对话框：**系统按顺序处理对话框：拒绝列表、用户规则（位于 revit-cli 数据目录中的 `dialog_rules.json`）、请求提供的 `dialog_answers`，最后是在 `dialog_wait_seconds` 等待后请求人工决策。用户可通过 `revit-cli decide` 或 `revit-cli task answer <id> --button <b>` 作出回应。若超时仍无人回应，则交由 Revit 原生机制处理。
- **关键操作由人工批准：**没有匹配规则的对话框、破坏性操作、结果未知的情况，以及需要审核的更改，都会生成待处理决策，并附带 TTL 和允许的选项。决策还可授予 `once`（仅一次）或 `task`（整个任务期间）的权限。一次性令牌通过 `REVIT_CLI_DECISION_TOKEN` 传递，绝不会放在命令行参数中。使用 `revit-cli wait --human` 等待第一个待处理决策，再用 `revit-cli decide <id> <choice>` 作答。拒绝也是有效选项。
- **可靠的任务结果记录：**每个任务都会报告 `outcome`：`applied`、`rolled_back`、`not_started` 或 `unknown`。每次状态变更都会先写入只追加的操作日志，再对外报告。主机重启时仍未结束的任务会标记为 `lost`。被长时间运行任务阻塞的排队任务，可通过 `POST /api/task/{id}/skip` 结束；如果跳过是合适的处理方式，`revit-cli next` 会明确提示。写入操作的回执会列出已创建、删除和修改的元素。
- **明确的下一步操作：**`revit-cli next` 会将桥接端状态转换为 `next_action {do, run}`，并以该操作对应的状态退出。退出码为 2、3 或 4 的动态命令也会输出一行 `next_action:`。退出码：`0` 成功；`1` 用法错误；`2` 无法连接或认证被拒；`3` 已超时但任务仍在运行；`4` 执行失败、已回滚、结果未知，或因等待人工处理而拒绝写入；`5` 等待人工处理（适用于 `next`、`wait`、`decide`、`task answer` 或 `run resume`）；`6` 尚未开始（使用新的请求 ID 重新发送）；`7` 主机无响应。
- **可恢复的 Agent 运行：**使用 `--run <id>` 记录每个步骤的发送时间及桥接端响应。日志保存在 revit-cli 数据目录中，因此即使客户端在步骤执行期间退出，请求 ID 仍会保留。`revit-cli run resume <id>` 只读取状态并指出下一步；`revit-cli run continue <id>` 则通过 `expected_document` 执行该步骤。使用 `--fingerprint <key>`，可根据 key、命令和参数生成请求 ID；重试时会重放已有请求，而不会重复执行。

### 可扩展的插件系统

创建你自己的 Revit CLI 命令。

桥接程序提供 `IBridgeCommand` 接口，用于实现第三方命令处理器。

基于 NuGet 的抽象层 SDK 让你无需修改核心桥接程序，即可扩展命令库。

### 自动安装

无需手动复制插件文件即可开始使用。

```powershell
revit-cli.exe configure setup
```

安装程序会检测可用的 Revit 版本，并自动部署对应的桥接组件。

---

<a id="architecture"></a>

## 系统架构

Revit CLI 由两个主要组件构成：

|组件|技术|职责|
|---|---|---|
|CLI 客户端|Go|执行命令、HTTP 通信和 SSE 事件流|
|Revit Bridge|C# / .NET|HTTP 服务器及 Revit API 执行|

### 工作原理

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI 客户端  │   stream                 │     (Revit 插件)             │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE 事件流             │  接收 HTTP 请求，在 Revit    │
│              │◄───────────────────────  │  主线程上执行并推送进度。    │
│              │   event: accepted        │                              │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### 多实例架构

每个正在运行的 Revit 实例都会向桥接发现系统注册。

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
                   │  CLI 客户端     │
                   │  revit-cli list │
                   │  --revit 2022   │
                   │  --pid 5678     │
                   └─────────────────┘
```

每个实例都有独立的 HTTP 端点，可以单独发现和指定目标实例。

---

<a id="quick-start"></a>

## 快速开始

### 1. 下载

下载最新版本：

[**下载 Revit CLI**](https://github.com/iandelivery/RevitCLI/releases/latest)

将发布压缩包解压到任意目录：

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

### 2. 安装 Revit Bridge

在解压后的目录中打开 PowerShell：

```powershell
.\revit-cli.exe configure setup
```

安装程序会自动检测已安装的 Revit 版本，并部署对应的桥接组件。

### 3. 启动 Revit

启动 Autodesk Revit。

如果在配置中启用了 AI Mode，Revit CLI Bridge 插件会自动以 AI Mode 启动。

### 4. 验证连接

```powershell
.\revit-cli.exe ping
```

列出可用的 Revit 实例：

```powershell
.\revit-cli.exe list
```

### 5. 执行第一条命令

```powershell
.\revit-cli.exe commands
```

恭喜！现在你已经可以通过命令行访问 Revit 环境。

<a id="examples"></a>

## 使用示例

以下示例展示了 Revit CLI 的一些常见用途。

### 发现正在运行的 Revit 实例

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### 查询模型构件

```
# 查找所有墙
revit-cli.exe get_elements --category OST_Walls

# 检查项目单位
revit-cli.exe get_units
```

### 创建建筑构件

```
# 创建一面墙
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  --level_id 3001
```

### 自动化机电（MEP）系统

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
# 创建一段管道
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

### 控制几何体和视图

```
# 设置剖面框
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# 关闭剖面框
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 控制单位

```
# 长度使用英尺
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# 跟随当前项目的单位设置
revit-cli.exe --units project get_rooms
```

<a id="ai-agent-integration"></a>

## AI 智能体集成

Revit CLI 专为与 AI 编程智能体协同工作而设计。

每个版本都包含 `SKILL.md`，用于指导兼容的智能体通过 CLI 操作 Revit。

### 支持的智能体

|智能体|集成状态|
|---|---|
|Claude Code|支持|
|Cursor|支持|
|OpenAI Codex|支持|
|Trae|支持|
|Trae CN|支持|
|CodeBuddy|支持|
|WorkBuddy|支持|
|Kimi|支持|

### 安装智能体 Skill

为一个或多个智能体安装（以逗号分隔 ID）：

```powershell
.\revit-cli.exe skill install --agent claude,cursor,codebuddy
```

为所有检测到的智能体安装：

```powershell
.\revit-cli.exe skill install --all
```

安装到当前仓库，而不是用户配置目录：

```powershell
.\revit-cli.exe skill install --agent claude --project
```

该命令会先将客户端二进制文件放到 `%LOCALAPPDATA%\revit-cli\bin\`，再将 `SKILL.md` 安装到各个智能体的 Skill 目录，并在文件中写入指向该二进制文件的路径。对于已安装的智能体，重复运行安装命令不会产生任何变化；升级 Revit CLI 后，请运行 `skill update`，以刷新所有已安装的副本。

### 管理智能体 Skill

```powershell
# 显示所有已检测到的智能体及其 Skill 安装状态
.\revit-cli.exe skill show

# 升级后刷新已安装的副本
.\revit-cli.exe skill update

# 从指定智能体中移除 Skill
.\revit-cli.exe skill uninstall --agent cursor

# 从所有已安装位置移除 Skill
.\revit-cli.exe skill uninstall --all
```

### AI 智能体可以做什么？

连接成功后，你可以让 AI 智能体执行以下任务：

- 创建墙、门、窗及其他建筑构件。
- 检查现有 BIM 模型并获取构件信息。
- 构建和修改机电（MEP）系统。
- 分析参数和模型属性。
- 生成自定义 Revit API 脚本。
- 自动化重复性的建模操作。
- 当内置命令无法满足需求时，探索可用的 Revit API 功能。

智能体会利用可用的命令定义和 API 参考资料，判断如何与 Revit 交互。

**从自然语言指令到实际 BIM 操作。**

### 探索更多可能

只需描述你的需求，AI 智能体就会判断如何操作 Revit。

**建筑设计**

`设计一栋现代两层别墅，包含挑高两层的客厅、落地玻璃、悬浮楼梯和开放式厨房，并直接在 Revit 中创建相应的建筑构件。`

**模型检查**

`分析当前模型，并汇总所有墙、房间、门及其关键参数。`

**机电自动化**

`沿主走廊创建一条标高为 3 米的电缆桥架路径。`

**视图管理**

`创建一个三维协调视图，隔离显示机电构件，并设置合适的剖面框。`

**模型审查**

`查找名称缺失、编号重复或面积为零的房间。`

**自定义 API**

`编写并执行一段 C# 脚本，查找所有底部偏移量大于 200 mm 的墙。`

**多实例操作**

`比较当前运行的 Revit 2022 和 2024 项目中的房间面积与墙数量。`

<a id="uninstall"></a>

## 卸载

### 1. 移除智能体 Skill

如果你曾将 `SKILL.md` 安装到 AI 编程智能体中，请先移除：

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. 移除桥接插件

关闭所有正在运行的 Revit 实例，然后执行：

```powershell
.\revit-cli.exe configure teardown
```

卸载程序会扫描所有检测到的 Revit 版本，并从各自的 `Addins` 文件夹中移除桥接插件文件。下次启动 Revit 时，将不再加载桥接程序代码。

### 3. 移除客户端数据（可选）

上述 teardown 操作不会删除客户端侧状态。如需清除这些数据，请删除以下文件夹：

|文件夹|内容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|实例注册信息、命令结构缓存、API 密钥文件|
|`%LOCALAPPDATA%\RevitCliBridge\`|桥接日志和设置窗口状态|

### 检查残留内容

```powershell
.\revit-cli.exe configure check
```

该命令会报告正在运行的实例、各 Revit 版本中已安装的插件，以及客户端数据路径。

---

## 从源代码构建

Revit CLI 使用 Go 和 C# 构建。

### 前置条件

|依赖项|版本|
|---|---|
|.NET SDK|6.0.x 和 7.0.x|
|Go|1.26.11+|

### 构建全部组件

克隆仓库：

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

运行统一构建脚本：

```powershell
.\build.ps1
```

构建脚本将执行以下操作：

1. 为 Revit 2019 至 2024 构建 Revit Bridge（使用 `-RevitVersions` 可选择部分版本）。
2. 编译 Go CLI 客户端。
3. 打包可用于发布的发行包和 NuGet SDK 产物。

构建输出会生成在 `dist/` 目录中。

### 单独构建组件

```powershell
# 构建桥接插件
cd bridge
.\build.ps1

# 构建 CLI 客户端
cd ..\client
.\build.ps1
```

---

<a id="documentation"></a>

## 文档

如需了解更多信息，请参阅项目文档：

|资源|说明|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|下载最新二进制文件|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit 插件源代码和文档|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI 客户端源代码和文档|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|版本历史和变更记录|

---

## 许可证

MIT — 详见 [LICENSE](LICENSE)
