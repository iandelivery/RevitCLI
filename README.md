# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>Bring Autodesk Revit into the world of AI agents and automation.</strong> </p>

<p align="center"> Control Revit, automate BIM workflows, and execute Revit API operations<br/> directly from your terminal, scripts, or AI coding agents. Supports Revit 2019, 2020, 2021, 2022, 2023, and 2024</p>

<p align="center"> <a href="#features">Features</a> • <a href="#architecture">Architecture</a> • <a href="#quick-start">Quick Start</a> • <a href="#examples">Examples</a> • <a href="#ai-agent-integration">AI Agents</a> • <a href="#uninstall">Uninstall</a> • <a href="#documentation">Documentation</a> </p>

---

## What is Revit CLI?

**Revit CLI is an automation bridge that exposes the Autodesk Revit API through a command-line interface and HTTP service.**

It connects external applications, automation scripts, and AI agents directly to a running Revit session.

Instead of manually interacting with Revit's interface, you can programmatically:

- Create and modify BIM elements.
- Query model data and inspect element properties.
- Build architectural and MEP systems.
- Manage documents, views, and parameters.
- Execute custom C# code against the Revit API.
- Automate complex workflows using AI agents.

Built with **Go and C#**, Revit CLI combines a lightweight command-line client with a native Revit add-in.

**Your Revit model becomes programmable. Your AI agent becomes a BIM operator.**

## Features

### AI-Native BIM Automation

Connect Revit to modern AI coding agents using the bundled Open Skill-compatible `SKILL.md`.

Supported integrations include:

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- Trae CN
- CodeBuddy
- WorkBuddy
- Kimi

Let your AI agent discover available commands, understand the Revit API, and perform model operations through natural-language instructions.

### 112 Built-in Commands

A comprehensive command library covering everyday Revit operations and advanced BIM automation.

|Category|Capabilities|
|---|---|
|Elements|Query, inspect, create, and modify elements|
|Architecture|Walls, doors, windows, rooms, and more|
|MEP|Ducts, pipes, cable trays, fittings, and connections|
|Parameters|Read and modify element parameters|
|Views|Export views and manage visualization settings|
|Documents|Inspect and manage active documents|
|Geometry|Bounding boxes, section boxes, and spatial operations|
|API|Execute custom C# against the Revit API|

### Direct Revit API Access

Go beyond predefined commands.

Use `execute_raw` to run custom C# code directly against the Revit API.

- Execute scripts from files, standard input, or command-line arguments.
- Access Revit API functionality not covered by built-in commands.
- Enable or disable raw execution at runtime.
- Extend automation without modifying the bridge itself.

### Real-Time Streaming

Long-running Revit operations don't have to be a black box.

Revit CLI supports Server-Sent Events (SSE), providing live execution updates:

- Request accepted
- Operation progress
- Operation completed
- Execution errors

Build responsive automation workflows that can monitor operations as they happen.

### Multi-Instance Support

Work with multiple Revit sessions simultaneously.

- Support different Revit versions running side by side.
- Automatically allocate ports for each instance.
- Discover running instances using `revit-cli list`.
- Target a specific Revit version or process ID.
- Maintain independent instance registrations.

### Intelligent Units Contract

Never make your AI agent guess Revit's internal units.

Revit CLI provides a consistent unit contract:

- Specify units per invocation using `--units`.
- Use project display units with `--units project`.
- Query the active project's unit configuration.
- Automatically convert dimensional inputs and outputs.
- Echo the effective units in every response.

Supported unit types include length, area, volume, and angle.

### Safer Automation

Built-in capabilities help make automated operations more predictable:

- **Dry-run mode:** Preview supported operations before execution.
- **Document validation:** Use `--expect-document` to ensure the intended document is active.
- **Request IDs:** Avoid duplicate execution when retrying requests.
- **Timeout controls:** Configure execution budgets.
- **Structured output:** Machine-readable JSON results.
- **Instance targeting:** Explicitly select the intended Revit process.

### Unattended Agents

Keep AI agents running safely, even when nobody is at the Revit workstation. Revit CLI reports what the host is doing, handles dialogs, asks for approval when needed, and gives the agent a clear next step.

- **Live host status:** `GET /api/host`, keyed `GET /api/health` responses, and every SSE heartbeat report `ui_state` (`idle`, `running`, `waiting_for_user`, or `unresponsive`), the active task, queue depth, current dialog, and time since the UI thread last responded. If that time exceeds `hang_threshold_seconds`, the host is marked `unresponsive`. This is advisory and does not stop a task. Capture the current dialog at `/api/host/dialog.png`.
- **Automatic dialog handling:** Dialogs are handled in order: deny list, user rules in `dialog_rules.json` (in the revit-cli data directory), answers supplied through `dialog_answers`, then a human decision after `dialog_wait_seconds`. A person can respond with `revit-cli decide` or `revit-cli task answer <id> --button <b>`. If nobody responds in time, the dialog falls back to Revit's native handling.
- **Human approval when it matters:** Dialogs without a matching rule, destructive operations, unknown outcomes, and changes that need review become pending decisions with a TTL and allowed choices. Decisions can optionally grant permission `once` or for the whole `task`. The single-use token is passed through `REVIT_CLI_DECISION_TOKEN`, never as a command-line argument. Use `revit-cli wait --human` to wait for the first pending decision, then `revit-cli decide <id> <choice>` to answer. Refusing is a valid choice.
- **Reliable task outcomes:** Every task reports an `outcome`: `applied`, `rolled_back`, `not_started`, or `unknown`. Each transition is written to an append-only operation ledger before it is reported. A task still open when the host restarts is marked `lost`. A queued task blocked behind a long-running task can be ended with `POST /api/task/{id}/skip`; `revit-cli next` recommends skipping when that is the right fix. Write receipts list the elements created, deleted, and modified.
- **One clear next step:** `revit-cli next` turns bridge state into `next_action {do, run}` and exits with that action. Dynamic commands that exit with code 2, 3, or 4 also print a `next_action:` line. Exit codes: `0` success; `1` usage error; `2` unreachable or authentication refused; `3` timed out but still running; `4` failed, rolled back, unknown outcome, or write refused while human input is owed; `5` waiting for a human (from `next`, `wait`, `decide`, `task answer`, or `run resume`); `6` not started (resend with a new request ID); `7` host unresponsive.
- **Recoverable agent runs:** Use `--run <id>` to record when each step is sent and when the bridge responds. The journal is stored in the revit-cli data directory, so a client interrupted mid-step leaves its request ID behind. `revit-cli run resume <id>` is read-only and identifies the next step; `revit-cli run continue <id>` executes it with `expected_document`. Use `--fingerprint <key>` to derive a request ID from the key, command, and parameters, so retries replay the existing request instead of executing it twice.

###  Extensible Plugin System

Build your own Revit CLI commands.

The bridge provides an `IBridgeCommand` interface for implementing third-party command handlers.

A NuGet-based abstractions SDK makes it possible to extend the command library without modifying the core bridge.

### Automated Installation

Get started without manually copying add-in files.

```powershell
revit-cli.exe configure setup
```

The installer detects available Revit versions and deploys the corresponding bridge components automatically.

---

## Architecture

Revit CLI consists of two main components:

|Component|Technology|Responsibility|
|---|---|---|
|CLI Client|Go|Command execution, HTTP communication, and SSE streaming|
|Revit Bridge|C# / .NET|HTTP server and Revit API execution|

### How it works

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

### Multi-instance architecture

Each running Revit instance registers itself with the bridge discovery system.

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

Each instance has its own HTTP endpoint and can be independently discovered and targeted.

---

## Quick Start

### 1. Download

Download the latest release:

[**Download Revit CLI**](https://github.com/iandelivery/RevitCLI/releases/latest)

Extract the release archive to a location of your choice:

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

### 2. Install the Revit Bridge

Open PowerShell in the extracted directory:

```powershell
.\revit-cli.exe configure setup
```

The installer automatically detects installed Revit versions and deploys the appropriate bridge.

### 3. Start Revit

Launch Autodesk Revit.

The Revit CLI Bridge add-in starts in AI Mode automatically when enabled in its configuration.

### 4. Verify the connection

```powershell
.\revit-cli.exe ping
```

List available Revit instances:

```powershell
.\revit-cli.exe list
```

### 5. Run your first command

```powershell
.\revit-cli.exe commands
```

Congratulations! Your Revit environment is now accessible through the command line.

## Examples

Here are a few examples of what you can do with Revit CLI.

### Discover running Revit instances

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### Query model elements

```
# Find all walls
revit-cli.exe get_elements --category OST_Walls

# Inspect project units
revit-cli.exe get_units
```

### Create architectural elements

```
# Create a wall
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  --level_id 3001
```

### Automate MEP systems

```
# Create a cable tray segment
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
# Create a pipe segment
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

### Control geometry and views

```
# Set a section box
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# Disable a section box
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### Control units

```
# Use feet for length
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# Follow the active project's units
revit-cli.exe --units project get_rooms
```

## AI Agent Integration

Revit CLI is designed to work with AI coding agents.

Every release includes a `SKILL.md` file that teaches compatible agents how to interact with Revit through the CLI.

### Supported agents

|Agent|Integration|
|---|---|
|Claude Code|Supported|
|Cursor|Supported|
|OpenAI Codex|Supported|
|Trae|Supported|
|Trae CN|Supported|
|CodeBuddy|Supported|
|WorkBuddy|Supported|
|Kimi|Supported|

### Install an agent skill

Install for one or more agents (comma-separated ids):

```powershell
.\revit-cli.exe skill install --agent claude,cursor,codebuddy
```

Install for all detected agents:

```powershell
.\revit-cli.exe skill install --all
```

Install into the current repository instead of the user profile:

```powershell
.\revit-cli.exe skill install --agent claude --project
```

The command stages the client binary once under `%LOCALAPPDATA%\revit-cli\bin\` and installs `SKILL.md` into each agent's skill directory with its path pointing at that binary. Re-running it on an installed agent changes nothing; run `skill update` after upgrading Revit CLI to refresh every installed copy.

### Manage the agent skill

```powershell
# Show every detected agent and whether the skill is installed
.\revit-cli.exe skill show

# Refresh the installed copy after an upgrade
.\revit-cli.exe skill update

# Remove the skill from specific agents
.\revit-cli.exe skill uninstall --agent cursor

# Remove it from every installed location
.\revit-cli.exe skill uninstall --all
```

### What can an AI agent do?

Once connected, you can ask your AI agent to perform tasks such as:

- Create walls, doors, windows, and other building elements.
- Inspect existing BIM models and retrieve element information.
- Build and modify MEP systems.
- Analyze parameters and model properties.
- Generate custom Revit API scripts.
- Automate repetitive modeling operations.
- Explore available Revit API functionality when built-in commands are insufficient.

The agent uses the available command schemas and API reference to determine how to interact with Revit.

**From natural language to actual BIM operations.**

### Explore What's Possible

Just describe what you want. Your AI agent figures out how to interact with Revit.

**Architectural Design**

`Design a modern two-story villa with a double-height living room, floor-to-ceiling glazing, a floating staircase, and an open-plan kitchen. Create the architectural elements directly in Revit.`

**Model Inspection**

`Analyze this model and summarize all walls, rooms, doors, and their key parameters.`

**MEP Automation**

`Create a cable tray route along the main corridor at 3 meters elevation.`

**View Management**

`Create a 3D coordination view, isolate MEP elements, and set an appropriate section box.`

**Model Audit**

`Find rooms with missing names, duplicate numbers, or zero area.`

**Custom API**

`Write and execute a C# script to find all walls with a base offset greater than 200 mm.`

**Multi-Instance**

`Compare the room areas and wall counts of my running Revit 2022 and 2024 projects.`

## Uninstall

### 1. Remove the agent skill

If you installed the `SKILL.md` into AI coding agents, remove it:

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. Remove the bridge add-in

Close all running Revit instances, then:

```powershell
.\revit-cli.exe configure teardown
```

The uninstaller scans every detected Revit version and removes the bridge add-in files from each `Addins` folder. Revit loads no bridge code after the next start.

### 3. Remove client data (optional)

The teardown above does not touch client-side state. Delete these folders to remove it:

|Folder|Contents|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|Instance registry, schema cache, API key files|
|`%LOCALAPPDATA%\RevitCliBridge\`|Bridge logs and settings-window state|

### Check what remains

```powershell
.\revit-cli.exe configure check
```

Reports running instances, the installed add-in per Revit version, and the client data paths.

---

## Build from Source

Revit CLI is built using Go and C#.

### Prerequisites

|Dependency|Version|
|---|---|
|.NET SDK|6.0.x and 7.0.x|
|Go|1.26.11+|

### Build everything

Clone the repository:

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

Run the unified build script:

```powershell
.\build.ps1
```

The build script:

1. Builds the Revit bridge for Revit 2019 to 2024 (`-RevitVersions` selects a subset).
2. Compiles the Go CLI client.
3. Packages release-ready distributions and NuGet SDK artifacts.
    
Build output is generated in the `dist/` directory.

### Build individual components

```powershell
# Build the bridge
cd bridge
.\build.ps1

# Build the CLI client
cd ..\client
.\build.ps1
```

---

## Documentation

For more detailed information, explore the project documentation:

|Resource|Description|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|Download the latest binaries|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit add-in source and documentation|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI client source and documentation|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|Version history and changes|

---

## License

MIT — see [LICENSE](LICENSE)
