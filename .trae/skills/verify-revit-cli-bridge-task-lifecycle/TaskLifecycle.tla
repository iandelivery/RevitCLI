---------------------------- MODULE TaskLifecycle ----------------------------
EXTENDS Naturals, Sequences, FiniteSets

VARIABLES status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
          revitPc, httpPc, watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger

None == "none"
Pending == "pending"
Running == "running"
Waiting == "waiting_for_user"
Completed == "completed"
Failed == "failed"
Timeout == "timeout"
Lost == "lost"
Terminal == {Completed, Failed, Timeout, Lost}

Ok == "ok"
Fail == "fail"
Tmo == "timeout"
LostErr == "lost"

Applied == "applied"
RolledBack == "rolled_back"
NotStarted == "not_started"
Unknown == "unknown"

EndOf(o) == IF o = Ok THEN Completed ELSE Failed
FrameOf(o) == IF o = Ok THEN "completed" ELSE "failed"
RecordOf(o, kind) == IF o = Ok THEN Applied ELSE kind
Line(st, oc) == <<st, oc>>

\* TaskStateMachine.CanTransition: the one table of legal moves and of the
\* outcome each terminal status carries. A terminal task moves nowhere.
CanTransition(from, to, oc) ==
  ~(from \in Terminal) /\
  (    (to = Running /\ oc = None /\ from \in {Pending, Running, Waiting})
    \/ (to = Waiting /\ oc = None /\ from \in {Pending, Running})
    \/ (to = Completed /\ oc = Applied)
    \/ (to = Failed /\ oc \in {RolledBack, NotStarted, Applied, Unknown})
    \/ (to = Timeout /\ oc = NotStarted /\ from = Pending)
    \/ (to = Timeout /\ oc = Unknown /\ from = Running)
    \/ (to = Lost /\ oc = Unknown))

\* TaskInfo.TrySetTimeout: under one lock, the first pair in <attempts> the table
\* admits from the status found there (a foreach over TrySetStatus); None when the
\* table refuses every pair. SetTimeout tries not_started then unknown (PR #416),
\* SkipPending tries not_started alone.
RECURSIVE FirstAdmitted(_, _)
FirstAdmitted(from, attempts) ==
  IF attempts = <<>>
    THEN None
    ELSE IF CanTransition(from, Timeout, Head(attempts))
      THEN Head(attempts)
      ELSE FirstAdmitted(from, Tail(attempts))

TimeoutAttempts == <<NotStarted, Unknown>>

\* One skip call per task, at any time (TaskRegistry.Skip)
Init ==
  /\ status = Pending
  /\ result = None
  /\ tcs = None
  /\ outcome = None
  /\ failKind = None
  /\ outcomeRec = None
  /\ winner = None
  /\ requestId = "req"
  /\ parked = "never"
  /\ revitPc = "queued"
  /\ httpPc = "waiting"
  /\ watchPc = "armed"
  /\ lostPc = "armed"
  /\ skipPc = "called"
  /\ httpFound = None
  /\ watchFound = None
  /\ stream = <<>>
  \* TaskRegistry.CreateTask writes the arrival line before the task exists
  /\ ledger = <<Line(Pending, None)>>

vars == <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
          revitPc, httpPc, watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

RevitStart ==
  /\ revitPc = "queued"
  /\ IF status \in Terminal
       THEN /\ revitPc' = "exit"
            \* SetSkipped records the skip and releases the request id under one lock; it writes nothing to the task and nothing to the ledger
            /\ requestId' = IF status = Timeout THEN None ELSE requestId
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked,
                           watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>
       ELSE /\ status' = Running
            /\ revitPc' = "running"
            /\ stream' = Append(stream, "progress")
            /\ ledger' = Append(ledger, Line(Running, None))
            /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                           watchPc, lostPc, skipPc, httpFound, watchFound>>
  /\ UNCHANGED <<httpPc>>

RevitWait ==
  /\ revitPc = "running"
  /\ parked = "never"
  /\ CanTransition(status, Waiting, None)
  /\ status' = Waiting
  /\ parked' = "parked"
  /\ stream' = Append(stream, "waiting")
  /\ ledger' = Append(ledger, Line(Waiting, None))
  /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, revitPc,
                 httpPc, watchPc, lostPc, skipPc, httpFound, watchFound>>

RevitResume ==
  /\ revitPc = "running"
  /\ status = Waiting
  /\ status' = Running
  /\ parked' = "resumed"
  /\ stream' = Append(stream, "progress")
  /\ ledger' = Append(ledger, Line(Running, None))
  /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, revitPc,
                 httpPc, watchPc, lostPc, skipPc, httpFound, watchFound>>

RevitFinishes ==
  /\ revitPc = "running"
  /\ outcome' \in {Ok, Fail}
  \* The caller's failure kinds: a handler error carries unknown or the
  \* warning-policy rollback, and since PR #378 a command the ROUTER refused
  \* before Execute (unknown command, invalid parameter, unsupported dry-run,
  \* invalid units, no document, read-only) reaches SetFailed with not_started
  \* (CommandRouter.OutcomeOf -> ToTaskOutcome, CliCommandHandler.cs:46-48)
  /\ IF outcome' = Fail THEN failKind' \in {Unknown, RolledBack, NotStarted} ELSE failKind' = failKind
  /\ revitPc' = "done"
  /\ UNCHANGED <<status, result, tcs, outcomeRec, winner, requestId, parked, httpPc, watchPc,
                 lostPc, skipPc, httpFound, watchFound, stream, ledger>>

\* One TrySetStatus under the lock: the status and its outcome are written together, the ledger line goes to disk, the end frame goes out, and the deadline watcher is disarmed
RevitEnd ==
  /\ revitPc = "done"
  /\ IF CanTransition(status, EndOf(outcome), RecordOf(outcome, failKind))
       THEN /\ status' = EndOf(outcome)
            /\ outcomeRec' = RecordOf(outcome, failKind)
            /\ winner' = "revit"
            /\ ledger' = Append(ledger, Line(EndOf(outcome), RecordOf(outcome, failKind)))
            /\ stream' = Append(stream, FrameOf(outcome))
            /\ revitPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, httpPc, lostPc,
                           skipPc, httpFound, watchFound>>
       ELSE /\ revitPc' = "exit"
            \* SetLateOutcome writes a ledger line only for a timed-out task; a task another writer won records nothing
            /\ ledger' = IF status = Timeout THEN Append(ledger, Line(EndOf(outcome), RecordOf(outcome, failKind))) ELSE ledger
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, httpPc, watchPc, lostPc, skipPc, httpFound, watchFound, stream>>

RevitResultWrite ==
  /\ revitPc = "statusSet"
  /\ result' = outcome
  /\ revitPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, httpPc,
                 watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

RevitTcsWrite ==
  /\ revitPc = "resultSet"
  /\ tcs' = IF tcs = None THEN outcome ELSE tcs
  /\ revitPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked,
                 httpPc, watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

HttpWakes ==
  /\ httpPc = "waiting"
  /\ httpPc' = "woke"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

\* SetTimeout is ONE locked step since PR #416 (TaskStateMachine.SetTimeout →
\* EndAsTimeout(not_started, unknown) → TaskInfo.TrySetTimeout): the status is read
\* under the lock and the first pair the table admits from it is applied, so a task
\* the Revit thread started after this thread's wait ended ends as unknown. Refused
\* (terminal, or waiting for a user): no-op (finalPending), no line
HttpEnd ==
  /\ httpPc = "woke"
  /\ httpFound' = status
  /\ LET oc == FirstAdmitted(status, TimeoutAttempts) IN
       IF oc # None
         THEN /\ status' = Timeout
              /\ outcomeRec' = oc
              /\ winner' = "http"
              /\ ledger' = Append(ledger, Line(Timeout, oc))
              /\ stream' = Append(stream, "failed")
              /\ httpPc' = "statusSet"
              /\ watchPc' = "done"
              /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, lostPc,
                             skipPc, watchFound>>
         ELSE /\ httpPc' = "finalPending"
              /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                             parked, revitPc, watchPc, lostPc, skipPc, watchFound, stream, ledger>>

HttpResultWrite ==
  /\ httpPc = "statusSet"
  /\ result' = Tmo
  /\ httpPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

\* A pending task answers not started and releases its request id; a running task answers unknown and keeps it
HttpIdStep ==
  /\ httpPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ httpPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

HttpTcsWrite ==
  /\ httpPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ httpPc' = "finalPending"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

\* The handler writes no terminal frame of its own any more: it awaits the broadcast's write and returns
HttpReturn ==
  /\ httpPc = "finalPending"
  /\ httpPc' = "exit"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

\* The task-owned deadline watcher (TaskInfo.ArmDeadline → SetTimeout): it reaches its one locked
\* step only while no terminal transition has disarmed it, and like HttpEnd reads the status under
\* the lock and applies the first pair the table admits, so a task the Revit thread started after
\* the deadline fired ends as unknown instead of refusing the pair (PR #416; before it the outcome
\* was chosen outside the lock and such a task kept running with no deadline, issue #371). The
\* table refuses both pairs from a task that waits for a user alone; the watcher records the status
\* it found either way, so DeadlineEndsOpenTask can tell a refusal from a win
WatcherEnd ==
  /\ watchPc = "armed"
  /\ winner = None
  /\ watchFound' = status
  /\ LET oc == FirstAdmitted(status, TimeoutAttempts) IN
       IF oc # None
         THEN /\ status' = Timeout
              /\ outcomeRec' = oc
              /\ winner' = "watcher"
              /\ ledger' = Append(ledger, Line(Timeout, oc))
              /\ stream' = Append(stream, "failed")
              /\ watchPc' = "statusSet"
              /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                             lostPc, skipPc, httpFound>>
         ELSE /\ watchPc' = "done"
              /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                             parked, revitPc, httpPc, lostPc, skipPc, httpFound, stream, ledger>>

WatcherResultWrite ==
  /\ watchPc = "statusSet"
  /\ result' = Tmo
  /\ watchPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

WatcherIdStep ==
  /\ watchPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ watchPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 httpPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

WatcherTcsWrite ==
  /\ watchPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ watchPc' = "done"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, skipPc, httpFound, watchFound, stream, ledger>>

\* SetLost (no production caller on a live task): any open task ends lost with outcome unknown; nothing disarms it, a late call is refused
LostEnd ==
  /\ lostPc = "armed"
  /\ IF winner = None /\ CanTransition(status, Lost, Unknown)
       THEN /\ status' = Lost
            /\ outcomeRec' = Unknown
            /\ winner' = "lost"
            /\ ledger' = Append(ledger, Line(Lost, Unknown))
            /\ stream' = Append(stream, "failed")
            /\ lostPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                           skipPc, httpFound, watchFound>>
       ELSE /\ lostPc' = "exit"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, watchPc, skipPc, httpFound, watchFound, stream, ledger>>

LostResultWrite ==
  /\ lostPc = "statusSet"
  /\ result' = LostErr
  /\ lostPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, skipPc, httpFound, watchFound, stream, ledger>>

LostTcsWrite ==
  /\ lostPc = "resultSet"
  /\ tcs' = IF tcs = None THEN LostErr ELSE tcs
  /\ lostPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, skipPc, httpFound, watchFound, stream, ledger>>

\* Since PR #365 the skip is ONE locked step: TaskRegistry.Skip hands the task to
\* TaskStateMachine.SkipPending, which calls EndAsTimeout with the outcome fixed to
\* not_started; since PR #416 EndAsTimeout goes through TrySetTimeout, so the table row
\* (Timeout, NotStarted) => from == Pending is the only check, under the lock. There is
\* no status read outside the lock any more (the old SkipDecide/SkipWant pair is
\* gone with commit 3706856). A refused skip answers 409 and writes nothing.
SkipEnd ==
  /\ skipPc = "called"
  /\ LET oc == FirstAdmitted(status, <<NotStarted>>) IN
     IF oc # None
       THEN /\ status' = Timeout
            /\ outcomeRec' = oc
            /\ winner' = "skip"
            /\ ledger' = Append(ledger, Line(Timeout, oc))
            /\ stream' = Append(stream, "failed")
            /\ skipPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                           lostPc, httpFound, watchFound>>
       ELSE /\ skipPc' = "finalPending"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, watchPc, lostPc, httpFound, watchFound, stream, ledger>>

SkipResultWrite ==
  /\ skipPc = "statusSet"
  /\ result' = Tmo
  /\ skipPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, lostPc, httpFound, watchFound, stream, ledger>>

SkipIdStep ==
  /\ skipPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ skipPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 httpPc, watchPc, lostPc, httpFound, watchFound, stream, ledger>>

SkipTcsWrite ==
  /\ skipPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ skipPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, lostPc, httpFound, watchFound, stream, ledger>>

\* A refused skip (409) returns without touching the task
SkipReturn ==
  /\ skipPc = "finalPending"
  /\ skipPc' = "exit"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, httpPc, watchPc, lostPc, httpFound, watchFound, stream, ledger>>

Done ==
  /\ revitPc = "exit"
  /\ httpPc = "exit"
  /\ watchPc = "done"
  /\ lostPc = "exit"
  /\ skipPc = "exit"
  /\ UNCHANGED vars

Next ==
  \/ RevitStart
  \/ RevitWait
  \/ RevitResume
  \/ RevitFinishes
  \/ RevitEnd
  \/ RevitResultWrite
  \/ RevitTcsWrite
  \/ HttpWakes
  \/ HttpEnd
  \/ HttpResultWrite
  \/ HttpIdStep
  \/ HttpTcsWrite
  \/ HttpReturn
  \/ WatcherEnd
  \/ WatcherResultWrite
  \/ WatcherIdStep
  \/ WatcherTcsWrite
  \/ LostEnd
  \/ LostResultWrite
  \/ LostTcsWrite
  \/ SkipEnd
  \/ SkipResultWrite
  \/ SkipIdStep
  \/ SkipTcsWrite
  \/ SkipReturn
  \/ Done

WriterReturned(w) == (w = "revit" /\ revitPc = "exit")
                    \/ (w = "http" /\ httpPc \in {"idReleased", "finalPending", "exit"})
                    \/ (w = "watcher" /\ watchPc \in {"idReleased", "done"})
                    \/ (w = "lost" /\ lostPc = "exit")
                    \/ (w = "skip" /\ skipPc \in {"idReleased", "finalPending", "exit"})

\* The outcome a timeout writer recorded is the first pair the table admits from the status
\* its locked attempt found (TrySetTimeout), not one chosen before the lock
FirstTerminalWins ==
  /\ (winner = None) <=> ~(status \in Terminal)
  /\ (winner = None) => outcomeRec = None
  /\ winner = "revit" => /\ status = EndOf(outcome)
                          /\ outcomeRec = RecordOf(outcome, failKind)
                          /\ result \in {None, outcome}
                          /\ tcs \in {None, outcome}
  /\ winner = "http"    => /\ status = Timeout
                           /\ outcomeRec = FirstAdmitted(httpFound, TimeoutAttempts)
                           /\ result \in {None, Tmo}
                           /\ tcs \in {None, Tmo}
  /\ winner = "watcher" => /\ status = Timeout
                           /\ outcomeRec = FirstAdmitted(watchFound, TimeoutAttempts)
                           /\ result \in {None, Tmo}
                           /\ tcs \in {None, Tmo}
  /\ winner = "lost"    => /\ status = Lost
                           /\ outcomeRec = Unknown
                           /\ result \in {None, LostErr}
                           /\ tcs \in {None, LostErr}
  /\ winner = "skip"    => /\ status = Timeout
                           /\ outcomeRec = NotStarted
                           /\ result \in {None, Tmo}
                           /\ tcs \in {None, Tmo}

\* The status and its outcome are written under one lock, and the outcome is the one the table pairs with that status
OutcomeMatchesStatus ==
  /\ (status \in Terminal) <=> (outcomeRec # None)
  /\ status = Completed => outcomeRec = Applied
  /\ status = Failed    => outcomeRec \in {RolledBack, NotStarted, Applied, Unknown}
  /\ status = Timeout   => outcomeRec \in {NotStarted, Unknown}
  /\ status = Lost      => outcomeRec = Unknown

\* The deadline never ends a task that is parked on a person; only the Revit thread or a restart (lost) can. A task parks at most once (bound).
DeadlineDoesNotEndWaiting ==
  parked = "parked" => winner \in {None, "revit", "lost"}

\* A deadline that fires ends every open task it finds (PR #416): once the watcher has taken
\* its locked attempt, it ended the task, or found it waiting for a user, the one open status
\* the table refuses both pairs from. Before, the outcome was chosen outside the lock, so a
\* task the Revit thread started in between refused the pair and kept running with no deadline
\* (issue #371).
DeadlineEndsOpenTask ==
  watchFound # None => (winner = "watcher" \/ watchFound = Waiting)

\* A task that timed out before it started releases its request id once its writer returns, so a resend runs as a new task; every other task keeps it
RequestIdReleased ==
  /\ (status = Timeout /\ outcomeRec = NotStarted /\ (WriterReturned(winner) \/ revitPc = "exit")) => requestId = None
  /\ ~(status = Timeout /\ outcomeRec = NotStarted) => requestId = "req"

\* Only a pending task can be skipped: a skip never ends a task that has started
\* (TaskStateMachine.SkipPending's doc comment: "The check and the transition are
\* one step under the task lock ... Returns false when the task is null or no
\* longer pending, because a running call cannot be stopped")
SkipEndsOnlyPending ==
  winner = "skip" => outcomeRec = NotStarted

\* Every status the task reached is on disk in the ledger, written under the task's lock before the frame that announces it; a refused transition adds no line
TransitionOnDiskFirst ==
  \E i \in 1..Len(ledger) : ledger[i] = Line(status, outcomeRec)

EndFrames(s) == { i \in 1..Len(s) : s[i] \in {"completed", "failed"} }

OneOutcomeOnTheWire ==
  \A i \in EndFrames(stream), j \in EndFrames(stream) :
    i =< j => stream[j] = stream[i]

\* The handler writes no second terminal frame, so a stream carries exactly one
OneTerminalFrame == Cardinality(EndFrames(stream)) =< 1

Spec == Init /\ [][Next]_vars
=============================================================================
