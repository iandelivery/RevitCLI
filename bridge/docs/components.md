# Core Components

> See [overview.md](overview.md) first for the big picture. Endpoints and data
> models live in [api-reference.md](api-reference.md); the command catalog and
> parameter binding live in [commands.md](commands.md). Every thread, timer and
> watcher a component starts, and the concurrency rules that bind it, are in
> [threading.md](threading.md#actors).

## CliHttpServer — IPC Layer

**File**: `CliBridge/Transport/CliHttpServer.cs`

Lightweight `HttpListener` server on `localhost`. Concurrency is bounded by
`SemaphoreSlim(10, 10)`; bodies over 10 MB return HTTP 413; queue full returns
HTTP 429. SSE streams are linked to the server shutdown token and end after
the task's terminal `completed` or `failed` frame; there is no separate `done`
event.

**Execution modes** on `POST /api/execute`:

| Mode | Trigger | Behavior |
|------|---------|----------|
| Sync (default) | `async: false` / omitted | Connection held until result or timeout |
| Async | `async: true` | Returns `task_id` immediately; poll `/api/task/{id}` |
| SSE | `Accept: text/event-stream` | Streams progress + result events |

Endpoints are listed in [api-reference.md](api-reference.md#endpoints).

## TaskRegistry + TaskStateMachine — Async-to-Sync Bridge

**Files**: `CliBridge/Tasks/TaskRegistry.cs` + `CliBridge/Tasks/TaskStateMachine.cs`

`TaskRegistry` owns the global state (`Tasks` dictionary, `CommandQueue`,
`RevitEvent`) and delegates transitions to `TaskStateMachine` (pure logic,
unit-testable):

```csharp
// TaskRegistry — global state + lookup only
public static TaskInfo CreateTask(string taskId, string command, string? requestId = null, bool dryRun = false);
public static void SetRunning(string taskId);     // → TaskStateMachine.SetRunning(task)
public static void SetCompleted(string taskId, string resultJson);
public static void SetFailed(string taskId, string errorJson, TaskOutcome outcome);
public static void SetTimeout(string taskId, string errorJson);
public static TaskInfo? FindByRequestId(string requestId);

// TaskStateMachine — pure logic, operates on a TaskInfo instance
public static bool IsTerminal(CliTaskStatus status);
public static void SetRunning(TaskInfo? task);              // Pending→Running, stamp, broadcast
public static void SetCompleted(TaskInfo? task, string r);  // → Completed, TCS.TrySetResult
public static void SetFailed(TaskInfo? task, string r, TaskOutcome outcome);  // → Failed, TCS.TrySetResult
public static void SetTimeout(TaskInfo? task, string r);    // → Timeout, TCS.TrySetResult
```

`TrySetResult` (not `SetResult`) avoids `InvalidOperationException` on double-set.
Terminal states (`Completed`, `Failed`, `Timeout`, `Lost`) are final: later
transitions are ignored, so a timed-out task cannot flip back to completed.
`CleanupOldTasks()` runs after each command loop; completed tasks are kept for
`task_retention_seconds` (default 900), failed and timed-out tasks for one hour.

**Timeout outcome**: the deadline ends a task with the pair the transition
table admits for the status it finds under the task lock. A pending task ends
`timeout` with `not_started` and releases its request id, so a resend runs as a
new task. A running task ends `timeout` with `unknown` and keeps its request id,
so a resend reads the late outcome. The Revit thread can start the task between
the deadline firing and the attempt; the task still ends, as `unknown`. A task
that waits for a user is never ended by a deadline.

**Operation ledger**: `OperationLedger` writes every task's arrival and
every status transition as one line in `operations\<date>.jsonl` under
the data directory, through `JournalFile` under a mutex named for the
folder, and flushes the line to disk before the bridge reports the
transition. The arrival line, which an HTTP thread writes under
`SubmitLock`, waits 5 s for the mutex; when it cannot be written the task
is refused with 503 and nothing runs. A transition, which the Revit thread
writes under the task lock, waits 200 ms; a failed write is logged as
`operation_ledger_write_failed` and the task still reports. The lost lines
of a startup wait 5 s like the arrival line. The mutex naming, the wait
per call site, the torn-line rule and the readers' contract are stated
once in [threading.md](threading.md#journals-and-the-log).

**Task lifecycle**: `pending → running → completed | failed | timeout`; a
`pending` or `running` task may park on `waiting_for_user` and resume to
`running`; every open status may end `lost` (outcome `unknown`, written at a
restart)

**TaskInfo** (all mutable fields `lock`-protected; `Tcs`, `LateOutcomeTcs` and
`DeadlineCancel` are `[JsonIgnore]`): `TaskId`, `RequestId`, `Command`,
`Status`, `Outcome` (wire `outcome`, absent until the task ends),
`LateOutcomeJson` (wire `late_outcome`, what Revit reported after a timeout),
`Receipt` (wire `receipt`, the write the handler made), `DryRun` (kept for the
ledger line, not serialized), `DocumentTitle` and `Ledger` (the
`OperationLedger` its transitions are written to), `Progress`,
`ProgressMessage`, `ResultJson`, `CreatedAt`, `StartedAt`, `CompletedAt`,
`LateOutcomeTcs` (completes when a timed-out task records its late outcome),
`DeadlineCancel` (completes at the first terminal transition and disarms the
deadline), `Tcs`.

> The enum is `CliTaskStatus` (not `TaskStatus`) to avoid clashing with
> `System.Threading.Tasks.TaskStatus`.

**Why three primitives?** `ConcurrentQueue` (FIFO under concurrency) +
`ExternalEvent` (wake the Revit UI thread safely) + `TaskCompletionSource`
(unblock the HTTP awaiter when Revit finishes).

## CliCommandHandler — Revit Main Thread Executor

**File**: `CliBridge/Tasks/CliCommandHandler.cs`

Implements `IExternalEventHandler`. On each wake-up it drains the queue in a
`while` loop, routing each command through `CommandRouter` and tracking the
lifecycle via `TaskRegistry`. A `try/catch` guarantees failed commands still
release the pending `TCS`.

## CommandRouter + CommandNameResolver — Routing

**Files**: `CliBridge/CommandRouter.cs` + `Abstractions/CommandNameResolver.cs`

Auto-discovers all `IBridgeCommand` implementations via reflection (lazy init,
re-entrancy-guarded). Third-party DLLs in `CliBridgePlugins/` are loaded by
`BridgePluginLoader`. `CommandNameResolver` (pure logic) implements the
matching rules so they're unit-testable:

1. **Exact match** — input is a registered name.
2. **Domain path suffix** — `"elements.create_wall"` → `"create_wall"`.
3. **Underscore reversal** — `"wall_create"` → `"create_wall"` (two segments).

`Execute` writes the resolved name back into `QueuedCommand.Command`. It
does not build a new `QueuedCommand`, because `UnitsContext.Prepare` has
already set `Units` and `ResolvedUnits` on the original object.

**Versioned routing**: each handler is registered under `{name}@{version}`.
The default version (`v1`) is *also* registered under the bare `{name}` so
legacy callers are unaffected. The resolver strips any `@version` suffix
before applying rules 2–3, then re-attaches it; see
[commands.md](commands.md#command-versioning).

See [commands.md](commands.md) for the full 112-command catalog and how to add one.

## CliBridgeStateManager — Bridge State

**File**: `CliBridge/Hosting/CliBridgeStateManager.cs`

Manages on/off state with `volatile _isEnabled` + `lock` for transitions.
`Initialize(revitVersion)` starts the server if config `enabled`; `Toggle()`
flips state from the Ribbon button; `Cleanup()` tears everything down.

### PortAllocator

`base_port = 5000 + (version - 2018) * 10 + 1` (R2019→5011, R2020→5021, …).
Probes `base_port…base_port+9`, then the configured fallback `port`, then an
OS-ephemeral port.

### InstanceRegistry

Writes `%LOCALAPPDATA%\revit-cli\instances\revit-{version}-{pid}.json` (atomic:
temp file + `File.Move`) on start, deletes on stop, cleans stale files on
startup. PID liveness checked via `Process.GetProcessById(pid)` (C#) or
`tasklist /FI` (Go).

### LlmsTxtGenerator

Serves `/api/llms.txt` — a text reference of raw Revit API elements (BuiltIn
categories/parameters, element class hierarchy, loaded families, project/shared
parameters) so AI agents can discover uncovered APIs and fall back to
`execute_raw`.

### HostMonitor

**Files**: `CliBridge/Host/HostMonitor.cs`, `HostProbe.cs`, `DialogScreenshot.cs`

The one owner of the host state (`ui_state`, `active_task`, `queue_depth`,
`dialog`, `last_pump_ms`, `bridge_instance_id`, `since`). The state manager
starts one with the server and stops it with the server. A background thread
reads the Revit windows every 250 ms through `HostProbe` (Win32: it reads
windows and text and never clicks or posts), the UI thread reports
`DialogBoxShowing`, and HTTP threads read the last published snapshot.
`DialogTracker` folds both feeds into one dialog and `HostStateTracker`
composes the state; both are pure and linked into the unit tests. The rules
and the payload are in
[api-reference.md](api-reference.md#host-state--get-apihost).

### DialogGate

**Files**: `CliBridge/Dialogs/DialogGate.cs`, `DialogLadder.cs`, `DialogHold.cs`, `DialogButtonTable.cs`, `DialogDenyList.cs`, `DialogRules.cs`

The `DialogBoxShowing` handler of the running bridge. `DialogLadder` is
pure and decides in order: the deny list, the user's rules, the declared
answers, the hold, native. `DialogHold` pushes a dispatcher frame on the
UI thread for the hold's length; `POST /api/task/{id}/answer` reaches it
from an HTTP thread through `Dispatcher.BeginInvoke`. The command handler
tells the gate which command runs, so a dialog finds its declared answers.
The ladder and its rules are in
[api-reference.md](api-reference.md#dialogs--the-ladder).

### Decisions

**Files**: `CliBridge/Decisions/DecisionRecord.cs`, `DecisionToken.cs`, `DecisionJournal.cs`, `DecisionRegistry.cs`, `DecisionHttp.cs`, `DecisionGate.cs`, `DecisionWait.cs`, `DecisionWindow.cs`, `DecisionNotifier.cs`, `CliBridge/Hosting/DecisionHost.cs`

`DecisionRegistry` is pure and owns the records: it raises a decision
with a single-use token, folds the first answer in and refuses the later
ones by outcome, burns a token after five failures, binds a task grant to
the task and the document fingerprint for five minutes, expires and
cancels, answers the pending count and the oldest pending decision, and
wakes a long poll on every raise once the raised line has been written
or skipped, and builds every journal line under the registry lock and
appends it once the lock is released. `DecisionJournal` appends one
line per event under a mutex named for its folder, waits at most 200 ms
for it, and skips and logs as `decision_journal_write_failed` a line it
cannot write in time. The mutex naming, the wait per call site and the
torn-line rule are stated once in
[threading.md](threading.md#journals-and-the-log). `DecisionToken` hashes the token so
the registry never stores it. `DecisionHttp` maps every outcome to a status
and an error code, strips the token hash from the record a client reads,
and validates the raise and decide bodies. `DecisionGate` is the
destructive gate's pure core: it raises the decision with the options it
is given, allow once and decline for a command run on its own and allow
for this task added inside a batch, parks and resumes the task through
callbacks and reads the settled record through an injected wait.
`DecisionWait` pushes a dispatcher frame on the UI thread until the
decision settles; `DecisionWindow` is the modeless window that shows the
question and the choices, answers through the registry on channel revit,
refuses a close while the decision is pending and closes by itself once
it is settled. `DecisionNotifier` spawns the configured hook with the
record on stdin and kills it after ten seconds. `DecisionHost`, in
Hosting, owns the registry for the running bridge: it raises, announces,
shows the window, applies a settled dialog decision to its hold and
closes the windows when the bridge stops. The wire contract is in
[api-reference.md](api-reference.md#decisions--what-a-person-owes).

`CommandRouter` asks the gate before a handler that carries
`IDestructiveCommand` and says the request is destructive; the three
handlers and the refusal codes are listed in the reference. The
architecture tests keep the gate honest: no handler calls another
handler's `Handle` directly, and every write handler is either
destructive or listed safe with its reason.

### DocumentClosingGuard

**File**: `CliBridge/Tasks/DocumentClosingGuard.cs`

Refuses closing the document a parked or running command recorded as
its document, so a hold cannot lose its document while it waits for a
person. `BridgeApp` forwards `DocumentClosing` to it.

## CliFailurePreprocessor — Transaction Safety

**File**: `CliBridge/Handlers/CliFailurePreprocessor.cs`

Implements `IFailuresPreprocessor`: `Warning` → auto-delete; `Error` → attempt
resolve + `ProceedWithCommit`. **Why**: AI agents can't click Revit's modal "OK"
button — without this, the workflow freezes. Apply via
`HandlerUtilities.ConfigureFailureHandling(this Transaction)`. Every removed
failure goes to the command's `WarningCapture` scope: deleted warnings in
`Warnings`, resolved errors in `ResolvedErrors`. The `command_executed` line
logs both as `warnings=N warning_texts=…` and
`resolved_errors=N resolved_error_texts=…`. `ResponseFinalizer` adds the top-level
`resolved_failures` field and its message suffix to a success that names none,
so a handler on a plain `Transaction`
reports its resolved errors the same way a `DryRunTransaction` handler does,
and the `data` shape stays stable.

Under `warning_policy=rollback` (`CliBridgeConfig.RollbackOnFailures`) the
preprocessor takes the other path: it records every failure of every severity
in `WarningCapture.RollbackFailures` and returns `ProceedWithRollBack`
without deleting or resolving anything, so `Commit()` returns with the
transaction rolled back. `HandlerUtilities.ApplyFailureHandling` sets
`SetClearAfterRollback(true)` under that policy, because Revit 2019 otherwise
shows the pending warnings in a modal dialog that blocks `Commit()`.
`ResponseFinalizer` rebuilds the handler's
result in place when the capture holds such failures: a success becomes the
error `Rolled back by warning_policy=rollback:
N warning(s): <texts>` with `outcome: rolled_back` (the client exits 4), `data`
is kept, an error the handler built stays
as it is, and the `command_executed` line gains
`rollback_failures=N rollback_texts=…`. A dry run never reaches the
preprocessor, so it rolls back as before.

`CommandRouter` also appends one record per such command to the failure
journal (`CliBridge/FailureJournal.cs`), one per command whose handler
answered with an error, and one per refusal before the handler ran: the
outcome (`committed`, `rolled_back`, `dry_run`, `failed` or `refused`),
the task and request ids, the command name, the policy in
force, the document title, the error for a `failed` or `refused` record
(the exception type and message, the `message` the handler answered, or
the refusal text), and the texts of
the `WarningCapture` lists (`Warnings`, `RollbackFailures`,
`ResolvedErrors`), each sanitized and cut to 500 characters.
`FailureOutcomeExtensions.Classify` picks the outcome: a throw, then a
policy rollback, then a handler's error, then a dry run, then a commit; a
refusal before the handler ran journals `refused` before those rules run. The journal is one JSON Lines file per local day in the
`failures` folder of the revit-cli data directory
(`%LOCALAPPDATA%\revit-cli\failures\` unless `REVIT_CLI_DATA_DIR` is set),
appended under a mutex named for its folder, waited for at most 200 ms,
and never rewritten, so a crash leaves at most a torn last line that
readers skip. `CliBridgeStateManager` deletes the day
files older than 30 days when the bridge starts — a day file another
process still holds is logged as `journal_purge_skipped` and left for
the next purge — and `GET /api/failures` reads the journal newest first
through `FailureJournal.Query` without loading the day file. The mutex
naming, the wait per call site and the torn-line rule are stated once
in [threading.md](threading.md#journals-and-the-log). A journal write
that fails, including a wait for the mutex longer than 200 ms, is
logged as `failure_journal_write_failed`, counted in
`journal_write_failures`, and never reaches the command's result. See
[api-reference.md](api-reference.md#failure-journal--get-apifailures) for the
record keys.

## DryRunTransaction — Auto-Rollback

**File**: `CliBridge/Handlers/DryRunTransaction.cs`

Wraps `Transaction` so `Commit()` rolls back when `cmd.DryRun` is true. Handlers
advertising `SupportsDryRun => true` use it to simulate modifications. Its
`ConfigureFailureHandling()` populates `ResolvedFailures`, the descriptions the
failure preprocessor resolved during the transaction.

**Build the result before the commit.** In dry-run mode, `Commit()` rolls the
transaction back. After that, every element the transaction created or
modified is invalid, and reading one throws
`Autodesk.Revit.Exceptions.InvalidObjectException`. Pass the result to the
commit instead of reading the element afterwards:

```csharp
using (var tx = new DryRunTransaction(doc, "Create Wall", cmd.DryRun))
{
    var wall = Wall.Create(doc, line, levelId, false);
    // ... set parameters ...

    var result = tx.Commit(() => new
    {
        element_id = ElementIdCompat.ValueOf(wall.Id),
        height = wall.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM)?.AsDouble() ?? 0
    });

    return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
        tx.Describe("[DRY-RUN] Wall validated and rolled back.",
                    "Wall created successfully."), tx.ResolvedFailures).ToJson();
}
```

`Commit(resultSnapshot)` evaluates the snapshot while the element is still live,
then commits or rolls back. `Describe(dryRunMessage, message)` picks the
response text that matches what happened to the transaction. Only handlers that
return nothing element-derived may call the parameterless `Commit()`.

Never read an element that the transaction created or modified after
`Commit()`. Under dry-run the element no longer exists, and the read throws
`Autodesk.Revit.Exceptions.InvalidObjectException` instead of returning the
preview. Pass the read to `Commit(resultSnapshot)`, as shown above, so it runs
while the element is still valid. `DryRunCommitTests` fails the build when a
handler breaks this rule.

## ParameterBinder — Typed Binding

**Files**: `Abstractions/ParameterBinder.cs` + `ParamAttribute.cs` +
`Handlers/BridgeCommandBase.cs` + `HandlerSupport/ParamConverter.cs`

Replaces per-handler `HandlerUtilities.GetXxxOrNull` + null-check boilerplate
with a declarative POCO + `[Param]` pattern. Declare a POCO, call `TryBind<T>`,
and the binder handles lookup, defaults, type conversion, and structured errors.

```csharp
public class CreateWallParams
{
    [Param("start_x", Required = true)] public double StartX { get; set; }
    [Param("height")]                  public double? Height { get; set; }
}

// In the handler:
var p = TryBind<CreateWallParams>(cmd, out var error);
if (p is null) return error!;  // missing/type-mismatch response already built
```

Supported types: `int`, `int?`, `double`, `double?`, `string`, `int[]`, `bool`,
`bool?`. Nullable value types are optional. Exceptions map to responses:
`MissingParameterException` → "Missing required parameter: {name}";
`ParameterTypeException` → conversion error. Arrays of objects are not bound;
they go through a `HandlerSupport` parser, see
[commands.md](commands.md#array-of-objects-parameters).

**Declared type check.** Before anything runs, `CommandRouter.Execute`
validates every declared parameter against its schema through
`ParamValidator` (Abstractions); the shared case file
`contracts/param-validation.json` pins the grammar in the bridge's xUnit
suite. A value that cannot convert answers
`Parameter 'template_id' must be an integer.` with `status: "error"` and
`outcome: "not_started"` before the destructive gate or the handler runs,
and the client reports it as exit 4. A double reads `must be a number` and
a bool reads `must be a boolean`. The integer grammar accepts `3`, `"3"`,
`3.0`, `"3.0"` and `+3` and rejects fractions, exponents, hex and padded
text; the boolean set accepts `true`/`false` in any case and trimmed, `0`,
`1`, `"0"`, `"1"` and the integral `1.0`/`0.0`. Arrays are checked element
by element with the index in the message, enum values are matched
case-insensitively and normalized to the canonical spelling, and
`minimum`/`maximum` bounds are enforced. An absent parameter and a null
value pass for an optional parameter. Handlers that read through
`HandlerUtilities` or `TryBind` get the check for free. `limit` and
`offset` that convert still reach `PagedResultBuilder` for its range check.

**Migration status**: 34 handlers bind a `[Param]` POCO through `TryBind<T>`
(`create_wall`, `move_element` and `create_family_instance` were the first
three); the rest use legacy `HandlerUtilities` incrementally. Old API remains
fully supported.

## Observability — Logging & Metrics

**Files**: `CliBridge/CliLogger.cs` + `CliBridge/Hosting/MetricsCollector.cs`

### CliLogger

Structured logger writing to a daily-rotated file under the bridge log
directory. Each line is grep-filterable:

```
[2026-08-13 14:30:45.123] [INFO] request_received request_id=ab12cd34 method=POST path=/api/execute
[2026-08-13 14:30:45.500] [INFO] command_completed request_id=ab12cd34 command=create_wall duration_ms=42 status=success
[2026-08-13 14:31:02.000] [WARN] plugin_rejected_unsigned dll=evil.dll reason="unsigned and allow_unsigned_plugins is false"
```

- **One writer thread**: every caller formats its line, hands it to a
  queue of 10,000 entries and returns, so no Revit thread waits on the
  disk. A background thread owns the file: it takes the named log mutex
  (without a bound, since nobody waits for it), seeks to the end, writes
  and flushes. A line that does not fit the queue is dropped and counted
  in `MetricsCollector.log_write_failures`. `Shutdown()` queues a close
  behind the pending lines and waits up to 2 s for it, so every queued
  line is written before the file closes (called from
  `CliBridgeStateManager.Cleanup`); a line logged after it opens the file
  again.
- **Levels**: `Info`, `Warn`, `Error` — each accepts `params (string, object)[]`
  fields rendered as `key=value` pairs.
- **Daily rotation**: file name includes `yyyy-MM-dd`; new day → new file.
  On open, a file that does not end in a line break gets one first, so a
  line torn by a crash stays alone on its line, and the day files older
  than 30 days are deleted.
- **Write failures**: a failed open, write or flush drops the writer and
  counts the lost line in `MetricsCollector.log_write_failures`; the next
  line opens the file again. The first failure after a written line goes
  to `System.Diagnostics.Trace`, and the first line written after a loss
  is a `log_lines_dropped count=N` line, so a gap in a day file explains
  itself.

### MetricsCollector

Process-wide counters updated by `CommandRouter` after every command and
served by `GET /api/metrics`. All counters use `Interlocked` so they're safe
under concurrent Revit-event execution:

- `total_commands`, `total_errors`, `total_duration_ms`
- per-command `CommandStats { Count, Errors, TotalDurationMs }` keyed by the
  resolved name with its `@version` suffix intact, so `create_wall`,
  `create_wall@v1` and `create_wall@v2` are three buckets
- `active_tasks`: the count of `running` tasks from `TaskRegistry`, passed in
  by the caller
- `finalization_failures` and `log_write_failures`: responses the finalizer
  could not stamp and log lines the file logger could not write
- `journal_write_failures`: lines the decision journal, the failure journal
  and the operation ledger could not write, one count per journal

`GetSnapshot(activeTasks)` returns a JSON-serializable DTO; see
[api-reference.md](api-reference.md#metrics-response--get-apimetrics) for the
shape. No persistence — counters reset on bridge restart.

## BridgePluginLoader — Signature Gating

**File**: `CliBridge/Hosting/BridgePluginLoader.cs`

Loads third-party `IBridgeCommand` DLLs from `CliBridgePlugins/`. Before
calling `Assembly.LoadFrom`, each DLL is checked for an Authenticode signature
via `X509Certificate.CreateFromSignedFile`:

| Config | Unsigned DLL | Signed DLL, publisher not in `trusted_publishers` | Signed DLL, publisher trusted |
|--------|:------------:|:--------------------------------------------------:|:-----------------------------:|
| `allow_unsigned_plugins: false` (default), `trusted_publishers: []` | rejected | loaded (any valid sig accepted) | loaded |
| `allow_unsigned_plugins: false`, `trusted_publishers: ["CN=MyCorp"]` | rejected | rejected | loaded |
| `allow_unsigned_plugins: true` | loaded | loaded | loaded |

The publisher is extracted as the `CN=` segment of the certificate subject.
Every accept/reject decision is logged via `CliLogger` for audit. Signature
*presence* is checked; full WinVerifyTrust chain validation is intentionally
deferred (P/Invoke) and noted in code comments for a future hardening pass.

→ Next: [api-reference.md](api-reference.md) or [commands.md](commands.md).
