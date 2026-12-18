---------------------------- MODULE TaskLifecycle ----------------------------
EXTENDS Naturals, Sequences, FiniteSets

VARIABLES status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
          revitPc, httpPc, watchPc, lostPc, httpWant, watchWant, stream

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
  /\ httpWant = None
  /\ watchWant = None
  /\ stream = <<>>

vars == <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
          revitPc, httpPc, watchPc, lostPc, httpWant, watchWant, stream>>

RevitStart ==
  /\ revitPc = "queued"
  /\ IF status \in Terminal
       THEN /\ revitPc' = "exit"
            \* SetSkipped records the skip and releases the request id under one lock; it writes nothing for a task that is not timed out
            /\ requestId' = IF status = Timeout THEN None ELSE requestId
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked,
                           watchPc, lostPc, httpWant, watchWant, stream>>
       ELSE /\ status' = Running
            /\ revitPc' = "running"
            /\ stream' = Append(stream, "progress")
            /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                           watchPc, lostPc, httpWant, watchWant>>
  /\ UNCHANGED <<httpPc>>

RevitWait ==
  /\ revitPc = "running"
  /\ parked = "never"
  /\ CanTransition(status, Waiting, None)
  /\ status' = Waiting
  /\ parked' = "parked"
  /\ stream' = Append(stream, "waiting")
  /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, revitPc,
                 httpPc, watchPc, lostPc, httpWant, watchWant>>

RevitResume ==
  /\ revitPc = "running"
  /\ status = Waiting
  /\ status' = Running
  /\ parked' = "resumed"
  /\ stream' = Append(stream, "progress")
  /\ UNCHANGED <<result, tcs, outcome, failKind, outcomeRec, winner, requestId, revitPc,
                 httpPc, watchPc, lostPc, httpWant, watchWant>>

RevitFinishes ==
  /\ revitPc = "running"
  /\ outcome' \in {Ok, Fail}
  /\ IF outcome' = Fail THEN failKind' \in {Unknown, RolledBack} ELSE failKind' = failKind
  /\ revitPc' = "done"
  /\ UNCHANGED <<status, result, tcs, outcomeRec, winner, requestId, parked, httpPc, watchPc,
                 lostPc, httpWant, watchWant, stream>>

\* One TrySetStatus under the lock: the status and its outcome are written together, the end frame goes out, and the deadline watcher is disarmed
RevitEnd ==
  /\ revitPc = "done"
  /\ IF CanTransition(status, EndOf(outcome), RecordOf(outcome, failKind))
       THEN /\ status' = EndOf(outcome)
            /\ outcomeRec' = RecordOf(outcome, failKind)
            /\ winner' = "revit"
            /\ stream' = Append(stream, FrameOf(outcome))
            /\ revitPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, httpPc, lostPc,
                           httpWant, watchWant>>
       ELSE /\ revitPc' = "exit"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, httpPc, watchPc, lostPc, httpWant, watchWant, stream>>

RevitResultWrite ==
  /\ revitPc = "statusSet"
  /\ result' = outcome
  /\ revitPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, httpPc,
                 watchPc, lostPc, httpWant, watchWant, stream>>

RevitTcsWrite ==
  /\ revitPc = "resultSet"
  /\ tcs' = IF tcs = None THEN outcome ELSE tcs
  /\ revitPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked,
                 httpPc, watchPc, lostPc, httpWant, watchWant, stream>>

HttpWakes ==
  /\ httpPc = "waiting"
  /\ httpPc' = "woke"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, httpWant, watchWant, stream>>

\* SetTimeout reads the status before it takes the lock: not started while the task is still pending, unknown otherwise
HttpDecide ==
  /\ httpPc = "woke"
  /\ httpWant' = TimeoutOutcome(status)
  /\ httpPc' = "decided"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, watchWant, stream>>

HttpEnd ==
  /\ httpPc = "decided"
  /\ IF CanTransition(status, Timeout, httpWant)
       THEN /\ status' = Timeout
            /\ outcomeRec' = httpWant
            /\ winner' = "http"
            /\ stream' = Append(stream, "failed")
            /\ httpPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, lostPc,
                           httpWant, watchWant>>
       ELSE /\ httpPc' = "finalPending"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, watchPc, lostPc, httpWant, watchWant, stream>>

HttpResultWrite ==
  /\ httpPc = "statusSet"
  /\ result' = Tmo
  /\ httpPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 watchPc, lostPc, httpWant, watchWant, stream>>

\* A pending task answers not started and releases its request id; a running task answers unknown and keeps it
HttpIdStep ==
  /\ httpPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ httpPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 watchPc, lostPc, httpWant, watchWant, stream>>

HttpTcsWrite ==
  /\ httpPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ httpPc' = "finalPending"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 watchPc, lostPc, httpWant, watchWant, stream>>

\* The handler writes no terminal frame of its own any more: it awaits the broadcast's write and returns
HttpReturn ==
  /\ httpPc = "finalPending"
  /\ httpPc' = "exit"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked,
                 revitPc, watchPc, lostPc, httpWant, watchWant, stream>>

\* The task-owned deadline watcher (TaskInfo.ArmDeadline): it reaches SetTimeout only while no terminal transition has disarmed it
WatcherDecide ==
  /\ watchPc = "armed"
  /\ winner = None
  /\ watchWant' = TimeoutOutcome(status)
  /\ watchPc' = "decided"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, httpWant, stream>>

WatcherEnd ==
  /\ watchPc = "decided"
  /\ winner = None
  /\ IF CanTransition(status, Timeout, watchWant)
       THEN /\ status' = Timeout
            /\ outcomeRec' = watchWant
            /\ winner' = "watcher"
            /\ stream' = Append(stream, "failed")
            /\ watchPc' = "statusSet"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                           lostPc, httpWant, watchWant>>
       ELSE /\ watchPc' = "done"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, lostPc, httpWant, watchWant, stream>>

WatcherResultWrite ==
  /\ watchPc = "statusSet"
  /\ result' = Tmo
  /\ watchPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, httpWant, watchWant, stream>>

WatcherIdStep ==
  /\ watchPc = "resultSet"
  /\ requestId' = IF outcomeRec = NotStarted THEN None ELSE requestId
  /\ watchPc' = "idReleased"
  /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, parked, revitPc,
                 httpPc, lostPc, httpWant, watchWant, stream>>

WatcherTcsWrite ==
  /\ watchPc = "idReleased"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ watchPc' = "done"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, lostPc, httpWant, watchWant, stream>>

\* SetLost (no production caller yet): any open task ends lost with outcome unknown; nothing disarms it, a late call is refused
LostEnd ==
  /\ lostPc = "armed"
  /\ IF winner = None /\ CanTransition(status, Lost, Unknown)
       THEN /\ status' = Lost
            /\ outcomeRec' = Unknown
            /\ winner' = "lost"
            /\ stream' = Append(stream, "failed")
            /\ lostPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, failKind, requestId, parked, revitPc, httpPc,
                           httpWant, watchWant>>
       ELSE /\ lostPc' = "exit"
            /\ UNCHANGED <<status, result, tcs, outcome, failKind, outcomeRec, winner, requestId,
                           parked, revitPc, httpPc, watchPc, httpWant, watchWant, stream>>

LostResultWrite ==
  /\ lostPc = "statusSet"
  /\ result' = LostErr
  /\ lostPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, httpWant, watchWant, stream>>

LostTcsWrite ==
  /\ lostPc = "resultSet"
  /\ tcs' = IF tcs = None THEN LostErr ELSE tcs
  /\ lostPc' = "exit"
  /\ UNCHANGED <<status, result, outcome, failKind, outcomeRec, winner, requestId, parked, revitPc,
                 httpPc, watchPc, httpWant, watchWant, stream>>

Done ==
  /\ revitPc = "exit"
  /\ httpPc = "exit"
  /\ watchPc = "done"
  /\ lostPc = "exit"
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
  \/ Done

WriterReturned(w) == (w = "revit" /\ revitPc = "exit")
                    \/ (w = "http" /\ httpPc \in {"idReleased", "finalPending", "exit"})
                    \/ (w = "watcher" /\ watchPc \in {"idReleased", "done"})
                    \/ (w = "lost" /\ lostPc = "exit")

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

EndFrames(s) == { i \in 1..Len(s) : s[i] \in {"completed", "failed"} }

OneOutcomeOnTheWire ==
  \A i \in EndFrames(stream), j \in EndFrames(stream) :
    i =< j => stream[j] = stream[i]

\* The handler writes no second terminal frame, so a stream carries exactly one
OneTerminalFrame == Cardinality(EndFrames(stream)) =< 1

Spec == Init /\ [][Next]_vars
=============================================================================
