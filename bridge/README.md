# RevitCliBridge

A Revit add-in that runs an HTTP server inside Revit, exposing Revit API operations as CLI commands. AI agents and automation scripts can send commands via HTTP and receive real-time progress updates via Server-Sent Events (SSE).

## Requirements

- **Revit 2019, 2020, 2021, 2022, 2023, or 2024**
- **.NET Framework 4.7** (Revit 2019/2020) or **4.8** (Revit 2021/2022/2023/2024)
- **Visual Studio 2022** with .NET desktop workload

## Build

1. Open `RevitCliBridge.sln` in Visual Studio
2. Select the configuration matching your Revit version (`Release R19` to `Release R22`; the solution file defines no `R23` or `R24` configuration). Build those from the command line (`dotnet build bridge/RevitCliBridge/RevitCliBridge.csproj -p:Configuration="Release R24" -p:Platform=x64`) or let the release workflow build them
3. Build the solution

The output DLLs will be in `RevitCliBridge/bin/Release R22/` (or corresponding version).

## Installation

### Automated (recommended)

```bash
revit-cli.exe configure setup
```

This scans for installed Revit versions, copies the add-in files, and generates version-specific configuration with correct port assignments.

### Manual

1. Create a folder in your Revit addins directory:
   ```
   %APPDATA%\Autodesk\Revit\Addins\<version>\RevitCliBridge\
   ```
   (e.g. `C:\Users\YourName\AppData\Roaming\Autodesk\Revit\Addins\2022\RevitCliBridge\`)

2. Copy these files into that folder:
   - `RevitCliBridge.dll`
   - `RevitCliBridge.Abstractions.dll`
   - `Newtonsoft.Json.dll`
   - `.config\cli_bridge_setting.json`

   Then copy `@RevitCliBridge.addin` into the Addins root (`...\Addins\<version>\`, one level above the `RevitCliBridge` folder). The `@` prefix makes Revit load the bridge before other add-ins, which is required for programmatic command registration from third-party add-ins.

3. Start Revit. The bridge starts in **AI Mode** automatically (controlled by `enabled` in `.config\cli_bridge_setting.json`, which is `true` by default). You should see a "Revit CLI Bridge" tab with a "Settings" button — it opens the modeless bridge status window, where the AI mode toggle lives; you only need it if you ever want to disable the bridge.

## Configuration

Edit `.config\cli_bridge_setting.json`:

```json
{
  "schema_version": "1",
  "enabled": true,
  "port": 5000,
  "auto_port": true,
  "default_timeout_seconds": 180,
  "max_command_queue_size": 100,
  "allow_raw_execution": true,
  "require_expected_document": false,
  "warning_policy": "suppress",
  "api_key": null
}
```

| Option | Default | Description |
|--------|---------|-------------|
| `schema_version` | `"1"` | Config schema version for future format migrations |
| `enabled` | `true` | Auto-start the bridge when Revit launches |
| `port` | `5000` | Fallback TCP port (used when `auto_port` is disabled or fails) |
| `auto_port` | `true` | Dynamically allocate port based on Revit version |
| `default_timeout_seconds` | `180` | Seconds a command may run before the bridge reports `status: "timeout"`. The report does not stop the command, so read `late_outcome` before you resend |
| `hang_threshold_seconds` | `60` | Seconds of main-window silence behind a running task before `ui_state` on `GET /api/host` reads `unresponsive`. Advisory only: no task is changed. Minimum 1; a lower value refuses the load with a named error |
| `dialog_wait_seconds` | `15` | How long a dialog nobody answers is held for `POST /api/task/{id}/answer`; after that Revit shows it. A request's `dialog_wait_seconds` overrides it per command |
| `decision_ttl_seconds` | `300` | How long a raised decision waits for an answer when its caller names none; a destructive command (`doc_save_as` with `overwrite`, `doc_close` without `save`, `doc_sync` with `compact` or `relinquish`) parks on a person for this long before it fails `not_started`. `execute_raw` does not raise the decision; it runs what was sent. Minimum 1; a lower value refuses the load with a named error |
| `notify_command` | `""` | A command run once for every raised decision, with the record on stdin and `REVIT_CLI_DECISION_ID` in its environment. Killed after 10 s, never retried. Null or empty turns it off |
| `max_command_queue_size` | `100` | Maximum pending commands |
| `task_retention_seconds` | `900` | How long completed tasks are kept after completion. Failed and timed-out tasks are kept for an hour, because CLI clients poll late exactly when something went wrong. Minimum 1; a lower value refuses the load with a named error |
| `max_page_size_bytes` | `4194304` | Max weight of the rows in one page of a paged command. A heavier page is cut and answers `has_more: true`. A value of 0 or less falls back to the default at load |
| `max_request_body_size_bytes` | `10485760` | Max size of an incoming HTTP request body. A larger request is rejected with HTTP 413. A value of 0 or less falls back to the default at load |
| `warning_policy` | `"suppress"` | What a committing transaction does with the warnings and errors Revit posts. `suppress` deletes every warning, resolves every error and commits. `rollback` rolls the transaction back and the command answers exit 4 with `Rolled back by warning_policy=rollback: N warning(s): <texts>`. Case-insensitive. A null or empty value is the default; any other value falls back to `rollback` with a `config_value_invalid` log line, because nobody writes the key to get the default |
| `read_only` | `false` | Session read-only lock. While `true`, the router refuses every command whose handler does not carry `IReadOnlyCommand`. `POST /api/read-only` flips it at runtime |
| `require_expected_document` | `false` | When `true`, the router refuses every command that does not carry `IReadOnlyCommand` unless the request names the active document in `expected_document`. Only `doc_open` is exempt |
| `allow_raw_execution` | `true` | Allow `execute_raw` command (C# code execution) |
| `trusted_publishers` | `[]` | Certificate subject CNs (e.g. `CN=Your Company Name`) a signed plugin DLL must come from. An empty list accepts any signature. Plugin-level key: a change applies at the next bridge start |
| `allow_unsigned_plugins` | `false` | Whether unsigned plugin DLLs may load from `CliBridgePlugins/`. Plugin-level key: a change applies after Revit restarts |
| `api_key` | `null` | Bearer token for `/api/*` endpoints. Auto-generated on first startup or by `configure setup`. The bridge replaces a `null` or empty value with a generated key at load, so an empty value never disables auth. |

The bridge watches the file and applies a change live, with a
`config_reloaded` log line naming the generation and the changed keys, so
`warning_policy` and `require_expected_document` apply to the next command
without a restart. Only `schema_version`, `enabled`, `api_key` and
`allow_unsigned_plugins` keep the value Revit started with until it
restarts; a change to one of those logs `config_key_deferred` with
`reason=restart_required`.

Every key has a level. `trusted_publishers` and `allow_unsigned_plugins`
belong to the plugin. The other keys are instance-level: the file's value
is the default a Revit instance starts from, and a running instance can
hold its own value in memory until Revit exits. The settings window has
two tabs for this. **Plugin** edits the file's defaults. **Instance** edits
this instance's values; an edit applies at once, or at the next bridge
start for `port` and `auto_port`, and is never written to the file.

Under `warning_policy: "rollback"` only failures the command raises roll
it back. A warning the document already carried is not posted again when
the command touches its element (measured on Revit 2019: moving a wall,
an opening, an instance and a door that each carried a warning committed
under `rollback`; the door also raised two new warnings, which rolled it
back). Other Revit versions were not measured. `--dry-run` rolls back as
before and is not affected.

### Authentication

All `/api/*` endpoints (except `/api/health`, `/api/identity`, and
`/api/auth/status`) require an `Authorization: Bearer <api_key>` header. The key
is auto-generated on first bridge startup and persisted to
`cli_bridge_setting.json`. The client syncs this key into its auth cache during
`configure setup`, so authenticated commands work transparently. The public
`/api/health` answers liveness only (`status`, `timestamp`, `read_only`); its
`host` state, `pending_decisions` and `decision` need the key in the request.

To rotate the key, delete the `api_key` field from the config file and restart
Revit — a new key will be generated. Then re-run `configure setup` so the
client cache is updated.

No config value turns authentication off. A `null` or empty `api_key` is
replaced by a generated key the next time the config loads.

### Upgrading

Upgrades keep the key stable on both supported paths:

- `revit-cli configure setup` (the documented update flow) rewrites the
  deployed config in place and preserves its `api_key`, then syncs the same
  key into the client cache. Revit can stay running — the preserved key is
  the one the bridge already loaded.
- `bridge\build.ps1 -Deploy` (the developer path) preserves the deployed
  `api_key` before copying the keyless template over it.

**Restart Revit after any deploy or file replacement.** A running bridge
keeps its binaries and its in-memory key until the process exits, so a
deploy only takes effect on the next start. If you ever replace the config
by hand and lose the key, re-run `configure setup` to generate a fresh one
and re-sync the client cache.

Public probe endpoints (no auth required):

- `GET /api/health` — liveness check (`status`, `timestamp`, `read_only`; the host state needs the key)
- `GET /api/identity` — instance identity (PID, version, document)
- `GET /api/auth/status` — reports whether auth is enabled


### Port Allocation

When `auto_port` is enabled (default), the bridge automatically selects an available port from a version-specific range:

| Revit Version | Base Port | Range |
|---------------|-----------|-------|
| 2019 | 5011 | 5011-5020 |
| 2020 | 5021 | 5021-5030 |
| 2021 | 5031 | 5031-5040 |
| 2022 | 5041 | 5041-5050 |
| 2023 | 5051 | 5051-5060 |
| 2024 | 5061 | 5061-5070 |

This allows multiple Revit instances (including different versions) to run simultaneously without port conflicts. Port 5000 is reserved as a legacy fallback.

### Multi-Instance Support

Each running bridge instance writes a registry file to `%LOCALAPPDATA%\revit-cli\instances\revit-{version}-{pid}.json` on startup and deletes it on shutdown. Stale files from crashed instances are cleaned up automatically.

The CLI client uses these registry files to discover and connect to specific instances via `--revit <version>` or `--pid <pid>` flags.

## API Endpoints

| Method | Path | Function |
|--------|------|----------|
| POST | `/api/execute` | Execute a command (sync, async, or SSE mode) |
| GET | `/api/task` | List all tasks (latest 50). With `?request_id=<id>`, that task's status instead |
| GET | `/api/task/{task_id}` | Query task status & result. `?wait=N` (0 to 60) holds the request until the next outcome |
| POST | `/api/task/{task_id}/skip` | Skip a pending task so the queue moves on without it. 409 when the task is not pending |
| POST | `/api/task/{task_id}/answer` | Answer the dialog a task is holding, with `{"button": "ok"}` (a common caption, `commandlink1` to `commandlink4`, or a result code) |
| GET | `/api/decisions` | List decisions (`state`, `limit`). With `?wait=N`, hold until a decision is pending and answer the oldest one |
| POST | `/api/decisions` | Raise a decision for a person. 201 with the record and its single-use token |
| GET | `/api/decisions/{decision_id}` | One decision record. 404 when unknown |
| POST | `/api/decisions/{decision_id}/decide` | Record a `choice` (with `note`, `by` and `channel`) on a raised decision |
| GET | `/api/failures` | Journaled commands that warned, rolled back, ran dry or failed (newest first). Filters: `since`, `command`, `outcome`, `limit` |
| GET | `/api/status` | Server status |
| GET | `/api/metrics` | Aggregate command metrics (count, errors, average duration) |
| GET | `/api/health` | Health check |
| GET | `/api/host` | The last published host state (`ui_state`, main window, open dialog) |
| GET | `/api/host/dialog.png` | The open dialog window as a PNG. 404 when no dialog is open, 504 when the window did not render in time |
| GET | `/api/identity` | Instance identity (version, PID, port) |
| GET | `/api/commands` | Full command schema (with ETag support) |
| GET | `/api/commands/{name}` | Single command schema |
| GET | `/api/catalog` | Lightweight command index (name, category, summary) |
| GET | `/api/llms.txt` | Revit API reference for AI agents |
| GET | `/api/documents` | Every open document and the active one |
| GET | `/api/raw-mode` | Whether raw execution is currently allowed |
| POST | `/api/raw-mode` | Turn raw execution on or off at runtime (`{"enabled": true}`) |
| GET | `/api/read-only` | Whether the read-only lock is on |
| POST | `/api/read-only` | Turn the read-only lock on or off at runtime (`{"enabled": true}`) |
| GET | `/api/auth/status` | Reports whether auth is enabled |

### /api/failures

Returns the journaled commands, newest first. The bridge journals a command when Revit posts warnings, the failure preprocessor resolves errors, the `rollback` policy rolls the transaction back, or the command throws or answers with an error. The journal is one JSON Lines file per local day under `%LOCALAPPDATA%\revit-cli\failures\`; `REVIT_CLI_DATA_DIR` moves the root, and the bridge deletes day files older than 30 days each time it starts. The filters are `since`, `command`, `outcome` and `limit`. See [docs/api-reference.md](docs/api-reference.md#failure-journal--get-apifailures) for the record keys and the 400 cases.

### /api/identity

Returns identity information about the bridge instance, enabling the CLI client to verify which Revit instance it's connected to:

```json
{
  "version": 2022,
  "pid": 5678,
  "port": 5041,
  "hostname": "localhost",
  "bridge_instance_id": "3f9a1c0e7b2d4e6f8a0b1c2d3e4f5a6b",
  "commands_count": 112
}
```

### /api/llms.txt

Returns a text reference file describing the raw Revit API elements, parameters, and classes available in the running instance. This enables AI agents to discover uncovered API structures and use `execute_raw` as a fallback when the built-in commands don't cover a specific need.

The reference includes:
- BuiltIn categories
- Common BuiltIn parameters
- Element class hierarchy
- Element filter classes
- Loaded families (dynamic, requires active document)
- Project/shared parameters (dynamic, requires active document)
- Registered bridge commands

## Units

Commands speak the **units contract**: a caller never receives a Revit internal unit. Every dimensional parameter and response field carries the request unit of its kind, and every response echoes the effective units in its `units` envelope field. Canonical units: `length=mm`, `area=m2`, `volume=m3`, `angle=deg`; a request chooses units with the top-level `units` field (a kind-to-unit map, or the string `project` to follow the active document's decimal display units — `get_units` reports them). Outputs round to 3 decimals; inputs are never rounded.

Handler-side mechanics (see [docs/commands.md](docs/commands.md) for the full contract):

- Schema parameters declare `unit_kind` — the middleware converts them from the request unit to Revit internal units before the handler runs
- `ResponseFieldKinds` maps response field names to kinds — the middleware rewrites them from internal units to the request units
- `ParameterUnits` serves the parameter commands, where the spec belongs to the element's parameter rather than the schema
- Handlers stay unit-blind and emit internal-unit values; conversion happens at one choke point

## Available Commands

The bridge auto-discovers all `IBridgeCommand` implementations — 112 built-in commands, listed below by their declared category. The running bridge is the source of truth: `revit-cli catalog`, `GET /api/catalog` (lightweight index), or `GET /api/commands` (full schemas) always reflect what is registered, including third-party plugins.

### System
- `ping` — Test bridge connectivity and return version info
- `batch` — Execute multiple commands in a single transaction group, with optional rollback on error

### Document
- `doc_open` — Open a document (.rvt, .rte, .rfa)
- `doc_close` — Close documents (the active document cannot be closed via API)
- `doc_save`, `doc_save_as` — Save the active document / save to a new path
- `doc_sync` — Synchronize with the central model. `compact` compacts the central model and defaults to false. `save_local_before` and `save_local_after` save the local file around the sync and default to true.
- `doc_list` — List open documents

### Query
- `get_elements`, `get_element_by_id` — Query elements (active or linked document)
- `search_elements` — Search elements by category and parameter value
- `get_element_types`, `get_family_symbol`, `get_family_symbols`, `get_symbol_instances` — Types and symbols
- `get_parameters` — Element parameters (with per-parameter `unit_kind`)
- `get_units` — The active document's unit matrix (project / canonical / allowed)
- `get_levels` — All levels
- `get_views`, `get_sheets`, `get_rooms` — Views/sheets/rooms
- `get_links` — Linked RVT documents
- `get_selected_elements` — Current selection
- `get_element_locations`, `get_element_boxes` — Element locations and bounding boxes
- `document_info` — Active document metadata
- `get_sheet_viewports`, `check_sheet_bounds`, `check_viewport_overlaps` — Sheet layout inspection
- MEP catalogs: `get_cable_trays`, `get_cable_tray_types`, `get_ducts`, `get_duct_types`, `get_duct_system_types`, `get_pipes`, `get_pipe_types`, `get_pipe_system_types`

### Create
- `create_wall`, `create_walls` — Walls
- `create_door`, `create_window` — Doors/windows on walls
- `create_grid` — Grid lines
- `create_dimensions` — Linear dimension across grid lines
- `create_room` — Rooms
- `create_view`, `duplicate_view` — Views
- `create_sheet` — Sheets
- `create_family_instance` — Family instances
- `create_beam`, `create_structural_column` — Structural framing and columns
- Cable trays: `create_cable_tray`, `create_elbow_fitting`, `create_tee_fitting`, `create_cross_fitting`, `create_transition_fitting`, `create_union_fitting`
- Ducts: `create_duct`, `create_duct_elbow_fitting`, `create_duct_tee_fitting`, `create_duct_cross_fitting`, `create_duct_transition_fitting`, `create_duct_union_fitting`, `create_duct_takeoff_fitting`
- Pipes: `create_pipe`, `create_pipe_elbow_fitting`, `create_pipe_tee_fitting`, `create_pipe_cross_fitting`, `create_pipe_transition_fitting`, `create_pipe_union_fitting`, `create_pipe_takeoff_fitting`
- `create_mep_fitting` — Unified fitting entry point for any pipe/duct/cable tray
- Annotation: `create_text_note`, `create_filled_region`, `create_detail_lines`, `create_spot_elevation`, `create_spot_coordinate`

### Modify
- `set_parameter`, `set_parameter_by_id`, `batch_set_param` — Set parameters
- `move_element`, `copy_element`, `rotate_element`, `mirror_element` — Transform elements
- `delete_element` — Delete elements
- `set_offset` — Base/top offset on walls or family instances
- `set_wall_constraint`, `set_walls_constraint` — Base/top level constraints on walls
- `undo` — Undo recent transactions
- `apply_view_template` — Apply a view template
- Sheet layout: `place_on_sheet`, `move_viewport`, `offset_viewport`, `remove_view_from_sheet`, `tag_rooms`
- 3D views: `set_section_box` (explicit or computed from elements), `toggle_section_box`
- MEP/structural: `modify_duct`, `modify_pipe`, `modify_cable_tray`, `modify_beam`, `modify_structural_column`

### UI
- `select_elements` — Get or set the current selection
- `hide_elements` / `unhide_elements` — Hide or unhide elements in a view
- `isolate_elements` — Temporarily isolate elements
- `clear_temporary_isolate` — Exit temporary hide/isolate mode
- `set_active_view` — Set the active view
- `zoom_to_fit` — Zoom the active view to fit all elements

### Export
- `export_view` — Export a view to an image (defaults to the active view)
- `batch_export` — Batch export views/sheets to PDF, DWG, or images
- `export_element_snapshot` — Export an image of specific elements (temporary isolate + section box, view state restored)

### Raw
- `execute_raw` — Execute raw C# code (requires `allow_raw_execution` in the config)

## Plugin Development

Create third-party command handlers by implementing `IBridgeCommand`:

```csharp
using RevitCliBridge.Abstractions;

public class MyCommand : IBridgeCommand
{
    public string CommandName => "my_command";
    public string Version => "v1";
    public string Description => "Does something useful";
    public string Category => "Custom";
    public bool SupportsDryRun => false;
    public string[] Aliases => new[] { "my_cmd" };
    public string[] Examples => new[] { "revit-cli.exe my_command --param value" };
    public CommandParamSchema[] Parameters => new[]
    {
        new CommandParamSchema { Name = "param", Type = "string", Required = true }
    };

    public string Handle(object uiApplication, QueuedCommand cmd)
    {
        var app = (Autodesk.Revit.UI.UIApplication)uiApplication;
        // ... your Revit API logic ...
        return CommandResponse.Success(cmd.TaskId, new { result = "done" }).ToJson();
    }
}
```

Compile your plugin DLL and place it in a `CliBridgePlugins/` subfolder next to `RevitCliBridge.dll`. The bridge will auto-discover and register it at startup (the DLL must carry an Authenticode signature — the loader checks that a signature is present and reads its publisher, not the certificate chain; unsigned DLLs are rejected unless `allow_unsigned_plugins` is enabled).

### Registering from your own add-in (recommended)

If your plugin is itself a Revit add-in, skip the `CliBridgePlugins` folder and register commands programmatically — using only the `RevitCliBridge.Abstractions` package, no reference to the bridge assembly:

```csharp
public class MyCompanyApp : IExternalApplication
{
    public Result OnStartup(UIControlledApplication app)
    {
        BridgeRegistration.Register(new MyCommand());
        return Result.Succeeded;
    }
}
```

Deployment rules:

- Ship only your own DLL. **Never** deploy a copy of `RevitCliBridge.Abstractions.dll` or `Newtonsoft.Json.dll` with your plugin — the bridge folder provides both, and a stale local copy splits type identity so your commands silently fail to register. Exclude them with `ExcludeAssets="runtime"` on the package references.
- Your `.addin` manifest must load after the bridge's (`@RevitCliBridge.addin` sorts first alphabetically). Any conventionally named manifest is fine.

Verify after starting Revit:

```bash
revit-cli catalog
```

Your command should appear in the index. Full authoring guide: [RevitCliBridge.Abstractions README](RevitCliBridge.Abstractions/README.md).

## Architecture

See [docs/README.md](docs/README.md) for the full protocol specification.

## License

MIT — see [../LICENSE](../LICENSE)
