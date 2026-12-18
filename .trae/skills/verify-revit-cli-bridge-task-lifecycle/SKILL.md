---
name: verify-revit-cli-bridge-task-lifecycle
description: Model-check the RevitCliBridge task lifecycle promise — TaskStateMachine (bridge/RevitCliBridge/CliBridge/Tasks/TaskStateMachine.cs) and its one table of legal moves (CanTransition) ending a TaskInfo from the Revit main thread (CliCommandHandler), from an HTTP thread's wait (SseExecuteHandler, CliHttpServer), from the task-owned deadline watcher (TaskInfo.ArmDeadline), or from the lost marking (SetLost) — with TLA+/TLC, and replay each bug path against the real C# TaskStateMachine. Use when a change touches TaskStateMachine.cs, TaskInfo.cs, TaskRegistry.cs, TaskStatus.cs, CliCommandHandler.cs, SseExecuteHandler.cs, CliHttpServer.cs, RevitCommandInput.cs, or the linked files in RevitCliBridge.Tests.csproj; when someone reports a command that changed the model but the client printed "Revit API execution timed out." (exit 3) or the reverse, GET /api/task/{id} disagreeing with what the client printed, a retried command running twice, two end frames on one SSE stream, a task that waits for a user but timed out, a resend with the same X-Request-Id that reads a stale snapshot, a status without its outcome, or when asked whether the task lifecycle is still verified.
---

# Verify the bridge task lifecycle (formal)

**Sync commit:** `029b802` (main, 2026-12-18, PR #333's merge; PR #332 merged
at `65a9d07`). Re-synced there on 2026-12-18 for PR #332 (commits `f33bdbf`,
`e720f77`, `644ec11`) and PR #333 (commits `37bb87b`, `b83105e`, `6759acc`):
the status set grew `waiting_for_user` and `lost`, every task carries an
`outcome`, the legal status-and-outcome pairs moved into one table
(`TaskStateMachine.CanTransition`), `SetTimeout` answers `not_started` from
pending and `unknown` from running and is refused from `waiting_for_user`, a
pending timeout and the dequeue loop's skip release the request id, and the
SSE handler writes no second terminal frame. The model gained the lost writer,
the outcome and the request id, four new rules and a split of `SetTimeout`
into its status read and its locked write; the replay grew from four tests to
nine. Both halves pass on `029b802`: nine replay tests, TLC 4810 states with
all six rules holding. Three breaks were proven the same day (section "Can the
check still fail?"). The old replay did not compile on the new code (API
drift, `SetFailed` takes an outcome), so the previous pass was on a stale
description. Previous sync: `7830e51` (main, 2026-12-16; covered code
unchanged since `b9df176`): four replay tests green, TLC 144 states / 288
steps, both breaks re-proven. Earlier: `b9df176` (PR #314 added the deadline
watcher), regenerated against `667e5e9` (PR #115, 2026-11-24); paths re-based
2026-12-06 onto `6aababd` (PR #173).

## What is verified

The bridge runs one task per command. Five writers can end it: the Revit main
thread (`CliCommandHandler.Execute` → `TaskStateMachine.SetRunning` →
`CommandRouter.Execute` → `SetCompleted` or `SetFailed`), the SSE HTTP thread
when its wait times out or the client disconnects (`SseExecuteHandler.HandleAsync`
→ `TaskStateMachine.SetTimeout`), the JSON HTTP thread
(`CliHttpServer.HandleExecuteRequestAsync` → `SetTimeout`), the task-owned
deadline watcher (`TaskInfo.ArmDeadline` → `SetTimeout`, PR #314), which
covers `async`/`--no-wait` submissions that leave no HTTP thread waiting, and
the lost marking (`TaskStateMachine.SetLost`, PR #333), which has no
production caller yet. The promise the code makes (TaskStateMachine.cs:9-12,
reworded by commit `37bb87b`): *"`CanTransition` is the one table of legal
moves and of the outcome each terminal status carries. Terminal states are
final: the first terminal transition wins and later transitions are ignored,
so a timed-out task cannot flip back to completed."* The table's own words
(TaskStateMachine.cs:27-37): *"Timeout means not started while the task is
still pending and unknown once it runs, and never ends a task that waits for a
user. Lost means unknown."*

The harm when it breaks (the words of commit `6143ff2`, 2026-11-17): *"a retried
command can run twice and /api/task reports completed for a task the client saw
fail."* A command whose Revit transaction committed is reported to the user as
timed out (client exit 3), an agent retries, and the wall, pipe or sheet is
created twice. Or the client prints success while `GET /api/task/{id}` later
says timeout, and a polling agent concludes the command failed. Two more since
PR #333: a task parked on a person that its deadline ends loses the human's
answer, and a resend that finds a task whose id was not released reads the
old snapshot instead of running (commit `e720f77`: *"a client that resent the
request with the same X-Request-Id read the same skipped snapshot for the 3600
second retention instead of running the command"*).

The promise is kept in one place. `TaskInfo.TrySetStatus`
(TaskInfo.cs:49-61) holds `_lock` across the `CanTransition` check (:53), the
status write and the outcome write (:54-55), and the SSE broadcast (:56), so
two threads cannot both pass the check, no poller can see a terminal status
without its outcome, and no later frame can overtake the one the winner sends.
The same lock completes `DeadlineCancel` on every first terminal write
(:57-58), which disarms the deadline watcher atomically with the win. `Status`
and `Outcome` have no setter (TaskInfo.cs:36-39, :66-70). `SetRunning` returns
false when the transition is refused and `CliCommandHandler.Execute` skips the
command (CliCommandHandler.cs:27-35). A losing Revit-side end records
`late_outcome` (TaskStateMachine.cs:115 / :137 → `SetLateOutcome`,
TaskInfo.cs:117-126), a documented second record that no invariant reads.
`SetTimeout` reads the status before it takes the lock (TaskStateMachine.cs:158)
and then writes under it; the table re-checks the pair under the lock, so a
status that moved in between refuses the write and the HTTP thread goes on.
A pending timeout releases the request id after the locked write
(:164), and the dequeue loop's skip releases it under the late-outcome lock
(`SetSkipped`, :193-198 → TaskInfo.cs:123). `OutcomeSignal` treats `lost` as
terminal (:208-214).

Six rules, each in one sentence:

| Rule (TLC name) | Reader's sentence |
|---|---|
| `FirstTerminalWins` (invariant) | Once a task has ended, its status, its outcome, its result and what the waiting client is handed all belong to that first outcome (or are still being written by it). |
| `OneOutcomeOnTheWire` (invariant) | The end-of-task frames on the client's event stream all say the same thing. |
| `OneTerminalFrame` (invariant) | The client's event stream carries exactly one end-of-task frame. |
| `OutcomeMatchesStatus` (invariant) | A task has an outcome exactly when it has ended, and it is the one the table pairs with that status. |
| `DeadlineDoesNotEndWaiting` (invariant) | While a task is parked on a person, neither the HTTP thread's timeout nor the deadline watcher has ended it. |
| `RequestIdReleased` (invariant) | A task that timed out before it started no longer holds its request id once its writer has returned; every other task keeps it. |

Tool: **TLA+ / TLC** (tla2tools 1.7.4, Java 25) through the `statechart` skill's runner. The
question is whether five writers can interleave into a torn task record, which is a
model-checker question. No SMT verifier runs on C#; the model is therefore paired with a C#
replay that runs the real `TaskStateMachine` (linked into `RevitCliBridge.Tests`) from two
threads and asserts the same rules.

## Expected result at the sync commit

The check **passes**:

- `run.ps1` exits **0**.
- `replay.txt`: all nine tests PASS — `TestVerify_Sequential_FirstTerminalWins`,
  `TestVerify_PendingTimeout_ReleasesRequestId_RunningTimeout_KeepsIt`,
  `TestVerify_Sequential_WaitingTask_SurvivesItsDeadline_And_LostEndsIt`,
  `TestVerify_Concurrent_CompletionVsTimeout_KeepFirstTerminal`,
  `TestVerify_Concurrent_StartVsTimeout_TimedOutTaskStaysEnded`,
  `TestVerify_Concurrent_DeadlineWatcherVsCompletion_KeepFirstTerminal`,
  `TestVerify_Concurrent_WaitingVsDeadline_TheDeadlineNeverEndsAWaitingTask`,
  `TestVerify_Concurrent_LostVsCompletion_KeepOneTerminalOutcome`,
  `TestVerify_Concurrent_LostVsDeadline_KeepOneTerminalOutcome` (the six
  concurrent tests run 20000 gated two-thread trials each, zero torn; the three
  watcher races alternate 0 ms and 1 ms budgets and require both orders to occur).
- `chart\report.md`: `FirstTerminalWins`, `OneOutcomeOnTheWire`, `OneTerminalFrame`,
  `OutcomeMatchesStatus`, `DeadlineDoesNotEndWaiting`, `RequestIdReleased`, `NoDeadlock`
  hold; TLC reports 4810 states. That is above the chart budget of 500, so the runner
  writes no `chart.mmd` while every rule holds; when a rule breaks it draws the
  bug paths only.

Anything else is news: exit 1 means a rule broke (read `replay.txt` and `chart\report.md`,
walk the path against the action table, and report it as a bug unless a step cannot happen
in the code); a sequential test failing alone means a guard was removed; `INCONCLUSIVE` in
`replay.txt` (exit 2) means the machine could not overlap the two threads or produced one
order only (one core, or fully loaded) — rerun on an idle machine with two or more cores;
exit 2 for any other reason is drift.

## History

The findings this skill was built for are fixed by PR #115 (`4096795`, merged as `667e5e9`).
At the previous sync commit `51e7d20` every transition was a read under one `lock` and a
write under the next; the model had 312 states and broke both rules, and the replay tore
20 to 30 percent of trials (`status=Completed tcs=timeout wire=[progress,failed,completed]`,
`status=Timeout tcs=completed wire=[completed,failed]`). A scratch version of the fix that
made only the check-and-write atomic still tore 36 of 20000 (`wire=[failed,progress]`: the
Revit thread sent `progress` after the HTTP thread sent `failed`), which is why the
broadcast is inside the lock.

Before the 2026-12-18 sync the model still drew the handler's own final frame as a
re-send of the registry and knew five statuses and no outcome; the code had seven
statuses, an outcome written under the same lock as the status, and one terminal frame
per stream. No rule failed on the old model because it described code that no longer
existed; the replay was the half that noticed, by refusing to compile.

## Run

From the repo root (one command):

```powershell
pwsh -NoProfile -File .trae\skills\verify-revit-cli-bridge-task-lifecycle\run.ps1
```

Exit code: `0` both halves hold on the model and on the real code; `1` a rule is broken (read
`replay.txt` and `chart\report.md` to see which finding); `2` the check could not run (the
line after `COULD NOT RUN:` says why, including a replay that no longer compiles against
the bridge: API drift). Evidence lands in
`dist\verify-evidence\bridge-task-lifecycle-<stamp>\` (`replay.txt`, `statechart.txt`,
`chart\`), which is gitignored. Pass `-Stamp <name>` to name the folder, `-SkipReplay` /
`-SkipModel` to run one half.

Prerequisites:

- The .NET SDK (`dotnet`; 10.0.301 was used) on Windows: the test project targets net48 and
  builds the real `TaskStatus.cs`, `TaskInfo.cs` and `TaskStateMachine.cs` as linked files.
- Two or more idle cores for the replay; with one core the two threads never overlap and the
  replay reports `INCONCLUSIVE` (exit 2).
- Node 22.18 or later (the `statechart` runner executes TypeScript directly; 22.19.0 was
  used). The `statechart` skill is not tracked by git, so a fresh worktree has no
  `.trae\skills\statechart`; copy it from the main checkout before `run.ps1`, and remove
  the copy afterwards. It needs no `node_modules` to run.
- TLC and Java. `run.ps1` uses `TLA2TOOLS` + `JAVA` when both are set, else the pinned tools
  under `%LOCALAPPDATA%\revit-cli-verify\tools\tools.json`, else lets `statechart` resolve them
  through `mise`. To install the pinned pair once (tla2tools 1.7.4, sha256-checked; Microsoft
  OpenJDK 25.0.5.1; GitHub fetched through the proxy discovered per the `proxy-guide` skill):

  ```powershell
  pwsh -NoProfile -File .trae\skills\verify-revit-cli-bridge-task-lifecycle\bootstrap-tools.ps1
  ```

- Run `run.ps1` outside a sandbox that redirects deletions to a recycle bin: the `statechart`
  runner deletes its own temp folder at exit and aborts with `ENOTEMPTY` when the delete is
  virtualised, before it writes the report.
- A model change that lets a loop append to `stream` without a bound (such as park and
  resume repeated) makes TLC explore until the runner's 100000-state bound, for minutes.
  Keep every loop bounded; the shipped model parks at most once.

What `run.ps1` does, in order: copies `replay\TaskLifecycleReplayTests.cs` into
`bridge\RevitCliBridge.Tests\`, runs `dotnet test --filter TestVerify_`, deletes the copy and
fails with exit 2 if the replay left `bridge` dirtier than it found it (a scratch edit that was
already there is left alone, so a drill can run through this command); then runs `statechart` on
`TaskLifecycle.tla` with `view.ts` and writes `chart\` (`report.md`, `chart.mmd` when the
model fits the budget or a rule breaks, `tlc.out`).

## Read the result

1. **Replay (real code).** `replay.txt` is a plain `dotnet test` transcript with nine tests.
   - The three sequential tests call the transitions one after another and check the whole
     record (status, `Outcome`, `ResultJson`, `RequestId`, the TCS result, the frames). They
     assert what `TaskStateMachineTests` and `TaskOutcomeTests` already assert, so they fail
     only when a guard is gone.
   - The six `TestVerify_Concurrent_*` tests release two threads on the same clock tick, one
     per writer, 20000 times, and fail when any trial ends with a record whose parts disagree.
     The message prints up to five torn records as
     `status=.. outcome=.. request_id=.. result=.. tcs=.. wire=[..]` — read them as the TLC
     states below. The harness aligns the two calls to within one clock tick; in production
     the threads are milliseconds apart, so the trial count proves the torn states are
     reachable, not how often they happen. Three races use the real `ArmDeadline` watcher
     and fail INCONCLUSIVE when only one order occurred.
   - `tcs=` is what the sync JSON client (`CliHttpServer.cs:409`) and the SSE client's
     `WhenAny` see; `wire=` is the order of the frames the SSE client reads (it acts on the
     first end frame, `sseclient.go:317-330`).
2. **Model.** Read `chart\report.md` with the `statechart` skill's `/statechart` reader. When
   a rule breaks, it shows the shortest path in plain words and `chart.mmd` marks the states
   on it. Refer to `/statechart` by name; its options and paths change between releases, so
   nothing about it is copied here.
3. **Decide bug or modeling error.** Walk the TLC path against the code, one step per action,
   using the table below. If an action's precondition cannot happen in the code at the sync
   commit, the model is wrong: fix the model, say what was wrong, and rerun. If every step can
   happen, it is a bug in the code: do not weaken a rule or the model to make it pass; report
   it with the path. The replay is the shortcut: if TLC breaks a rule and a replay sample shows
   the same record, the finding is on the real code.

## Rules and the code they cover

`TaskLifecycle.tla` has one action per indivisible step in the code. `vars` are: `status`
(`TaskInfo._status`: pending/running/waiting_for_user/completed/failed/timeout/lost),
`outcomeRec` (`TaskInfo._outcome`: none/applied/rolled_back/not_started/unknown), `result`
(`ResultJson`: none/the ok result/the error result/the timeout error/the lost error), `tcs`
(the `TaskCompletionSource` result), `winner` (which writer recorded the first terminal
status: revit/http/watcher/lost), `outcome` (what the Revit handler returned: ok or fail) and
`failKind` (the outcome a failure carries: unknown or rolled back, two of the caller's four
choices), `requestId` (held or released), `parked` (never/parked/resumed), `revitPc`,
`httpPc`, `watchPc`, `lostPc` (each writer's program counter), `httpWant` and `watchWant`
(the outcome `SetTimeout` decided from the status it read), and `stream` (the frames sent, in
order). `CanTransition` in the model is the code's table, row for row.

All `File.cs:line` anchors below are at the sync commit `029b802`.

| Model action | Code at the sync commit |
|---|---|
| `RevitStart` — the dequeue loop reads the status. Terminal → skip the command (`exit`) and, through `SetSkipped`, release the request id of a timed-out task; else `status' = Running` and the "progress" frame is sent | `CliCommandHandler.cs:16-25` (`IsTerminal` covers `lost` too; `SetSkipped` → `TaskStateMachine.cs:193-198` → `TaskInfo.cs:117-126`, the release at `:123`), `:27-35` (`if (!TaskRegistry.SetRunning(...)) continue;`) → `TaskRegistry.cs:37-40` → `TaskStateMachine.cs:60-71` → `TaskInfo.cs:49-61`. One lock over check, status, outcome, and broadcast (`TaskInfo.cs:53-56`); `StartedAt` (`TaskStateMachine.cs:69`) is not modelled |
| `RevitWait` — `SetWaitingForUser` from running: `status' = Waiting`, the "waiting" frame is sent, no outcome | `TaskStateMachine.cs:79-84` into `TaskInfo.cs:49-61`; legal from pending or running (`:43`), modelled from running only. No production caller yet (PR #333: "No caller sets `waiting_for_user` or `lost` yet") |
| `RevitResume` — `SetRunning` from waiting: `status' = Running`, the "progress" frame is sent | `TaskStateMachine.cs:63-69` (the `resumed` payload; `StartedAt` kept) |
| `RevitFinishes` — the command returns ok or an error | `CliCommandHandler.cs:37-46` (`CommandRouter.Execute`, `IsErrorResult`; a failure carries `CommandResponse.OutcomeOf(resultJson).ToTaskOutcome()` at `:42-43`), the `catch` at `:47-58` is the unknown failure |
| `RevitEnd` — one `TrySetStatus(Completed|Failed, frame, …, outcome)`: refused → keep the status, record `late_outcome`, (`exit`); else `status'` and `outcomeRec'` are written together, `winner' = "revit"`, the end frame is sent, and the deadline watcher is disarmed (`watchPc' = "done"`) | `TaskStateMachine.cs:108-122` (`SetCompleted`, outcome applied) / `:131-144` (`SetFailed`, the caller's outcome), both into `TaskInfo.cs:49-61`; the loss path records `late_outcome` at `:115` / `:137` → `TaskInfo.cs:117-126` |
| `RevitResultWrite` — `result' = outcome` | `TaskStateMachine.cs:119` / `:141` (`CompletedAt` at `:120` / `:142` is not modelled) |
| `RevitTcsWrite` — `tcs' = IF tcs = None THEN outcome ELSE tcs` | `TaskStateMachine.cs:121` / `:143` (`Tcs.TrySetResult`) |
| `HttpWakes` — the HTTP thread's wait ends (the timeout, the result, or a cancelled delay after a client disconnect) | `SseExecuteHandler.cs:178-180` (`Task.Delay`, `Task.WhenAny`); `CliHttpServer.cs:402` |
| `HttpDecide` — `SetTimeout` reads the status outside the lock: `httpWant' = not_started` while pending, else `unknown` | `TaskStateMachine.cs:158`, reached from `SseExecuteHandler.cs:182-186` and `CliHttpServer.cs:411-414` |
| `HttpEnd` — one `TrySetStatus(Timeout, "failed", …, httpWant)`: refused (terminal, or a waiting task, or the status moved since the read) → no-op (`finalPending`); else `status' = Timeout`, `outcomeRec' = httpWant`, `winner' = "http"`, the "failed" frame is sent, and the watcher is disarmed | `TaskStateMachine.cs:159-160` into `TaskInfo.cs:49-61`; the table rows at `:47-48` |
| `HttpResultWrite` — `result' = timeout` | `TaskStateMachine.cs:162` |
| `HttpIdStep` — `requestId' = IF outcomeRec = NotStarted THEN released ELSE requestId` | `TaskStateMachine.cs:164` |
| `HttpTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs` | `TaskStateMachine.cs:165` |
| `HttpReturn` — await the last frame the broadcast wrote, clear the subscribers, return; no frame | `SseExecuteHandler.cs:188-192` (`lastFrame` from `:122-128`); the sync path `CliHttpServer.cs:404-417` writes `Tcs.Task.Result` or the timeout error. PR #332 (`644ec11`) removed the handler's own terminal frame, so the model no longer has a final-frame action |
| `WatcherDecide` — the watcher wakes before any terminal transition and reads the status | `TaskInfo.cs:183-193` (`ArmDeadline`: `Task.Delay(budget)` vs `DeadlineCancel.Task`, then `SetTimeout`); armed right after `CreateTask` at `SseExecuteHandler.cs:113-118` and `CliHttpServer.cs:365-370`. Enabled only while `winner = None`: the disarm at `TaskInfo.cs:57-58` fires inside the winning transition's lock, so a watcher that wakes after any terminal write never calls `SetTimeout` |
| `WatcherEnd` — one `TrySetStatus(Timeout, "failed", …, watchWant)` that wins, or is refused (`done`) | `TaskStateMachine.cs:158-160` (the same `SetTimeout` body). The table lets it end a pending task before `RevitStart` and never a waiting one |
| `WatcherResultWrite` — `result' = timeout` | `TaskStateMachine.cs:162` |
| `WatcherIdStep` — the same release as `HttpIdStep` | `TaskStateMachine.cs:164` |
| `WatcherTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs` | `TaskStateMachine.cs:165` |
| `LostEnd` — one `TrySetStatus(Lost, "failed", …, Unknown)` from any open task, or a refused call (`exit`) | `TaskStateMachine.cs:174-186` into `TaskInfo.cs:49-61` (table row `:49`). No production caller (PR #333: "Nothing marks a task `lost` yet"); the model keeps it because it is a terminal transition in the same table |
| `LostResultWrite` — `result' = the lost error` | `TaskStateMachine.cs:183` |
| `LostTcsWrite` — `tcs' = IF tcs = None THEN the lost error ELSE tcs` | `TaskStateMachine.cs:185` |
| `RevitStart`'s skip branch — `requestId' = released` for a timed-out task | `TaskStateMachine.cs:193-198` → `TaskInfo.cs:117-126` (`releaseRequestId`) |
| `Done` — all four writers have returned (`revitPc`, `httpPc`, `lostPc` = "exit", `watchPc` = "done") | the end state, so that `NoDeadlock` has a step out of it |

`TaskRegistry.cs:37-72` is the pass-through the handlers call for the other transitions;
`TaskRegistry.CreateTask` (`:18-29`) is the `Init` state (pending, no outcome, request id
held). `SseExecuteHandler.cs:69-75` and `CliHttpServer.cs:337-343` refuse
`timeout_seconds` of 0 or less (`RevitCommandInput.TimeoutSecondsError`) before any task
exists, so a refused request never reaches `Init`.

## Bounds and assumptions

- One task, one command, five writers (the Revit thread, one HTTP thread, the deadline
  watcher, the lost marking), one dequeue. Revit's `ExternalEvent.Raise()` coalescing is not
  modelled: the command is dequeued once. The two HTTP entry paths are folded into one
  `httpPc` because both run the same wait → `SetTimeout` shape; each request has its own
  wait, and only one is modelled.
- The Revit handler's outcome is ok or fail; a failure carries `unknown` or `rolled_back`,
  two of the four outcomes the table allows, so that "the caller's choice" is visible
  (`not_started` and `applied` failures are the same shape). The model keeps both end paths
  so that `SetCompleted` and `SetFailed` are each covered.
- A task parks at most once (`parked` is never/parked/resumed). The table allows parking
  from pending or running and resuming any number of times; a second park is the same
  transition and would make the model unbounded (each resume appends a frame).
- The HTTP thread's wake is one step whether the timeout, the result, or a
  disconnect-cancelled delay ended the wait; a wake after the task ended takes the refused
  path, as in the code (`WhenAny` returns the TCS task and `SetTimeout` is never called, or
  `CanTransition` refuses it).
- The watcher's budget is not modelled as time: `WatcherDecide` is enabled exactly while the
  task is not terminal, which is the code's behaviour — the disarm completes `DeadlineCancel`
  inside the winning transition's lock, so a watcher that wakes later never reaches
  `SetTimeout`.
- The "progress 0" frame is on the wire because it is sent under the same lock as the
  `Running` write; the "waiting" frame likewise. Handler progress frames, heartbeats, and
  the `accepted` frame are not. None carries an outcome the registry does not already have.
- `StartedAt`, `CompletedAt`, `Progress` and `ProgressMessage` are not modelled; no rule
  reads them.
- `late_outcome` (PRs #227/#291, with an `outcome` since PR #333) is deliberately not
  modelled beyond the request id: `SetLateOutcome` (TaskInfo.cs:117-126) and `SetSkipped`
  (TaskStateMachine.cs:193-198) write `LateOutcomeJson`, complete `LateOutcomeTcs` and, with
  `releaseRequestId`, clear `_requestId` under one lock; only the last is visible to a rule.
  This is a promise extension with evidence (commit `efaebe0`, PR #291's `?wait=`, PR #315's
  docs, and PR #333's "Late outcomes carry an `outcome`"), not drift. `SetLateOutcome`
  records only when `_status == Timeout`, so a task another writer won never grows one.
- The request id release is checked once the winning writer has returned, not the instant
  the status is written: `SetTimeout` writes the status under the lock and clears the id a
  few lines later (TaskStateMachine.cs:159-164), so a dedup lookup that scans the registry
  in between can still find the task (`FindByRequestId`, TaskRegistry.cs:79-88). That
  window is microseconds and is not covered.
- `GET /api/task/{id}` (`CliHttpServer.cs:507-557`) reads status, outcome and result in
  separate locks; a poller can see `status: timeout` with no `result`, or a status without
  its `outcome`, for the microseconds between the writes. `FirstTerminalWins` and
  `OutcomeMatchesStatus` allow the winner's own in-progress write, so that transient is not
  a finding here and is not covered. The `?wait=N` holder (PR #291, `CliHttpServer.cs:468-500`)
  awaits `OutcomeSignal` (`TaskStateMachine.cs:208-214`) — a reader, not a writer.
- The SSE subscriber attaches after `ArmDeadline` (SseExecuteHandler.cs:117 then :124), so a
  budget that elapses in between ends the task before any frame can reach the stream; the
  client then reads no terminal frame on the wire. Not covered; unchanged since PR #314.
- Not covered: `TaskRegistry.CreateTask` overwriting a task when a client reuses a `task_id`,
  the `FindByRequestId` dedup lookup (`TaskRegistry.cs:79-88`) which is itself a check-then-act
  across two requests with one `X-Request-Id`, `CleanupOldTasks` (which treats `lost` with the
  completed retention, TaskRegistry.cs:111-113), concurrent writes to one SSE `OutputStream`
  from the heartbeat task and the HTTP thread, and `SetProgress` after a terminal state (no
  guard at `TaskStateMachine.cs:91-99`, but handlers call it only inside `Handle`). The
  queue-full answers moved before `CreateTask` (JSON in PR #245 at `CliHttpServer.cs:357-363`,
  SSE in PR #218 at `SseExecuteHandler.cs:87-93`), so a refused request leaves no task and
  stores no request id; the `timeout_seconds` of 0 or less 400s (`CliHttpServer.cs:337-343`,
  `SseExecuteHandler.cs:69-75`) are likewise pre-queue refusals, moved by PR #332 (`f33bdbf`)
  from `< 0` to `=< 0`. The SSE disconnect path still has a variant of the old bug when the
  client disconnects after task creation but before the enqueue (`SseExecuteHandler.cs` —
  tracked in issue #250); since PR #314 such a task carries the armed watcher, which bounds
  the window it can sit in `pending`, and since PR #333 its pending timeout releases the id.
- A pass covers this model and these bounds, not the whole bridge.

## Can the check still fail?

Yes, and all three breaks were proven at this sync (2026-12-18), on the real code for the
replay and on a scratch copy of the model for TLC.

- **Let the deadline end a waiting task.** In `CanTransition`, change the row
  `(Timeout, Unknown) => from == Running` to also allow `WaitingForUser`. The replay fails
  two tests: the sequential waiting test (`Expected: WaitingForUser, Actual: Timeout`) and
  the waiting-versus-deadline race, 18655 of 20000 trials torn with
  `status=timeout outcome=unknown request_id=req-0 result=timeout tcs=timeout wire=[progress,waiting,failed]`.
  The same row in the model breaks `DeadlineDoesNotEndWaiting`: Revit parks the task, the
  watcher reads the status, the watcher takes the lock and writes `timed out (unknown)`.
- **Let a pending timeout keep its request id.** Delete `if (outcome == TaskOutcome.NotStarted)
  task.RequestId = null;` in `SetTimeout`. The replay fails two tests (`Expected: null`,
  `Actual: "req-p"` and `"req-2"`). A model whose `HttpIdStep` and `WatcherIdStep` keep the
  id breaks `RequestIdReleased`: the watcher writes `timed out (not started)`, stores the
  error, keeps the request id.
- **Delete the transition guard.** Remove the `CanTransition` line in `TaskInfo.TrySetStatus`
  (`TaskInfo.cs:53`). All nine replay tests fail, 20000 of 20000 trials torn with
  `status=completed outcome=applied result=completed tcs=timeout wire=[progress,failed,completed]`,
  the deadline race 10365 of 20000 with `status=timeout outcome=unknown result=timeout tcs=completed
  wire=[completed,failed]`.

The shipped model and the shipped code pass both halves (exit 0, 4810 states).

## Does a change touch the verified code?

```powershell
# Changes since the sync commit 029b802 (PR #333's merge).
git diff --stat 029b802 -- bridge/RevitCliBridge/CliBridge/Tasks bridge/RevitCliBridge/CliBridge/Transport/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/Transport/CliHttpServer.cs bridge/RevitCliBridge/CliBridge/Models/RevitCommandInput.cs bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj

# The commits in that window, with their messages.
git log --oneline 029b802..HEAD -- bridge/RevitCliBridge/CliBridge/Tasks bridge/RevitCliBridge/CliBridge/Transport/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/Transport/CliHttpServer.cs
```

A non-empty result from the first command for `TaskStateMachine.cs`, `TaskInfo.cs`,
`TaskStatus.cs` or `CliCommandHandler.cs` means the verification needs another look before it
can be trusted on the new commit. A new caller of `SetTimeout`, `SetLost` or
`SetWaitingForUser` (such as the PR #333 units that mark a task lost or park one) is a new
writer or a new path to a guarded state: add it to the model. The `.csproj` matters because
the replay compiles the real `TaskStatus.cs`, `TaskInfo.cs` and `TaskStateMachine.cs` through
its `<Compile Include>` links and `CommandResponse` through the Abstractions project
reference; if a file leaves that list, the replay compiles against a copy or not at all. A
change only to doc comments, to `StartedAt`/`CompletedAt`, or to handlers has no effect on
the model; say so by checking against the action table, not the commit message.

## After a change

1. Run `run.ps1` as it is and record the exit code and which rules/tests fail.
2. Diff the covered files from the sync commit and classify each hunk against the action
   table: no effect, the model no longer describes the code (a step split or merged, a branch
   added or removed, a new path to the guarded state), or the promise changed on purpose (cite
   the doc comment, test, or commit that says so).
3. Update `TaskLifecycle.tla` from the code, never from the result. Keep one indivisible step
   in the code as one action. Update the action table and the replay test to the new code.
4. Show the updated check can still fail: break the code the way the rules guard against (for
   example delete the transition check in `TaskInfo.TrySetStatus` in a scratch edit, or split a
   transition back into check and write in a scratch copy of the model), confirm the rule or
   test breaks, then drop the break and confirm `git status -- bridge` is clean. Restore a
   scratch model edit by reversing the edit, not with `git checkout`, which would also drop
   uncommitted model changes.
5. Move the sync commit forward only after confirming the model and the replay describe the
   code at the new commit. If a rule breaks and every step of its path can happen in the code,
   write a "Findings" section with the path and the harm, and keep the check failing.
6. Put verification changes in their own PR, never mixed with product changes.

For changes that skipped this skill (merges, refactors), use `/maintain-formal-verification-skill`.

## Files

- `TaskLifecycle.tla` — the model (`Init`, `Next`, `CanTransition`, the six rules).
- `TaskLifecycle.cfg` — `SPECIFICATION Spec`, the six invariants.
- `view.ts` — the reader's words for `statechart`: states and arrows. It hides `Done` and shows
  `result` / `tcs` only when they disagree with the status, so that the correct paths read as
  one state per step, and it labels each writer's program counter. The rules are checked on all
  of them.
- `replay/TaskLifecycleReplayTests.cs` — the C# replay; copied into the test project by
  `run.ps1`, never committed there. `bridge/RevitCliBridge.Tests/TaskLifecycleRaceTests.cs` is
  the committed cousin of the same harness (PR #115, extended by PR #333), so the fix is
  guarded for developers who never run the skill; it races waiting, lost and the deadline
  with its own predicate per pair but does not check the request id.
- `run.ps1`, `bootstrap-tools.ps1` — the runner and the pinned tool installer.
