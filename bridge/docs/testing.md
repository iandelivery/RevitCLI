# Testing

> Test strategy and coverage. Pure-logic extraction enables fast, isolated unit
> tests without the Revit API — see [overview.md](overview.md#key-design-principle-pure-logic-extraction).

## Project

`RevitCliBridge.Tests/` — net48 xUnit project. References only
`RevitCliBridge.Abstractions.csproj` and links 64 pure-logic sources via
`<Compile Include="..\RevitCliBridge\CliBridge\Tasks\TaskStateMachine.cs" />`.

The linked-sources pattern lets tests exercise production code that lives in the
main `RevitCliBridge` project without taking a dependency on `Revit_API_x64`.
If a linked file starts depending on the Revit API, remove it from the
`<ItemGroup>` in `RevitCliBridge.Tests.csproj` and refactor the pure logic into
`RevitCliBridge.Abstractions` instead.

**1411 tests** in `RevitCliBridge.Tests` and **45** in `RevitCliBridge.ArchTests`.
All tests are deterministic, independent, and free of network or
Revit-process dependencies, so they run identically locally and in CI/CD.
The suite tables below list part of the unit suites; the totals come from the
summary line of each `dotnet test` run under [Running](#running).

## Suites

### Unit tests — pure-logic components

| Suite | File | Tests | Covers |
|-------|------|:-----:|--------|
| CommandNameResolver | `CommandNameResolverTests.cs` | 36 | Exact match, domain-path suffix, underscore reversal, alias fallback, empty/null input, `SplitVersion` (single/multiple `@`, no `@`), versioned domain-path resolution, versioned underscore reversal, re-attached version suffix |
| TaskStateMachine | `TaskStateMachineTests.cs` | 51 | Status transitions (Pending→Running→Completed/Failed/Timeout), timestamp stamping (`StartedAt`/`CompletedAt`), SSE broadcast payload shape & ordering, TCS one-shot completion, double-set idempotency, null-progress-message handling, the late outcome and its signal after a timeout, `OutcomeSignal` per status |
| TaskOutcome | `TaskOutcomeTests.cs` | 25 | The legal status and outcome pairs through `CanTransition`, `waiting_for_user` and its resume, the refused timeout from a waiting task, `lost` from every open state, the pending and running timeout outcomes and the request id release, the outcome a failed task takes from its caller and from a response field, the outcome inside `late_outcome`, the wire names |
| ParameterBinder | `ParameterBinderTests.cs` | 35 | Required/default/optional, `List<object>`→`int[]`, nullable value types, string→numeric conversion, snake_case binding, `MissingParameterException` & `ParameterTypeException` with `ParameterName`, missing key vs null value |
| CommandResponse | `CommandResponseTests.cs` | 42 | `Success`/`Error` factory methods, default status values, `task_id` propagation (including null), stable JSON key ordering (`task_id`→`status`→`message`→`data`), complex payload nesting, `IsError` true for every error factory and false for a success or for text that is not a JSON object, `MessageOf` returning the top-level `message` of an error or a success and null for a response without one or for text that is not a JSON object, `WithResolvedFailures` adding the field and the suffix to a success and leaving every other input unchanged, `RolledBackByPolicy` listing each text once and counting them, `ApplyWarningPolicy` turning a success into that error and leaving an error, an empty list, and non-JSON unchanged |
| WarningCapture | `WarningCaptureTests.cs` | 6 | Nested scopes keeping their own lists, line-break flattening, deleted warnings, resolved errors, policy-rollback failures kept apart, a write without an open scope dropped |
| PortAllocator | `PortAllocatorTests.cs` | 13 | `GetBasePort` deterministic mapping by Revit version and version-range slots; `AllocatePort` through an injected port probe: the base port when the first candidate is free, the next candidate after a taken one with the probe asked in order, the configured fallback when every slot in the range is taken, and the ephemeral port when the fallback is taken too |
| CliBridgeConfigAuth | `CliBridgeConfigAuthTests.cs` | 20 | API key validation, Bearer prefix stripping, constant-time comparison, empty/whitespace-key edge cases, `IsEnabled` semantics, `GenerateKey` URL-safe output & 200-iteration uniqueness |
| PagedResultBuilder | `PagedResultBuilderTests.cs` | 58 | `GetPagingParams` defaults, accepted forms (int, long, whole double, numeric string), and the error for a `limit` outside 1 to the caller's maximum, a negative `offset`, or a value that is not an integer; `PagingParameters` publishing the caller's default, maximum, and byte budget; `Build` slicing with `TotalCount` for a cut page, a partial last page, and an offset past the end, one enumeration of the source, `HasMore` boundary detection (exactly-N and N+1), custom `IEnumerable<T>` sources; `TrimToByteBudget` leaving an under-budget page alone, dropping last rows and setting `HasMore` over budget, keeping the first row when one row is over budget, weighing UTF-8 bytes, weighing exactly the serialized row's bytes for ascii, CJK and accents, and emoji with a lone surrogate, `WithPageNote` on a partial and a full page; `ToEnvelope` writing the six wire fields under the caller's items property, defaulting it to `items`, taking extra caller fields, the parse → build → trim → envelope → success recipe answering snake_case, `PagedResult<T>` serialized directly with snake_case names |

### Unit tests — DTOs and attributes

| Suite | File | Tests | Covers |
|-------|------|:-----:|--------|
| SchemaDtoContract | `SchemaDtoContractTests.cs` | 26 | JSON field names & `NullValueHandling.Ignore` for `CommandDef`, `CommandParamSchema`, `CommandSchema`, `CommandCatalog`, `CatalogEntry`, `ServerInfo`, `ServerFeatures`, `QueuedCommand`. Default values, non-null required fields, array-vs-list serialization. |
| ParamAttribute | `ParamAttributeTests.cs` | 11 | `[Param(Required = true)]` flag, default `Description`/`ShortFlag`/`Default` nullability, exception message format for `MissingParameterException` & `ParameterTypeException` |
| CliBridgeConfigDefaults | `CliBridgeConfigDefaultsTests.cs` | 37 | Constructor default of every config key (`Enabled`, `Port`, `TimeoutSeconds`, `MaxCommandQueueSize`, `MaxRequestBodySizeBytes`, `MaxPageSizeBytes`, `WarningPolicy`, auth and plugin keys), every property overridable, JSON key names `read_only`, `max_page_size_bytes` and `warning_policy`, the derived `RollbackOnFailures` flag staying out of the serialized JSON, `ValidateSizeLimits` falling back to the default for a file value of 0 or less and keeping a positive value, `ValidateWarningPolicy` keeping `rollback` in any case, keeping `suppress`, resolving a misspelled value to `rollback` and a blank one to the default |

### Unit tests — observability and runtime state

| Suite | File | Tests | Covers |
|-------|------|:-----:|--------|
| CliLogger | `CliLoggerTests.cs` | 33 | `[INFO]`/`[WARN]`/`[ERROR]` prefix, structured field rendering with backslash, quote, CR, LF and TAB escaped so one event stays one physical line, daily-rollover file naming, the writer thread: a call behind a held mutex returning at once with the line landing after the release, the queue of 10,000 entries dropping the overflow and counting it, a mutex another process abandoned adopted, a torn last line closed before the writer's own line, no byte order mark, logging resuming after a failed open behind a file another process holds exclusive, the failure count in `/api/metrics` and the trace notice on the first failure only |
| Journal append, readers and contention | `OperationLedgerTests.cs`, `FailureJournalTests.cs`, `JournalContentionTests.cs`, `JournalPerfTests.cs`, `JournalReaderTests.cs`, `JournalReaderPerfTests.cs`, `TaskRegistryLedgerIndexTests.cs`, `WriteReceiptCaptureTests.cs` | 65 | The three journals' mutexes named for their folders, an append behind a held mutex giving up within half a second and counting `journal_write_failures`, the arrival line keeping its 5 s wait; the receipt capped at 200 ids per list with its counts; the request-id index answering a fresh submit without reading the ledger; the readers streaming so a query keeps its results and not the files, skipping torn, blank and unparsable lines, and the purge deleting what it can and logging a locked day file as `journal_purge_skipped` |
| TaskInfo | `TaskInfoTests.cs` | 21 | `OnSseEvent` broadcast to multiple subscribers, `ClearSseSubscribers` teardown, default property values (`Status` = `Pending`, `Progress` = 0), thread-safe `Status` read/write under concurrent readers & writers, subscriber-exception propagation |
| DialogTracker + HostStateTracker | `HostStateTests.cs` | 27 | The event naming a dialog before any window exists, the probe enriching it with handle, text and buttons, excluded windows skipped, an unseen window kept one tick then cleared, an event-only dialog kept twelve ticks, a new window replacing the old one, the destructive caption test, the four composed states with their precedence, a task parked on a person with no dialog reading `waiting_for_user` then `running` when it resumes, `since` moving only on a change, the injected hang threshold, the wire names and the payload keys |
| HostMonitor | `HostMonitorTests.cs` | 15 | A disabled main window making the topmost window the dialog, an enabled one making no window a dialog, a modal window the probe cannot read still needing a person, progress and the settings window never the dialog, the decision window's exact title excluded and nothing else of the bridge's, a parked task reading `waiting_for_user` without any dialog, pump silence reaching `unresponsive` at the threshold and recovering, no main window being no evidence, silence without a task staying `idle`, the event dialog held until the window appears, the hang threshold read from the setting with its fallback, `since`, a new instance GUID per monitor, `Start`/`Stop` publishing snapshots and ending the thread |
| Dialog ladder | `DialogLadderTests.cs` | 41 | Button captions, accelerators, command links and numeric codes resolving to result codes; the request validator naming a refused wait, an unknown button and an empty key; the deny list on id and message; rules loaded from a file with unknown buttons dropped and a broken file yielding none; rules found by id and by message fragment; the deny list winning over a rule and a declared answer; a rule answering by id or by text; a destructive rule falling to the hold; a declared answer beating the hold and a destructive one not; the hold using the requested length, the default, or nothing at zero; a nested dialog getting the deny list and the rules only; declared answers mapped from the queued command; the first common caption of a result code, and no caption for a code the table does not name |
| Decision record, token, journal and journal contention | `DecisionRecordTests.cs`, `DecisionTokenTests.cs`, `DecisionJournalTests.cs`, `DecisionJournalContentionTests.cs` | 52 | The record in the wire form with every key present and the enumerations as wire names, a copy through JSON, an unknown value failing the read; the token's length, alphabet, hash and constant-time match; the journal appending one line per event with the `version` field first and the timestamp shape, reading the events of one decision and the newest across all, skipping torn and blank lines, a line without `version` reading back as version 1, purging old days; the contention tests, which hold a journal's mutex, named for its folder, from the test process: a raise that appends its line before it releases a long poll, an append behind the held mutex that gives up within half a second and logs the skipped line (from #423), and an append from a journal on another folder that writes its line without waiting |
| Decision registry | `DecisionRegistryTests.cs`, `DecisionRegistryServiceTests.cs` | 26 | Raising with a token hash and copied options, the first answer winning and the second answering conflict with the recorded choice, token rejection, counting and burning, a bad choice spending no token, expiry, cancellation, a rule refused a destructive option without a grant and allowed with one, the task grant bound to the task and the fingerprint for its lifetime; the pending decision of a task, the oldest pending, the count, expiry and cancellation, the journal recovery that cancels what a crash left open and nothing else, the wait that wakes on a raise and times out, the pruning of ended records after a day; a journal on the registry recording the Raised, Expired and Cancelled lines of `Expire` and `CancelForTask` beside the raised ones |
| Decision registry model replay | `DecisionRegistryModelReplayTests.cs` | 7 | The invariants of `bridge/models/DecisionRegistry.tla` replayed against the real registry with a real journal on disk: the first answer winning with one decided line, a burned token refusing every later token answer without a line, an unknown choice leaving the token usable, a rule allowed a destructive option only behind a person's grant and only inside its lifetime, expired and cancelled lines naming the state a restart reads; the inverted file order TLC found — a burned line landing after the decided line — left in place by a restart that keys on the terminal lines, and a burned token without an answer still cancelled |
| Decision HTTP and fingerprint | `DecisionHttpTests.cs` | 32 | The status and error code of every outcome, the public payload keeping every wire field but the token hash and the failure count, the decide body read with the body token winning over the bearer and refused for a blank choice or an unknown key, the raise body validated field by field and an unknown key refused by the serializer; the fingerprint's shape, its change with the title or the path, and the shape the validator accepts |
| Decision gate | `DecisionGateTests.cs`, `DecisionGateQuestionTests.cs` | 26 | The destructive decision raised with allow once, allow for this task and decline, the task parked before the wait and resumed after, a person's answer applied, decline and expiry with their refusal codes and outcome, a task grant letting the next command through without a decision and covering only its task and document, a lost record, a wait without a fingerprint, the question texts, the grant of each option, the hold options matching the button table and none destructive, the window's words in every language and a headline for every kind, and the pending wait |
| Decision notifier | `DecisionNotifierTests.cs` | 4 | The hook receiving the record without the token hash on stdin and the id and kind in its environment, a hook that does not finish killed after the timeout, no hook and a blank hook doing nothing, a hook that cannot start logged and never thrown |

### Integration tests — end-to-end workflows

| Suite | File | Tests | Covers |
|-------|------|:-----:|--------|
| IntegrationTests | `IntegrationTests.cs` | 15 | Multi-component workflows that mirror production HTTP handler flows: command dispatch (resolve → bind → respond), pagination (parse query → build page → serialize), SSE event stream (Pending → Running → Progress → Completed/Failed), auth gate + dispatch, schema generation + serialization, missing-parameter and wrong-type error paths |
| ScalabilityIntegrationTests | `IntegrationTests.cs` | 15 | Same workflows exercised against a registry of **150 registered commands** spanning bare, versioned (`@v1`), and domain-prefixed name patterns. Guards against O(n²) regressions in `CommandNameResolver`, schema serialization size growth, catalog-vs-full-schema size ratio, pagination overlap/gap coverage across 6 pages, and auth-gate O(1) behavior. |

### Test infrastructure

| Suite | File | Tests | Covers |
|-------|------|:-----:|--------|
| StaticStateTestCollection | `StaticStateTestCollection.cs` | — | The `[CollectionDefinition("StaticStateSerial", DisableParallelization = true)]` that serializes the test classes marked `[Collection("StaticStateSerial")]`, the ones touching static state (e.g., `CliLogger`'s static log file path). It declares no fixture and shares no state; it prevents parallel-execution races without disabling parallelism for the whole suite. |
| PortBindingGuard | `PortBindingGuardTests.cs` | 1 | Source guard for the test project: no test constructs a `TcpListener` on a port other than 0 or calls `Bind`, so a live bridge or a shared runner holding a port cannot fail the suite. A test that needs a real listener binds port 0 and reads the assigned port. |

### Architecture tests

`RevitCliBridge.ArchTests/` (net48 xUnit + Mono.Cecil, 45 tests) reads the compiled
`RevitCliBridge.dll` as metadata. The assembly is never loaded, so the
Revit-typed types never enter the test host and the suite runs in CI without
Revit. The project builds the bridge in `Debug R19` after itself and copies the
DLL next to the tests. It holds no project or assembly reference; its one
link to the bridge is `CliBridge\HandlerSupport\ParameterEnums.cs`, compiled
in as source so `EnumDefaultArmTests` can name the declared values.

`ModuleBoundaryTests` holds five facts, two of them rules:

- Every module references only the directions listed in
  [overview.md](overview.md#module-boundaries). The handlers never reference
  the HTTP adapter, and the two known back-edges (`CliCommandHandler` →
  Hosting and `CliHttpServer` → Hosting) are pinned to the type that
  carries them.
- Every `Models` type is referenced from a module other than the handlers, so
  handler-local and unreferenced types cannot accumulate in the shared data
  layer. The failure names the type and the modules that reference it.
- Every constrained module still has a type in the assembly and every
  `RevitCliBridge` namespace belongs to one of them, so a module that
  empties out or a new namespace fails before review.

`DryRunCommitTests` holds the third rule: a handler that calls the
parameterless `DryRunTransaction.Commit()` does not read the model afterwards.
Under `--dry-run` that commit rolls the transaction back, so the read fails or
returns the reverted state (see
[components.md](components.md#dryruntransaction--auto-rollback)). The 22
handlers that read only pre-existing elements after the commit are pinned in
`DryRunCommitTests.PinnedSafe`, each with the reason they are safe. A second
rule fails when a pin no longer matches a handler, so the list cannot go stale.

`DryRunTransactionGuardTests` holds the next two rules, read from the
compiled IL because the class needs a live Revit transaction:
`DryRunTransaction.Commit()` reads the status `Transaction.Commit()` leaves
and throws unless it is `Committed`, and `Dispose()` calls `RollBack()` only
after reading the transaction's state and only inside a catch.

`PagedHandlerTests` holds the paging rule: a command with category `Query`
derives from `PaginatedQueryHandler`, unless it is one of the exceptions in
`PagedHandlerTests.UnpagedQueryCommands`, each with the reason it returns one
object or one row per requested id. `select_elements` has category `UI`, so
it has its own entry in `PagedOutsideQuery`. A second rule fails when an
exception no longer matches an unpaged command, so the list cannot go stale.
The test reads the category from the compiled getter, so a new list handler
that returns every row fails before review.

`HandlerBoundaryTests` holds the two rules of the destructive gate: no
type under `RevitCliBridge.Handlers` calls `IBridgeCommand.Handle`
directly, so every write passes the router where the gate asks, and
every concrete handler without `IReadOnlyCommand` is either
`IDestructiveCommand` or listed in `HandlerBoundaryTests.SafeWrites`
with the reason its write is safe to run unattended. A new write handler
fails the second rule until someone classifies it; a listed name whose
handler is gone fails too, so the list cannot go stale. Unclassified
writes are not refused at runtime, because that would block every new
command until classified.

`LockRegionIoTests` holds the concurrency rule (#431): nothing a Monitor
region runs calls a `System.IO` file member, opens a `FileStream` or
`StreamWriter`, flushes a stream, waits on `Process.WaitForExit`, or
appends to a journal, where the region's reach is the whole call graph
inside the assembly. Seven deliberate sites are in the allowlist, each
with its reason: the three `TaskInfo` methods that keep the ledger line
before the SSE frame under the task lock, the two `StateManager`
methods that run the startup purge and recovery under their lock, and
`TaskRegistry.Submit` with `CliBridgeConfigLoader.Bootstrap`. An
allowlist entry whose method is gone fails the test, so the list cannot
rot. A second fact inventories every `WaitHandle.WaitOne` site: the two
file-mutex writers and the three event waiters, each with its role, so
a new blocking wait states its role or reroutes through the writers.
`MutexNamingTests` keeps every mutex name literal inside `JournalFile`.
`MutexReleaseTests` holds the release rule (#431 item 3): every
`Mutex.ReleaseMutex` call runs inside a finally behind a conditional
branch, the method holds its `WaitHandle.WaitOne` inside a try, and the
two writers (`JournalFile.Append`, `CliLogger.UnderFileMutex`) are a
closed inventory.

`DeclaredParameterReadsTests` holds the parameter-read rule: every concrete
handler declares, in `Parameters`, each key it reads from its `parameters`
dictionary, whether it reads the key itself, hands the dictionary to a
helper that reads it, or binds a `[Param]` POCO with `TryBind`. The client
rejects a flag the schema does not declare, so an undeclared read is a
switch no CLI caller can reach (#247). The test follows the compiled IL
with Mono.Cecil. It also fails on a key a handler computes at run time and
on a `Parameters` getter it cannot read. A second test keeps the sweep
honest with a floor on the handlers and read sites it must find.

`DeclaredParameterImpliesReadTests` holds the inverse of the parameter-read
rule, on the same sweep: a handler declares no key it never reads, because
a declared-but-unread flag is one the schema promises every agent and the
bridge then ignores (#246). `UnreadByDesign` lists the exceptions with a
reason, and holds none today; a listed key that is read again fails the
test until its entry is removed. Two more tests keep a floor on what the
sweep sees (112 handlers and 446 declared keys when the rule was written)
and pin the wording of the failure.

`ResponseFinalizerCallSiteTests` holds the single-exit rule:
`ResponseFinalizer.Run` is called from `CommandRouter.Execute` and nowhere
else, nested compiler-generated methods included, because the unit field
rewrites are conversions that must run exactly once.

`ValidationOrderTests` holds the pre-flight order rule, read from
`CommandRouter.PreflightAndRun`: `ParamValidator.Validate` runs before the
destructive gate is consulted and before any handler's `Handle`, so an
invalid destructive request never reaches a person, and the phases never
call `ResponseFinalizer.Run` themselves, so every refusal reaches the
single exit of `Execute` with its units echo and journal record.

`SseDeadlineOwnershipTests` holds the SSE deadline rule:
`SseExecuteHandler.HandleAsync` and every method nested under it arm the
task's own watcher (`TaskInfo.ArmDeadline`) and wait on the task's `Tcs`,
and never call `SetTimeout` on the registry or the state machine, so a
client that disconnects cannot write a running task as timed out.

`EnumDefaultArmTests` holds the default-arm rule: each of the six methods
that maps a declared string parameter to a Revit enum (`ParseDpi`,
`ParseFileType`, `ParseMode`, `MapHorizontalAlignment`,
`MapVerticalAlignment`, `MatchesParameter`) names every value of its
`ParameterEnums` list and ends in a `throw` of `ParameterReader.NotOneOf`,
never a silent default.

`GeometryCreateBoundaryTests` holds the #356 geometry boundary:
`BridgeCommandBase.Handle` carries a catch for Revit's
`ArgumentsInconsistentException`, and every handler call to a geometry
factory (`Line.CreateBound`, `Arc.Create`, the `Plane.Create…` set) sits
inside a try with a catch or a filter, so the router never wraps the
exception with a stack in `error_details`.

`DialogGateGuardTests` holds the `DialogBoxShowing` promise:
`DialogGate.Handle` keeps its whole body inside a catch-all that logs
`dialog_gate_failed`, with `DialogLadder.Resolve` inside it, resets its
nesting depth in a `finally`, and never rethrows;
`CliBridgeStateManager.CurrentRules` has the same shape around the rules
file and answers `DialogRules.Empty` on a failure.

`DecisionGateGuardTests` holds the #401 window rule: inside
`DecisionHost.AuthorizeDestructive`, `DecisionWindow.ForceClose` is called
after `DecisionGate.Authorize` settles, so a decision answered from a
tunnel or the CLI never leaves its window on screen while the handler runs.

`ExportElementSnapshotIsolationTests` holds the isolation rules of
`ExportElementSnapshotHandler`: the response carries
`isolation_transactions` as an int, and the bulk hide set is filtered
through `Element.CanBeHidden` before the first `View.HideElements`, so one
element Revit refuses to hide does not cost the per-element fallback.

`bridge/models/DecisionRegistry.tla` models the decision registry's fold
and its journal append as two actions, so the appends can land in an
order different from the folds. TLC on a two-record, one-task model
bounded at eight journal lines found the drained-file order broken: the
token's burned line can land in the file after the person's decided
line. The model's contract is therefore the restart's:
`DrainedRecoveryIsSound` says that once the appends drain, the file
holds the decided line of every record the registry holds Decided, so
`MarkLostOnStartup`, which keys on the terminal lines and not on which
line is newest, never cancels a decision a person made.
`DecisionRegistryModelReplayTests` replays each invariant against the
real registry with a real journal on disk, including the inverted file
order. Run the model with the `statechart` skill or directly with
`java -cp tla2tools.jar tlc2.TLC -config bridge/models/DecisionRegistry.cfg bridge/models/DecisionRegistry.tla`.

## Coverage strategy

The 80% coverage target applies to **critical pure-logic components** — the
ones whose failure would break every command dispatch:

- `CommandNameResolver` — every resolution strategy and edge case.
- `TaskStateMachine` — every transition and broadcast contract.
- `ParameterBinder` — every supported type conversion and error path.
- `CliBridgeConfigAuth` — every auth-enabled / auth-disabled branch.
- `PagedResultBuilder` — pagination math and `HasMore` boundary.
- `PortAllocator` — deterministic mapping and runtime fallback.
- `CommandResponse` — JSON serialization contract for client compatibility.
- Schema DTOs — field-name and null-handling contract for Go-client compat.

Coverage is **not** enforced for Revit-coupled handlers (they require the Revit
API and are exercised by integration tests in the Revit process) or for
trivial DTOs whose only logic is auto-properties.

## Conventions

### Naming

Test method names follow `Method_Condition_ExpectedBehavior`:

```csharp
[Fact]
public void SetProgress_BroadcastMessageIsNull_WhenNullPassed() { ... }
```

This makes the test runner output self-documenting — the failing assertion's
name says exactly what contract was violated.

### Determinism

- **No clocks**: tests that need a timestamp pass a fixed `DateTime` or assert
  only `NotNull` / ordering, not exact values.
- **No filesystem state**: `CliLoggerTests` write to a unique temp path per test
  method and clean up in a `try/finally`. No test reads from a hardcoded path.
- **No network**: no test listens on a chosen port. `PortAllocatorTests` inject
  the port probe into `AllocatePort`, and `PortBindingGuardTests` fails on a
  `TcpListener` constructed on a port other than 0 or on any `Bind` call in
  the test sources. A test that needs a real listener binds port 0 and reads
  the port the OS assigned. No test calls out to a real HTTP server.
- **No parallel races on static state**: tests touching static fields
  (`CliLogger`'s path) are decorated with `[Collection("StaticStateSerial")]`
  so xUnit runs them sequentially.

### Independence

- Each test constructs its own `TaskInfo` / `CliBridgeConfig` / parameter
  dictionary — no shared mutable state between tests.
- `NewTask()` helpers in each suite produce a fresh, isolated task per test.
- No test depends on another test having run first.

### Setup / teardown

Tests minimize setup cost:

- No `IClassFixture` for per-class state — each `[Fact]` is self-contained.
- `using` blocks (not `IDisposable` fixtures) manage temp files, so teardown
  cost scales with the test, not the suite.
- The only collection definitions are `StaticStateSerial` (in
  `StaticStateTestCollection.cs`) and `JournalReaderPerfSerial` (in
  `JournalReaderPerfTests.cs`), used solely to serialize the classes they
  name, not to share mutable state.

## Running

### Local

```bash
dotnet test bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj
dotnet test bridge/RevitCliBridge.ArchTests/RevitCliBridge.ArchTests.csproj
```

Requires the net48 test host (Visual Studio or `dotnet test` with x64 net48
support on Windows).

Filter to a single suite:

```bash
dotnet test bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj --filter "FullyQualifiedName~ScalabilityIntegrationTests"
```

Filter to a single test:

```bash
dotnet test bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj --filter "FullyQualifiedName=IntegrationTests.Pagination_FullFlow_ParsesQuery_BuildsPage_SerializesResult"
```

### CI/CD

The suite is CI-safe by construction:

- **No external dependencies** — no Revit, no HTTP server, no database.
- **Module boundaries enforced** — `RevitCliBridge.ArchTests` runs right after
  the unit tests with `--no-build`, against the bridge the solution build
  produced.
- **Deterministic** — no `DateTime.Now` assertions, no `Thread.Sleep` racing.
- **Fast** — 1411 unit tests and 45 architecture tests; runs on every PR
  without gating.
- **Independent** — tests can run in any order and in parallel (except the
  `[Collection("StaticStateSerial")]` and `[Collection("JournalReaderPerfSerial")]`
  groups, which xUnit serializes automatically).

Recommended CI invocation:

```bash
dotnet test bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj \
  -c Release \
  --nologo \
  -- RunConfiguration.TreatNoTestsAsError=true
```

## Adding a new test

1. **Identify the suite** by the component under test. If the component is new,
   create a `*Tests.cs` file in `RevitCliBridge.Tests/`.
2. **Follow the naming convention** — `Method_Condition_ExpectedBehavior`.
3. **Keep it pure-logic** — if the code under test touches the Revit API,
   extract the pure logic into `RevitCliBridge.Abstractions` first, then test
   that. Linked-source files in the `.csproj` must remain Revit-free.
4. **Test edge cases** — null input, empty collections, boundary values
   (exactly N, N+1, N-1), type-coercion failures, double-application.
5. **Put the contract in the test name**: the naming convention above is the
   place a contract lives. A failing test's name says what was violated, and
   the repository allows no code comments except API comments.
6. **If the test touches static state**, decorate it with
   `[Collection("StaticStateSerial")]` and document why.

## Scalability tests

The `ScalabilityIntegrationTests` class simulates a registry of **150
registered commands** — well above the projected 100+ future-command count —
spanning three real-world naming patterns:

- 70 bare names (`cmd_000` … `cmd_069`)
- 50 versioned names (`cmd_070@v1` … `cmd_119@v1`)
- 30 domain-prefixed names (`domain_alpha.cmd_120` … `domain_alpha.cmd_149`)

These tests guard against algorithmic regressions as the command catalog grows:

- `CommandNameResolver` must stay O(1)-per-lookup (no O(n) scan over the
  registry).
- `CommandSchema` serialization must include every command — no silent
  truncation at 150 entries.
- Schema response size must stay under 200 KB; if it grows, switch clients to
  the `CommandCatalog` (lightweight) response.
- `CommandCatalog` must be smaller than the full `CommandSchema` — that's its
  reason for existing.
- Pagination must cover all 150 commands across 6 pages with no overlap or gap,
  and `HasMore` must flip exactly on the final page.

If you add a new resolver strategy, serializer, or pagination path, add a
matching scalability test.

→ Next: [operations.md](operations.md).
