# Revit CLI Bridge

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![Go Version](https://img.shields.io/badge/go-%3E%3D1.26-blue.svg)](https://go.dev/)

A command-line interface toolkit that enables AI agents and automation scripts to drive Autodesk Revit through an HTTP API. Supports **Revit 2019, 2020, 2021, 2022, 2023, and 2024**.

## Features

- **112 built-in commands** — create walls/doors/windows, manage cable trays, ducts, and pipes, query elements, modify parameters, export views, manage documents
- **Units contract** — an agent never sees a Revit internal unit: per-invocation units via `--units`, the `project` sentinel, `get_units`, and a `units` echo on every response
- **SSE real-time streaming** — live progress updates for long-running operations
- **Schema discovery** — the client auto-discovers available commands from the bridge
- **Multi-instance support** — run multiple Revit versions simultaneously with auto port allocation
- **Instance discovery** — `--revit`, `--pid`, and `list` commands for targeting specific instances
- **llms.txt API reference** — AI agents can discover raw Revit API elements and use `execute_raw` as fallback
- **Plugin system** — third-party command handlers via `IBridgeCommand` interface
- **Multi-version support** — Revit 2019, 2020, 2021, 2022, 2023, 2024
- **Dry-run mode** — preview operations without modifying the document
- **Raw execution mode** — `execute_raw` runs ad-hoc C# against the Revit API (enabled by default), toggled at runtime with `raw-mode` without editing config or restarting Revit
- **Automated setup** — `configure setup` installs the bridge across all detected Revit versions
- **AI agent skill management** — `skill install` registers the bundled `SKILL.md` with Claude Code, Cursor, Trae, CodeBuddy, Kimi and other coding agents

## Architecture

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI Client  │   stream                 │     (Revit Add-in)           │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE Event Stream       │  Receives HTTP requests,     │
│              │◄───────────────────────  │  executes on Revit main      │
│              │   event: accepted        │  thread, streams progress.   │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### Multi-Instance Architecture

Multiple Revit instances (different versions or same version) can run simultaneously. Each bridge auto-selects a port from its version's range and registers itself in the revit-cli data directory.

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

## Local Storage Locations

Revit CLI stores runtime state on disk using a **cascading directory strategy**. Both the instance registry and the schema cache share the same base directory, resolved by this priority order:

| Priority | Base Directory | When it is used |
|----------|---------------|-----------------|
| 1 | `%REVIT_CLI_DATA_DIR%` | Explicit override (headless, CI, custom mount points) |
| 2 | `%LOCALAPPDATA%\revit-cli\` | Best Windows practice for local app data |
| 3 | `%USERPROFILE%\.revit-cli\` | Standard CLI dot-folder fallback (bypasses most group policies) |
| 4 | `<exe directory>\.revit-cli\` | Portable mode — no user profile required |

The bridge and CLI both try each path in order, create it on first use, and fall through to the next if creation fails. To verify which path is in use, run `revit-cli.exe configure check`.

### Instance Registry (written by the bridge)

Each running bridge writes a JSON descriptor to `<data-dir>/instances/` so the CLI can discover it:

```
%LOCALAPPDATA%\revit-cli\instances\
  ├── revit-2020-1234.json   # one file per running Revit
  ├── revit-2022-5678.json
  └── revit-2022-9012.json
```

Use `revit-cli.exe list` to see the current contents.

### Schema Cache (written by the CLI client)

The CLI caches the command schema (fetched from `GET /api/commands`) locally with a 30-minute TTL and ETag-based conditional revalidation. Falls back to the stale cache when the bridge is unreachable.

```
%LOCALAPPDATA%\revit-cli\cache\
  ├── localhost_5041_schema.json
  └── localhost_5041_schema.etag
```

## Projects

| Directory | Language | Description |
|-----------|----------|-------------|
| [`bridge/`](bridge/) | C# (.NET) | Revit add-in that runs an HTTP server inside Revit, exposing Revit API operations as CLI commands |
| [`client/`](client/) | Go | Standalone CLI client that sends commands to the bridge via HTTP/SSE |

## Quick Start

### Option 1 — Download a pre-built release

1. Download the latest `revit-cli-<version>.zip` from the [Releases](../../releases) page.
2. Extract it anywhere (e.g. `C:\revit-cli\`). The zip contains the `revit-cli.exe` client, the `SKILL.md` for AI agents, and a `bridge/` folder with all four supported Revit versions. To register the skill with your AI coding agent, see [Use with AI Agents](#use-with-ai-agents).
3. Install the bridge for every Revit on this machine:
   ```powershell
   .\revit-cli.exe configure setup
   ```
   This scans the Windows registry, then copies the matching bridge files to each Revit version's addins folder with the correct port assignment. For uninstalling and upgrading later, see [Install, Uninstall, and Update](#install-uninstall-and-update).
4. Start Revit. The bridge starts in **AI Mode** automatically (controlled by `enabled` in `.config/cli_bridge_setting.json`, which is `true` by default). The **AI Mode Toggle** button in the **Revit CLI Bridge** ribbon tab is only needed if you ever want to disable it.
5. Test the connection:
   ```powershell
   .\revit-cli.exe ping
   ```

### Option 2 — Build from source

A unified build script at the repo root builds both the C# bridge and the Go client in one step and packages them into release-ready zips, exactly like the GitHub release workflow.

**Prerequisites**

| Tool | Version | Purpose |
|------|---------|---------|
| Windows | 10+ | Bridge targets `x64`; Go build uses `GOOS=windows` |
| PowerShell | 5.1+ (PowerShell 7+ recommended) | Runs `build.ps1` |
| .NET SDK | 6.0.x and 7.0.x | Builds the C# bridge for all Revit versions |
| Go | 1.21 or newer (matches `go.mod`) | Builds `revit-cli.exe` |
| Git | any recent version | Provides version tags via `git describe` |

Verify everything is on `PATH` before building:

```powershell
dotnet --version     # should print 6.x or 7.x
go version           # should print go1.26 or newer
git --version
```

**Step 1 — Run the unified build**

From the repository root:

```powershell
cd C:\path\to\revit-cli-opensource
.\build.ps1
```

The script performs four phases, mirroring the CI release pipeline:

1. **Build the bridge** for every supported Revit version (2019, 2020, 2021, 2022, 2023, 2024). Output lands in `bridge/dist/Revit20XX/`, including a per-version `.config/cli_bridge_setting.json` with the correct port (5011, 5021, 5031, 5041, 5051, 5061).
2. **Build the Go client** (`go vet` + `go build`) and inject the version string via `-ldflags "-X main.Version=…"`.
3. **Generate API documentation** from the `RevitCliBridge.Abstractions` XML doc comments into `bridge/docs/api/` via the `XMLDoc2Markdown` dotnet tool (restored automatically from `.config/dotnet-tools.json`).
4. **Package** the artifacts into the repo-root `dist/` folder:
   - `revit-cli-<version>.zip` — full bundle (client + SKILL.md + all bridges)
   - `revit-cli-client-<version>.zip` — client + SKILL.md only
   - `RevitCliBridge-<revitYear>.<major>.<minor>.zip` — per-version bridge, named after the bridge assembly version (e.g. `RevitCliBridge-2022.1.0.zip`)
   - `dist/nuget/RevitCliBridge.Abstractions.<revitYear>.<major>.<minor>.nupkg` — Plugin SDK NuGet package, one per Revit version (e.g. `RevitCliBridge.Abstractions.2022.1.0.nupkg`)

**Step 2 — Verify the build succeeded**

A successful run prints each phase in cyan/yellow and finishes with a green `Build Complete` summary. The exit code is `0` when every step succeeded.

```powershell
# Confirm the exit code was zero
echo $LASTEXITCODE   # should print 0

# Confirm the artifacts exist
Get-ChildItem .\dist\*.zip
Get-ChildItem .\dist\nuget\*.nupkg
```

Expected output (example for tag `v1.0.0`):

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

**Common options**

| Flag | Effect |
|------|--------|
| `-RevitVersions "2021,2022"` | Build the bridge for a subset of Revit versions |
| `-SkipBridge` | Reuse existing `bridge/dist/` output and only build/package the client |
| `-SkipDocs` | Skip API documentation generation (XMLDoc2Markdown) |
| `-SkipClient` | Reuse an existing `revit-cli.exe` and only build/package the bridge |
| `-SkipPackage` | Run the builds but don't create zips (faster iteration) |
| `-SkipVet` | Skip `go vet` for a quicker client build |

Examples:

```powershell
# Quick iteration on the Go client only
.\build.ps1 -SkipBridge

# Build and package only the Revit 2022 bridge
.\build.ps1 -RevitVersions "2022" -SkipVet

# Regenerate API docs only
.\build.ps1 -SkipBridge -SkipClient -SkipPackage
```

**Versioning**

Versions derive from the Git tag (`v1.11.0` → Major/Minor/Patch; falls back to csproj defaults without a tag). The bridge binds Revit API types, so it uses Nice3point-style versions (`{RevitYear}.{Major}.{Minor}`, e.g. `2022.1.11`); the Abstractions SDK is netstandard2.0 with no Revit API reference, so it uses plain semantic versions (`1.11.0`) independent of the Revit year.

**Building components independently**

The root `build.ps1` is the recommended one-stop script, but you can still build either component on its own when you only need a quick local iteration cycle. Each sub-project ships with its own build script that performs the same steps the root script would for that component.

```powershell
# Build only the bridge (all Revit versions, no packaging)
cd bridge
.\build.ps1

# Build only the Go client
cd ..\client
.\build.ps1
```

Both scripts accept the same flags and write to the same output directories the root script uses (`bridge/dist/Revit20XX/` and `client/revit-cli.exe`), so artifacts produced by either path are interchangeable. Use the root `build.ps1` for releases; use the per-project scripts for tight inner-loop development.

**Troubleshooting**

| Symptom | Likely cause | Fix |
|---------|--------------|-----|
| `[ERROR] Go is not installed or not on PATH.` | `go` not on `PATH` in this PowerShell session | Install Go from <https://go.dev/dl/> or run `winget install GoLang.Go`, then open a new terminal |
| `[ERROR] dotnet CLI not found.` | .NET SDK missing or not on `PATH` | Install .NET 6.0 and 7.0 SDKs (both are required for the Revit version matrix) |
| `dotnet build` fails with `MSB4019: The imported project … was not found.` | Missing `RevitAPI.dll` / `RevitAPIUI.dll` references | The csproj expects the Revit SDK assemblies to be on `PATH` or in the standard `C:\Program Files\Autodesk\Revit <year>\` location |
| `git describe` returns `dev` | No git tag matches the current commit | Tag the commit (e.g. `git tag v1.0.0`) or set `-Version` explicitly; the resulting zips will use `dev` as the version string |
| Bridge builds but `revit-cli.exe --version` smoke test fails | The exe was built but the new binary path is stale | Delete `client/revit-cli.exe` and re-run `.\build.ps1` |
| `Compress-Archive` produces empty zips on PowerShell 5.1 | A long-standing PowerShell 5.1 quirk with `-Path` globs | Use PowerShell 7+ (`pwsh`) or `tar -a -cf <name>.zip -C staging .` instead |
| `Access to the path 'bridge/dist' is denied.` | A previous Revit session or build still has files locked | Close any open File Explorer windows pointing at `bridge/dist/` and re-run |

**Installing the bridge manually** if you did not pass an installer step:

1. Copy the DLLs and `@RevitCliBridge.addin` from `bridge/dist/Revit<year>/` to:
   - DLLs → `%APPDATA%\Autodesk\Revit\Addins\<version>\RevitCliBridge\`
   - `@RevitCliBridge.addin` → `%APPDATA%\Autodesk\Revit\Addins\<version>\` (the Addins root — the `@` prefix makes Revit load the bridge before other add-ins)
2. Start Revit. The bridge starts in **AI Mode** automatically (controlled by `enabled` in `.config/cli_bridge_setting.json`, which is `true` by default). The **AI Mode Toggle** button in the **Revit CLI Bridge** ribbon tab is only needed if you ever want to disable it.

### Run Commands

```bash
# List running Revit instances
revit-cli.exe list

# Test connection (auto-discovers if single instance)
revit-cli.exe ping

# Connect to a specific Revit version
revit-cli.exe --revit 2022 ping

# List available commands
revit-cli.exe commands

# Query elements
revit-cli.exe elements -c OST_Walls

# Create a wall
revit-cli.exe create_wall --start-x 0 --start-y 0 --end-x 5000 --end-y 0 -l 3001

# Create a cable tray segment
revit-cli.exe create_cable_tray --start-x 0 --start-y 0 --start-z 3000 --end-x 5000 --end-y 0 --end-z 3000 -l 3001

# Create an elbow fitting between two cable trays
revit-cli.exe create_elbow_fitting --element-id-1 12345 --element-id-2 12346

# Create a pipe segment (requires a piping system type)
revit-cli.exe create_pipe --start-x 0 --start-y 0 --start-z 3000 --end-x 5000 --end-y 0 --end-z 3000 -l 3001 --system-type-id 12345

# Create an elbow fitting between two pipes
revit-cli.exe create_pipe_elbow_fitting --element-id-1 12345 --element-id-2 12346

# Set a section box on a 3D view (defaults to the active view)
revit-cli.exe set_section_box --min-x 0 --min-y 0 --min-z 0 --max-x 10000 --max-y 8000 --max-z 4000

# Set a section box computed from the bounding boxes of the given elements
revit-cli.exe set_section_box -ids 12345,12346,12347

# Toggle the section box off on a specific view
revit-cli.exe toggle_section_box --view-id 12345 --enable false

# Choose the request units per invocation (defaults: mm/m2/m3/deg)
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345
revit-cli.exe --units project get_rooms

# Inspect the active document's unit matrix
revit-cli.exe get_units

# View the Revit API reference for uncovered operations
revit-cli.exe llms
```

### Global flags, exit codes, and streams

Global flags work on every command: `--timeout <seconds>` (per-command budget, default 120), `--no-wait` (submit, print `task_id`, exit immediately; poll later with `task -ti <id>`), `--request-id <id>` (stable retry key — the bridge returns the existing task instead of running the command twice), `--units <kind=unit | project>` (request units for the invocation, repeatable — see Units below), and `--expect-document <title or full path>` (refuse the command with exit 4 unless the active document's title or full path matches; title and path come from `document_info`, and the file name alone is neither).

Exit codes: `0` success, `1` usage error, `2` bridge unreachable or auth rejected, `3` timed out, `4` command failed. A timed-out task may still have committed its Revit transaction; treat `3` as "outcome unknown".

stdout carries the result JSON only. Progress lines, `task_id`, and error payloads go to stderr, so piping stderr away yields parseable JSON. One more stderr line appears when a paged command returns a cut page: `has_more: true. Run again with --offset <offset+count> for the next page.` Dynamic commands answer `--help` from their schema, and unknown names get up to three "Did you mean" suggestions.

### Units

Commands speak the **units contract**: an agent never sees a Revit internal unit. Every dimensional value a command takes or returns is expressed in the request unit of its kind, and every response carries a `units` echo naming the units used. Canonical defaults: `length=mm`, `area=m2`, `volume=m3`, `angle=deg`; allowed per kind: length `mm cm m ft in`, area `m2 mm2 ft2`, volume `m3 cm3 mm3 ft3 in3 l`, angle `deg rad`.

Choose per invocation with `--units`: repeatable kind=unit pairs (`--units length=ft --units angle=rad`) or `--units project` to follow the active document's decimal display units (query them with `get_units`). Outputs round to 3 decimals; inputs are never rounded. Command schemas declare `unit_kind` per dimensional parameter, and `get_parameters` reports each parameter's `unit_kind` (`raw` when the contract does not convert that spec yet, e.g. flow or pressure). `execute_raw` scripts bypass the contract and talk to the Revit API directly in internal feet.

### Raw Execution Mode

The `execute_raw` command (which runs arbitrary C# code against the Revit API) is **enabled by default**. The `raw-mode` command lets you toggle this at runtime without editing config files or restarting Revit:

```bash
# Check current state
revit-cli.exe raw-mode

# Enable raw execution
revit-cli.exe raw-mode --enable

# Disable raw execution
revit-cli.exe raw-mode --disable
```

This calls `GET /api/raw-mode` to query and `POST /api/raw-mode` to toggle. The setting is in-memory only — restarting Revit resets it to the value in `cli_bridge_setting.json` (`allow_raw_execution`). For persistent changes, edit that file.

`execute_raw` accepts the script through `--code`, `--file`, or `--stdin` (one at a time). Piping avoids shell quoting of multi-line C# on Windows:

```powershell
Get-Content script.cs -Raw | revit-cli.exe execute_raw --stdin
```

## Install, Uninstall, and Update

Two components can be managed independently: the **bridge add-in** (copied into each Revit version's addins folder) and the **agent skill** (`SKILL.md` registered with AI coding agents). `configure check` reports the bridge state; `skill show` reports which agents have the skill.

### Install

```powershell
# Bridge add-in — installs into every detected Revit version
revit-cli.exe configure setup

# Agent skill — see Use with AI Agents below for all flags
revit-cli.exe skill install
```

Re-running `configure setup` is safe: it refreshes the bridge files in place and preserves the stored API key so already-configured instances keep authenticating. `skill install --force` overwrites an existing skill installation.

### Uninstall

```powershell
# Remove the bridge add-in from every Revit version
revit-cli.exe configure teardown

# Remove the skill from agents
revit-cli.exe skill uninstall --all            # every agent that has it
revit-cli.exe skill uninstall --agent claude   # user-level (default)
revit-cli.exe skill uninstall --agent claude --project   # project-level installs
revit-cli.exe skill uninstall --target <dir>   # a custom skills root
```

`configure teardown` removes the `RevitCliBridge` folder and both the `@RevitCliBridge.addin` and legacy `RevitCliBridge.addin` manifests from each detected version, so upgrades never leave a stale registration behind. Close Revit first if the DLL folder is locked. Runtime state under `%LOCALAPPDATA%\revit-cli\` (instance registry, schema cache, stored API keys) is not touched — delete that folder manually for a full reset.

### Update

1. Download the new `revit-cli-<version>.zip` from [Releases](../../releases) and replace the previous install location (e.g. `C:\revit-cli\`).
2. Re-run `revit-cli.exe configure setup` — it upgrades the bridge files in each Revit version's addins folder and preserves the API key.
3. Re-sync the skill so agents reference the new executable: `revit-cli.exe skill update` (or `skill install --force`).
4. Restart Revit, then confirm: `revit-cli.exe --version` and `revit-cli.exe ping`.

If you deploy from source instead (`bridge\build.ps1 -Deploy`), the deployed API key is preserved and the same restart rule applies: a running bridge keeps its binaries until Revit exits, so restart Revit to activate the new build.

## Use with AI Agents

Every release zip ships `SKILL.md` — an [Open Skill protocol](https://github.com/open-skill/protocol) file that teaches AI coding agents (Claude Code, Cursor, Codex, Trae, Trae CN, CodeBuddy, WorkBuddy, Kimi) how to drive Revit through this CLI. Register it with the agents installed on your machine (user-level, the default) or in the current project (`--project`):

```powershell
.\revit-cli.exe skill install --list              # 1. list detected agent directories (user-level)
.\revit-cli.exe skill install --agent claude,codebuddy   # 2. install non-interactively
.\revit-cli.exe skill install --agent claude --project   # or: project-level (cwd) instead
```

Installation copies `SKILL.md` into `<agent>/skills/revit-cli/` and stages a machine-wide copy of the binary at `%LOCALAPPDATA%\revit-cli\bin\revit-cli.exe`; the `revit-cli.exe` reference inside `SKILL.md` is rewritten to that stable path, so the skill works out of the box and survives moving or upgrading the original install folder.

| Flag | Description |
|------|-------------|
| `--agent <ids>` | Comma-separated agent ids: `claude`, `cursor`, `codex`, `trae`, `trae-cn`, `codebuddy`, `workbuddy`, `kimi-work`, `kimi-code` |
| `--all` | Install into every detected agent directory |
| `--target <dir>` | Custom skills root; installs into `<dir>/revit-cli/` |
| `--project` | Project-level (cwd) agent directories instead of user-level (`~`, the default) |
| `--force` | Overwrite an existing installation |
| `--list` / `--json` | List candidates / machine-readable output |

Run without flags in a terminal for an interactive multi-select. For `skill show` / `skill update` / `skill uninstall`, see [Install, Uninstall, and Update](#install-uninstall-and-update).

## Port Allocation

When `auto_port` is enabled (default), each Revit version gets a dedicated port range:

| Revit Version | Base Port | Range |
|---------------|-----------|-------|
| 2019 | 5011 | 5011-5019 |
| 2020 | 5021 | 5021-5029 |
| 2021 | 5031 | 5031-5039 |
| 2022 | 5041 | 5041-5049 |
| 2023 | 5051 | 5051-5059 |
| 2024 | 5061 | 5061-5069 |

Port 5000 is reserved as a legacy fallback. If all ports in a version's range are occupied, the bridge falls back to the configured `port` value or an ephemeral OS-assigned port.

## Documentation

| Document | Description |
|----------|-------------|
| [Bridge README](bridge/README.md) | Build, install, configure, and use the Revit add-in |
| [Bridge Architecture](bridge/docs/README.md) | Full protocol specification and internal architecture |
| [Client README](client/README.md) | Build and use the Go CLI client |

## License

MIT — see [LICENSE](LICENSE)
