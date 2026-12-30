-------------------------------- MODULE DecisionRegistry --------------------------------
(***************************************************************************)
(* The decision registry's fold and its journal append, as one model.      *)
(* Two records share one task and one clock. A fold runs atomically: the   *)
(* token first, burned before mismatch, a mismatch counts and burns at the *)
(* fifth, an unknown choice changes nothing, a terminal state answers its  *)
(* outcome without a line, a record at or past its expiry expires now, a   *)
(* rule needs a live grant for a destructive option, and a person may      *)
(* always decide. The line a fold produces lands in an outbox; a separate  *)
(* action appends it to the journal, so two folds can append in the        *)
(* opposite order to the one they folded in, which is what the real        *)
(* registry allows by appending after the lock.                            *)
(***************************************************************************)
EXTENDS Integers, Sequences, FiniteSets

CONSTANTS R1, R2, MaxClock, MaxFailures, Pending, Decided, Expired,
          Cancelled, Allow, Refuse, None, Person, Token, Rule

VARIABLES st, ch, by, tf, tb, exp, decidedAt, grant, clock, jl, ob

Records == {R1, R2}
Choices == {Allow, Refuse}

LineName == [r: Records, e: {"raised", "decided", "expired", "cancelled", "tokenburned"}]

Vars == <<st, ch, by, tf, tb, exp, decidedAt, grant, clock, jl, ob>>

TypeOK ==
    /\ st  \in [Records -> {Pending, Decided, Expired, Cancelled}]
    /\ ch  \in [Records -> {Allow, Refuse, None}]
    /\ by  \in [Records -> {Person, Token, Rule, None}]
    /\ tf  \in [Records -> 0..MaxFailures]
    /\ tb  \in [Records -> BOOLEAN]
    /\ exp \in [Records -> 1..MaxClock]
    /\ decidedAt \in [Records -> -1..MaxClock]
    /\ grant \in -1..MaxClock
    /\ clock \in 0..MaxClock
    /\ jl \in Seq(LineName)
    /\ ob \subseteq LineName

Init ==
    /\ st = [r \in Records |-> Pending]
    /\ ch = [r \in Records |-> None]
    /\ by = [r \in Records |-> None]
    /\ tf = [r \in Records |-> 0]
    /\ tb = [r \in Records |-> FALSE]
    /\ exp = [r \in Records |-> 1]
    /\ decidedAt = [r \in Records |-> -1]
    /\ grant = -1
    /\ clock = 0
    /\ jl = << [r |-> R1, e |-> "raised"], [r |-> R2, e |-> "raised"] >>
    /\ ob = {}

GrantLive == clock <= grant

DecidePerson(r, c) ==
    /\ st[r] = Pending
    /\ clock < exp[r]
    /\ st' = [st EXCEPT ![r] = Decided]
    /\ ch' = [ch EXCEPT ![r] = c]
    /\ by' = [by EXCEPT ![r] = Person]
    /\ decidedAt' = [decidedAt EXCEPT ![r] = clock]
    /\ grant' = IF c = Allow THEN clock + 1 ELSE grant
    /\ ob' = ob \cup {[r |-> r, e |-> "decided"]}
    /\ UNCHANGED << tf, tb, exp, clock, jl >>

(***************************************************************************)
(* A remote decide carries a token. Fold checks burned before the choice.  *)
(* A used token burns on success; the fifth failure burns it and appends   *)
(* its line. A burned token refuses every later remote decide, while a     *)
(* person deciding in the window never reads the token at all.             *)
(***************************************************************************)
DecideToken(r, c) ==
    /\ st[r] = Pending
    /\ tb[r] = FALSE
    /\ clock < exp[r]
    /\ st' = [st EXCEPT ![r] = Decided]
    /\ ch' = [ch EXCEPT ![r] = c]
    /\ by' = [by EXCEPT ![r] = Token]
    /\ tb' = [tb EXCEPT ![r] = TRUE]
    /\ decidedAt' = [decidedAt EXCEPT ![r] = clock]
    /\ ob' = ob \cup {[r |-> r, e |-> "decided"]}
    /\ UNCHANGED << tf, exp, grant, clock, jl >>

FailToken(r) ==
    /\ st[r] = Pending
    /\ tb[r] = FALSE
    /\ tf[r] < MaxFailures
    /\ tf' = [tf EXCEPT ![r] = tf[r] + 1]
    /\ IF tf[r] + 1 = MaxFailures
       THEN /\ tb' = [tb EXCEPT ![r] = TRUE]
            /\ ob' = ob \cup {[r |-> r, e |-> "tokenburned"]}
       ELSE /\ tb' = tb
            /\ ob' = ob
    /\ UNCHANGED << st, ch, by, exp, decidedAt, grant, clock, jl >>

BadChoice(r) ==
    /\ st[r] = Pending
    /\ clock < exp[r]
    /\ UNCHANGED Vars

DecideRule(r, c) ==
    /\ st[r] = Pending
    /\ clock < exp[r]
    /\ (c = Refuse \/ GrantLive)
    /\ st' = [st EXCEPT ![r] = Decided]
    /\ ch' = [ch EXCEPT ![r] = c]
    /\ by' = [by EXCEPT ![r] = Rule]
    /\ decidedAt' = [decidedAt EXCEPT ![r] = clock]
    /\ ob' = ob \cup {[r |-> r, e |-> "decided"]}
    /\ UNCHANGED << tf, tb, exp, grant, clock, jl >>

ExpireFold(r) ==
    /\ st[r] = Pending
    /\ clock >= exp[r]
    /\ st' = [st EXCEPT ![r] = Expired]
    /\ ob' = ob \cup {[r |-> r, e |-> "expired"]}
    /\ UNCHANGED << ch, by, tf, tb, exp, decidedAt, grant, clock, jl >>

Cancel(r) ==
    /\ st[r] = Pending
    /\ st' = [st EXCEPT ![r] = Cancelled]
    /\ ob' = ob \cup {[r |-> r, e |-> "cancelled"]}
    /\ UNCHANGED << ch, by, tf, tb, exp, decidedAt, grant, clock, jl >>

Tick ==
    /\ clock < MaxClock
    /\ clock' = clock + 1
    /\ UNCHANGED << st, ch, by, tf, tb, exp, decidedAt, grant, jl, ob >>

AppendLine ==
    \E line \in ob :
    /\ jl' = Append(jl, line)
    /\ ob' = ob \ {line}
    /\ UNCHANGED << st, ch, by, tf, tb, exp, decidedAt, grant, clock >>

(* The end state: every record has answered and the file has caught up. *)
Done == /\ ob = {}
        /\ \A r \in Records : st[r] # Pending
        /\ UNCHANGED Vars

Next ==
    \/ DecidePerson(R1, Allow)  \/ DecidePerson(R1, Refuse)
    \/ DecidePerson(R2, Allow)  \/ DecidePerson(R2, Refuse)
    \/ DecideToken(R1, Allow)   \/ DecideToken(R1, Refuse)
    \/ DecideToken(R2, Allow)   \/ DecideToken(R2, Refuse)
    \/ FailToken(R1)            \/ FailToken(R2)
    \/ BadChoice(R1)            \/ BadChoice(R2)
    \/ DecideRule(R1, Allow)    \/ DecideRule(R1, Refuse)
    \/ DecideRule(R2, Allow)    \/ DecideRule(R2, Refuse)
    \/ ExpireFold(R1)           \/ ExpireFold(R2)
    \/ Cancel(R1)               \/ Cancel(R2)
    \/ Tick
    \/ AppendLine
    \/ Done

Spec == Init /\ [][Next]_Vars


(***************************************************************************)
(* The answers a journal read derives. EventsOf returns the lines of one   *)
(* record oldest first; a reader folds them in file order, so the last     *)
(* line for a record carries what the reader believes.                     *)
(***************************************************************************)
RECURSIVE LastLineOf(_, _), CountE(_, _, _)

LastLineOf(seq, r) ==
    IF seq = <<>> THEN "none"
    ELSE LET rest == LastLineOf(Tail(seq), r)
         IN IF rest /= "none" THEN rest
            ELSE IF Head(seq)["r"] = r THEN Head(seq)["e"]
            ELSE "none"

CountE(seq, r, e) ==
    IF seq = <<>> THEN 0
    ELSE (IF Head(seq)["r"] = r /\ Head(seq)["e"] = e THEN 1 ELSE 0)
         + CountE(Tail(seq), r, e)

LastEvent(r) == LastLineOf(jl, r)

(* The decided state of a record has exactly one decided line in the *)
(* journal or the outbox, so a second decide can never answer again. *)
CountDecided(r) ==
    Cardinality({L \in ob : L["r"] = r /\ L["e"] = "decided"})
    + CountE(jl, r, "decided")

FirstAnswerWins ==
    \A r \in Records : st[r] = Decided => CountDecided(r) = 1

BadChoiceNeverBurns ==
    \A r \in Records :
        st[r] = Pending => (ch[r] = None \/ CountDecided(r) = 0)

BurnedTokenNeverDecides ==
    \A r \in Records :
        tb[r] = TRUE => tf[r] = MaxFailures \/ st[r] = Decided

RuleNeedsGrant ==
    \A r \in Records :
        (st[r] = Decided /\ by[r] = Rule /\ ch[r] = Allow) => decidedAt[r] <= grant

(* The journal is what a restart reads. The last line for a record must *)
(* name the state the registry actually holds, mapped from the fold: a  *)
(* raised or tokenburned line says pending, the others say their state. *)
LineState(L) ==
    CASE L["e"] = "raised"      -> Pending
      [] L["e"] = "tokenburned" -> Pending
      [] L["e"] = "decided"     -> Decided
      [] L["e"] = "expired"     -> Expired
      [] L["e"] = "cancelled"   -> Cancelled

(* A reader and a restart read only the file, so the property holds in *)
(* every state whose outbox has drained: the last line for a record     *)
(* must then name the state the registry actually holds. Mid-flight the *)
(* file lags by the lines still in the outbox, which is by design.      *)
DrainedJournalMatchesState ==
    ob = {} => \A r \in Records :
        LastEvent(r) /= "none" => LineState([r |-> r, e |-> LastEvent(r)]) = st[r]

Inv == TypeOK /\ FirstAnswerWins /\ BadChoiceNeverBurns
       /\ BurnedTokenNeverDecides /\ RuleNeedsGrant /\ DrainedJournalMatchesState

(* The model bound: the journal holds at most 6 lines beyond what is in *)
(* it at Init, so TLC finishes; each record produces at most three. *)
StateBound == Len(jl) <= 8


=============================================================================
