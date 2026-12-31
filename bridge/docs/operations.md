# Operations

> Dependencies, file paths, and CI/CD. For config schema see
> [api-reference.md](api-reference.md#configuration--cli_bridge_settingjson).

## Dependency Graph

```
                        ┌─────────────────────────────────────┐
                        │  RevitCliBridge.Tests.dll (xUnit)   │
                        │  net48 — no Revit API dependency    │
                        └──────────────┬──────────────────────┘
                                       │ links pure-logic sources via <Compile Include>
                                       ▼
┌──────────────────────────────────────────────────────────────────────┐
│  RevitCliBridge.dll (IExternalApplication, configurations R19–R24)   │
│  PackageReference: Newtonsoft.Json 13.0.4 + Revit_API_x64            │
│  ProjectReference: Abstractions; Reference: System.Drawing           │
└──────────────┬───────────────────────────────────────┬───────────────┘
               │ uses pure-logic helpers                │ depends on
               ▼                                        ▼
   ┌────────────────────────────────────┐  ┌──────────────────────────────────────┐
   │  Pure logic extracted from main    │  │  RevitCliBridge.Abstractions.dll     │
   │  • CommandNameResolver             │  │  netstandard2.0 — no Revit reference │
   │  • TaskStateMachine                │  │  References: Newtonsoft.Json only    │
   │  • ParameterBinder                 │  │  • IBridgeCommand, QueuedCommand     │
   │  • CommandResponse                 │  │  • CommandResponse, CommandSchema    │
   │  • PortAllocator (algo)            │  │  • ParameterBinder, ParamAttribute   │
   │  • CliBridgeConfigAuth             │  │  • CommandNameResolver               │
   └────────────────────────────────────┘  └──────────────────────────────────────┘
```

**Why an Abstractions project**: third-party plugin authors compile against
`RevitCliBridge.Abstractions.dll` alone (netstandard2.0, no Revit reference)
instead of the multi-targeted main assembly tied to a specific Revit version.
The pure-logic classes live there so tests can exercise them without loading
Revit or the executing assembly.

## File Paths

| File | Path | Purpose |
|------|------|---------|
| `cli_bridge_setting.json` | `.config/` | Bridge on/off, port, auto_port, timeout, api_key, plugin signing policy |
| Instance registry | `%LOCALAPPDATA%\revit-cli\instances\revit-{version}-{pid}.json` | Running instance discovery |
| Schema cache | `%LOCALAPPDATA%\revit-cli\` | Client-side command schema cache (TTL 30 min) |
| Schema ETag cache | `%LOCALAPPDATA%\revit-cli\` | ETag for conditional revalidation |
| Failure journal | `%LOCALAPPDATA%\revit-cli\failures\<yyyy-MM-dd>.jsonl` | One JSON record per line for each command that warned, resolved a failure, rolled back, threw, answered with an error or was refused before the handler ran. Day files older than 30 days are deleted when the bridge starts |
| Decision journal | `%LOCALAPPDATA%\revit-cli\decisions\<yyyy-MM-dd>.jsonl` | One JSON record per line for each raised decision and its answer. Day files older than 30 days are deleted when the bridge starts |
| Operation ledger | `%LOCALAPPDATA%\revit-cli\operations\<yyyy-MM-dd>.jsonl` | One JSON record per line for each task arrival and status transition, flushed before the bridge reports the transition. Day files older than 30 days are deleted when the bridge starts |
| Bridge log | `%LOCALAPPDATA%\RevitCliBridge\Logs\cli_bridge_<yyyy-MM-dd>.log` | Daily-rotated structured log (buffered) |

All `.config/` files copy to build output via
`<CopyToOutputDirectory>Always</CopyToOutputDirectory>`.

## Logging

`CliLogger` writes structured single-line entries with `key=value` fields so
they're grep-friendly (see [components.md](components.md#clilogger) for
format). Log lines go through a 10,000-line bounded queue to a background
writer thread whose `StreamWriter` has `AutoFlush` on, so nothing waits for
a buffer to fill. `CliBridgeStateManager.Cleanup()` calls `CliLogger.Shutdown()`,
which waits up to 2 s for the queue to drain. Levels: `INFO`, `WARN`, `ERROR`.

Typical entries:

```
[2026-08-13 14:30:45.123] [INFO] request_received request_id=ab12cd34 method=POST path=/api/execute
[2026-08-13 14:30:45.500] [INFO] command_completed request_id=ab12cd34 command=create_wall duration_ms=42 status=success
[2026-08-13 14:31:02.000] [WARN] plugin_rejected_unsigned dll=evil.dll reason="unsigned and allow_unsigned_plugins is false"
```

## Plugin Security

Plugin DLLs in `CliBridgePlugins/` are gated by Authenticode signature checks
before being loaded (see [components.md](components.md#bridgepluginloader--signature-gating)):

| Config | Default | Recommendation |
|--------|---------|----------------|
| `allow_unsigned_plugins` | `false` | Leave `false` in production; set `true` only for local dev builds |
| `trusted_publishers` | `[]` (any valid sig) | Populate with `CN=...` entries to pin specific publishers in production |

Unsigned or untrusted plugins are rejected and logged with `plugin_rejected_*`
events — no assembly is loaded, so malicious code never executes.

## CI/CD Pipeline

**Files**: `.github/workflows/release.yml` — builds both components and creates a
GitHub Release with distribution packages. `.github/workflows/ci.yml` builds the
solution and `Release R20` to `R24`, runs both test projects, and runs gofmt, vet,
test and lint for the client. Both pin their actions by commit SHA
(`actions/setup-dotnet` v6.1.0, `actions/cache` v6.1.0, `actions/setup-go` v7.1.0).

| Feature | Implementation |
|---------|---------------|
| Version injection | Git tag → Go binary via `-ldflags "-X main.Version=$v"`; C# assembly via `-p:Major/Minor/Patch` |
| Dependency caching | Go module cache (`actions/setup-go` v7.1.0, `cache: true`); NuGet (`actions/cache` v6.1.0) |
| Artifact retention | 7 days |
| Checksums | SHA256 for all release artifacts |
| Permissions | Top-level `contents: read`; release job `contents: write` |
| Security default | `allow_raw_execution: true` in the configs the release workflow, `build.ps1` and `configure setup` write. `allow_unsigned_plugins` is never written; the code default `false` applies |

← Back to [README.md](README.md).
