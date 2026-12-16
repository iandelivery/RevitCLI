---
name: verify-revit-cli-bridge-task-lifecycle
description: Model-check the RevitCliBridge task lifecycle promise — TaskStateMachine (bridge/RevitCliBridge/CliBridge/Tasks/TaskStateMachine.cs) ending a TaskInfo from the Revit main thread (CliCommandHandler), from either HTTP thread's wait (SseExecuteHandler, CliHttpServer), or from the task-owned deadline watcher (TaskInfo.ArmDeadline) — with TLA+/TLC, and replay each bug path against the real C# TaskStateMachine. Use when a change touches TaskStateMachine.cs, TaskInfo.cs, TaskRegistry.cs, CliCommandHandler.cs, SseExecuteHandler.cs, the SetTimeout or ArmDeadline calls in CliHttpServer.cs, or the linked files in RevitCliBridge.Tests.csproj; when someone reports a command that changed the model but the client printed "Revit API execution timed out." (exit 3) or the reverse, GET /api/task/{id} disagreeing with what the client printed, a retried command running twice, two end frames on one SSE stream, or when asked whether the task lifecycle is still verified.
---

# Verify the bridge task lifecycle (formal)

**Sync commit:** `7830e51` (main, 2026-12-16). Maintained there on
2026-12-16: the covered code is unchanged since the previous sync —
`Tasks\*.cs`, `SseExecuteHandler.cs` and `CliHttpServer.cs` have no diff
from `b9df176`; PR #317 only added seven `Compile Include` links to
`RevitCliBridge.Tests.csproj` (the ConfigReload and UI files) and
removed none, so the replay still compiles the real state machine. Both
halves re-run green on `7830e51`: the four replay tests pass and TLC
reports 144 states / 288 steps with all three rules holding. Both breaks
were re-proven the same day: deleting the terminal check in
`TaskInfo.TrySetStatus` fails all four replay tests (20000/20000 and
10003/20000 torn `status=Timeout tcs=completed wire=[completed,failed]`,
sequential first), while the shipped model passes.
Previous sync: `b9df176` (main, 2026-12-15, PR #315's docs commit; the covered
code last changed at `660bc2e`, PR #314). The model and the replay were
confirmed to describe the bridge code at `b9df176` on 2026-12-15: TLC 144
states / 288 steps with all three rules holding, and four replay tests green
including the new deadline-watcher race. Both breaks were re-proven that day:
decoupling the deadline disarm and splitting the watcher's step in a scratch
model breaks `FirstTerminalWins` and `OneOutcomeOnTheWire` (exit 1), and
deleting the terminal check in `TrySetStatus` tears all four replay tests
(20000/20000 and 10802/20000).

Re-synced 2026-12-15 for PRs #288-#292 and #314 (commits `d2a7560`..`660bc2e`
all touch covered files): the promise text is unchanged, but the code grew a
third and fourth `SetTimeout` caller — the task-owned deadline watcher
(`TaskInfo.ArmDeadline`, PR #314) joins the two HTTP threads — and a losing
Revit-side end now records `late_outcome` (PR #227, read by the PR #291 task
wait) instead of being fully swallowed. The model gained the watcher as a
third ender; `late_outcome` writes no state any invariant reads and is
documented as a deliberate promise extension, not modelled. Earlier sync
history: regenerated against `667e5e9` (PR #115, 2026-11-24); paths re-based
2026-12-06 onto `6aababd` (PR #173).

## What is verified

The bridge runs one task per command. Four writers can end it: the Revit main
thread (`CliCommandHandler.Execute` → `TaskStateMachine.SetRunning` →
`CommandRouter.Execute` → `SetCompleted` or `SetFailed`), the SSE HTTP thread
when its wait times out or the client disconnects (`SseExecuteHandler.HandleAsync`
→ `TaskStateMachine.SetTimeout`), the JSON HTTP thread (`CliHttpServer.HandleExecuteRequestAsync`
→ `SetTimeout`), and — since PR #314 — the task-owned deadline watcher
(`TaskInfo.ArmDeadline` → `SetTimeout`), which covers `async`/`--no-wait`
submissions that leave no HTTP thread waiting. The promise the code makes
(TaskStateMachine.cs:11-12, written
by commit `6143ff2` on 2026-11-17): *"Terminal states are final: the first terminal transition
wins and later transitions are ignored, so a timed-out task cannot flip back to completed."*

The harm when it breaks (the words of that commit): *"a retried command can run twice and
/api/task reports completed for a task the client saw fail."* A command whose Revit
transaction committed is reported to the user as timed out (client exit 3), an agent retries,
and the wall, pipe or sheet is created twice. Or the client prints success while
`GET /api/task/{id}` later says timeout, and a polling agent concludes the command failed.

Since PR #115 the promise is kept in one place. `TaskInfo.TrySetStatus`
(TaskInfo.cs:40-52) holds `_lock` across the terminal check, the status write, and the SSE
broadcast, so two threads cannot both pass the check, and no later frame can overtake the
one the winner sends. The same lock now completes `DeadlineCancel` on every first terminal
write (TaskInfo.cs:48-49), which disarms the deadline watcher atomically with the win.
`Status` has no setter (TaskInfo.cs:28-32). `SetRunning` returns
false when the transition is refused, and `CliCommandHandler.Execute` skips the command
instead of running it (CliCommandHandler.cs:27-35). A losing Revit-side end records
`late_outcome` (TaskStateMachine.cs:70/:92 → `SetLateOutcome`, TaskInfo.cs:85-93) — a
documented second record that no invariant reads, never on the wire, and only when the
winner was a timeout.

Two rules, each in one sentence:

| Rule (TLC name) | Reader's sentence |
|---|---|
| `FirstTerminalWins` (invariant) | Once a task has ended, its status, its result and what the waiting client is handed all belong to that first outcome (or are still being written by it). |
| `OneOutcomeOnTheWire` (invariant) | The end-of-task frames on the client's event stream all say the same thing. |

Tool: **TLA+ / TLC** (tla2tools 1.7.4, Java 25) through the `statechart` skill's runner. The
question is whether two threads and a timer can interleave into a torn task record, which is a
model-checker question. No SMT verifier runs on C#; the model is therefore paired with a C#
replay that runs the real `TaskStateMachine` (linked into `RevitCliBridge.Tests`) from two
threads and asserts the same two rules.

## Expected result at the sync commit

The check **passes**:

- `run.ps1` exits **0**.
- `replay.txt`: all four tests PASS — `TestVerify_Sequential_FirstTerminalWins`,
  `TestVerify_Concurrent_CompletionVsTimeout_KeepFirstTerminal`,
  `TestVerify_Concurrent_StartVsTimeout_TimedOutTaskStaysEnded`,
  `TestVerify_Concurrent_DeadlineWatcherVsCompletion_KeepFirstTerminal` (the first
  three run 20000 gated two-thread trials each, zero torn; the deadline race alternates
  0 ms and 1 ms budgets and requires BOTH orders to occur).
- `chart\report.md`: `FirstTerminalWins`, `OneOutcomeOnTheWire`, `NoDeadlock` hold; TLC
  reports 144 states and 288 steps; the chart draws 78 states and 157 arrows.

Anything else is news: exit 1 means a rule broke (read `replay.txt` and `chart\report.md`,
walk the path against the action table, and report it as a bug unless a step cannot happen
in the code); the sequential test failing alone means a guard was removed; `INCONCLUSIVE` in
`replay.txt` (exit 2) means the machine could not overlap the two threads (one core, or
fully loaded) — rerun on an idle machine with two or more cores; exit 2 for any other
reason is drift.

## History

The findings this skill was built for are fixed by PR #115 (`4096795`, merged as `667e5e9`).
At the previous sync commit `51e7d20` every transition was a read under one `lock` and a
write under the next; the model had 312 states and broke both rules, and the replay tore
20 to 30 percent of trials (`status=Completed tcs=timeout wire=[progress,failed,completed]`,
`status=Timeout tcs=completed wire=[completed,failed]`). A scratch version of the fix that
made only the check-and-write atomic still tore 36 of 20000 (`wire=[failed,progress]`: the
Revit thread sent `progress` after the HTTP thread sent `failed`), which is why the
broadcast is inside the lock.

## Run

From the repo root (one command):

```powershell
pwsh -NoProfile -File .trae\skills\verify-revit-cli-bridge-task-lifecycle\run.ps1
```

Exit code: `0` both rules hold on the model and on the real code; `1` a rule is broken (read
`replay.txt` and `chart\report.md` to see which finding); `2` the check could not run (the
line after `COULD NOT RUN:` says why). Evidence lands in
`dist\verify-evidence\bridge-task-lifecycle\<stamp>\` (`replay.txt`, `statechart.txt`,
`chart\`), which is gitignored. Pass `-Stamp <name>` to name the folder, `-SkipReplay` /
`-SkipModel` to run one half.

Prerequisites:

- The .NET SDK (`dotnet`; 10.0.301 was used) on Windows: the test project targets net48 and
  builds the real `TaskStateMachine.cs`, `TaskInfo.cs` and `TaskStatus.cs` as linked files.
- Two or more idle cores for the replay; with one core the two threads never overlap and the
  replay reports `INCONCLUSIVE` (exit 2).
- Node 22.18 or later (the `statechart` runner executes TypeScript directly).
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

What `run.ps1` does, in order: copies `replay\TaskLifecycleReplayTests.cs` into
`bridge\RevitCliBridge.Tests\`, runs `dotnet test --filter TestVerify_`, deletes the copy and
fails with exit 2 if the replay left `bridge` dirtier than it found it (a scratch edit that was
already there is left alone, so a drill can run through this command); then runs `statechart` on
`TaskLifecycle.tla` with `view.ts` and writes `chart\` (`report.md`, `chart.mmd`, `tlc.out`).

## Read the result

1. **Replay (real code).** `replay.txt` is a plain `dotnet test` transcript with four tests.
   - `TestVerify_Sequential_FirstTerminalWins` calls the transitions one after another and
     checks the whole record (status, `ResultJson`, the TCS result, the frames). It asserts what
     `TaskStateMachineTests` already asserts, so it fails only when a guard is gone.
   - The two `TestVerify_Concurrent_*` non-deadline tests release two threads on the same
     clock tick, one calling the Revit-side transition and one calling `SetTimeout`, 20000
     times, and fail when any trial ends with a record whose parts disagree. The message
     prints up to five torn records as `status=.. result=.. tcs=.. wire=[..]` — read them as
     the TLC states below. The harness aligns the two calls to within one clock tick; in
     production the two threads are milliseconds apart, so the trial count proves the torn
     states are reachable, not how often they happen.
   - `TestVerify_Concurrent_DeadlineWatcherVsCompletion_KeepFirstTerminal` (PR #314) races
     the REAL `ArmDeadline` watcher against the Revit-side completion: thread A arms the
     deadline (alternating 0 ms and 1 ms budgets), thread B posts the completion at the same
     gate, 20000 trials. It asserts the two rules as above AND the late_outcome rule — a
     completed task never records one, a timed-out task records at most the completion — and
     it fails INCONCLUSIVE when only one order occurred, so both winner kinds are exercised
     every run.
   - `tcs=` is what the sync JSON client (`CliHttpServer.cs:405`) and the SSE client's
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
(`TaskInfo._status`: pending/running/completed/failed/timeout), `result` (`ResultJson`:
none/the ok result/the error result/the timeout error), `tcs` (the `TaskCompletionSource`
result), `winner` (which writer recorded the first terminal status: revit/http/watcher),
`outcome` (what the Revit handler returned: ok or fail), `revitPc`, `httpPc`, `watchPc`
(the deadline watcher's three-place program counter), `stream` (the frames sent, in order).

All `File.cs:line` anchors below are at the sync commit `b9df176`.

| Model action | Code at the sync commit |
|---|---|
| `RevitStart` — one `TrySetStatus(Running, "progress", …)`: terminal → skip the command (`exit`); else `status' = Running` and the "progress" frame is sent | `CliCommandHandler.cs:16-25` (the earlier `IsTerminal` skip, now also calling `SetSkipped`), `:27-35` (`if (!TaskRegistry.SetRunning(...)) continue;`) → `TaskRegistry.cs:37-40` → `TaskStateMachine.cs:33-41` → `TaskInfo.cs:40-52`. One lock over check, write, and broadcast (`TaskInfo.cs:42-51`); `StartedAt` (`TaskStateMachine.cs:39`) is not modelled |
| `RevitFinishes` — the command returns ok or an error | `CliCommandHandler.cs:37-57` (`CommandRouter.Execute`, `IsErrorResult`; the `catch` at `:46-57` is the fail outcome) |
| `RevitEnd` — one `TrySetStatus(Completed|Failed, frame, …)`: terminal → keep it, record `late_outcome`, (`exit`); else `status' = Completed|Failed`, first writer records `winner`, the end frame is sent, and the deadline watcher is disarmed (`watchPc' = "done"`, the `DeadlineCancel.TrySetResult` at `TaskInfo.cs:48-49` inside the same lock) | `TaskStateMachine.cs:64-77` (`SetCompleted`) / `:86-99` (`SetFailed`), both into `TaskInfo.cs:40-52`; the loss path records `late_outcome` at `:70` / `:92` → `TaskInfo.cs:85-93` |
| `RevitResultWrite` — `result' = outcome` | `TaskStateMachine.cs:74` / `:96` (`CompletedAt` at `:75` / `:97` is not modelled) |
| `RevitTcsWrite` — `tcs' = IF tcs = None THEN outcome ELSE tcs` | `TaskStateMachine.cs:76` / `:98` (`Tcs.TrySetResult`) |
| `HttpWakes` — the HTTP thread's wait ends (the timeout, the result, or a cancelled delay after a client disconnect) | `SseExecuteHandler.cs:170-172` (`Task.Delay`, `Task.WhenAny`); `CliHttpServer.cs:398` |
| `HttpEnd` — one `TrySetStatus(Timeout, "failed", …)`: terminal → no-op (`finalPending`); else `status' = Timeout`, first writer records `winner`, the "failed" frame is sent, and the watcher is disarmed (`watchPc' = "done"`) | `TaskStateMachine.cs:110-111` (`SetTimeout`) into `TaskInfo.cs:40-52`, reached from `SseExecuteHandler.cs:174-176` and `CliHttpServer.cs:409-411` |
| `HttpResultWrite` — `result' = timeout` | `TaskStateMachine.cs:113` |
| `HttpTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs` | `TaskStateMachine.cs:115` |
| `HttpFinalFrame` — send the final frame and return | `SseExecuteHandler.cs:190-201` (final frame from the task's status/result, heartbeat cancel, `ClearSseSubscribers`); the sync path `CliHttpServer.cs:400-415` writes `Tcs.Task.Result` or the timeout error. The frame re-sends the registry, which `FirstTerminalWins` guards, so it is not put on the wire |
| `WatcherEnd` — the task-owned deadline elapsed before any terminal transition; one `TrySetStatus(Timeout, "failed", …)` that wins (`winner = "watcher"`) | `TaskInfo.cs:142-159` (`ArmDeadline`: `Task.Delay(budget)` vs `DeadlineCancel.Task`, then `TaskStateMachine.SetTimeout`); armed right after `CreateTask` at `SseExecuteHandler.cs:114-116` and `CliHttpServer.cs:364-366`. The model enables it only while `winner = None` — the disarm at `TaskInfo.cs:48-49` fires inside the winning transition's lock, so a watcher that wakes after any terminal write calls `SetTimeout` and loses silently; `SetTimeout` accepts a Pending task, so the watcher can end the task before `RevitStart` |
| `WatcherResultWrite` — `result' = timeout` | `TaskStateMachine.cs:113` (the same `SetTimeout` body) |
| `WatcherTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs` | `TaskStateMachine.cs:115` |
| `Done` — all three writers have returned (`revitPc`, `httpPc` = "exit", `watchPc` = "done") | the end state, so that `NoDeadlock` has a step out of it |

`TaskRegistry.cs:42-68` is the pass-through the handlers call for the other transitions;
`TaskRegistry.CreateTask` (`:18-29`) is the `Init` state (pending, nothing written).

## Bounds and assumptions

- One task, one command, exactly three writers (the Revit thread, one HTTP
  thread, the deadline watcher), one dequeue. Revit's `ExternalEvent.Raise()`
  coalescing is not modelled: the command is dequeued once. The two HTTP
  entry paths are folded into one `httpPc` because both run the same
  wait → `SetTimeout` shape; each request has its own wait, and only one
  is modelled.
- The Revit handler's outcome is ok or fail; both end paths have the same shape, and the model
  keeps both so that `SetCompleted` and `SetFailed` are each covered.
- The HTTP thread's wake is one step whether the timeout, the result, or a
  disconnect-cancelled delay ended the wait; a wake
  after the task ended takes the no-op path, as in the code (`WhenAny` returns the TCS task
  and `SetTimeout` is never called, or `TrySetStatus` returns false).
- The watcher's budget is not modelled as time: `WatcherEnd` is enabled
  exactly while the task is not terminal, which is the code's behaviour —
  the disarm completes `DeadlineCancel` inside the winning transition's
  lock, so a watcher that wakes later loses silently and writes nothing.
- The "progress 0" frame is on the wire because it is sent under the same lock as the
  `Running` write; handler progress frames, heartbeats, and the final frame are not. None
  carries an outcome the registry does not already have.
- `StartedAt` and `CompletedAt` are not modelled; no rule reads them.
- `late_outcome` (PRs #227/#291) is deliberately not modelled: `SetLateOutcome`
  (TaskInfo.cs:85-93) and `SetSkipped` (TaskStateMachine.cs:123-127) write
  only `LateOutcomeJson` and complete `LateOutcomeTcs`, which no invariant
  reads, and they change neither `status`, `result`, `tcs` nor the wire. This
  is a promise extension with evidence (commit `efaebe0`, PR #291's `?wait=`,
  and PR #315's docs: a timeout REPORTS and cannot stop the command — the
  late outcome is how the agent learns what actually happened), not drift.
  `SetLateOutcome` records only when `_status == Timeout`, so a task the
  Revit thread won never grows one.
- `GET /api/task/{id}` (`CliHttpServer.cs:417-459`) reads status and result in separate locks;
  a poller can see `status: timeout` with no `result` for the microseconds between
  `TaskStateMachine.cs:110` and `:113`. `FirstTerminalWins` allows the winner's own in-progress
  write, so that transient is not a finding here and is not covered. The
  `?wait=N` holder (PR #291, `CliHttpServer.cs:464-488`) awaits
  `OutcomeSignal` (`TaskStateMachine.cs:137-143`) — a reader, not a writer.
- Not covered: `TaskRegistry.CreateTask` overwriting a task when a client reuses a `task_id`,
  the `FindByRequestId` dedup lookup (`TaskRegistry.cs:79-88`) which is itself a check-then-act
  across two requests with one `X-Request-Id`, `CleanupOldTasks`, concurrent
  writes to one SSE `OutputStream` from the heartbeat task and the HTTP thread, and
  `SetProgress` after a terminal state (no guard at `TaskStateMachine.cs:48-56`, but handlers
  call it only inside `Handle`). The queue-full answers moved before
  `CreateTask` (JSON in PR #245 at `CliHttpServer.cs:343-350`, SSE in PR
  #218), so a refused request leaves no task and stores no request id; the
  new `timeout_seconds < 0` 400s (`CliHttpServer.cs:333-340`,
  `SseExecuteHandler.cs:67-74`) are likewise pre-queue refusals. The SSE
  disconnect path still has a variant of the old bug when the client disconnects after
  task creation but before the enqueue (`SseExecuteHandler.cs` — tracked in
  issue #250); since PR #314 such a task now also carries the armed watcher,
  which bounds the window it can sit in `pending`.
- A pass covers this model and these bounds, not the whole bridge.

## Can the check still fail?

Yes, and both halves were re-proven at this sync (2026-12-15). On the model:
a scratch copy that decouples the deadline disarm (a winning `RevitEnd`/`HttpEnd`
no longer sets `watchPc = "done"`) and splits the watcher's step back into
fire (`WatcherFired`) and an unguarded write breaks BOTH `FirstTerminalWins`
and `OneOutcomeOnTheWire` (statechart exit 1): the Revit thread completes the
task, the watcher's fire lands before the disarm could, and its write flips
`completed` to `timeout`. The shipped model passes (exit 0, 144 states). On
the real code, deleting the terminal check in `TaskInfo.TrySetStatus`
(`TaskInfo.cs:44-45`) makes all four replay tests fail — the sequential test
first (`Expected: Timeout, Actual: Completed`-style torn records), and the
deadline race tears 10802 of 20000 trials with
`status=Timeout result=timeout tcs=completed` (the watcher path is covered by
the same guard).

## Does a change touch the verified code?

```powershell
# Changes since the paths were re-based (PR #173, tip 6aababd).
git diff --stat 6aababd -- bridge/RevitCliBridge/CliBridge/Tasks/TaskStateMachine.cs bridge/RevitCliBridge/CliBridge/Tasks/TaskInfo.cs bridge/RevitCliBridge/CliBridge/Tasks/TaskRegistry.cs bridge/RevitCliBridge/CliBridge/Tasks/CliCommandHandler.cs bridge/RevitCliBridge/CliBridge/Transport/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/Transport/CliHttpServer.cs bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj

# The window between the model-confirmed commit and the re-base, rename-aware.
git diff --stat -M 667e5e93e17294070f3ea42f0b598d0c0519cfc5 6aababd -- bridge/RevitCliBridge/CliBridge/TaskStateMachine.cs bridge/RevitCliBridge/CliBridge/TaskInfo.cs bridge/RevitCliBridge/CliBridge/TaskRegistry.cs bridge/RevitCliBridge/CliBridge/CliCommandHandler.cs bridge/RevitCliBridge/CliBridge/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/CliHttpServer.cs bridge/RevitCliBridge/CliBridge/Tasks bridge/RevitCliBridge/CliBridge/Transport/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/Transport/CliHttpServer.cs bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj
```

A non-empty result from the first command for `TaskStateMachine.cs`, `TaskInfo.cs`, or `CliCommandHandler.cs` means
the verification needs another look before it can be trusted on the new commit. The `.csproj`
matters because the replay compiles the real `TaskStateMachine.cs`, `TaskInfo.cs` and
`TaskStatus.cs` through its `<Compile Include>` links; if a file leaves that list, the replay
compiles against a copy or not at all. A change only to doc comments, to
`StartedAt`/`CompletedAt`, or to handlers has no effect on the model; say so by checking
against the action table, not the commit message.

## After a change

1. Run `run.ps1` as it is and record the exit code and which rules/tests fail.
2. Diff the covered files from the sync commit and classify each hunk against the action
   table: no effect, the model no longer describes the code (a step split or merged, a branch
   added or removed, a new path to the guarded state), or the promise changed on purpose (cite
   the doc comment, test, or commit that says so).
3. Update `TaskLifecycle.tla` from the code, never from the result. Keep one indivisible step
   in the code as one action. Update the action table and the replay test to the new code.
4. Show the updated check can still fail: break the code the way the rules guard against (for
   example delete the terminal check in `TaskInfo.TrySetStatus` in a scratch edit, or split a
   transition back into check and write in a scratch copy of the model), confirm the rule or
   test breaks, then drop the break and confirm `git status -- bridge` is clean.
5. Move the sync commit forward only after confirming the model and the replay describe the
   code at the new commit. If a rule breaks and every step of its path can happen in the code,
   write a "Findings" section with the path and the harm, and keep the check failing.
6. Put verification changes in their own PR, never mixed with product changes.

For changes that skipped this skill (merges, refactors), use `/maintain-formal-verification-skill`.

## Files

- `TaskLifecycle.tla` — the model (`Init`, `Next`, the two rules).
- `TaskLifecycle.cfg` — `SPECIFICATION Spec`, the two invariants.
- `view.ts` — the reader's words for `statechart`: states and arrows. It hides `Done` and shows
  `result` / `tcs` only when they disagree with the status, so that the correct paths read as
  one state per step, and it labels the watcher's `watchPc`. The rules are checked on all of
  them.
- `replay/TaskLifecycleReplayTests.cs` — the C# replay; copied into the test project by
  `run.ps1`, never committed there. `bridge/RevitCliBridge.Tests/TaskLifecycleRaceTests.cs` is
  the committed copy of the same harness (PR #115), so the fix is guarded for developers who
  never run the skill.
- `run.ps1`, `bootstrap-tools.ps1` — the runner and the pinned tool installer.
