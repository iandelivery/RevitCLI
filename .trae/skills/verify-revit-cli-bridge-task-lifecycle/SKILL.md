---
name: verify-revit-cli-bridge-task-lifecycle
description: Model-check the RevitCliBridge task lifecycle promise — TaskStateMachine (bridge/RevitCliBridge/CliBridge/Tasks/TaskStateMachine.cs) and its one table of legal moves (CanTransition) ending a TaskInfo from the Revit main thread (CliCommandHandler), from an HTTP thread's wait (SseExecuteHandler, CliHttpServer), from the task-owned deadline watcher (TaskInfo.ArmDeadline), from the client's skip (TaskRegistry.Skip), or from the lost marking (SetLost), each transition written to the operation ledger under the task's lock before it is reported (TaskInfo.TrySetStatus → OperationLedger.RecordTransition) — with TLA+/TLC, and replay each bug path against the real C# TaskStateMachine. Use when a change touches TaskStateMachine.cs, TaskInfo.cs, TaskRegistry.cs, TaskStatus.cs, CliCommandHandler.cs, SseExecuteHandler.cs, CliHttpServer.cs, OperationLedger.cs, OperationLine.cs, RevitCommandInput.cs, CliBridgeStateManager.cs or DecisionHost.cs (the park and resume callers), or the linked files in RevitCliBridge.Tests.csproj; when someone reports a command that changed the model but the client printed "Revit API execution timed out." (exit 3) or the reverse, GET /api/task/{id} disagreeing with what the client printed, a retried command running twice, two end frames on one SSE stream, a task that waits for a user but timed out, a task still running after its deadline fired (the deadline dropped as the task started), a resend with the same X-Request-Id that reads a stale snapshot, a status without its outcome, a task reported before its ledger line, a skip that ended a running command, or when asked whether the task lifecycle is still verified.
---

# Verify the bridge task lifecycle (formal)

**Sync commit:** `b1e0496` (main tip, 2026-12-28; PR #416 `ae9275e` and PR #417
`b1e0496` the last two merged after the previous sync). Re-synced there on
2026-12-29 for PR #416 ("choose the timeout outcome under the task lock")
through `/maintain-formal-verification-skill`. **Run as it stood on `b1e0496`:
the replay did not compile** (exit 2: PR #417 made `SetWaitingForUser` take the
decision, so the three replay calls missed an argument) **and TLC held, 18706
states, all eight rules and `NoDeadlock`** — a pass on a stale description: the
model still had the watcher and the HTTP thread read the status outside the
lock, as the code did until #416. The change: `SetTimeout`
(TaskStateMachine.cs:161-166) no longer reads the status; it hands both
outcomes to `EndAsTimeout` (`:165`), which calls the new
`TaskInfo.TrySetTimeout` (TaskInfo.cs:81-99): one `lock`, a `foreach` over
`TrySetStatus(Timeout, …, outcome)`, the first pair the table admits from the
status found under the lock is applied, else null. So a task the Revit thread
starts between the deadline firing and the attempt ends `timeout` / `unknown`
instead of refusing `(Timeout, NotStarted)` and running on with no deadline
(issue #371); both pairs stay refused from `waiting_for_user`. The promise
changed on purpose, with evidence: the CHANGELOG ("A deadline that fires as a
task starts is no longer dropped ... kept running with no deadline. The outcome
is now chosen under the lock"), `bridge/docs/components.md` ("Timeout outcome:
the deadline ends a task with the pair the transition table admits for the
status it finds under the task lock ... the task still ends, as `unknown`"),
the doc comment on `SetTimeout`, and three product tests in
`TaskStateMachineTests.cs` that use the new `TaskInfo.BeforeTimeoutAttempt`
hook. The model: `HttpDecide` and `WatcherDecide` (the unlocked reads) are
gone, `HttpEnd` and `WatcherEnd` are one locked step through `FirstAdmitted`
(a `foreach` over `CanTransition`, mirroring `TrySetTimeout`), `SkipEnd` goes
through the same operator with its one pair, `httpWant`/`watchWant` became
`httpFound`/`watchFound` (the status each locked attempt found), and a ninth
rule `DeadlineEndsOpenTask` states the new promise. The replay compiles again
(`SetWaitingForUser(task, null)`) and gained
`TestVerify_Sequential_TimeoutOutcomeChosenUnderLock_StartedTaskStillEnds`
(the hook starts the task in the window: timeout / unknown, id kept, progress
then failed, the later completion is a late outcome; pending → not_started,
id released; waiting → left alone) and
`TestVerify_Concurrent_StartVsDeadline_TheDeadlineEndsAStartedTask` (20000
gated trials of `SetRunning` vs the real `ArmDeadline`, 0 ms and 1 ms budgets,
both orders required, every trial must end timeout). Re-ran both halves on
`b1e0496`: **exit 0** — replay fourteen of fourteen PASS, TLC **7914 states**
(was 18706; the two decide steps and their states are gone), **all nine rules
and `NoDeadlock` hold**. Both drills: with the watcher scratch-put back into
the decide/end shape, TLC reaches 23346 states and `DeadlineEndsOpenTask`
breaks in three steps (watcher reads pending → Revit writes running → watcher
takes the lock, every pair refused, task still running) while the other eight
rules hold; with `SetTimeout` scratch-edited to read the status outside the
lock again, exactly the two new tests fail (`Expected: Timeout, Actual:
Running`; 23 of 20000 trials `status=running outcome=none request_id=req-…
result=none tcs=none wire=[progress]`) and the other twelve pass. Both edits
were reversed and `git status -- bridge` verified clean before the final green
run. The other changes in the window touch no guarded write: PR #417 gave
`SetWaitingForUser` a `DecisionRecord?` carried on the waiting event (payload
only; the dialog hold now raises the decision before it parks,
CliBridgeStateManager.cs:228-231), PR #410/#413/#414 touched the decision
window, the batch envelope and `DialogScreenshot`, and the csproj gained seven
links, none of the replay's.

Previous sync `89945b9` (main tip, 2026-12-22; PRs #377/#378, the command
contract, merged after the previous sync). Re-synced there on 2026-12-22 for
C2m through `/maintain-formal-verification-skill`. The covered files
(`Tasks/`, `Operations/`, `Transport/`, `Hosting/`, `OperationLedger`,
`WriteReceiptCapture`, the replay's `.csproj` links) are **unchanged** from
`357cd72` except `RevitCliBridge.Tests.csproj` (+3 lines: the C2 case-file
`contracts/param-validation.json` link) — no guarded write moved. What
changed is a caller's value set: since PR #378 a command the ROUTER refused
before `Execute` (unknown command, invalid parameter, unsupported dry-run,
invalid units, no document, read-only) answers its error body with
`outcome: "not_started"`, and `CliCommandHandler.cs:46-48` passes
`OutcomeOf(resultJson).ToTaskOutcome()` to `SetFailed` — so the Revit
thread's failure kind set grew from {unknown, rolled_back} to {unknown,
rolled_back, **not_started**}. The table row
`(Failed, RolledBack or NotStarted or Applied or Unknown) => true`
(TaskStateMachine.cs:45-46) already admitted the pair, and the model's
`OutcomeMatchesStatus` invariant already allowed it — what was missing was
coverage: no model action ever produced it and no replay test drove it. The
model's `RevitFinishes` now draws `failKind` from the three kinds
(TaskLifecycle.tla, with the C2 evidence comment), and the replay gained
`TestVerify_Sequential_Refusal_FailedCarriesNotStarted` (a running task's
refusal ends failed/not_started and KEEPS its request id — the release
lives only in the pending-timeout path, so a resend reads the failed
snapshot and the client plans fix_input; a refusal after a running timeout
wins is a late outcome carrying not_started; a second refusal after any
terminal write is refused). Re-ran both halves on `89945b9`: baseline
(all-green before the edit, matching the `357cd72` record), then **exit 0**
— replay twelve of twelve PASS, TLC 18706 states (trunk 14674; P2m wall
time sub-2 s on both, well under twice trunk's and the runner budget),
**all eight rules and `NoDeadlock` hold**. The mutation drill confirmed the
new coverage can still fail: with `(Failed, NotStarted)` scratch-removed
from the code's table row, ONLY the new test fails — the refusal no longer
ends the task (`Expected: Failed, Actual: Running`); the scratch edit was
reversed and `git status -- bridge` verified clean before the final green
run. Open issue #371 (SetTimeout picks the outcome outside the task lock)
was unchanged by those PRs; it landed as PR #416, and the `b1e0496` sync
above is the pass it asked for.

Previous sync `357cd72` (main tip, 2026-12-21; PRs #365-#370 merged after the
previous sync). Re-synced there on 2026-12-21 under
`/maintain-formal-verification-skill`. The change that matters is PR #365
(commit `3706856`): **the open finding `SkipEndsOnlyPending` is FIXED in the
code** — `TaskRegistry.Skip` no longer reads the status outside the lock and
no longer routes through `SetTimeout`'s second read; it hands the task to
`TaskStateMachine.SkipPending`, which calls the new private `EndAsTimeout`
with the outcome fixed to `not_started`, so the only status check is the
table row inside `TrySetStatus` under the task's lock
(TaskStateMachine.cs:163-172, the doc comment is the promise's evidence,
backed by commit `3706856` "take the skip transition from pending only
under the task lock" and `bridge/RevitCliBridge.Tests/TaskSkipTests.cs`'s
20000-trial race). The model's skip writer was reshaped from the two-read
`SkipDecide`/`SkipWant`/`SkipEnd` chain into one locked `SkipEnd` action
with the outcome constant `not_started`; the `skipWant` variable is gone.
The replay gained `TestVerify_Concurrent_StartVsSkip_TheSkipNeverEndsAStartedTask`
(20000 gated trials of `SetRunning` vs `SkipPending` on the real
`TaskStateMachine`, which needs no Revit type). PR #369 removed the SSE
handler's own `SetTimeout`/second deadline entirely — the model's folded
`http` writer is now the JSON path only (`CliHttpServer.cs:484-495`), its
anchors rebased; no rule reads the difference. The other churn (PR #367
auth gates, PR #366 body decoding, line moves in `CliBridgeStateManager`)
touches no guarded write. Re-ran both halves on `357cd72`: **exit 0** —
replay eleven of eleven PASS (the new skip race included, both orders
observed), TLC 14674 states, **all eight rules and `NoDeadlock` hold** —
the first all-green run of this check. The mutation drill confirmed the
updated check can still fail: with `SkipPending` scratch-edited to pass
`unknown` instead of `not_started`, the new replay test fails 19799/20000
with `status=timeout outcome=unknown wire=[progress,failed]` — the exact
old finding's signature.

Previous sync `1f4d745` (main tip, 2026-12-19; the u4 dialog ladder landed
through `710d601`, u3 host state is PR #338, u5 decisions PR #340 `6d3b474`,
u6 client PR #343 `2dbd3b5`). Re-synced there on 2026-12-19 under
`/maintain-formal-verification-skill` for the four waves that landed after
the previous sync: the verified core — `TaskStateMachine.cs`, `TaskInfo.cs`,
`TaskStatus.cs`, `OperationLine.cs`, `OperationLedger.cs`,
`WriteReceiptCapture.cs` and the `Submit`/`Skip`/`CreateTask` bodies of
`TaskRegistry.cs` — is unchanged; what changed is callers, and none of them
writes a guarded state. The dialog hold and the decision gate are the first
production callers of the park: `SetWaitingForUser` from
`DialogGate.HoldOpened` (CliBridgeStateManager.cs:228) and from
`DecisionGate.Authorize` (DecisionHost.cs:96), both while the command runs
on the UI thread, which is the model's park-from-running. The resume gained
the same two callers: `TaskRegistry.SetRunning` from `HoldClosed`
(CliBridgeStateManager.cs:239) and `ResumeWaiting` (TaskRegistry.cs:180-183)
from the decision gate (DecisionHost.cs:97) and from `OnDialogGone`
(CliBridgeStateManager.cs:343). `CliCommandHandler.Execute` enters the
dialog gate around the command (:44, cleared in the finally at :63-66) — no
guarded write. `SseExecuteHandler` gained pre-queue refusals (400 for bad
`dialog_answers`, 400 for a bad fingerprint, 409 `RefusedWhileWaiting`,
:79-100) that answer before any task exists, so they sit outside `Init`
with the other refusals; its accepted frame gained `queue_position` (:144)
and its heartbeats host facts — payloads no rule reads. The action-table
anchors below were rebased onto `1f4d745`. Both halves re-ran on `1f4d745`
with the recorded result: replay ten of ten PASS, TLC 46006 states,
`SkipEndsOnlyPending` still the only rule broken — the finding is unchanged
and still open.

Previous sync `0de1e03` (main, 2026-12-18, PR #336's merge; PR #333 merged
at `029b802`, PR #332 at `65a9d07`). Re-synced there on 2026-12-19 for PR
#336 (commits `b2ec8ab`, `fd260c9`, `c6cb929`, `5f8bb0a`, `5c504e4`,
`a75dc72`): every transition writes a ledger line inside
`TaskInfo.TrySetStatus`, under the lock, after the legal pair is written and
before the frame is broadcast (`TaskInfo.Ledger?.RecordTransition`); a
transition line that cannot be written is logged and the task still reports,
only the arrival line refuses a task (`LedgerWriteException`, nothing is
created); `TaskRegistry.Submit` reserves the request id and creates the task
under one lock; `TaskRegistry.Skip` ends a pending task through `SetTimeout`
with a skipped-by-the-client result and is called by
`POST /api/task/{id}/skip` and by the SSE handler when the accepted frame
cannot be written. The model gained the ledger (`ledger`), the skip writer
(`skipPc`, `skipWant`, seven actions), a late-outcome ledger line in the
refused `RevitEnd`, and two rules (`SkipEndsOnlyPending`,
`TransitionOnDiskFirst`); the replay grew from nine tests to ten. **The
check fails on `0de1e03`: `SkipEndsOnlyPending` breaks** (section
"Findings"), the other seven rules and `NoDeadlock` hold over 46006 states,
and the ten replay tests pass. Two new breaks were proven the same day
(section "Can the check still fail?").

Earlier sync `029b802` (2026-12-18, for PR #332 commits `f33bdbf`, `e720f77`,
`644ec11` and PR #333 commits `37bb87b`, `b83105e`, `6759acc`): the status set grew
`waiting_for_user` and `lost`, every task carries an `outcome`, the legal pairs moved
into one table (`TaskStateMachine.CanTransition`), `SetTimeout` answers `not_started`
from pending and `unknown` from running and is refused from `waiting_for_user`, a
pending timeout and the dequeue loop's skip release the request id, and the SSE handler
writes no second terminal frame. Nine replay tests, TLC 4810 states, all six rules
holding, three breaks proven. The old replay did not compile on that code (API drift,
`SetFailed` takes an outcome), so the pass before it was on a stale description.
Earlier: `7830e51` (2026-12-16, four tests, 144 states), `b9df176` (PR #314 added the
deadline watcher), regenerated against `667e5e9` (PR #115, 2026-11-24); paths re-based
2026-12-06 onto `6aababd` (PR #173).

## What is verified

The bridge runs one task per command. Six writers can end it: the Revit main thread
(`CliCommandHandler.Execute` → `TaskStateMachine.SetRunning` → `CommandRouter.Execute`
→ `SetCompleted` or `SetFailed`), the SSE HTTP thread when its wait times out
(`SseExecuteHandler.HandleAsync` → `TaskStateMachine.SetTimeout`), the JSON HTTP thread
(`CliHttpServer.HandleExecuteRequestAsync` → `SetTimeout`), the task-owned deadline
watcher (`TaskInfo.ArmDeadline` → `SetTimeout`, PR #314), which covers `async`/`--no-wait`
submissions that leave no HTTP thread waiting, the client's skip (`TaskRegistry.Skip` →
`SetTimeout`, PR #336), reached from `POST /api/task/{id}/skip` and from the SSE handler
when the accepted frame cannot be written, and the lost marking (`TaskStateMachine.SetLost`,
PR #333), which still has no caller on a live task. The promise the code makes
(TaskStateMachine.cs:9-12): *"`CanTransition` is the one table of legal moves and of
the outcome each terminal status carries. Terminal states are final: the first terminal
transition wins and later transitions are ignored, so a timed-out task cannot flip back
to completed."* The table's own words (TaskStateMachine.cs:28-38): *"Timeout means not
started while the task is still pending and unknown once it runs, and never ends a task
that waits for a user. Lost means unknown."* Two promises joined in PR #336. Commit
`fd260c9`: *"The ledger line now rides inside TaskInfo.TrySetStatus, after the legal
pair is accepted and before the frame is broadcast, so a transition the task reports is
on disk first and a refused transition writes nothing."* Commit `5f8bb0a` and the doc
comment at TaskRegistry.cs:47-48: *"409 for one that already started, because nothing in
the bridge can stop a running call"* / *"Returns false when the task is missing or no
longer pending, because a running call cannot be stopped."* The second was the one the
code did not keep (the finding below); PR #365 (commit `3706856`) made it true by
moving the skip's only status check inside the locked `TrySetStatus` and fixing the
skip's outcome to `not_started`.

The harm when it breaks (the words of commit `6143ff2`, 2026-11-17): *"a retried
command can run twice and /api/task reports completed for a task the client saw
fail."* A command whose Revit transaction committed is reported to the user as
timed out (client exit 3), an agent retries, and the wall, pipe or sheet is
created twice. Or the client prints success while `GET /api/task/{id}` later
says timeout, and a polling agent concludes the command failed. Since PR #333: a
task parked on a person that its deadline ends loses the human's answer, and a
resend that finds a task whose id was not released reads the old snapshot instead
of running (commit `e720f77`). Since PR #336: a client that comes back after a
restart reads a ledger that lacks the line of the transition it was told, and a
client that skipped a task is answered 200 while the command runs on.

The promise is kept in one place. `TaskInfo.TrySetStatus`
(TaskInfo.cs:66-79) holds `_lock` across the `CanTransition` check (:70), the
status write and the outcome write (:71-72), the ledger line (:73,
`Ledger?.RecordTransition`) and the SSE broadcast (:74), so two threads cannot both
pass the check, no poller can see a terminal status without its outcome, the line is on
disk before any frame or reader can see the status, and no later frame can overtake the
one the winner sends. The same lock completes `DeadlineCancel` on every first terminal
write (:75-76), which disarms the deadline watcher atomically with the win. `Status`
and `Outcome` have no setter (TaskInfo.cs:52-56, :130-137). `SetRunning` returns
false when the transition is refused and `CliCommandHandler.Execute` skips the
command (CliCommandHandler.cs:31-39). A losing Revit-side end records
`late_outcome` (TaskStateMachine.cs:117-120 / :139-142 → `SetLateOutcome`,
TaskInfo.cs:189-201) and, only for a timed-out task, its own ledger line
(TaskInfo.cs:196-197), a documented second record that no invariant reads beyond the
request id. Since PR #416 `SetTimeout` takes the lock once and never reads the status
outside it: `EndAsTimeout` (TaskStateMachine.cs:179-191) calls `TaskInfo.TrySetTimeout`
(TaskInfo.cs:89-99), which under `_lock` tries `(Timeout, NotStarted)` then
`(Timeout, Unknown)` through `TrySetStatus` and applies the first the table admits from
the status it finds there. A pending task therefore answers not started, a running task
unknown, a task the Revit thread started after the deadline fired still ends (as
unknown), and a waiting task is left alone with both pairs refused.
A pending timeout releases the request id after the locked write
(EndAsTimeout, :188), and the dequeue loop's skip releases it under the late-outcome lock
(`SetSkipped`, :218-223 → TaskInfo.cs:198). The client's skip has NO read outside the
lock since PR #365: `TaskRegistry.Skip` (:52-55) hands the task to
`TaskStateMachine.SkipPending` (:176-177), which calls `EndAsTimeout` with the outcome
fixed to `not_started`, so the table row `(Timeout, NotStarted) => from == Pending`
inside the locked `TrySetStatus` is the only check — a task that started in between
refuses the write and the skip answers 409.
`OperationLedger.RecordTransition`
(OperationLedger.cs:89-101) swallows an `IOException` or `TimeoutException` of the
transition line and logs it: *"The command already ran, so a failed write is logged and
the task still reports. Only the arrival line refuses the task."* The arrival line is
written before the task exists (TaskRegistry.cs:68, before :85) and its failure throws
(TaskRegistry.cs:70-73), so a refused task is never created, queued or run; both handlers
answer and return (CliHttpServer.cs:439, SseExecuteHandler.cs:125).
`OutcomeSignal` treats `lost` as terminal (:233-239).

Nine rules, each in one sentence:

| Rule (TLC name) | Reader's sentence |
|---|---|
| `FirstTerminalWins` (invariant) | Once a task has ended, its status, its outcome, its result and what the waiting client is handed all belong to that first outcome (or are still being written by it); a timeout writer's outcome is the first pair the table admits from the status its locked attempt found. |
| `OneOutcomeOnTheWire` (invariant) | The end-of-task frames on the client's event stream all say the same thing. |
| `OneTerminalFrame` (invariant) | The client's event stream carries exactly one end-of-task frame. |
| `OutcomeMatchesStatus` (invariant) | A task has an outcome exactly when it has ended, and it is the one the table pairs with that status. |
| `DeadlineDoesNotEndWaiting` (invariant) | While a task is parked on a person, neither the HTTP thread's timeout, the deadline watcher nor a skip has ended it. |
| `DeadlineEndsOpenTask` (invariant) | A deadline that fires ends every open task it finds: once the watcher has taken its locked attempt, it ended the task or found it waiting for a user. Held since PR #416; before it a task that started as the deadline fired was left running with no deadline. |
| `RequestIdReleased` (invariant) | A task that timed out before it started no longer holds its request id once its writer has returned; every other task keeps it. |
| `SkipEndsOnlyPending` (invariant) | A skip ends a task only as not started; a task that has started is never ended by a skip. Fixed in the code by PR #365; held on `357cd72`. |
| `TransitionOnDiskFirst` (invariant) | The status and outcome the task shows are on disk in the ledger, written in the same locked step that set them, before the frame that announces them; a refused transition adds no line. |

Tool: **TLA+ / TLC** (tla2tools 1.7.4, Java 25) through the `statechart` skill's runner. The
question is whether six writers can interleave into a torn task record, which is a
model-checker question. No SMT verifier runs on C#; the model is therefore paired with a C#
replay that runs the real `TaskStateMachine` (linked into `RevitCliBridge.Tests`) from two
threads and asserts the same rules.

## Expected result at the sync commit

The check **passes** (`b1e0496`):

- `run.ps1` exits **0**.
- `replay.txt`: all fourteen tests PASS — `TestVerify_Sequential_FirstTerminalWins`,
  `TestVerify_Sequential_Refusal_FailedCarriesNotStarted`,
  `TestVerify_PendingTimeout_ReleasesRequestId_RunningTimeout_KeepsIt`,
  `TestVerify_Sequential_TimeoutOutcomeChosenUnderLock_StartedTaskStillEnds`,
  `TestVerify_Sequential_WaitingTask_SurvivesItsDeadline_And_LostEndsIt`,
  `TestVerify_Sequential_LedgerLineIsOnDiskBeforeTheFrame_AFailingLedgerStillReports`,
  `TestVerify_Concurrent_CompletionVsTimeout_KeepFirstTerminal`,
  `TestVerify_Concurrent_StartVsTimeout_TimedOutTaskStaysEnded`,
  `TestVerify_Concurrent_StartVsSkip_TheSkipNeverEndsAStartedTask`,
  `TestVerify_Concurrent_DeadlineWatcherVsCompletion_KeepFirstTerminal`,
  `TestVerify_Concurrent_StartVsDeadline_TheDeadlineEndsAStartedTask`,
  `TestVerify_Concurrent_WaitingVsDeadline_TheDeadlineNeverEndsAWaitingTask`,
  `TestVerify_Concurrent_LostVsCompletion_KeepOneTerminalOutcome`,
  `TestVerify_Concurrent_LostVsDeadline_KeepOneTerminalOutcome` (the eight
  concurrent tests run 20000 gated two-thread trials each, zero torn; the skip
  race and the four watcher races require both orders to occur, the watcher
  races alternating 0 ms and 1 ms budgets).
- TLC: 7914 states, **all nine rules and `NoDeadlock` hold**. That is above the
  chart budget of 500, so the runner writes no `chart.mmd`.

Anything else is news: a rule breaking (a guard was removed or a new writer
reaches a guarded state), or a sequential test
failing alone (a guard was removed), is a finding to walk against the action table;
`INCONCLUSIVE` in `replay.txt` (exit 2) means the machine could not overlap the two
threads or produced one order only (one core, or fully loaded) — rerun on an idle
machine with two or more cores; exit 2 for any other reason is drift.

## Findings

### `DeadlineEndsOpenTask` — a deadline that fired as a task started was dropped (issue #371, FIXED by PR #416 / commit `ae9275e`)

**Closed 2026-12-28.** `SetTimeout` no longer reads the status before the lock.
It hands both outcomes to `EndAsTimeout` (TaskStateMachine.cs:165), which calls
`TaskInfo.TrySetTimeout` (TaskInfo.cs:89-99): under one `lock`, a `foreach` over
`TrySetStatus(Timeout, …, outcome)` applies the first pair the table admits from
the status found there, so the Revit thread starting the task in the window
changes the answer from `not_started` to `unknown` instead of refusing it.
Evidence: the CHANGELOG entry ("A deadline that fires as a task starts is no
longer dropped ... kept running with no deadline"), `bridge/docs/components.md`
("the task still ends, as `unknown`"), the doc comment on `SetTimeout`, and
`SetTimeout_TaskStartedAfterTheDeadlineFired_EndsTimeoutUnknownAndKeepsTheRequestId`
in `bridge/RevitCliBridge.Tests/TaskStateMachineTests.cs`, which drives the
window through `TaskInfo.BeforeTimeoutAttempt`. The model was reshaped to the
one-step `WatcherEnd` and `HttpEnd` and gained the ninth rule; the replay gained
the hook test and the start-versus-deadline race; both halves pass (see
"Expected result"). Both drills re-broke it: the pre-#416 model shape breaks
`DeadlineEndsOpenTask` in three steps, and the pre-#416 `SetTimeout` fails
exactly the two new replay tests (`Expected: Timeout, Actual: Running`; 23 of
20000 trials `status=running outcome=none request_id=req-… result=none
tcs=none wire=[progress]`).

The historical path, in the code's words, each step a line at `89945b9`:

1. The task's deadline elapsed; `ArmDeadline`'s `Task.Run` saw `Task.Delay`
   win `Task.WhenAny` and called `TaskStateMachine.SetTimeout`
   (TaskInfo.cs:238-248 at `89945b9`).
2. `SetTimeout` read `task.Status` outside the lock, found `Pending`, and chose
   `TaskOutcome.NotStarted` (TaskStateMachine.cs:159 at `89945b9`).
3. The Revit thread dequeued the command and `SetRunning` → `TrySetStatus(Running)`
   wrote `running` under `_lock`; the command started.
4. `EndAsTimeout` → `TrySetStatus(Timeout, "failed", …, NotStarted)` took the lock;
   the table row `(Timeout, NotStarted) => from == Pending` refused it because the
   status was now `Running`, so nothing was written, the watcher returned, and
   the task kept running with no deadline.

Every step could happen: the first read and the lock were two acquisitions with
the Revit thread between them. Harm was the CHANGELOG's: a task that started as
its deadline fired ran on with nothing left to end it, so a hung command stayed
`running` for good and an `async` submission, which leaves no HTTP thread
waiting, never got an end frame. The window is microseconds; the replay's race
hit it 23 times in 20000 trials on the pre-#416 code, and the product test
pins it with the hook.

### `SkipEndsOnlyPending` — a skip ends a running command as timed out (commit `5f8bb0a`, FIXED by PR #365 / commit `3706856`)

**Closed 2026-12-21.** The fix is exactly the shape the finding asked for: the skip's
expected outcome now rides into the locked check. `TaskRegistry.Skip` (:52-55) calls
`TaskStateMachine.SkipPending`, which calls `EndAsTimeout` with the outcome fixed to
`not_started` (TaskStateMachine.cs:163-172); the table row
`(Timeout, NotStarted) => from == Pending` refuses the write inside `TrySetStatus`
under the task's lock, so a task that started in between is never ended by a skip —
`Skip` returns false and the route answers 409. Evidence: the doc comment on
`SkipPending` ("The check and the transition are one step under the task lock, because
the transition table admits timeout with not started from pending alone"), commit
`3706856` "fix(tasks): take the skip transition from pending only under the task
lock", and `bridge/RevitCliBridge.Tests/TaskSkipTests.cs` (a 20000-trial race pinned
in the product suite). The model was reshaped to the one-step skip (the `skipWant`
variable and the two unlocked reads are gone) and the replay gained the
skip-vs-start race; both halves now pass (see "Expected result"). The mutation drill
re-broke the code (`SkipPending` passing `unknown`) and the new replay test failed
19799/20000 with `status=timeout outcome=unknown wire=[progress,failed]` — the same
signature as below, so the updated check still watches the right thing.

The historical path, in the code's words, each step a line at `1f4d745`:

1. `POST /api/task/{id}/skip` → `TaskRegistry.Skip` read `task.Status` and found it
   `Pending` (TaskRegistry.cs:55 at `1f4d745`), so it did not return false.
2. The Revit thread dequeued the command and `TaskRegistry.SetRunning` →
   `TaskInfo.TrySetStatus(Running)` wrote `running` under `_lock`
   (CliCommandHandler.cs:31 → TaskStateMachine.cs:67 → TaskInfo.cs:70-74); the command
   started.
3. `Skip` called `SetTimeout` (TaskRegistry.cs:56), which read the status again outside
   the lock: it was no longer pending, so `outcome = Unknown` (TaskStateMachine.cs:159).
4. `TrySetStatus(Timeout, "failed", …, Unknown)` took the lock; the table row
   `(Timeout, Unknown) => from == Running` (TaskStateMachine.cs:48) allowed it, so the
   task was written `timeout` / `unknown`, the failed frame went out, the watcher was
   disarmed (TaskInfo.cs:70-76), `Skip` returned true (TaskRegistry.cs:57) and the route
   answered 200 (CliHttpServer.cs:547 at `1f4d745`).

Every step could happen: the first read and the second were two lock acquisitions with the
Revit thread between them. A scratch race on the real `TaskStateMachine` (50 000
two-thread trials, thread A `SetRunning`, thread B the two lines of `Skip`) hit it 452
times with the skip's check passed and the task ended `timeout` / `unknown`; in 3582
trials the skip won first with `not_started` and in 42288 the skip's `SetTimeout` was
refused because the status moved after its read, which is the no-op the model already
allowed. The window was the microseconds between TaskRegistry.cs:55 and the lock at
TaskInfo.cs:68.

Harm was: a client that skipped a task was answered 200 while its command ran and could change
the model; the task read `timeout` / `unknown` instead of `not_started`, the ledger
held a timeout line, and the completion survived only as a late outcome.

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

Before the 2026-12-19 sync the model knew four writers and no disk. On `0de1e03` the
old check still passed (nine tests, 4810 states): it described code that no longer
existed, because the skip writer and the ledger were outside it. The pass was on a stale
description; the re-sync is what found the skip finding.

Before the 2026-12-29 sync the model had both timeout writers read the status
outside the lock and pick one outcome from it, as the code did until PR #416. On
`b1e0496` the eight rules still held over 18706 states on that stale description,
and no rule covered the window the read left open; the replay was the half that
noticed, by refusing to compile. The re-sync is what gave the window a rule.

## Run

From the repo root (one command):

```powershell
pwsh -NoProfile -File .trae\skills\verify-revit-cli-bridge-task-lifecycle\run.ps1
```

Exit code: `0` both halves hold on the model and on the real code; `1` a rule is broken (read
`replay.txt` and `chart\report.md` to see which); `2` the check could not run (the line after `COULD NOT RUN:` says
why, including a replay that no longer compiles against the bridge: API drift). Evidence
lands in `dist\verify-evidence\bridge-task-lifecycle-<stamp>\` (`replay.txt`,
`statechart.txt`, `chart\`), which is gitignored. Pass `-Stamp <name>` to name the folder,
`-SkipReplay` / `-SkipModel` to run one half.

Prerequisites:

- The .NET SDK (`dotnet`; 10.0.301 was used) on Windows: the test project targets net48 and
  builds the real `TaskStatus.cs`, `TaskInfo.cs`, `TaskStateMachine.cs`, `OperationLine.cs`,
  `OperationLedger.cs`, `WriteReceipt.cs` and `WriteReceiptCapture.cs` as linked files
  (PR #336 added the last four). `TaskRegistry.cs` is not linked: it needs the Revit
  `ExternalEvent` type, so `Submit`, `Skip` and `CreateTask` cannot be replayed.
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
  virtualised, before it writes the report. The runner renames its temp folder to the output
  folder, so the output folder must not exist beforehand.
- A model change that lets a loop append to `stream` without a bound (such as park and
  resume repeated) makes TLC explore until the runner's 100000-state bound, for minutes.
  Keep every loop bounded; the shipped model parks at most once and skips at most once.

What `run.ps1` does, in order: copies `replay\TaskLifecycleReplayTests.cs` into
`bridge\RevitCliBridge.Tests\`, runs `dotnet test --filter TestVerify_`, deletes the copy and
fails with exit 2 if the replay left `bridge` dirtier than it found it (a scratch edit that was
already there is left alone, so a drill can run through this command); then runs `statechart` on
`TaskLifecycle.tla` with `view.ts` and writes `chart\` (`report.md`, `chart.mmd` when the
model fits the budget or a rule breaks, `tlc.out`).

## Read the result

1. **Replay (real code).** `replay.txt` is a plain `dotnet test` transcript with fourteen tests.
   - The six sequential tests call the transitions one after another and check the whole
     record (status, `Outcome`, `ResultJson`, `RequestId`, the TCS result, the frames, and
     since PR #336 the ledger line read inside the frame callback). They assert what
     `TaskStateMachineTests`, `TaskOutcomeTests` and `TaskLedgerHookTests` already
     assert, so they fail only when a guard is gone or the ledger line moved after the frame.
   - The eight `TestVerify_Concurrent_*` tests release two threads on the same clock tick, one
     per writer, 20000 times, and fail when any trial ends with a record whose parts disagree.
     The message prints up to five torn records as
     `status=.. outcome=.. request_id=.. result=.. tcs=.. wire=[..]` — read them as the TLC
     states below. The harness aligns the two calls to within one clock tick; in production
     the threads are milliseconds apart, so the trial count proves the torn states are
     reachable, not how often they happen. Four races use the real `ArmDeadline` watcher
     and fail INCONCLUSIVE when only one order occurred. The concurrent tasks carry no
     ledger: 20000 file flushes per trial set would take minutes; the ledger order is the
     sequential test's.
   - `tcs=` is what the sync JSON client (`CliHttpServer.cs:491`) and the SSE client's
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
status: revit/http/watcher/skip/lost), `outcome` (what the Revit handler returned: ok or fail)
and `failKind` (the outcome a failure carries: unknown, rolled back, or — since the
`89945b9` sync — not_started for a router refusal, three of the caller's four
choices), `requestId` (held or released), `parked` (never/parked/resumed), `revitPc`,
`httpPc`, `watchPc`, `lostPc`, `skipPc` (each writer's program counter), `httpFound` and
`watchFound` (the status each timeout writer's locked attempt found under the lock, since
the `b1e0496` sync; the old `httpWant`/`watchWant` were the outcome chosen from an
unlocked read, and `skipWant` died with the 2026-12-21 sync),
`stream` (the frames sent, in order) and `ledger` (the lines on disk, in order, each the
status and outcome the line carries). `CanTransition` in the model is the code's table, row
for row, and `FirstAdmitted(from, attempts)` is `TaskInfo.TrySetTimeout`: the first pair
in `attempts` the table admits from `from`, or `None`. A transition's ledger line is part of the same action as its status write, because
the code holds `_lock` across both and the broadcast (TaskInfo.cs:68-74): no thread can
observe the status before the line is written, so a separate action would invent an
interleaving the code cannot produce.

All `File.cs:line` anchors below are at the sync commit `b1e0496` (re-anchored there
for PR #416 and PR #417; `TaskRegistry.cs`, `SseExecuteHandler.cs`,
`CliCommandHandler.cs` and the ledger files are unchanged since `357cd72`).

| Model action | Code at the sync commit |
|---|---|
| `RevitStart` — the dequeue loop reads the status. Terminal → skip the command (`exit`) and, through `SetSkipped`, release the request id of a timed-out task; else `status' = Running`, the "progress" frame is sent and a running line goes to disk | `CliCommandHandler.cs:16-25` (`IsTerminal` covers `lost` too; `SetSkipped` → `TaskStateMachine.cs:218-223` → `TaskInfo.cs:189-201`, the release at `:198`, no line for a skip at `:196-197`); `:27-29` sets `DocumentTitle` (not modelled); `:31-39` (`if (!TaskRegistry.SetRunning(...)) continue;`) → `TaskRegistry.cs:150-152` → `TaskStateMachine.cs:61-72` → `TaskInfo.cs:66-79`. One lock over check, status, outcome, ledger line and broadcast (`TaskInfo.cs:70-74`); `StartedAt` (`TaskStateMachine.cs:70`) is not modelled |
| `RevitWait` — `SetWaitingForUser` from running: `status' = Waiting`, the "waiting" frame is sent, a waiting line goes to disk, no outcome | `TaskStateMachine.cs:82-87` into `TaskInfo.cs:66-79`; legal from pending or running (`:44`), modelled from running only — which is where its production callers fire: the dialog hold (`DialogGate.HoldOpened`, CliBridgeStateManager.cs:231) and the decision gate (DecisionHost.cs:103), both on the UI thread during the command. Since PR #417 the frame carries the decision's public summary, a payload no rule reads |
| `RevitResume` — `SetRunning` from waiting: `status' = Running`, the "progress" frame is sent, a running line goes to disk | `TaskStateMachine.cs:61-72` (the `resumed` payload; `StartedAt` kept). Called from `HoldClosed` (CliBridgeStateManager.cs:239), `ResumeWaiting` (TaskRegistry.cs:177-180; DecisionHost.cs:104) and `OnDialogGone` (CliBridgeStateManager.cs:351-354) |
| `RevitFinishes` — the command returns ok or an error (a failure carries unknown, the warning-policy rollback, or — since PR #378 — not_started for a command the ROUTER refused before `Execute`) | `CliCommandHandler.cs:45-50` (`CommandRouter.Execute`; the dialog gate rides around the command, enter at `:44`, cleared in the finally at `:63-66`, and writes no guarded state; a failure carries `CommandResponse.OutcomeOf(resultJson).ToTaskOutcome().RefinedByReceipt(task?.Receipt)` at `:47-48`, `TaskStatus.cs:72-77`: unknown becomes applied for a committed receipt with ids, and since PR #378 the router stamps `not_started` on every refusal body, so the outcome stays inside the table), the `catch` at `:52-63` is the unknown failure |
| `RevitEnd` — one `TrySetStatus(Completed|Failed, frame, …, outcome)`: refused → keep the status, record `late_outcome` and, for a timed-out task only, its ledger line (`exit`); else `status'` and `outcomeRec'` are written together with the ledger line, `winner' = "revit"`, the end frame is sent, and the deadline watcher is disarmed (`watchPc' = "done"`) | `TaskStateMachine.cs:111-126` (`SetCompleted`, outcome applied) / `:135-148` (`SetFailed`, the caller's outcome), both into `TaskInfo.cs:66-79` (the line at `:73`); the loss path records `late_outcome` at `:117-120` / `:139-142` → `TaskInfo.cs:189-201` (the line at `:196-197`) |
| `RevitResultWrite` — `result' = outcome` | `TaskStateMachine.cs:123` / `:145` (`CompletedAt` at `:124` / `:146` is not modelled) |
| `RevitTcsWrite` — `tcs' = IF tcs = None THEN outcome ELSE tcs` | `TaskStateMachine.cs:125` / `:147` (`Tcs.TrySetResult`) |
| `HttpWakes` — the HTTP thread's wait ends (the timeout, the result, or a cancelled delay after a client disconnect) | `CliHttpServer.cs:484` (`Task.WhenAny`); the SSE path's wait ends on the result, the deadline cancel, a disconnect-cancelled delay or a heartbeat write failure (`SseExecuteHandler.cs:207,223-228`) but since PR #369 NEVER calls `SetTimeout` itself |
| `HttpEnd` — ONE locked step since PR #416: `httpFound' = status`, then the first pair in (not_started, unknown) the table admits from it is applied (`FirstAdmitted`): refused (terminal, or a waiting task) → no-op (`finalPending`), no line; else `status' = Timeout`, `outcomeRec' = ` that pair, the ledger line goes to disk, `winner' = "http"`, the "failed" frame is sent, and the watcher is disarmed. The status moved since the thread's wait ended is no longer a refusal: a task that started is ended as unknown | `SetTimeout` `TaskStateMachine.cs:161-166` → `EndAsTimeout` `:179-191` → `TaskInfo.TrySetTimeout` `TaskInfo.cs:89-99` (the `foreach` at `:93-96`, each `TrySetStatus` into `:66-79`); the table rows at `:48-49`; reached from `CliHttpServer.cs:494-497` (the JSON path; the SSE handler's own second deadline was removed by PR #369, so the folded `http` writer is the JSON path only) |
| `HttpResultWrite` — `result' = timeout` | `TaskStateMachine.cs:186` |
| `HttpIdStep` — `requestId' = IF outcomeRec = NotStarted THEN released ELSE requestId` | `TaskStateMachine.cs:188` |
| `HttpTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs` | `TaskStateMachine.cs:189` |
| `HttpReturn` — await the last frame the broadcast wrote, clear the subscribers, return; no frame | `SseExecuteHandler.cs:228` (`lastFrame` awaited after the wait); the sync path `CliHttpServer.cs:483-500` writes `Tcs.Task.Result` or the timeout error. PR #332 (`644ec11`) removed the handler's own terminal frame, so the model has no final-frame action |
| `WatcherEnd` — the watcher's ONE locked step since PR #416 (`watchPc = "armed"`, `winner = None`): `watchFound' = status`, then the first pair the table admits is applied with its ledger line (`winner' = "watcher"`), or every pair is refused (`done`, nothing written), which the table does only from `waiting_for_user`. A task the Revit thread started after the deadline fired (`RevitStart` before this step) is found `running` and ends as unknown | `TaskInfo.cs:264-273` (`ArmDeadline`: `Task.Delay(budget)` vs `DeadlineCancel.Task`, then `SetTimeout`); armed right after `Submit` at `SseExecuteHandler.cs:158` and `CliHttpServer.cs:448-450`. `SetTimeout` `TaskStateMachine.cs:161-166` (the `BeforeTimeoutAttempt` hook at `:164` is a test seam, null in production) → the same `EndAsTimeout`/`TrySetTimeout` as `HttpEnd`. Enabled only while `winner = None`: the disarm at `TaskInfo.cs:75-76` fires inside the winning transition's lock, and a watcher whose `WhenAny` already returned the delay reaches `SetTimeout` after a terminal write, where every pair is refused and nothing is written — a no-op the model folds into the guard |
| `WatcherResultWrite` — `result' = timeout` | `TaskStateMachine.cs:186` |
| `WatcherIdStep` — the same release as `HttpIdStep` | `TaskStateMachine.cs:188` |
| `WatcherTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs` | `TaskStateMachine.cs:189` |
| `SkipEnd` — ONE locked step since PR #365: `SkipPending` calls `EndAsTimeout` with the one attempt `not_started`, which `TrySetTimeout` hands to the table under the lock (`FirstAdmitted(status, <<NotStarted>>)`); the row `(Timeout, NotStarted) => from == Pending` admits it only from pending — won: `status' = Timeout`, `outcomeRec' = not_started`, the ledger line goes to disk, `winner' = "skip"`, the "failed" frame is sent, the watcher is disarmed; refused (no longer pending): no-op (`finalPending`), the route answers 409 | `TaskRegistry.Skip` (:52-55) → `TaskStateMachine.SkipPending` (:176-177) → `EndAsTimeout` (:179-191) → `TaskInfo.TrySetTimeout` (:89-99, its one `TrySetStatus` into `:66-79`); the route at `CliHttpServer.cs:520-547` (409 at :536-542, 200 at :546); the SSE accepted-frame failure call at `SseExecuteHandler.cs:153`. The old two-read chain (`SkipDecide` reading the status outside the lock, `SkipWant` reading it again inside `SetTimeout`) died with commit `3706856` |
| `SkipResultWrite` — `result' = the skipped-by-the-client error` (the model's timeout error) | `TaskStateMachine.cs:186`, the error from `TaskRegistry.cs:53` |
| `SkipIdStep` — the same release as `HttpIdStep` | `TaskStateMachine.cs:188` |
| `SkipTcsWrite` — `tcs' = IF tcs = None THEN timeout ELSE tcs`; then `Skip` returns true and the route answers 200 (`exit`) | `TaskStateMachine.cs:189`; `TaskRegistry.cs:54`; `CliHttpServer.cs:546` |
| `SkipReturn` — a refused skip returns false; no task change | `TaskRegistry.cs:54-55`, `CliHttpServer.cs:535-543` |
| `LostEnd` — one `TrySetStatus(Lost, "failed", …, Unknown)` from any open task with its ledger line, or a refused call (`exit`) | `TaskStateMachine.cs:199-211` into `TaskInfo.cs:66-79` (table row `:50`). No caller on a live task (PR #333: "Nothing marks a task `lost` yet"); `TaskRegistry.MarkLostOnStartup` (TaskRegistry.cs:221-239, from `MarkLostOperations`, CliBridgeStateManager.cs:369-382) appends a lost line per open operation on a fresh registry and creates no task, so it is outside the model's one-live-task bound. The model keeps `LostEnd` because it is a terminal transition in the same table |
| `LostResultWrite` — `result' = the lost error` | `TaskStateMachine.cs:208` |
| `LostTcsWrite` — `tcs' = IF tcs = None THEN the lost error ELSE tcs` | `TaskStateMachine.cs:210` |
| `Init` — `status = Pending`, the request id held, one pending line on disk | `TaskRegistry.Submit` (TaskRegistry.cs:34-41) under `SubmitLock`: `FindByRequestId` (:93-102, the live registry then `OperationLedger.RebuildTask`) answers the existing task, else `CreateTask` (:62-85) appends the arrival line (:66) before the task exists (:83) and throws `LedgerWriteException` when the line cannot be written (:68-71), so a refused task never reaches `Init` |
| `Done` — all five writers have returned (`revitPc`, `httpPc`, `lostPc`, `skipPc` = "exit", `watchPc` = "done") | the end state, so that `NoDeadlock` has a step out of it |

`TaskRegistry.cs:147-211` is the pass-through the handlers call for the other transitions.
`SseExecuteHandler.cs:71-77` and `CliHttpServer.cs:385-391` refuse
`timeout_seconds` of 0 or less (`RevitCommandInput.TimeoutSecondsError`) before any task
exists; the u4/u5 refusals (400 for bad `dialog_answers`, 400 for a bad fingerprint, 409
`RefusedWhileWaiting` — `SseExecuteHandler.cs:79-100`, `CliHttpServer.cs:394-415`) answer
before any task exists too; the queue-full answers (`SseExecuteHandler.cs:102-109`,
`CliHttpServer.cs:419-426`)
and the dedup answers (`SseExecuteHandler.cs:111-128`, `CliHttpServer.cs:428-446`) likewise
come before `CreateTask` or write no line, so a refused request never reaches `Init`.

## Bounds and assumptions

- One task, one command, six writers (the Revit thread, one HTTP thread, the deadline
  watcher, the skip, the lost marking), one dequeue. Revit's `ExternalEvent.Raise()` coalescing is not
  modelled: the command is dequeued once. The two HTTP entry paths are folded into one
  `httpPc` because both run the same wait → `SetTimeout` shape; each request has its own
  wait, and only one is modelled. The skip is called exactly once per task, at any time,
  including after the task ended (the refused path, 409); a client that never skips is that
  same refused path once the task is terminal. The park and resume of the dialog hold and
  the decision gate run on the same UI thread as the dequeue loop, so they are the model's
  `revitPc` steps; a batch's destructive decision binds to the running root task, which is
  the modelled task (its synthetic sub-task ids have no registry task and no status).
- The ledger accepts every line the model writes. A transition line that cannot be written
  is logged and the task still reports (`OperationLedger.RecordTransition`,
  OperationLedger.cs:89-101); that branch is asserted by the replay's sequential test with
  a ledger whose folder is a file, not by TLC. The arrival line's failure refuses the task
  (TaskRegistry.cs:70-73) and is outside `Init`: a refused task has no state to check.
- The skip is ONE locked step since PR #365 (TaskRegistry.Skip → SkipPending →
  EndAsTimeout with the outcome fixed to `not_started`); its only refusal happens
  inside the locked `TrySetStatus`, which is the model's `SkipEnd` else-branch. The
  old "two status reads are two actions" bound is gone with commit `3706856`; folding
  the reads was what hid the finding before, and there is nothing left to fold.
- The Revit handler's outcome is ok or fail; a failure carries `unknown`,
  `rolled_back` or `not_started` (PR #378 added the third: a router refusal
  body answers `outcome: "not_started"` and `CliCommandHandler.cs:46-48`
  passes it to `SetFailed`), three of the four outcomes the table allows, so
  that "the caller's choice" is visible (`applied` failures are the same
  shape). `RefinedByReceipt`
  (TaskStatus.cs:72-77) turns an `unknown` into `applied` inside the same set. The model
  keeps both end paths so that `SetCompleted` and `SetFailed` are each covered.
- A task parks at most once (`parked` is never/parked/resumed). The table allows parking
  from pending or running and resuming any number of times; a second park is the same
  transition and would make the model unbounded (each resume appends a frame and a line).
- The HTTP thread's wake is one step whether the timeout, the result, or a
  disconnect-cancelled delay ended the wait; a wake after the task ended takes the refused
  path, as in the code (`WhenAny` returns the TCS task and `SetTimeout` is never called, or
  `CanTransition` refuses it).
- The watcher's budget is not modelled as time: `WatcherEnd` is enabled exactly while no
  writer has won (`winner = None`). The disarm completes `DeadlineCancel` inside the
  winning transition's lock, and a watcher whose `WhenAny` already returned the delay
  reaches `SetTimeout` after a terminal write, where the table refuses every pair and
  nothing is written; the model folds that no-op into the guard. `TaskInfo.BeforeTimeoutAttempt`
  (TaskInfo.cs:246) is a test seam that runs before the lock and is null in production;
  the window it forces, the Revit thread starting the task between the deadline firing
  and the attempt, is in the model as `RevitStart` before `WatcherEnd`, where the watcher
  finds `running` and ends the task as unknown.
- The "progress 0" frame is on the wire because it is sent under the same lock as the
  `Running` write; the "waiting" frame likewise. Handler progress frames, heartbeats, and
  the `accepted` frame are not. None carries an outcome the registry does not already have.
- `StartedAt`, `CompletedAt`, `Progress`, `ProgressMessage`, `DocumentTitle`, `DryRun` and
  `Receipt` are not modelled; no rule reads them. `Receipt` is set by the Revit thread
  before the end and read inside `RecordTransition` without a lock (TaskInfo.cs:42-50);
  a timeout line written by another thread may or may not carry it.
- `late_outcome` (PRs #227/#291, with an `outcome` since PR #333) is deliberately not
  modelled beyond the request id and its ledger line: `SetLateOutcome` (TaskInfo.cs:189-201)
  and `SetSkipped` (TaskStateMachine.cs:218-223) write `LateOutcomeJson`, complete
  `LateOutcomeTcs` and, with `releaseRequestId`, clear `_requestId` under one lock; the line
  is written only when `_status == Timeout` (:194-197), so a task another writer won never
  grows one. This is a promise extension with evidence (commit `efaebe0`, PR #291's `?wait=`,
  PR #315's docs, PR #333's "Late outcomes carry an `outcome`", and commit `fd260c9`: "A
  late outcome after a timeout writes its own line with the status the command reached"),
  not drift.
- The request id release is checked once the winning writer has returned, not the instant
  the status is written: `SetTimeout` writes the status under the lock and clears the id a
  few lines later (TaskStateMachine.cs:182-188), so a dedup lookup that scans the registry
  in between can still find the task (`FindByRequestId`, TaskRegistry.cs:93-101). That
  window is microseconds and is not covered.
- `TaskRegistry.Submit` closes the old check-then-act across two requests with one
  `X-Request-Id`: the lookup and the creation run under `SubmitLock` (TaskRegistry.cs:24,
  :34-41). Two requests are outside the model's one-request bound, so TLC does not check
  it; the code is one lock over both steps. `FindByRequestId` falls back to the ledger
  (:104 → `OperationLedger.RebuildTask`, OperationLedger.cs:126-140): null for a newest
  line of `timeout` with `not_started`, so a resend of a released id runs as a new task
  (the ledger side of `RequestIdReleased`, asserted by `TaskLedgerHookTests`), lost with
  unknown for a line the ledger left open, the recorded pair for an ended one, built by
  `TaskInfo.FromLedger` (TaskInfo.cs:95-108) with no ledger, no broadcast and no write.
- `GET /api/task/{id}` (`CliHttpServer.cs:517`, `WriteTaskStatusAsync` :930+) reads
  status, outcome and result in separate locks, each after the ledger line of the status
  it reads was written; a poller can see `status: timeout` with no `result`, or a status
  without its `outcome`, for the microseconds between the writes. `FirstTerminalWins` and
  `OutcomeMatchesStatus` allow the winner's own in-progress write, so that transient is not
  a finding here and is not covered. The `?wait=N` holder (PR #291, `CliHttpServer.cs:951-954`)
  awaits `OutcomeSignal` (`TaskStateMachine.cs:233-239`) — a reader, not a writer.
  `POST /api/task/{id}/answer` (:593) folds an answer into a
  hold and writes no task status; `RefusedWhileWaiting` (:629) refuses a second execute
  while a hold or a decision is open — two concurrent requests are outside the bound above.
- The SSE subscriber attaches after `ArmDeadline` (SseExecuteHandler.cs:156 then :163), so a
  budget that elapses in between ends the task before any frame can reach the stream; the
  client then reads no terminal frame on the wire. Not covered; unchanged since PR #314.
- A restart is not modelled: `MarkLostOnStartup` (TaskRegistry.cs:221-243) and the ledger
  day files, the torn last line, the writer mutex and the flush are `OperationLedger`'s own
  (covered by `OperationLedgerTests`). An arrival line whose task was never created (a crash
  between TaskRegistry.cs:69 and :86) reads as lost with unknown after a restart, the
  conservative answer for a command that may have been queued.
- Not covered: `TaskRegistry.CreateTask` overwriting a task when a client reuses a `task_id`,
  `CleanupOldTasks` (which treats `lost` with the completed retention, TaskRegistry.cs:211-213),
  concurrent writes to one SSE `OutputStream` from the heartbeat task and the HTTP thread,
  `SetProgress` after a terminal state (no guard at `TaskStateMachine.cs:94-102`, but handlers
  call it only inside `Handle`), and `TaskRegistry.Skip` itself (not linkable into the test
  project; its two lines were copied into the scratch race of the finding). The SSE
  disconnect path still has a variant of the old bug when the client disconnects after task
  creation but before the enqueue (tracked in issue #250); since PR #314 such a task carries
  the armed watcher, since PR #333 its pending timeout releases the id, and since PR #336
  (`5f8bb0a`) the accepted-frame failure calls `Skip` on a task that is not enqueued yet,
  which is the one skip call that cannot race `SetRunning`.
- A pass covers this model and these bounds, not the whole bridge.

## Can the check still fail?

Yes. One break from the `b1e0496` sync, three from the `029b802` sync and two from the
`0de1e03` sync were proven, on
the real code for the replay and on a scratch copy of the model for TLC.

- **Put the status read back outside the lock** (`b1e0496`, 2026-12-29; the
  `DeadlineEndsOpenTask` drills). In the code, make `SetTimeout` read `task.Status`
  before the `BeforeTimeoutAttempt` hook and pass that one outcome to `EndAsTimeout`
  (the pre-#416 rule). The replay fails exactly the two PR #416 tests:
  `TestVerify_Sequential_TimeoutOutcomeChosenUnderLock_StartedTaskStillEnds` at its
  first assert (`Expected: Timeout, Actual: Running`) and
  `TestVerify_Concurrent_StartVsDeadline_TheDeadlineEndsAStartedTask`, 23 of 20000
  trials `status=running outcome=none request_id=req-… result=none tcs=none
  wire=[progress]`; the other twelve pass, because the older races complete the task
  or park it afterwards, which hides the drop. In the model, split `WatcherEnd` back
  into a `WatcherDecide` that picks the outcome from an unlocked read and a
  `WatcherEnd` that tries that one pair under the lock: TLC reaches 23346 states and
  `DeadlineEndsOpenTask` breaks in three steps — the watcher reads pending, Revit
  writes running, the watcher takes the lock and every pair is refused while the task
  stays running — while the other eight rules hold.

- **Let the deadline end a waiting task.** In `CanTransition`, change the row
  `(Timeout, Unknown) => from == Running` to also allow `WaitingForUser`. The replay fails
  two tests: the sequential waiting test (`Expected: WaitingForUser, Actual: Timeout`) and
  the waiting-versus-deadline race, 18655 of 20000 trials torn with
  `status=timeout outcome=unknown request_id=req-0 result=timeout tcs=timeout wire=[progress,waiting,failed]`.
  The same row in the model breaks `DeadlineDoesNotEndWaiting`.
- **Let a pending timeout keep its request id.** Delete `if (outcome == TaskOutcome.NotStarted)
  task.RequestId = null;` in `EndAsTimeout`. The replay fails two tests (`Expected: null`,
  `Actual: "req-p"` and `"req-2"`). A model whose `HttpIdStep` and `WatcherIdStep` keep the
  id breaks `RequestIdReleased`.
- **Delete the transition guard.** Remove the `CanTransition` line in `TaskInfo.TrySetStatus`
  (`TaskInfo.cs:70`). All replay tests fail, 20000 of 20000 trials torn with
  `status=completed outcome=applied result=completed tcs=timeout wire=[progress,failed,completed]`,
  the deadline race 10365 of 20000 with `status=timeout outcome=unknown result=timeout tcs=completed
  wire=[completed,failed]`.
- **Write the ledger line after the frame** (`0de1e03`, 2026-12-19). In `TaskInfo.TrySetStatus`,
  move `Ledger?.RecordTransition(this, target, outcome);` below `Broadcast(eventName, payload);`.
  The replay fails one test,
  `TestVerify_Sequential_LedgerLineIsOnDiskBeforeTheFrame_AFailingLedgerStillReports`, with
  `FileNotFoundException: Could not find file '<temp>\revit-cli-lifecycle-replay-…\2026-12-19.jsonl'`
  (the frame callback ran before the ledger folder existed); the other nine pass. In a
  scratch copy of the model with the ledger append split out of `RevitEnd` into an action
  after the frame, `TransitionOnDiskFirst` breaks in three steps: Revit writes running, the
  command returns ok, *Revit takes the lock: writes 'completed' (applied), sends 'completed'*
  with no line on disk.
- **Let the skip end a started task** (`357cd72`, 2026-12-21; the closed finding's
  signature, now the mutation drill): scratch-edit `SkipPending` to pass
  `TaskOutcome.Unknown` instead of `TaskOutcome.NotStarted`. The replay fails one
  test, `TestVerify_Concurrent_StartVsSkip_TheSkipNeverEndsAStartedTask`, 19799 of
  20000 trials with `status=timeout outcome=unknown request_id=req-0 result=failed
  tcs=failed wire=[progress,failed]`; the other ten pass. In the model, change
  `SkipEnd`'s fixed `NotStarted` to `TimeoutOutcome(status)` with the old
  `SkipWant` read and `SkipEndsOnlyPending` breaks again.
- **Let a refusal stop ending the task** (`89945b9`, 2026-12-22; the new
  coverage's mutation drill): scratch-remove `NotStarted` from the code's
  `(Failed, …)` table row (TaskStateMachine.cs:45-46). The replay fails ONE
  test, `TestVerify_Sequential_Refusal_FailedCarriesNotStarted`, at its first
  assert with `Expected: Failed, Actual: Running` — the router refusal no
  longer ends the task; the other eleven pass. In the model, drop
  `NotStarted` from `RevitFinishes`' `failKind` set and nothing breaks —
  the model loses the path, which is why the replay half carries the
  guarantee.
- **Let the skip's two reads see a task that started in between** (the finding the
  2026-12-21 sync closed): at `1f4d745` the shipped model already broke
  `SkipEndsOnlyPending` on the shipped code, so no edit was needed to see the path;
  the 50000-trial scratch race above was the replay half.

The shipped model on the shipped code (`b1e0496`): fourteen replay tests pass, TLC
7914 states, all nine rules and `NoDeadlock` holding.

## Does a change touch the verified code?

```powershell
# Changes since the sync commit b1e0496 (main tip, re-synced 2026-12-29).
git diff --stat b1e0496 -- bridge/RevitCliBridge/CliBridge/Tasks bridge/RevitCliBridge/CliBridge/Operations bridge/RevitCliBridge/CliBridge/WriteReceiptCapture.cs bridge/RevitCliBridge/CliBridge/Transport/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/Transport/CliHttpServer.cs bridge/RevitCliBridge/CliBridge/Models/RevitCommandInput.cs bridge/RevitCliBridge/CliBridge/Hosting/CliBridgeStateManager.cs bridge/RevitCliBridge/CliBridge/Hosting/DecisionHost.cs bridge/RevitCliBridge.Tests/RevitCliBridge.Tests.csproj

# The commits in that window, with their messages.
git log --oneline b1e0496..HEAD -- bridge/RevitCliBridge/CliBridge/Tasks bridge/RevitCliBridge/CliBridge/Operations bridge/RevitCliBridge/CliBridge/Transport/SseExecuteHandler.cs bridge/RevitCliBridge/CliBridge/Transport/CliHttpServer.cs
```

A non-empty result from the first command for `TaskStateMachine.cs`, `TaskInfo.cs`,
`TaskStatus.cs`, `TaskRegistry.cs` or `CliCommandHandler.cs` means the verification needs
another look before it can be trusted on the new commit. A new caller of `SetTimeout`,
`SetLost`, `SetWaitingForUser`, `ResumeWaiting`, or `SetRunning` from waiting (such as the
PR #336 units that skip a task, or the u4/u5 holds that park and resume) is a new writer
or a new path to a guarded state: add it to the model. The park and resume callers live in
`Hosting/CliBridgeStateManager.cs` and `Hosting/DecisionHost.cs` (and `Dialogs/` for the
hold itself); a change there moves a guarded path even though the state machine stands
still. A change to `OperationLedger.RecordTransition` or `CreateTask`'s arrival line
moves the disk side of `TransitionOnDiskFirst`: check the order against TaskInfo.cs:70-74
and TaskRegistry.cs:62-85. The `.csproj` matters because the replay compiles the real
`TaskStatus.cs`, `TaskInfo.cs`, `TaskStateMachine.cs` and the four ledger files through its
`<Compile Include>` links and `CommandResponse` through the Abstractions project reference;
if a file leaves that list, the replay compiles against a copy or not at all. A change only
to doc comments, to `StartedAt`/`CompletedAt`, to handlers, or to the receipt and document
title a line carries has no effect on the model; say so by checking against the action
table, not the commit message.

## After a change

1. Run `run.ps1` as it is and record the exit code and which rules/tests fail.
2. Diff the covered files from the sync commit and classify each hunk against the action
   table: no effect, the model no longer describes the code (a step split or merged, a branch
   added or removed, a new path to the guarded state), or the promise changed on purpose (cite
   the doc comment, test, or commit that says so).
3. Update `TaskLifecycle.tla` from the code, never from the result. Keep one indivisible step
   in the code as one action. Update the action table and the replay test to the new code.
4. Show the updated check can still fail: break the code the way the rules guard against (for
   example delete the transition check in `TaskInfo.TrySetStatus` in a scratch edit, move a
   status read back outside the lock, or split a transition back into check and write in a
   scratch copy of the model), confirm the rule or
   test breaks, then drop the break and confirm `git status -- bridge` is clean. Restore a
   scratch model edit by reversing the edit, not with `git checkout`, which would also drop
   uncommitted model changes.
5. Move the sync commit forward only after confirming the model and the replay describe the
   code at the new commit. If a rule breaks and every step of its path can happen in the code,
   write a "Findings" section with the path and the harm, and keep the check failing.
6. Put verification changes in their own PR, never mixed with product changes.

For changes that skipped this skill (merges, refactors), use `/maintain-formal-verification-skill`.

## Files

- `TaskLifecycle.tla` — the model (`Init`, `Next`, `CanTransition`, `FirstAdmitted`, the nine rules).
- `TaskLifecycle.cfg` — `SPECIFICATION Spec`, the nine invariants.
- `view.ts` — the reader's words for `statechart`: states and arrows. It hides `Done` and shows
  `result` / `tcs` only when they disagree with the status, so that the correct paths read as
  one state per step, and it labels each writer's program counter. The rules are checked on all
  of them.
- `replay/TaskLifecycleReplayTests.cs` — the C# replay; copied into the test project by
  `run.ps1`, never committed there. `bridge/RevitCliBridge.Tests/TaskLifecycleRaceTests.cs` is
  the committed cousin of the same harness (PR #115, extended by PR #333), so the fix is
  guarded for developers who never run the skill; it races waiting, lost and the deadline
  with its own predicate per pair but does not check the request id.
  `bridge/RevitCliBridge.Tests/TaskLedgerHookTests.cs` (PR #336) is the committed cousin for
  the ledger: the line before the frame, the refused move, the late completion, the skip and
  the rebuild; the replay's fourth sequential test repeats the first three with every writer
  and adds the failing ledger.
- `run.ps1`, `bootstrap-tools.ps1` — the runner and the pinned tool installer.
