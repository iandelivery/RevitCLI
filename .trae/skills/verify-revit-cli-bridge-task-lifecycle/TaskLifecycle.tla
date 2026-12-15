---------------------------- MODULE TaskLifecycle ----------------------------
EXTENDS Naturals, Sequences

VARIABLES status, result, tcs, winner, outcome, revitPc, httpPc, watchPc, stream

None == "none"
Pending == "pending"
Running == "running"
Completed == "completed"
Failed == "failed"
Timeout == "timeout"
Terminal == {Completed, Failed, Timeout}

Ok == "ok"
Fail == "fail"
Tmo == "timeout"

EndOf(o) == IF o = Ok THEN Completed ELSE Failed
FrameOf(o) == IF o = Ok THEN "completed" ELSE "failed"

Init ==
  /\ status = Pending
  /\ result = None
  /\ tcs = None
  /\ winner = None
  /\ outcome = None
  /\ revitPc = "queued"
  /\ httpPc = "waiting"
  /\ watchPc = "armed"
  /\ stream = <<>>

vars == <<status, result, tcs, winner, outcome, revitPc, httpPc, watchPc, stream>>

RevitStart ==
  /\ revitPc = "queued"
  /\ IF status \in Terminal
       THEN /\ revitPc' = "exit"
            /\ UNCHANGED <<status, result, tcs, winner, watchPc>>
       ELSE /\ status' = Running
            /\ revitPc' = "running"
            /\ UNCHANGED <<result, tcs, winner, watchPc>>
  /\ UNCHANGED <<outcome, httpPc>>
  /\ IF status \in Terminal THEN UNCHANGED stream ELSE stream' = Append(stream, "progress")

RevitFinishes ==
  /\ revitPc = "running"
  /\ outcome' \in {Ok, Fail}
  /\ revitPc' = "done"
  /\ UNCHANGED <<status, result, tcs, winner, httpPc, watchPc, stream>>

RevitEnd ==
  /\ revitPc = "done"
  /\ IF status \in Terminal
       THEN /\ revitPc' = "exit"
            /\ UNCHANGED <<status, result, tcs, winner, outcome, httpPc, watchPc, stream>>
       ELSE /\ status' = EndOf(outcome)
            /\ winner' = IF winner = None THEN "revit" ELSE winner
            /\ stream' = Append(stream, FrameOf(outcome))
            /\ revitPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, httpPc>>

RevitResultWrite ==
  /\ revitPc = "statusSet"
  /\ result' = outcome
  /\ revitPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, winner, outcome, httpPc, watchPc, stream>>

RevitTcsWrite ==
  /\ revitPc = "resultSet"
  /\ tcs' = IF tcs = None THEN outcome ELSE tcs
  /\ revitPc' = "exit"
  /\ UNCHANGED <<status, result, winner, outcome, httpPc, watchPc, stream>>

HttpWakes ==
  /\ httpPc = "waiting"
  /\ httpPc' = "woke"
  /\ UNCHANGED <<status, result, tcs, winner, outcome, revitPc, watchPc, stream>>

HttpEnd ==
  /\ httpPc = "woke"
  /\ IF status \in Terminal
       THEN /\ httpPc' = "finalPending"
            /\ UNCHANGED <<status, result, tcs, winner, outcome, revitPc, watchPc, stream>>
       ELSE /\ status' = Timeout
            /\ winner' = IF winner = None THEN "http" ELSE winner
            /\ stream' = Append(stream, "failed")
            /\ httpPc' = "statusSet"
            /\ watchPc' = "done"
            /\ UNCHANGED <<result, tcs, outcome, revitPc>>

HttpResultWrite ==
  /\ httpPc = "statusSet"
  /\ result' = Tmo
  /\ httpPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, winner, outcome, revitPc, watchPc, stream>>

HttpTcsWrite ==
  /\ httpPc = "resultSet"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ httpPc' = "finalPending"
  /\ UNCHANGED <<status, result, winner, outcome, revitPc, watchPc, stream>>

HttpFinalFrame ==
  /\ httpPc = "finalPending"
  /\ httpPc' = "exit"
  /\ UNCHANGED <<status, result, tcs, winner, outcome, revitPc, watchPc, stream>>

\* The task-owned deadline watcher (TaskInfo.ArmDeadline): one thread per task,
\* armed at CreateTask. It reaches SetTimeout only when the budget elapses
\* before any terminal transition disarms it — the disarm completes
\* DeadlineCancel inside TrySetStatus's lock on every first terminal write, so
\* the model enables WatcherEnd only while the task is not yet terminal
\* (winner = None), and a winning RevitEnd/HttpEnd sets watchPc = "done" in the
\* same step (the atomic disarm). SetTimeout accepts a Pending task, so the
\* watcher can end the task before the Revit thread starts it.
WatcherEnd ==
  /\ watchPc = "armed"
  /\ winner = None
  /\ status' = Timeout
  /\ winner' = "watcher"
  /\ stream' = Append(stream, "failed")
  /\ watchPc' = "statusSet"
  /\ UNCHANGED <<result, tcs, outcome, revitPc, httpPc>>

WatcherResultWrite ==
  /\ watchPc = "statusSet"
  /\ result' = Tmo
  /\ watchPc' = "resultSet"
  /\ UNCHANGED <<status, tcs, winner, outcome, revitPc, httpPc, stream>>

WatcherTcsWrite ==
  /\ watchPc = "resultSet"
  /\ tcs' = IF tcs = None THEN Tmo ELSE tcs
  /\ watchPc' = "done"
  /\ UNCHANGED <<status, result, winner, outcome, revitPc, httpPc, stream>>

Done ==
  /\ revitPc = "exit"
  /\ httpPc = "exit"
  /\ watchPc = "done"
  /\ UNCHANGED vars

Next ==
  \/ RevitStart
  \/ RevitFinishes
  \/ RevitEnd
  \/ RevitResultWrite
  \/ RevitTcsWrite
  \/ HttpWakes
  \/ HttpEnd
  \/ HttpResultWrite
  \/ HttpTcsWrite
  \/ HttpFinalFrame
  \/ WatcherEnd
  \/ WatcherResultWrite
  \/ WatcherTcsWrite
  \/ Done

FirstTerminalWins ==
  /\ (winner = None) <=> ~(status \in Terminal)
  /\ winner = "revit" => /\ status = EndOf(outcome)
                          /\ result \in {None, outcome}
                          /\ tcs \in {None, outcome}
  /\ winner = "http"  => /\ status = Timeout
                          /\ result \in {None, Tmo}
                          /\ tcs \in {None, Tmo}
  /\ winner = "watcher" => /\ status = Timeout
                            /\ result \in {None, Tmo}
                            /\ tcs \in {None, Tmo}

EndFrames(s) == { i \in 1..Len(s) : s[i] \in {"completed", "failed"} }

OneOutcomeOnTheWire ==
  \A i \in EndFrames(stream), j \in EndFrames(stream) :
    i =< j => stream[j] = stream[i]

Spec == Init /\ [][Next]_vars
=============================================================================
