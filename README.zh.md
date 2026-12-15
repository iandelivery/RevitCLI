# Revit CLI Bridge

一个命令行接口工具包，使 AI Agent和自动化脚本能够通过 HTTP API 驱动 Autodesk Revit。支持 **Revit 2019、2020、2021、2022、2023、2024**。

## 功能特性

- **112 内置命令** — 创建墙体/门/窗、管理电缆桥架、风管和水管、查询元素、修改参数、导出视图、管理文档
- **单位契约** — Agent 永远接触不到 Revit 内部单位：`--units` 按次选择单位、`project` 哨兵、`get_units` 查询、每个响应携带 `units` 回显
- **SSE 实时流** — 长时间运行操作的实时进度更新
- **Schema 发现** — 客户端自动从桥接器发现可用命令
- **多实例支持** — 同时运行多个 Revit 版本，自动端口分配
- **实例发现** — `--revit`、`--pid` 和 `list` 命令用于定位特定实例
- **llms.txt API 参考** — AI 代理可发现原始 Revit API 元素，使用 `execute_raw` 作为回退
- **插件系统** — 通过 `IBridgeCommand` 接口支持第三方命令处理器
- **多版本支持** — Revit 2019、2020、2021、2022、2023、2024
- **试运行模式** — 预览操作而不修改文档
- **原始执行模式** — `execute_raw` 可对 Revit API 运行临时 C# 代码（默认启用），通过 `raw-mode` 在运行时切换，无需修改配置文件或重启 Revit
- **自动安装** — `configure setup` 可在所有检测到的 Revit 版本中安装桥接器
- **AI Agent skill 管理** — `skill install` 把内置 `SKILL.md` 注册到 Claude Code、Cursor、Trae、CodeBuddy、Kimi 等编程 Agent

## 架构

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI 客户端   │   stream                 │     (Revit 插件)              │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE 事件流              │  接收 HTTP 请求，              │
│              │◄───────────────────────  │  在 Revit 主线程执行，          │
│              │   event: accepted        │  流式传输进度。                 │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### 多实例架构

多个 Revit 实例（不同版本或相同版本）可以同时运行。每个桥接器从其版本对应的端口范围中自动选择端口，并在 revit-cli 数据目录中注册自身。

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
                   │  CLI 客户端      │
                   │  revit-cli list │
                   │  --revit 2022   │
                   │  --pid 5678     │
                   └─────────────────┘
```

## 本地存储位置

Revit CLI 使用**级联目录策略**在本地保存运行期状态。实例注册表和 Schema 缓存共享相同的基础目录，按以下优先级解析：

| 优先级 | 基础目录 | 适用场景 |
|--------|---------|----------|
| 1 | `%REVIT_CLI_DATA_DIR%` | 显式覆盖（无头、CI、自定义挂载点） |
| 2 | `%LOCALAPPDATA%\revit-cli\` | Windows 本地应用数据最佳实践 |
| 3 | `%USERPROFILE%\.revit-cli\` | 符合 CLI 工具惯例的点文件夹（可绕过大多数组策略） |
| 4 | `<exe 所在目录>\.revit-cli\` | 便携模式——无需用户配置目录 |

桥接器和 CLI 都按顺序尝试每个路径，首次使用时自动创建，失败则继续尝试下一个。如需确认实际使用的路径，运行 `revit-cli.exe configure check`。

### 实例注册表（由桥接器写入）

每个运行中的桥接器都会向 `<数据目录>/instances/` 写入一个 JSON 描述文件，供 CLI 客户端发现：

```
%LOCALAPPDATA%\revit-cli\instances\
  ├── revit-2020-1234.json   # 每个运行中的 Revit 一个文件
  ├── revit-2022-5678.json
  └── revit-2022-9012.json
```

可用 `revit-cli.exe list` 查看当前内容。

### Schema 缓存（由 CLI 客户端写入）

CLI 客户端会把命令 schema（通过 `GET /api/commands` 获取）在本地缓存起来，TTL 为 30 分钟，并使用 ETag 实现条件请求。桥接器不可达时会回退到陈旧缓存。

```
%LOCALAPPDATA%\revit-cli\cache\
  ├── localhost_5041_schema.json
  └── localhost_5041_schema.etag
```

## 项目

| 目录 | 语言 | 描述 |
|-----------|----------|-------------|
| [`bridge/`](bridge/) | C# (.NET) | 在 Revit 内运行 HTTP 服务器的插件，将 Revit API 操作暴露为 CLI 命令 |
| [`client/`](client/) | Go | 独立的 CLI 客户端，通过 HTTP/SSE 向桥接器发送命令 |

## 快速开始

### 方式 1 — 下载 release

1. 从 [Releases](../../releases) 页面下载最新的 `revit-cli-<version>.zip`。
2. 解压到任意目录（例如 `C:\revit-cli\`）。压缩包内含 `revit-cli.exe` 客户端、供 AI 代理使用的 `SKILL.md`，以及包含全部 6 个 Revit 版本桥接器的 `bridge/` 文件夹。如需把 skill 注册到你的 AI 编程 Agent，参见[配合 AI 编程 Agent 使用](#配合-ai-编程-agent-使用)。
3. 为本机所有 Revit 安装桥接器：
   ```powershell
   .\revit-cli.exe configure setup
   ```
   命令会扫描 Windows 注册表，然后把每个版本对应的桥接器文件复制到对应 Revit 版本的插件目录，并写入正确的端口。卸载与升级参见[安装、卸载与更新](#安装卸载与更新)。
4. 启动 Revit。桥接器会以 **AI Mode（默认开启）** 自动运行（由 `.config/cli_bridge_setting.json` 中的 `enabled` 控制，默认为 `true`）。**Revit CLI Bridge** 功能区选项卡中的 **AI Mode Toggle** 按钮仅在需要关闭桥接器时使用。
5. 测试连接：
   ```powershell
   .\revit-cli.exe ping
   ```

### 方式 2 — 从源码编译

仓库根目录的 `build.ps1` 会在一次执行中同时编译 C# Bridge 和 Go 客户端，并打包成可直接发布的 zip，与 GitHub Release 工作流完全一致。

**前置条件**

| 工具 | 版本要求 | 用途 |
|------|---------|------|
| Windows | 10+ | Bridge 目标平台 `x64`；Go 构建使用 `GOOS=windows` |
| PowerShell | 5.1+（推荐 PowerShell 7+） | 执行 `build.ps1` |
| .NET SDK | 6.0.x 和 7.0.x | 编译覆盖所有 Revit 版本的 C# Bridge |
| Go | 1.26 或更新（与 `go.mod` 一致） | 编译 `revit-cli.exe` |
| Git | 任意较新版本 | 通过 `git describe` 读取版本号 |

构建前请先确认工具在 `PATH` 中可用：

```powershell
dotnet --version     # 应输出 6.x 或 7.x
go version           # 应输出 go1.26 或更新版本
git --version
```

**步骤 1 — 执行统一构建脚本**

在仓库根目录执行：

```powershell
cd C:\path\to\revit-cli-opensource
.\build.ps1
```

脚本按四个阶段运行，完全对应 CI 发布流水线：

1. **编译 Bridge**：依次构建所有受支持的 Revit 版本（2019、2020、2021、2022、2023、2024）。产物输出到 `bridge/dist/Revit20XX/`，并为每个版本生成包含正确端口（5011、5021、5031、5041、5051、5061）的 `.config/cli_bridge_setting.json`。
2. **编译 Go 客户端**：`go vet` + `go build`，并通过 `-ldflags "-X main.Version=…"` 注入版本号。
3. **生成 API 文档**：使用 [XMLDoc2Markdown](https://github.com/charlesdevandiere/xmldoc2markdown) 把 `RevitCliBridge.Abstractions` 的 XML 文档注释转成 Markdown，输出到 `bridge/docs/api/`。工具通过 `dotnet tool restore` 自动从 `.config/dotnet-tools.json` 还原，无需手动安装。
4. **打包**：在仓库根目录的 `dist/` 下生成发布产物：
   - `revit-cli-<version>.zip` — 完整包（客户端 + SKILL.md + 所有 Bridge 版本）
   - `revit-cli-client-<version>.zip` — 仅客户端 + SKILL.md
   - `RevitCliBridge-<revitYear>.<major>.<minor>.zip` — 单个 Bridge 版本，以 Bridge 程序集版本号命名（如 `RevitCliBridge-2022.1.0.zip`）
   - `dist/nuget/RevitCliBridge.Abstractions.<revitYear>.<major>.<minor>.nupkg` — 插件 SDK NuGet 包，每个 Revit 版本一份（如 `RevitCliBridge.Abstractions.2022.1.0.nupkg`）

**步骤 2 — 验证构建结果**

成功执行时，脚本会用青色/黄色输出每个阶段，最后以绿色的 `Build Complete` 汇总收尾。退出码为 `0` 表示所有阶段都成功。

```powershell
# 检查退出码是否为零
echo $LASTEXITCODE   # 应输出 0

# 确认产物已生成
Get-ChildItem .\dist\*.zip
Get-ChildItem .\dist\nuget\*.nupkg
```

预期输出（以 `v1.0.0` 标签为例）：

```
revit-cli-1.0.0.zip
revit-cli-client-1.0.0.zip
RevitCliBridge-2019.1.0.zip
RevitCliBridge-2020.1.0.zip
RevitCliBridge-2021.1.0.zip
RevitCliBridge-2022.1.0.zip
nuget\RevitCliBridge.Abstractions.2019.1.0.nupkg
nuget\RevitCliBridge.Abstractions.2020.1.0.nupkg
nuget\RevitCliBridge.Abstractions.2021.1.0.nupkg
nuget\RevitCliBridge.Abstractions.2022.1.0.nupkg
```

**常用参数**

| 参数 | 作用 |
|------|------|
| `-RevitVersions "2021,2022"` | 仅编译指定的 Revit 版本 Bridge |
| `-SkipBridge` | 复用现有 `bridge/dist/` 产物，只构建/打包客户端 |
| `-SkipClient` | 复用现有 `revit-cli.exe`，只构建/打包 Bridge |
| `-SkipDocs` | 跳过 API 文档生成阶段 |
| `-SkipPackage` | 执行构建但跳过打包 zip（适合快速迭代） |
| `-SkipVet` | 跳过 `go vet`，加快客户端编译速度 |

使用示例：

```powershell
# 仅快速迭代 Go 客户端
.\build.ps1 -SkipBridge

# 仅编译并打包 Revit 2022 Bridge
.\build.ps1 -RevitVersions "2022" -SkipVet

# 仅重新生成 API 文档
.\build.ps1 -SkipBridge -SkipClient -SkipPackage
```

**版本号管理**

版本号来自 Git 标签（`v1.11.0` → Major/Minor/Patch，无标签时回落 csproj 默认值）。Bridge 因绑定 Revit API 类型，采用 Nice3point 风格版本（`{RevitYear}.{Major}.{Minor}`，如 `2022.1.11`）；Abstractions SDK 为 netstandard2.0、无 Revit API 依赖，故使用与 Revit 年份无关的纯语义版本（`1.11.0`）。

**单独构建某个组件**

根目录的 `build.ps1` 是一站式的推荐脚本，但当你只想做本地快速迭代时，仍然可以单独构建某一个组件。每个子项目都自带 `build.ps1`，执行的就是根脚本里针对该组件的那部分步骤。

```powershell
# 仅构建 Bridge（所有 Revit 版本，不打包）
cd bridge
.\build.ps1

# 仅构建 Go 客户端
cd ..\client
.\build.ps1
```

两个脚本接受同样的 `-SkipVet` 等开关，产物输出目录也与根脚本一致（分别是 `bridge/dist/Revit20XX/` 和 `client/revit-cli.exe`），所以任意一条路径生成的产物都可以互换使用。发布构建请用根目录的 `build.ps1`；紧密的内循环开发则推荐使用子项目脚本。

**故障排查**

| 现象 | 可能原因 | 解决方法 |
|------|----------|----------|
| `[ERROR] Go is not installed or not on PATH.` | 当前 PowerShell 会话找不到 `go` | 从 <https://go.dev/dl/> 安装 Go，或执行 `winget install GoLang.Go` 后重新打开终端 |
| `[ERROR] dotnet CLI not found.` | .NET SDK 未安装或未加入 `PATH` | 安装 .NET 6.0 与 7.0 SDK（编译多版本 Revit 都需要） |
| `dotnet build` 报 `MSB4019: The imported project … was not found.` | 缺少 `RevitAPI.dll` / `RevitAPIUI.dll` 引用 | csproj 期望 Revit SDK 程序集位于 `PATH` 或标准路径 `C:\Program Files\Autodesk\Revit <year>\` 下 |
| `git describe` 返回 `dev` | 当前提交没有匹配的 git 标签 | 给当前提交打标签（例如 `git tag v1.0.0`），或在脚本中显式指定版本；否则 zip 名称会使用 `dev` |
| Bridge 构建成功但 `revit-cli.exe --version` 烟雾测试失败 | 新旧二进制路径冲突 | 删除 `client/revit-cli.exe` 后重新执行 `.\build.ps1` |
| PowerShell 5.1 下 `Compress-Archive` 生成空 zip | PowerShell 5.1 处理 `-Path` 通配符的历史 bug | 改用 PowerShell 7+（`pwsh`），或改用 `tar -a -cf <name>.zip -C staging .` |
| `Access to the path 'bridge/dist' is denied.` | 上一次 Revit 进程或构建进程仍在占用文件 | 关闭任何指向 `bridge/dist/` 的资源管理器窗口后重新执行 |

**手动安装 Bridge**（如果你没有走自动安装流程）：

1. 把 `bridge/dist/Revit<year>/` 下的 DLL 和 `@RevitCliBridge.addin` 复制到：
   - DLL → `%APPDATA%\Autodesk\Revit\Addins\<version>\RevitCliBridge\`
   - `@RevitCliBridge.addin` → `%APPDATA%\Autodesk\Revit\Addins\<version>\`（Addins 根目录——`@` 前缀确保 Revit 先于其他插件加载 Bridge）
2. 启动 Revit，Bridge 会以 **AI Mode（默认开启）** 自动运行（由 `.config/cli_bridge_setting.json` 中的 `enabled` 控制，默认为 `true`）。**Revit CLI Bridge** 功能区选项卡中的 **AI Mode Toggle** 按钮仅在需要关闭 Bridge 时使用。

### 运行命令

```bash
# 列出运行中的 Revit 实例
revit-cli.exe list

# 测试连接（单实例时自动发现）
revit-cli.exe ping

# 连接到特定 Revit 版本
revit-cli.exe --revit 2022 ping

# 列出可用命令
revit-cli.exe commands

# 查询元素
revit-cli.exe elements -c OST_Walls

# 创建墙体
revit-cli.exe create_wall --start-x 0 --start-y 0 --end-x 5000 --end-y 0 -l 3001

# 创建电缆桥架段
revit-cli.exe create_cable_tray --start-x 0 --start-y 0 --start-z 3000 --end-x 5000 --end-y 0 --end-z 3000 -l 3001

# 在两个电缆桥架之间创建弯头配件
revit-cli.exe create_elbow_fitting --element-id-1 12345 --element-id-2 12346

# 创建水管段（需提供水管系统类型）
revit-cli.exe create_pipe --start-x 0 --start-y 0 --start-z 3000 --end-x 5000 --end-y 0 --end-z 3000 -l 3001 --system-type-id 12345

# 在两段水管之间创建弯头配件
revit-cli.exe create_pipe_elbow_fitting --element-id-1 12345 --element-id-2 12346

# 查看 Revit API 参考（用于未覆盖的操作）
revit-cli.exe llms
```

### 单位契约

命令遵循**单位契约（units contract）**：Agent 永远不会接触到 Revit 内部单位。命令接收和返回的每一个带量纲的数值，都以请求所指定单位的种类（kind）表达；每个响应都携带 `units` 回显字段，标明所用的单位。规范默认值：`length=mm`、`area=m2`、`volume=m3`、`angle=deg`；各 kind 允许的单位：长度 `mm cm m ft in`、面积 `m2 mm2 ft2`、体积 `m3 cm3 mm3 ft3 in3 l`、角度 `deg rad`。

通过 `--units` 按次调用选择单位：可重复的 kind=unit 键值对（`--units length=ft --units angle=rad`），或 `--units project` 跟随当前文档的十进制显示单位（用 `get_units` 查询）。输出四舍五入到 3 位小数；输入永不取整。命令 schema 为每个带量纲的参数声明 `unit_kind`，`get_parameters` 逐参数报告其 `unit_kind`（契约暂不换算的 spec 报告为 `raw`，例如流量、压力）。`execute_raw` 脚本不经过契约，直接以内部英尺与 Revit API 交互。

```bash
# 以英尺查询包围盒
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# 跟随项目单位查询房间
revit-cli.exe --units project get_rooms

# 查看当前文档的单位矩阵
revit-cli.exe get_units
```

### 全局参数、退出码与输出流

所有命令都接受全局参数：`--timeout <秒>`（单命令预算，默认 120）、`--no-wait`（提交后打印 `task_id` 立即退出，稍后用 `task -ti <id>` 轮询）、`--request-id <id>`（稳定重试键——桥接器遇到相同 ID 时返回已有任务，不会重复执行）、`--units <kind=unit | project>`（为本次调用选择请求单位，可重复——见上文「单位契约」）、`--expect-document <标题或完整路径>`（活动文档的标题或完整路径都不匹配时以退出码 4 拒绝执行；两者均来自 `document_info`，仅文件名不算）。

退出码：`0` 成功，`1` 用法错误，`2` 无法连接或认证被拒，`3` 超时，`4` 命令执行失败。超时的任务仍可能已提交 Revit 事务；把 `3` 视为"结果未知"。

stdout 只输出结果 JSON；进度行、`task_id` 和错误信息走 stderr，因此重定向 stderr 后即可直接解析 JSON。动态命令支持 `--help`（由 schema 生成），未知命令名会给出最多三条 "Did you mean" 建议。

### 原始执行模式

`execute_raw` 命令（用于在 Revit API 上执行任意 C# 代码）**默认启用**。`raw-mode` 命令允许你在运行时切换该设置，而无需修改配置文件或重启 Revit：

```bash
# 查看当前状态
revit-cli.exe raw-mode

# 启用原始执行
revit-cli.exe raw-mode --enable

# 禁用原始执行
revit-cli.exe raw-mode --disable
```

该命令通过 `GET /api/raw-mode` 查询当前状态，通过 `POST /api/raw-mode` 进行切换。设置仅保存在内存中——重启 Revit 后会恢复为 `cli_bridge_setting.json` 中 `allow_raw_execution` 的值。若需持久化更改，请直接编辑该文件。

`execute_raw` 支持三种互斥的脚本来源：`--code`、`--file`、`--stdin`。通过管道传入可避免在 Windows 上为多行 C# 转义引号：

```powershell
Get-Content script.cs -Raw | revit-cli.exe execute_raw --stdin
```

## 安装、卸载与更新

两个组件可以独立管理：**桥接器插件**（复制到各 Revit 版本的插件目录）和 **Agent skill**（注册到 AI 编程 Agent 的 `SKILL.md`）。`configure check` 报告桥接器状态；`skill show` 查看哪些 Agent 已安装 skill。

### 安装

```powershell
# 桥接器插件 — 安装到所有检测到的 Revit 版本
revit-cli.exe configure setup

# Agent skill — 完整参数见下文「配合 AI 编程 Agent 使用」
revit-cli.exe skill install
```

重复执行 `configure setup` 是安全的：它会原地刷新桥接器文件，并保留已存储的 API key，已配置的实例仍可正常认证。`skill install --force` 可覆盖已安装的 skill。

### 卸载

```powershell
# 从所有 Revit 版本移除桥接器插件
revit-cli.exe configure teardown

# 从 Agent 移除 skill
revit-cli.exe skill uninstall --all            # 所有已安装的 Agent
revit-cli.exe skill uninstall --agent claude   # 用户级（默认）
revit-cli.exe skill uninstall --agent claude --project   # 项目级安装
revit-cli.exe skill uninstall --target <dir>   # 自定义 skills 根目录
```

`configure teardown` 会移除每个检测到版本中的 `RevitCliBridge` 文件夹，以及 `@RevitCliBridge.addin` 和旧版 `RevitCliBridge.addin` 两个清单文件，确保升级不会留下过期注册。若 DLL 目录被占用，请先关闭 Revit。`%LOCALAPPDATA%\revit-cli\` 下的运行期状态（实例注册表、Schema 缓存、已存 API key）不会被触碰——如需彻底重置，请手动删除该文件夹。

### 更新

1. 从 [Releases](../../releases) 下载新的 `revit-cli-<version>.zip`，替换原安装目录（如 `C:\revit-cli\`）。
2. 重新执行 `revit-cli.exe configure setup` —— 它会升级各 Revit 版本插件目录中的桥接器文件，并保留 API key。
3. 重新同步 skill，使 Agent 指向新的可执行文件：`revit-cli.exe skill update`（或 `skill install --force`）。
4. 重启 Revit，然后确认：`revit-cli.exe --version` 和 `revit-cli.exe ping`。

如果从源码部署（`bridge\build.ps1 -Deploy`），已部署的 API key 同样会被保留；重启规则相同——运行中的桥接器在 Revit 退出前一直使用旧的二进制文件，重启 Revit 后新构建才会生效。

## 配合 AI 编程 Agent 使用

每个 release 压缩包都内置 `SKILL.md` —— 一个 [Open Skill 协议](https://github.com/open-skill/protocol)文件，教会 AI 编程 Agent（Claude Code、Cursor、Codex、Trae、Trae CN、CodeBuddy、WorkBuddy、Kimi）如何通过本 CLI 驱动 Revit。默认注册到本机用户级（`~`）已安装的 Agent，加 `--project` 则注册到当前项目：

```powershell
.\revit-cli.exe skill install --list              # 1. 列出检测到的 Agent 目录（用户级）
.\revit-cli.exe skill install --agent claude,codebuddy   # 2. 非交互式安装
.\revit-cli.exe skill install --agent claude --project   # 或者：项目级（当前目录）
```

安装会把 `SKILL.md` 复制到 `<agent>/skills/revit-cli/`，并把其中 `revit-cli.exe` 的引用改写为本机绝对路径，装完即用。

| 参数 | 说明 |
|------|------|
| `--agent <ids>` | 逗号分隔的 Agent id：`claude`、`cursor`、`codex`、`trae`、`trae-cn`、`codebuddy`、`workbuddy`、`kimi-work`、`kimi-code` |
| `--all` | 安装到所有检测到的 Agent 目录 |
| `--target <dir>` | 自定义 skills 根目录；安装到 `<dir>/revit-cli/` |
| `--project` | 操作项目级（当前目录）Agent 目录而非用户级（`~`，默认） |
| `--force` | 覆盖已安装版本 |
| `--list` / `--json` | 仅列出候选目标 / 机器可读输出 |

在终端中不带参数运行会进入交互式多选。`skill show` / `skill update` / `skill uninstall` 参见[安装、卸载与更新](#安装卸载与更新)。

## 端口分配

启用 `auto_port`（默认）时，每个 Revit 版本获得专用端口范围：

| Revit 版本 | 基础端口 | 范围 |
|------------|---------|------|
| 2019 | 5011 | 5011-5019 |
| 2020 | 5021 | 5021-5029 |
| 2021 | 5031 | 5031-5039 |
| 2022 | 5041 | 5041-5049 |
| 2023 | 5051 | 5051-5059 |
| 2024 | 5061 | 5061-5069 |

端口 5000 保留为传统回退端口。如果版本范围内的所有端口都被占用，桥接器将回退到配置的 `port` 值或操作系统分配的临时端口。

## 文档

| 文档 | 说明 |
|------|------|
| [桥接器 README](bridge/README.md) | 编译、安装、配置和使用 Revit 插件 |
| [桥接器架构文档](bridge/docs/README.md) | 完整协议规范与内部架构 |
| [客户端 README](client/README.md) | 编译和使用 Go CLI 客户端 |

## 许可证

MIT — 详见 [LICENSE](LICENSE)
