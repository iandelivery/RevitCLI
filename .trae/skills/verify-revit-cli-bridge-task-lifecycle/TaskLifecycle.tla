---------------------------- MODULE TaskLifecycle ----------------------------
EXTENDS Naturals, Sequences, FiniteSets

VARIABLES status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
          revitPc, httpPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger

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
TimeoutOutcome(from) == IF from = Pending THEN NotStarted ELSE Unknown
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
  /\ httpWant = None
  /\ watchWant = None
  /\ skipWant = None
  /\ stream = <<>>
  \* TaskRegistry.CreateTask writes the arrival line before the task exists
  /\ ledger = <<Line(Pending, None)>>

vars == <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
          revitPc, httpPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

RevitStart ==
  /\ revitPc = "queued"
  /\ IF status \in Terminal
       THEN /\ revitPc' = "exit"
            \* SetSkipped records the skip and releases the request id under one lock; it writes nothing to the task and nothing to the ledger
            /\ requestId' = IF status = Timeout THEN None ELSE requestId
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked,
                           watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>
       ELSE /\ status' = Running
            /\ revitPc' = "running"
            /\ stream' = Append(stream, "progress")
            /\ ledger' = Append(ledger, Line(Running, None))
            /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                           watchPc, lostPc, skipPc, httpWant, watchWant, skipWant>>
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
                 httpPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant>>

RevitResume ==
  /\ revitPc = "running"
  /\ status = Waiting
  /\ status' = Running
  /\ parked' = "resumed"
  /\ stream' = Append(stream, "progress")
  /\ ledger' = Append(ledger, Line(Running, None))
  /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, revitPc,
                 httpPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant>>

RevitFinishes ==
  /\ revitPc = "running"
  /\ outcome' \in {Ok, Fail}
  /\ IF outcome' = Fail THEN failKind' \in {Unknown, RolledBack} ELSE failKind' = failKind
  /\ revitPc' = "done"
  /\ UNCHANGED <<status, result, tcs, outcomeRec, winner, requestId, parked, httpPc, watchPc,
                 lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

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
                           skipPc, httpWant, watchWant, skipWant>>
       ELSE /\ revitPc' = "exit"
            \* SetLateOutcome writes a ledger line only for a timed-out task; a task another writer won records nothing
            /\ ledger' = IF status = Timeout THEN Append(ledger, Line(EndOf(outcome), RecordOf(outcome, failKind))) ELSE ledger
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, httpPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream>>

RevitResultWrite ==
  /\ revitPc = "statusSet"
  /\ result' = outcome
  /\ revitPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, httpPc,
                 watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

RevitTcsWrite ==
  /\ revitPc = "resultSet"
  /\ tcs' = IF tcs = None THEN outcome ELSE tcs
  /\ revitPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked,
                 httpPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

HttpWakes ==
  /\ httpPc = "waiting"
  /\ httpPc' = "woke"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

\* SetTimeout reads the status before it takes the lock: not started while the task is still pending, unknown otherwise
HttpDecide ==
  /\ httpPc = "woke"
  /\ httpWant' = TimeoutOutcome(status)
  /\ httpPc' = "decided"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, skipPc, watchWant, skipWant, stream, ledger>>

HttpEnd ==
  /\ httpPc = "decided"
  /\ IF CanTransition(status, Timeout, httpWant)
       THEN /\ status' = Timeout
            /\ outcomeRec' = httpWant
            /\ winner' = "http"
            /\ ledger' = Append(ledger, Line(Timeout, httpWant))
            /\ stream' = Append(stream, "failed")
            /\ httpPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, lostPc,
                           skipPc, httpWant, watchWant, skipWant>>
       ELSE /\ httpPc' = "finalPending"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

HttpResultWrite ==
  /\ httpPc = "statusSet"
  /\ result' = Tmo
  /\ httpPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

\* A pending task answers not started and releases its request id; a running task answers unknown and keeps it
HttpIdStep ==
  /\ httpPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ httpPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

HttpTcsWrite ==
  /\ httpPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ httpPc' = "finalPending"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

\* The handler writes no terminal frame of its own any more: it awaits the broadcast's write and returns
HttpReturn ==
  /\ httpPc = "finalPending"
  /\ httpPc' = "exit"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

\* The task-owned deadline watcher (TaskInfo.ArmDeadline): it reaches SetTimeout only while no terminal transition has disarmed it
WatcherDecide ==
  /\ watchPc = "armed"
  /\ winner = None
  /\ watchWant' = TimeoutOutcome(status)
  /\ watchPc' = "decided"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, skipPc, httpWant, skipWant, stream, ledger>>

WatcherEnd ==
  /\ watchPc = "decided"
  /\ winner = None
  /\ IF CanTransition(status, Timeout, watchWant)
       THEN /\ status' = Timeout
            /\ outcomeRec' = watchWant
            /\ winner' = "watcher"
            /\ ledger' = Append(ledger, Line(Timeout, watchWant))
            /\ stream' = Append(stream, "failed")
            /\ watchPc' = "statusSet"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                           lostPc, skipPc, httpWant, watchWant, skipWant>>
       ELSE /\ watchPc' = "done"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

WatcherResultWrite ==
  /\ watchPc = "statusSet"
  /\ result' = Tmo
  /\ watchPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

WatcherIdStep ==
  /\ watchPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ watchPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 httpPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

WatcherTcsWrite ==
  /\ watchPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ watchPc' = "done"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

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
                           skipPc, httpWant, watchWant, skipWant>>
       ELSE /\ lostPc' = "exit"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, watchPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

LostResultWrite ==
  /\ lostPc = "statusSet"
  /\ result' = LostErr
  /\ lostPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

LostTcsWrite ==
  /\ lostPc = "resultSet"
  /\ tcs' = IF tcs = None THEN LostErr ELSE tcs
  /\ lostPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, skipPc, httpWant, watchWant, skipWant, stream, ledger>>

\* TaskRegistry.Skip reads the status outside the lock: a task that is not pending is refused (409) and nothing is written
SkipDecide ==
  /\ skipPc = "called"
  /\ IF status # Pending
       THEN /\ skipPc' = "exit"
       ELSE /\ skipPc' = "decided"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, httpPc, watchPc, lostPc, httpWant, watchWant, skipWant, stream, ledger>>

\* SetTimeout reads the status again before it takes the lock
SkipWant ==
  /\ skipPc = "decided"
  /\ skipWant' = TimeoutOutcome(status)
  /\ skipPc' = "wantRead"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, httpPc, watchPc, lostPc, httpWant, watchWant, stream, ledger>>

SkipEnd ==
  /\ skipPc = "wantRead"
  /\ IF CanTransition(status, Timeout, skipWant)
       THEN /\ status' = Timeout
            /\ outcomeRec' = skipWant
            /\ winner' = "skip"
            /\ ledger' = Append(ledger, Line(Timeout, skipWant))
            /\ stream' = Append(stream, "failed")
            /\ skipPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                           lostPc, httpWant, watchWant, skipWant>>
       ELSE /\ skipPc' = "finalPending"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, watchPc, lostPc, httpWant, watchWant, skipWant, stream, ledger>>

SkipResultWrite ==
  /\ skipPc = "statusSet"
  /\ result' = Tmo
  /\ skipPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, lostPc, httpWant, watchWant, skipWant, stream, ledger>>

SkipIdStep ==
  /\ skipPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ skipPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 httpPc, watchPc, lostPc, httpWant, watchWant, skipWant, stream, ledger>>

SkipTcsWrite ==
  /\ skipPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ skipPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, lostPc, httpWant, watchWant, skipWant, stream, ledger>>

\* A refused skip (409) returns without touching the task
SkipReturn ==
  /\ skipPc = "finalPending"
  /\ skipPc' = "exit"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, httpPc, watchPc, lostPc, httpWant, watchWant, skipWant, stream, ledger>>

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
  \/ HttpDecide
  \/ HttpEnd
  \/ HttpResultWrite
  \/ HttpIdStep
  \/ HttpTcsWrite
  \/ HttpReturn
  \/ WatcherDecide
  \/ WatcherEnd
  \/ WatcherResultWrite
  \/ WatcherIdStep
  \/ WatcherTcsWrite
  \/ LostEnd
  \/ LostResultWrite
  \/ LostTcsWrite
  \/ SkipDecide
  \/ SkipWant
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

FirstTerminalWins ==
  /\ (winner = None) <=> ~(status \in Terminal)
  /\ (winner = None) => outcomeRec = None
  /\ winner = "revit" => /\ status = EndOf(outcome)
                          /\ outcomeRec = RecordOf(outcome, failKind)
                          /\ result \in {None, outcome}
                          /\ tcs \in {None, outcome}
  /\ winner = "http"    => /\ status = Timeout
                           /\ outcomeRec = httpWant
                           /\ result \in {None, Tmo}
                           /\ tcs \in {None, Tmo}
  /\ winner = "watcher" => /\ status = Timeout
                           /\ outcomeRec = watchWant
                           /\ result \in {None, Tmo}
                           /\ tcs \in {None, Tmo}
  /\ winner = "lost"    => /\ status = Lost
                           /\ outcomeRec = Unknown
                           /\ result \in {None, LostErr}
                           /\ tcs \in {None, LostErr}
  /\ winner = "skip"    => /\ status = Timeout
                           /\ outcomeRec = skipWant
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

\* A task that timed out before it started releases its request id once its writer returns, so a resend runs as a new task; every other task keeps it
RequestIdReleased ==
  /\ (status = Timeout /\ outcomeRec = NotStarted /\ (WriterReturned(winner) \/ revitPc = "exit")) => requestId = None
  /\ ~(status = Timeout /\ outcomeRec = NotStarted) => requestId = "req"

\* Only a pending task can be skipped: a skip never ends a task that has started (TaskRegistry.Skip, "a running call cannot be stopped")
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
