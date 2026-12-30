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

## Safety Measures

| Risk | Protection |
|------|----------|
| Revit dialog freeze | `CliFailurePreprocessor` auto-handles warnings/errors |
| Deadlock wait | `Task.WhenAny` timeout (default 180s). The timeout ends the wait and reports `status: "timeout"`. It cannot stop a handler that is still running on the main thread |
| Edit mode conflict | Check `doc.IsModifiable` |
| Invalid parameters | `ArgHelper` type-safe parsing + `ParameterBinder` validation |
| External network exposure | Listen on `localhost` only |
| Running when disabled | `CliBridgeStateManager` + config `enabled` toggle |
| Task memory leak | `CleanupOldTasks()` removes finished tasks after `task_retention_seconds` (failed/timeout kept 1 h) |
| Timed-out task overwritten | Terminal states final in `TaskStateMachine`; `CliCommandHandler` skips terminal tasks on dequeue |
| Unbounded concurrency | `SemaphoreSlim(10, 10)` limits concurrent request handlers |
| Queue overflow | HTTP 429 when `CommandQueue.Count >= max` |
| Large request bodies | HTTP 413 for bodies > 10 MB |
| Double-set TCS | `TrySetResult` (not `SetResult`) in `SetCompleted`/`SetFailed` |
| Stale CTS after restart | `Start()` creates fresh `CancellationTokenSource` |
| SSE stream not closed | `responseHandled` flag + final `event: done` before cleanup |
| Race in TaskInfo | All mutable properties protected by `lock(_lock)` |
| Race in state manager | `volatile _isEnabled` + `lock(_lock)` for transitions |
| Re-entrancy in CommandRouter | `_initializing` flag breaks recursion during `GetTypes()` |
| Config thread safety | Double-check locking in `CliBridgeConfigLoader` |
| Cache corruption | Atomic writes (temp file + rename) in Go `SchemaCache` |
| Cache version mismatch | `LoadWithVersion()` detects bridge version changes |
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
| Wait per call site | A line written under the task or the registry lock waits 200 ms (`JournalFile.MutexWait`). The ledger's arrival line runs on an HTTP thread and waits 5 s (`JournalFile.ArrivalWait`). The log's writer thread waits without a bound, because no caller waits for it | `JournalPerfTests.Perf_Append_BehindAHeldMutex_MedianUnderHalfASecond`, `Perf_ArrivalLine_BehindAHeldMutex_MedianAtLeastFourAndAHalfSeconds`, `CliLoggerPerfTests.Perf_Log_BehindAHeldMutex_ReturnsAtOnce_MedianUnderFiveMilliseconds` |
| Give-up semantics | A journal line whose wait runs out is logged under the journal's key (`decision_journal_write_failed`, `failure_journal_write_failed`, `operation_ledger_write_failed`), counted per journal in `journal_write_failures`, and never changes the command's answer. The arrival line is the one exception: its timeout answers HTTP 503 and nothing runs | `JournalContentionTests.Append_BehindItsOwnHeldMutex_GivesUpWithinHalfASecond_AndLogsTheSkippedLine`, `TransitionLine_BehindTheHeldMutex_ThrowsTimeoutWithinHalfASecond`, `Append_BehindTheHeldMutex_CountsOneJournalWriteFailureForItsKind`, `Append_BehindAnotherFoldersMutex_WritesItsLineWithinHalfASecond` |
| Durability | The decision journal and the operation ledger flush every line to disk (`Flush(true)`); the failure journal flushes to the OS (`Flush()`) | `FailureJournalTests.Append_OfTheFiveFixtureInputs_WritesTheSampleFileByteForByte` pins the failure line's bytes; the ledger's durable flush is asserted by the byte fixtures in `OperationLedgerTests` |
| Torn lines | A writer closes a torn last line with a line break before its own; a reader treats a line as complete only when a line break follows it, so a torn tail is skipped and never parsed | `JournalContentionTests` append fixtures, `Readers_SkipATornTail_ABlankLine_AndAnUnparsableLine`, `Log_AfterATornLastLine_StartsANewLine` |
| Readers | The readers stream: a query that stops at its limit reads only the chunks behind the lines it answers, and a full scan keeps only its results, never the file | `JournalReaderPerfTests.Perf_QueryByRequestIdOverThirtyTenMegabyteFiles_KeepsUnderTwentyMegabytes`, `Perf_Recent50_OnA100MegabyteDayFile_AnswersWithin200Milliseconds` |
| Retention | Day files older than 30 days are purged at startup and on the log's first open of a day. A day file another process still holds is logged as `journal_purge_skipped` and left for the next purge | `PurgeOldDays_DeletesOnlyDayFilesOlderThanRetention`, `PurgeOldDays_SkipsALockedFile_AndDeletesTheRest`, `FirstWriteOfADay_PurgesDayFilesOlderThanThirtyDays` |
| Log writer thread | Every log caller formats its line, hands it to a queue of 10,000 entries and returns. One background thread owns the file, adopts a mutex a process abandoned, and closes the writer inside the mutex. A line that does not fit the queue is dropped and counted, and the first line written after a loss states how many were lost | `CliLoggerTests.Log_BehindAHeldMutex_ReturnsAtOnce_AndTheLineLandsAfterRelease`, `Log_WhenTheQueueIsFull_BehindAHeldMutex_DropsTheOverflowAndCountsIt`, `Log_AfterFileMutexAbandoned_AdoptsItAndWritesTheLine` |
| Log line format | One event is one physical line. A value with a space, a quote, a backslash or a control character is quoted with `\`, `"`, CR, LF and TAB escaped; the message region escapes CR, LF and TAB | `Log_AValueWithALineBreak_StaysOnePhysicalLine`, `Log_AValueWithQuoteOrBackslash_IsQuotedAndEscaped`, `Log_APlainTokenValue_StaysUnquoted` |
| Run journal (client) | The Go client's `runjournal` guards one run id with a per-process mutex and appends with `O_APPEND`, so each line is one atomic write. It does not fsync, so a sent line survives a process death and not a power loss; the bridge's `accepted` ledger line is the durable record of a write | the bridge suite answers the durable record; the Go tests pin the file shape |

→ Next: [integration.md](integration.md).
