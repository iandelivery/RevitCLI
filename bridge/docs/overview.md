# Architecture Overview

## Design Goal

Enable AI Agents to drive Revit through a CLI or HTTP API. Revit's API is
strictly single-threaded and bound to the Revit process — external processes
cannot call it directly. The bridge solves this with **IPC (HTTP) + External
Event** coordination.

## Data Flow

```
┌─────────────┐   HTTP POST    ┌──────────────┐   Enqueue     ┌──────────────┐
│  AI Agent   │ ─────────────► │ CliHttpServer│ ────────────► │ TaskRegistry │
│  (external) │                │  (localhost) │               │ CommandQueue │
└──────┬──────┘                └──────┬───────┘               └──────┬───────┘
       │                              │    await TaskInfo.Tcs        │ Raise()
       │   JSON Response              │◄─────────────────────────────┤
       │◄─────────────────────────────┤                  ExternalEvent.Raise()
       │                              │                              │
       │                              │                  ┌───────────▼──────────┐
       │                              │                  │ Revit Main Thread    │
       │                              │                  │ CliCommandHandler    │
       │                              │                  │   .Execute()         │
       │                              │                  └───────────┬──────────┘
       │                              │                              │
       │                              │                  CommandRouter.Execute()
       │                              │                              ▼
       │                              │                  ┌──────────────────────┐
       │                              │                  │ Revit API + Transaction│
       │                              │                  └──────────────────────┘
```

**Async mode**: `POST /api/execute {async: true}` returns `{task_id, status:"pending"}`
immediately; poll `GET /api/task/{task_id}` for `running` → `completed`/`failed`.

## Architecture Layers

| Layer | Responsibility | Key Components |
|------|------|----------|
| L1 IPC | Receive HTTP requests | `CliHttpServer` |
| L2 Bridge | Async-to-sync coordination | `TaskRegistry`, `TaskStateMachine`, `TaskInfo` |
| L3 Execution | Revit main thread | `CliCommandHandler` |
| L4 Routing | Command dispatch + name resolution | `CommandRouter`, `CommandNameResolver` |
| L5 Handler | Per-command logic | 112 handlers in 16 category folders |
| L6 Binding | Typed parameter binding | `ParameterBinder`, `ParamAttribute`, `BridgeCommandBase.TryBind<T>` |
| L7 Safety | Transaction failure handling | `CliFailurePreprocessor`, `DryRunTransaction` |
| L8 Utility | Logging, config, state | `CliLogger`, `CliBridgeConfigLoader`, `CliBridgeStateManager` |

## Project Structure

```
revit-cli-opensource/
├── bridge/
│   ├── RevitCliBridge.Abstractions/      # Plugin SDK — netstandard2.0, no Revit dep
│   │   ├── IBridgeCommand.cs             # Plugin interface
│   │   ├── IReadOnlyCommand.cs           # Marker: a handler that never writes
│   │   ├── IDestructiveCommand.cs        # Marker: a handler that needs a person's decision
│   │   ├── BridgeRegistration.cs         # Register commands from another add-in
│   │   ├── QueuedCommand.cs              # TaskId + Command + Parameters + DryRun
│   │   ├── CommandResponse.cs            # Success/Error factory + ToJson()
│   │   ├── CommandSchema.cs              # Schema DTOs for discovery
│   │   ├── CommandNameResolver.cs        # Pure-logic name resolution
│   │   ├── ParamAttribute.cs             # [Param] attribute + exceptions
│   │   └── ParameterBinder.cs            # Reflective POCO binder
│   │
│   ├── RevitCliBridge/                   # Main project — configurations R19 to R24
│   │   ├── BridgeApp.cs                  # IExternalApplication entry
│   │   └── CliBridge/                    # One namespace per module directory
│   │       ├── Models/                   # RevitCommandInput, CliBridgeConfig
│   │       ├── Handlers/                 # 112 handlers in 16 category subfolders
│   │       │   ├── BridgeCommandBase.cs  # BridgeCommandBase + DocumentCommandBase, TryBind<T>
│   │       │   ├── CliFailurePreprocessor.cs
│   │       │   ├── DryRunTransaction.cs
│   │       │   ├── ElementIdCompat.cs
│   │       │   └── HandlerUtilities.cs
│   │       ├── Units/                    # UnitContracts, UnitsJson, UnitsContext
│   │       ├── HandlerSupport/           # Pure helpers the handlers share
│   │       ├── Tasks/                    # TaskRegistry, TaskStateMachine, TaskInfo, CliCommandHandler, closing guard
│   │       ├── Transport/                # CliHttpServer, SSE, HTTP I/O, auth
│   │       ├── Discovery/                # CommandSchemaCache, LlmsTxtGenerator
│   │       ├── Hosting/                  # State, ports, instance registry, plugin loader, metrics, decision host
│   │       ├── Host/                     # Host state, window probe, dialog screenshot
│   │       ├── Dialogs/                  # Dialog ladder, button table, rules, the hold
│   │       ├── Decisions/                # Decision record, registry, journal, gate, window, wait, notify
│   │       ├── Operations/               # OperationLedger, OperationLine, WriteReceipt — task transition ledger (declares namespace RevitCliBridge, so it is root)
│   │       ├── CommandRouter.cs          # Routing (delegates to CommandNameResolver)
│   │       ├── ResponseFinalizer.cs      # IResponseFieldKinds, IDocumentRequirement, the one exit of CommandRouter.Execute
│   │       ├── WriteReceiptCapture.cs    # Per-thread capture of the writes one command made, for its receipt
│   │       ├── WarningCapture.cs         # Per-thread capture of the warnings and errors one command's transaction dealt with
│   │       ├── FailureJournal.cs         # Append-only JSON Lines journal of command failures
│   │       ├── JournalFile.cs            # Day-file append, read and purge rule shared by the three journals
│   │       └── CliLogger.cs              # Structured file logger
│   │
│   ├── RevitCliBridge.Tests/             # xUnit, net48 — no Revit dependency; 86 test files, 1411 tests
│   │   ├── CommandNameResolverTests.cs   # 36 tests
│   │   ├── TaskStateMachineTests.cs      # 51 tests
│   │   ├── ParameterBinderTests.cs       # 35 tests
│   │   ├── CommandResponseTests.cs       # 42 tests
│   │   ├── PortAllocatorTests.cs         # 13 tests
│   │   └── CliBridgeConfigAuthTests.cs   # 20 tests (the other 80 files are not listed)
│   ├── RevitCliBridge.ArchTests/         # Module boundary rules over the compiled DLL
│   └── docs/                             # This documentation
│
└── client/                               # Go CLI client (module revit-cli)
    ├── cmd/revit-cli/main.go
    └── internal/                         # abstractions, config, instance, models
        └── client/                       # discovery, builtin, auth, fingerprint, nextaction, runjournal
```

### Module boundaries

`CliBridge/` is split into modules, one namespace per directory. The
dependencies between them are enforced by `RevitCliBridge.ArchTests` (see
[testing.md](testing.md#architecture-tests)). "root" is the
`RevitCliBridge` namespace (`CommandRouter`, `CliLogger`, the add-in
entry files, and the `Operations/` directory: `OperationLedger`,
`OperationLine` and `WriteReceipt` declare `namespace RevitCliBridge`, so
the operations ledger is part of root and has no row of its own:
`AssemblyReferences.ModuleOf` maps only the listed namespaces, and these
three files declare `RevitCliBridge` itself).

| Module | May reference |
|---|---|
| `Units` | `Abstractions`, `Models` |
| `HandlerSupport` | `Abstractions`, `Models` |
| `Tasks` | `Abstractions`, `Models`, root, `HandlerSupport`, `Dialogs`, `Decisions` |
| `Transport` | `Abstractions`, `Models`, root, `HandlerSupport`, `Tasks`, `Discovery`, `Host`, `Dialogs`, `Decisions` |
| `Discovery` | `Abstractions`, `Models`, root, `Handlers` (schema metadata) |
| `Hosting` | `Abstractions`, `Models`, root, `HandlerSupport`, `Units`, `Tasks`, `Transport`, `Discovery`, `Host`, `Dialogs`, `Decisions` |
| `Host` | `Abstractions`, `Models`, root |
| `Dialogs` | `Abstractions`, `Models`, root, `Host` |
| `Decisions` | `Abstractions`, `Models`, root |
| `Handlers` | `Abstractions`, `Models`, root, `HandlerSupport`, `Units`, `Tasks` |
| root | `Abstractions`, `Models`, `Units`, `Tasks`, `Discovery`, `Hosting`, `Host`, `Dialogs`, `Decisions` |

Two dependencies point the other way and are pinned to the type that
carries them (`KnownBackEdges` in `ModuleBoundaryTests`):
`CliCommandHandler` hands the UI application to `Hosting`, and
`CliHttpServer` reports to the bridge state and metrics. A handler's
response field kinds do not need an edge: `BridgeCommandBase` implements
`IResponseFieldKinds`, declared in root (`ResponseFinalizer.cs`) and read
by `CommandRouter.Execute`, so `Units` never references `Handlers`.

`Models` is the data layer shared by the transport side and the handlers, so
every type in it must be referenced from a module other than `Handlers`: a type
only one handler uses belongs to that handler (`CreateWallsHandler.WallItem`),
and a type nothing references is dead. `ModelsTypes_AreReferencedOutsideTheHandlers`
fails naming the type and the modules that reference it.

## Key Design Principle: Pure-Logic Extraction

Revit-coupled classes can't be unit-tested in isolation. To enable fast tests,
pure logic was extracted into separate static classes living in the
`Abstractions` project (no Revit reference):

| Global singleton (Revit-coupled) | Pure-logic extraction (testable) |
|---|---|
| `CommandRouter` | `CommandNameResolver` — name matching rules |
| `TaskRegistry` | `TaskStateMachine` — status transitions + SSE + TCS |

This is why an `Abstractions` project exists: third-party plugin authors compile
against it alone, and the test project links the pure-logic sources via
`<Compile Include>` without loading Revit.

→ Next: [components.md](components.md) for per-component detail.
