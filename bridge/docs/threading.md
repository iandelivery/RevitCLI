# Thread Model & Safety

> How concurrency works and what guards are in place. See
> [components.md](components.md) for component internals.

## Revit Thread Constraints

```
┌───────────────────────────────────────────────────────┐
│                   Revit Process                       │
│                                                       │
│  ┌──────────────┐    ┌───────────────────────────┐    │
│  │ HTTP Server  │    │   Revit Main Thread       │    │
│  │ (background) │    │   (UI thread)             │    │
│  │              │    │                           │    │
│  │ Receive req  │───►│ IExternalEventHandler     │    │
│  │ Create Task  │    │   .Execute()              │    │
│  │ Enqueue+Raise│    │   CommandRouter.Execute() │    │
│  │ await TCS    │◄───│   SetCompleted/SetFailed  │    │
│  │ Return resp  │    │                           │    │
│  └──────────────┘    └───────────────────────────┘    │
│                                                       │
│  Concurrency: SemaphoreSlim(10,10) limits concurrent  │
│  request handlers to prevent unbounded task spawning  │
└───────────────────────────────────────────────────────┘
```

**Key principles**:

- Revit API **must only** be called on the main thread.
- `ExternalEvent.Raise()` notifies the main thread from a background thread.
- `IExternalEventHandler.Execute()` runs during the next UI idle.
- All `Transaction`s must be opened and committed within `Execute()`.

## Actors

Every thread, timer and watcher in the bridge, where it starts, and
what it may block on. The rules below hold for all of them.

| Actor | Starts at | May block on | Never does |
|-------|-----------|--------------|------------|
| Revit main thread (UI thread) | `IExternalEventHandler.Execute` (`CommandRouter.Execute` inside); the ribbon toggle and the settings window, which call `CliBridgeStateManager.Toggle` | A journal or log line bounded by `JournalFile.MutexWait` (200 ms); the lost lines the start path writes through `TaskRegistry.MarkLostOnStartup`, each bounded by `JournalFile.ArrivalWait` (5 s) | An unbounded mutex wait, `Process.WaitForExit`, a Revit API call off this thread; `JournalFile.ArrivalWait` anywhere but the start path's lost lines |
| HTTP request threads (10, `SemaphoreSlim(10, 10)`) | `CliHttpServer.ListenLoopAsync` | The arrival line's 5 s `ArrivalWait`, a journal reader's file, a task's completion (`TaskCompletionSource`) | A Revit API call, writing to a journal under the task or registry lock |
| Task deadline timer | `TaskInfo.ArmDeadline` (`Task.Run` + `Task.Delay`) | `Task.Delay`; the transition line of the timeout it records through `TaskStateMachine.SetTimeout` → `TaskInfo.TrySetTimeout` → `Ledger.RecordTransition` under the task lock, bounded by `JournalFile.MutexWait` (200 ms) | Any other I/O; it ends the task and nothing else |
| Log writer thread (`RevitCliBridge.LogWriter`) | `CliLogger.EnsureWriterThread` | The log mutex without a bound (no caller waits for it), the entry queue | Returning a failure to a caller; a caller never waits for a line to land |
| Host probe thread (`RevitCliBridge.HostProbe`) | `HostMonitor.Start` | Its stop event (`HostMonitor.Loop`) | Any file I/O; it publishes snapshots and lets readers decide |
| HostProbe window reader | `HostProbe` probe loop | The window reader's one-shot read | Anything past the one read |
| Config reload thread (`RevitCliBridge.ConfigReload`) | `ConfigReloadCoordinator.Start` | Its `AutoResetEvent` signal; `WaitForQuietWindow` with a budget at shutdown | Publishing a stale snapshot (the generation guard discards it) |
| `FileSystemWatcher` | `FileSystemWatcherDetector` (`ChangeDetectors.cs`) | Nothing; it raises only | Reloading; the config reload thread owns every reload |
| Decision notifier | `DecisionNotifier` (`Task.Run` per notification) | The hook process with `Process.WaitForExit(timeout)` on its own background task | The UI thread, the registry lock; it never blocks a decision |
| Dialog screenshot thread | `DialogScreenshot` (one thread per capture) | The capture's own timeout | Anything else; callers arriving while a capture is pending share it |
| SSE heartbeat | `SseExecuteHandler` (`Task.Run`) | Its own response stream | Every other resource; it writes only to its connection |
| Decision window timer | `DispatcherTimer` in `DecisionWindow` | Nothing (UI timer) | Finishing a decision; `DecisionRegistry.Decide` owns it |
| Decision wait deadline and poll timers | `DispatcherTimer`s in `DecisionWait` | Nothing (UI timers) | Finishing the expiry; `DecisionRegistry.Expire` owns it, the poll timer only wakes the waiter |
| Dialog hold timer | `DispatcherTimer` in `DialogHold` | Nothing (UI timer) | The task state; it releases its own hold only |
| Sibling Revit processes | Another bridge with the same data directory | The journals' named mutexes | Staying inside this process's bounds; every wait on them is bounded per call site |

## Rules

| Rule | The contract | Proven by |
|------|--------------|-----------|
| R1. No file I/O under a lock | Nothing a Monitor region runs calls a `System.IO` file member, opens a `FileStream` or `StreamWriter`, flushes a stream, waits on `Process.WaitForExit`, or appends to a journal. Seven deliberate sites are allowlisted with their reasons; a stale entry fails the build | `LockRegionIoTests.LockRegions_ReachNoFileIoJournalAppendOrWaitForExit` |
| R2. The UI thread's file writes are bounded | The decision window's decide and the task's transition write wait at most `JournalFile.MutexWait`. The one `ArrivalWait` on the UI thread is the start path: `CliBridgeStateManager.Toggle` → `StartBridge` → `TaskRegistry.MarkLostOnStartup` appends each lost line with the 5 s arrival wait, under the state manager's lock and before the server accepts a request. Nothing on the UI thread waits without a bound. The allowlist names each UI-thread site with its bound | `LockRegionIoTests` (the `TaskInfo` and window sites), `JournalPerfTests.Perf_Append_BehindAHeldMutex_MedianUnderHalfASecond` |
| R3. Release shape | Every `Mutex.ReleaseMutex` runs inside a finally behind a conditional branch, the method holds its `WaitHandle.WaitOne` inside a try, and the two writers are a closed inventory | `MutexReleaseTests.EveryMutexRelease_RunsBehindAConditionalBranch_InTheFinallyOfItsTry`, `MutexReleaseTests.TheMutexWriters_AreTheTwoKnownSites` |
| R4. Failed paths leave nothing held | A failed open, write or flush closes the writer inside the mutex and counts the lost line; an abandoned mutex is adopted and released; a process handle is closed after use | `CliLoggerTests.Log_AfterFileMutexAbandoned_AdoptsItAndWritesTheLine`, `Log_AfterRolloverOpenFails_ResumesOnceTheLockIsReleased`, and the wait inventory `LockRegionIoTests.BlockingWaits_AreOnlyTheNamedSites` |
| R5. One owner per state change | A state change is finished end to end by one component. A second timer may observe it and wake a waiter, never finish it: the deadline timer owns the task timeout, `DecisionRegistry.Expire` owns expiry, the config reload thread owns every reload, the log writer thread owns the log file, each hold timer owns only its hold | `TaskStateMachineTests` (the late outcome after a timeout), `DecisionRegistryTests.Expire_MovesEveryPendingRecordPastItsTtl_AndNothingElse`, `ConfigReloadTests.StaleParse_DelayedA_LosesToB`, `HostMonitorTests` (start and stop publish snapshots and end the thread), `CliLoggerTests.Log_BehindAHeldMutex_ReturnsAtOnce_AndTheLineLandsAfterRelease` |
| Decision registry interleavings | The registry's fold and journal append are modeled in TLA+; a restart keys on the terminal lines, so an inverted append order never cancels a decided decision | `bridge/models/DecisionRegistry.tla`, checked with TLC, replayed by `DecisionRegistryModelReplayTests` |

## Safety Measures

| Risk | Protection |
|------|----------|
| Revit dialog freeze | `CliFailurePreprocessor` auto-handles warnings/errors |
| Deadlock wait | `Task.WhenAny` timeout (default 180s). The timeout ends the wait and reports `status: "timeout"`. It cannot stop a handler that is still running on the main thread |
| Edit mode conflict | Check `doc.IsModifiable` |
| Invalid parameters | `ParamValidator` checks every declared parameter against its schema before the handler runs; `ParameterBinder` converts what a handler binds through `TryBind<T>` (`ArgHelper` is the Go client's flag parser) |
| External network exposure | Listen on `localhost` only |
| Running when disabled | `CliBridgeStateManager` + config `enabled` toggle |
| Task memory leak | `CleanupOldTasks()` removes finished tasks after `task_retention_seconds` (failed/timeout kept 1 h) |
| Timed-out task overwritten | Terminal states final in `TaskStateMachine`; `CliCommandHandler` skips terminal tasks on dequeue |
| Unbounded concurrency | `SemaphoreSlim(10, 10)` limits concurrent request handlers |
| Queue overflow | HTTP 429 when `CommandQueue.Count >= max` |
| Large request bodies | HTTP 413 for bodies > 10 MB |
| Double-set TCS | `TrySetResult` (not `SetResult`) in `SetCompleted`/`SetFailed` |
| Stale CTS after restart | `Start()` creates fresh `CancellationTokenSource` |
| SSE stream not closed | `responseHandled` flag; the stream ends after the task's terminal `completed` or `failed` frame, awaits the last frame, clears its subscribers and disposes its tokens |
| Race in TaskInfo | All mutable properties protected by `lock(_lock)` |
| Race in state manager | `volatile _isEnabled` + `lock(_lock)` for transitions |
| Re-entrancy in CommandRouter | `_initializing` flag breaks recursion during `GetTypes()` |
| Config thread safety | Double-check locking in `CliBridgeConfigLoader` |
| Cache corruption | Atomic writes (temp file + rename) in Go `SchemaCache` |
| Cache version mismatch | `SchemaCache.Load` and `LoadStale` check the 30-minute TTL only; a bridge upgrade surfaces through the version-stamped ETag (`{bridgeVersion}:{count}:{hash}`) the fetcher sends as `If-None-Match`, so the bridge answers 200 instead of 304 and the cache is rewritten |
| Process handle leak | `Process.Close()` after `GetProcessById()` (C#); `tasklist` (Go) |

## Journals and the log

The decision journal, the failure journal, the operation ledger and the
bridge log are append-only day files that several Revit processes
share. The actors are the Revit main thread, the HTTP threads, the
deadline timer, the log writer thread, the journal readers on HTTP
threads, and the sibling Revit processes whose bridges point at the
same data directory. The rules below hold for every writer and reader;
each names the test that proves it.

| Rule | The contract | Proven by |
|------|--------------|-----------|
| Mutex naming | A journal's mutex is `Global\RevitCliBridge.<Kind>.<sha256 of the normalized folder>` from `JournalFile.MutexNameFor`, so two spellings of one folder contend and two folders never do | `JournalContentionTests.MutexName_FoldsCaseSeparatorsAndDotSegments_ToOneName`, `MutexName_OfAFolderWithInvalidCharacters_HashesTheRawFolder`, and the `MutexNamingTests` arch test, which fails on any mutex literal outside `JournalFile` |
| Wait per call site | A line written under the task or the registry lock waits 200 ms (`JournalFile.MutexWait`). The ledger's arrival line runs on an HTTP thread and waits 5 s (`JournalFile.ArrivalWait`); the lost lines of a startup wait the same 5 s, and when the bridge starts from the ribbon toggle or the settings window they run on the UI thread. The log's writer thread waits without a bound, because no caller waits for it | `JournalPerfTests.Perf_Append_BehindAHeldMutex_MedianUnderHalfASecond`, `Perf_ArrivalLine_BehindAHeldMutex_MedianAtLeastFourAndAHalfSeconds`, `CliLoggerPerfTests.Perf_Log_BehindAHeldMutex_ReturnsAtOnce_MedianUnderFiveMilliseconds` |
| Give-up semantics | A journal line whose wait runs out is logged under the journal's key (`decision_journal_write_failed`, `failure_journal_write_failed`, `operation_ledger_write_failed`), counted per journal in `journal_write_failures`, and never changes the command's answer. The arrival line is the one exception: its timeout answers HTTP 503 and nothing runs | `JournalContentionTests.Append_BehindItsOwnHeldMutex_GivesUpWithinHalfASecond_AndLogsTheSkippedLine`, `TransitionLine_BehindTheHeldMutex_ThrowsTimeoutWithinHalfASecond`, `Append_BehindTheHeldMutex_CountsOneJournalWriteFailureForItsKind`, `Append_BehindAnotherFoldersMutex_WritesItsLineWithinHalfASecond` |
| Durability | The decision journal and the operation ledger flush every line to disk (`Flush(true)`); the failure journal flushes to the OS (`Flush()`) | `FailureJournalTests.Append_OfTheFiveFixtureInputs_WritesTheSampleFileByteForByte` pins the failure line's bytes; the ledger's durable flush is asserted by the byte fixtures in `OperationLedgerTests` |
| Torn lines | A writer closes a torn last line with a line break before its own; a reader treats a line as complete only when a line break follows it, so a torn tail is skipped and never parsed | `JournalContentionTests` append fixtures, `JournalReaderTests.Readers_SkipATornTail_ABlankLine_AndAnUnparsableLine`, `CliLoggerTests.Log_AfterATornLastLine_StartsANewLine` |
| Readers | The readers stream: a query that stops at its limit reads only the chunks behind the lines it answers, and a full scan keeps only its results, never the file | `JournalReaderPerfTests.Perf_QueryByRequestIdOverThirtyTenMegabyteFiles_KeepsUnderTwentyMegabytes`, `Perf_Recent50_OnA100MegabyteDayFile_AnswersWithin200Milliseconds` |
| Retention | Day files older than 30 days are purged at startup and on the log's first open of a day. A day file another process still holds is logged as `journal_purge_skipped` and left for the next purge | `PurgeOldDays_DeletesOnlyDayFilesOlderThanRetention`, `PurgeOldDays_SkipsALockedFile_AndDeletesTheRest`, `FirstWriteOfADay_PurgesDayFilesOlderThanThirtyDays` |
| Log writer thread | Every log caller formats its line, hands it to a queue of 10,000 entries and returns. One background thread owns the file, adopts a mutex a process abandoned, and closes the writer inside the mutex. A line that does not fit the queue is dropped and counted, and the first line written after a loss states how many were lost | `CliLoggerTests.Log_BehindAHeldMutex_ReturnsAtOnce_AndTheLineLandsAfterRelease`, `Log_WhenTheQueueIsFull_BehindAHeldMutex_DropsTheOverflowAndCountsIt`, `Log_AfterFileMutexAbandoned_AdoptsItAndWritesTheLine` |
| Log line format | One event is one physical line. A value with a space, a quote, a backslash or a control character is quoted with `\`, `"`, CR, LF and TAB escaped; the message region escapes CR, LF and TAB | `Log_AValueWithALineBreak_StaysOnePhysicalLine`, `Log_AValueWithQuoteOrBackslash_IsQuotedAndEscaped`, `Log_APlainTokenValue_StaysUnquoted` |
| Run journal (client) | The Go client's `runjournal` guards one run id with a per-process mutex and appends with `O_APPEND`, so each line is one atomic write. It does not fsync, so a sent line survives a process death and not a power loss; the bridge's `accepted` ledger line is the durable record of a write | the bridge suite answers the durable record; the Go tests pin the file shape |

→ Next: [integration.md](integration.md).
