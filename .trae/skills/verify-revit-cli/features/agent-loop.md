# The agent loop (run journal, fingerprint ids, decisions, next actions)

## Sub-features

- `--run <id>` — journal every execute of the invocation to
  `<data dir>\runs\<id>.jsonl` (`ValidRunID`: 1-64 letters, digits,
  dots, underscores, dashes, the FIRST character necessarily a letter
  or digit — `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$`,
  `runjournal/journal.go:61,65`; live 2026-12-20: `--run=-probe9` exits
  1 `Error: --run needs a run id of 1 to 64 letters, digits, dots,
  underscores or dashes, got "-probe9"` before any request, through the
  `contractFlagError` gate below). `makeSend`
  probes the bridge instance and active document first, writes a `sent`
  line BEFORE the POST (`main.go:312-331`, `journalSent` :417-424), and
  an outcome line after (`journalStep` :429-445); the outcome line
  carries `task_id`, `status`, `outcome`, `exit_code` and the sent
  line's step number. `run journal|resume|continue <id>` reads it
  (`builtin/run.go:45`; `resume` plans exits, `continue` resends steps
  through the send func at `run.go:204`). An invocation the CLIENT
  refuses before `send` journals NOTHING: an unconvertible typed flag
  under `--run probe9` exits 1 at the validator (`Error: Parameter
  'height' must be a number.` + `Usage:`, since PR #382; the `Error:
  --height must be a number` form until then), sends no probe and no
  POST, and leaves no `probe9.jsonl`, so a later `run resume probe9`
  exits 1 `Error: no journal for run probe9 at <data
  dir>\runs\probe9.jsonl` (`run.go:112-113`; live 2026-12-20, re-proven
  live 2026-12-22 with no `r1.jsonl`). A step the BRIDGE refuses does
  journal: `raw -j` with `height:"abc"` → exit 4 `invalid_parameter`,
  the outcome line `status:"failed"`, `outcome:"not_started"`,
  `exit_code:4` and NO `error_code` field (`Step` has none,
  `journal.go:26-50`), and `run resume` plans it `open` → `fix_input`,
  exit 4, never a resend (`journal.go:320-328`; live 2026-12-22).
  `refused` is the bridge's failure-journal outcome that `revit-cli
  failures` lists, never a value in `runs\*.jsonl`.
- `--fingerprint <key>` — derives the `X-Request-Id` from the key, the
  command, its parameters and its top-level request fields
  (`fingerprint.Derive`, `fingerprint.go:24`), so a re-run replays the
  bridge's task instead of racing it. Mutually exclusive with
  `--request-id`: `contractFlagError` (`main.go:164-172`) refuses the
  combination exit 1 BEFORE URL resolution, and a bad `--run` id fails
  the same gate. Request-id precedence: ctx resend id > `--request-id` >
  fingerprint-derived > random (`requestIDFor`, `main.go:361-372`).
- `next [--task <id> | --request-id <id>]` — names the ONE next action
  from the shared table (`nextaction/nextaction.go:117`), with its exit
  code.
- `decide <id> <choice> [--note] [--grant once|task] [--token]` —
  answers a pending decision. The choice must be the id of one of the
  RECORD's options, forwarded verbatim (`decisions.go:81`): `allow_once`
  or `decline` on a standalone destructive record, `allow_for_task` only
  on a batch's (bridge PR #418; the client does not know the options
  itself). A choice the record lacks answers 400 `unknown_choice`:
  stdout carries the unchanged `pending` record plus `error_code:
  "unknown_choice"`, `outcome: "unknown_choice"` and "The choice is not
  one of the decision's options; nothing changed.", exit **1**, no
  `next_action:` line (`decisions.go:144-145` maps 400 to 1 without a
  hint), and the record stays answerable. Live 2026-12-29 against the
  bridge on main 63f9767: `decide <id> allow_for_task` and `decide <id>
  allow` on standalone `doc_sync --compact` and `doc_close --all` parks
  both answered that way (HTTP 400 through the raw twin), then `decide
  <id> decline` exited 0. Since PR #412 the exit comes from the
  body's `error_code` FIRST (`decideExit`, `builtin/decisions.go:132-154`):
  `decision_conflict`, `decision_expired` and `decision_cancelled`
  (HTTP 409, a record nobody waits for any more) exit **1** with the
  stderr line `next_action: read_back | revit-cli task -ti <task_id>`
  (the run part is empty for a decision without a task); every other
  403 or 409 still maps to exit **5** (a person is still owed). Live
  2026-12-29 against the bridge on main b1e0496: `decide <id> decline`
  exit 0, the same id `allow_once` → exit 1 with
  `error_code decision_conflict` / `outcome conflict` and
  `next_action: read_back | revit-cli task -ti 6b86e985-…`; an expired
  id → exit 1 `decision_expired` / `outcome expired` with the same hint.
  The client unit table pins both rows (`decisions_test.go:209-216`).
- `wait --human [--wait <seconds>]` — blocks for the first decision a
  person owes (`decisions.go:185`).
- `task answer <id> --button <b>` — answers a held dialog through
  `POST /api/task/{id}/answer`; 409 → exit **5**, 401/503 → exit **2**,
  400/404 → exit 1 (`builtin/system.go:151,188-212`).
- `next_action:` hint line — every dynamic/raw execute that ends 2, 3
  or 4 prints one stderr line `next_action: <action> | <command>`
  (`main.go:332-335`, `nextaction.go:186-206`); exit 0 prints none. On
  exit 3 with no streamed outcome the client first probes
  `GET /api/task/{id}` for the bridge's outcome (`hintFacts`,
  `main.go:344-355`).
- Exit codes **5** waiting for a human, **6** not started (resend with
  a new request id — only a `status:timeout` + `outcome:not_started`
  step since PR #378, `nextaction.go:127-128`; a still-pending step also
  exits 6 as `skip_or_wait`, `:125-126`; a REFUSED step — `status:failed`
  + `outcome:not_started` — plans `fix_input` at exit **4** instead,
  `:149-150`, live 2026-12-22), **7** host unresponsive — defined in
  `nextaction.go:11-20`, surfaced by `decide`/`wait`/`task answer`/`next`
  and run-resume planning; the SSE execute path itself only ever exits
  0-4 (`sseclient.go:23-29`).
- Health-refused reads (PR #367, live 2026-12-21) — a `/api/health`
  answer with NO `host` object is an error, not a tolerated shape
  (`host.go:75-77`: "the key was not accepted, or the bridge has no
  host state yet (starting or stopping)"). `next` maps it to
  `HealthRefused` → exit **2** with `next_action: list_instances |
  revit-cli list` (`nextaction.go:121-122`, live against the mock:
  `{"exit_code":2,"facts":{"health_refused":true,...}}`);
  `run resume|continue` wraps the same error in `bridgeUnreachable` and
  exits **2** (`run.go:115-118` via `planExit` `run.go:82-88`, live);
  the execute path's own probe (`main.go:385-388`) degrades SILENTLY —
  the sent line records an empty `bridge_instance_id`, which also
  disables the resume planner's bridge-restarted detection
  (`journal.go:254` needs a non-empty recorded id). The mock's health
  is liveness-only, so every `next`/`run resume` drive against the mock
  answers exit 2 since this change.

## How to get to it (user POV)

An unattended agent journals every step, crashes, resumes the run from
the journal, and anything that needs a person — a destructive decision,
a held dialog — is named by `next` and answered by `decide`/`task
answer`; a rerun derives the same request id from `--fingerprint` so the
bridge replays instead of duplicating. `decide` names one of the options
the record lists, the ones the waiting document prints: two for a
destructive command run on its own, three (`allow_for_task` added) inside
a batch; any other choice is refused and the decision stays open.

## Driving it with the terminal + mock bridge

Live 2026-12-19 against the mock (v3.1.0-97); the `$wall` definition, the
k2 fingerprint pair, the dash/typed `--run` lines, `run journal`, `next`,
`decide` and `wait` re-proven 2026-12-20 (client vv3.1.0-125-gb599d12):

```powershell
$wall = @("create_wall","--start_x","0","--start_y","0","--end_x","5000","--end_y","0","-l","3001")   # -l = --level_id; --height defaults to 3000
Run "fp-clash" @("--url","http://127.0.0.1:$PORT","--fingerprint","k","--request-id","r","ping")
# exit 1 "Error: --fingerprint and --request-id are mutually exclusive"; zero HTTP
Run "fp-1" ($wall + @("--fingerprint","probe1"))   # exit 0
Run "fp-2" ($wall + @("--fingerprint","probe1"))   # exit 0; same derived request id -> the mock replays task 1
Run "fp-k2-a" ($wall + @("--fingerprint","k2"))    # exit 0; create_wall, element_id 4249 (live 2026-12-20)
Run "fp-k2-b" ($wall + @("--fingerprint","k2"))    # exit 0; the SAME element_id 4249 — the mock's log shows two POST lines with one rid=, then "request_dedup task=mock-task-8"
Run "run-bad" @("--url","http://127.0.0.1:$PORT","--run","bad id!","ping")
# exit 1 "--run needs a run id of 1 to 64 letters, digits, dots, underscores or dashes"; zero HTTP
Run "run-dash" @("--url","http://127.0.0.1:$PORT","--run=-probe9","ping")
# exit 1 `Error: --run needs a run id of 1 to 64 letters, digits, dots, underscores or dashes, got "-probe9"`; zero HTTP (live 2026-12-20)
Run "run-step" (@("--url","http://127.0.0.1:$PORT","--run","probe9") + $wall)   # exit 0
Get-Content "$env:REVIT_CLI_DATA_DIR\runs\probe9.jsonl"
# TWO lines: the sent line (request_id, write:true, document_title) and the
# outcome line (same step, + task_id/status/exit_code)
Run "run-resume" @("--run","probe9","run","resume","probe9")
# exit 2 since PR #367 (live 2026-12-21): the planner's FetchHost reads the mock's
#   liveness-only health and refuses ("answered without the host state: the key was
#   not accepted, or the bridge has no host state yet"); the 2026-12-20 "exit 0,
#   plans the next step" predates the refused read
Run "run-journal" @("--run","probe9","run","journal","probe9") # exit 0; prints the lines
Run "run-journal-probe1" @("--url","http://127.0.0.1:$PORT","run","journal","probe1")
# exit 0; `run journal <id>` prints that run's lines as a JSON array (no `run journal list` sub-command exists); live 2026-12-20: two entries, step 1, one request_id, the second with task_id/status/exit_code
Run "run-typed-bad" (@("--url","http://127.0.0.1:$PORT","--run","probe9") + $wall + @("--height","abc"))
# exit 1 "Error: Parameter 'height' must be a number." + "Usage: create_wall ..." — refused BEFORE send: no probe, no POST, no journal line ("Error: --height must be a number" live 2026-12-20; wire form live 2026-12-22)
Run "run-raw-refused" @("--url","http://127.0.0.1:$PORT","--run","r1","raw","-j",'{"command":"create_wall","parameters":{"start_x":0,"start_y":0,"end_x":5000,"end_y":0,"level_id":311,"height":"abc"}}')
# real bridge: exit 4, error_code invalid_parameter, next_action fix_input; runs\r1.jsonl = sent line + outcome line (status failed, outcome not_started, exit_code 4, no error_code) (live 2026-12-22)
Run "run-resume-refused" @("--url","http://127.0.0.1:$PORT","run","resume","r1")
# exit 4, next_action {"do":"fix_input","run":"revit-cli failures"}, next_step disposition "open" — no resend_request_id (live 2026-12-22); `failures --command create_wall` lists it as outcome refused
Run "run-resume-missing" @("--url","http://127.0.0.1:$PORT","run","resume","probe9")
# exit 1 `Error: no journal for run probe9 at <data dir>\runs\probe9.jsonl` (live 2026-12-20; the runs dir held only probe1.jsonl)
Run "next" @("--url","http://127.0.0.1:$PORT","next")
# exit 2 since PR #367 (live 2026-12-21): {"exit_code":2,"facts":{"health_refused":true,
#   "instance_count":0,"pinned":true},"next_action":{"do":"list_instances","run":"revit-cli list"}}
#   — the mock's health is liveness-only, so the refused read fires even though the
#   bridge answers; the 2026-12-20 exit-0/ready read predates it (a REAL bridge with
#   the right key still answers exit 0 ready)
Run "decide-404" @("--url","http://127.0.0.1:$PORT","decide","d-none","allow_once")
# exit 1; the mock has no decide route: its 404 body {"error": "not found: /api/decisions/d-none/decide"} on stdout, 404 -> 1 (decisions.go:118-119); live 2026-12-20
Run "wait-nohuman" @("--url","http://127.0.0.1:$PORT","wait")
# exit 1 "Error: wait needs --human: revit-cli wait --human [--wait <seconds>]" — checked before any request (decisions.go:151-154); live 2026-12-20
Run "task-answer-404" @("--url","http://127.0.0.1:$PORT","task","answer","mock-task-1","--button","ok")
# exit 1; the mock has no answer route, so this only proves the subform exists
# against a real bridge a 409 (nothing held) is exit 5
# REAL BRIDGE (live 2026-12-29, main b1e0496; the mock cannot raise a decision):
Run "decide-decline" @("--pid","<PID>","decide","<pending d_…>","decline")
# exit 0: {"decision":{…state:"decided",choice:"decline",decided_by:"human",channel:"cli"…},"outcome":"decided"}
Run "decide-settled" @("--pid","<PID>","decide","<same d_…>","allow_once")
# exit 1; stdout {"decision":{…choice:"decline"…},"error":"Decision 'd_…' was already answered
#   with 'decline'. The first answer stands.","error_code":"decision_conflict","outcome":"conflict"}
#   stderr: next_action: read_back | revit-cli task -ti <task_id>
# an EXPIRED id answers exit 1 the same way with error_code decision_expired,
#   outcome "expired", message "…expired before the answer arrived."
Run "next-parked" @("--pid","<PID>","next")
# exit 5: {"exit_code":5,"facts":{"ui_state":"waiting_for_user","decision_id":"d_…",
#   "decision_kind":"destructive","decision_options":[…],"instance_count":N,"pinned":true},
#   "next_action":{"do":"human_decides","run":"revit-cli decide d_… <choice>"}}
#   (instance_count is every registered instance on the box — 2 here because a
#   second disposable Revit was running; pinned:true is what `--pid` buys)
# THE CHOICE MUST BE ONE OF THE RECORD'S OPTIONS (live 2026-12-29, main 63f9767):
Run "decide-allow-for-task-standalone" @("--pid","<PID>","decide","<pending standalone d_…>","allow_for_task")
# exit 1: stdout {"decision":{…"state":"pending","options":[allow_once, decline]…},
#   "error":"The choice is not one of the decision's options; nothing changed.",
#   "error_code":"unknown_choice","outcome":"unknown_choice"}; stderr EMPTY (no next_action);
#   the record stays pending, `decide <same d_…> decline` then exits 0
# A BATCH ASKS WITH THREE OPTIONS (blocking client in a background job, raw -j):
#   {"command":"batch","parameters":{"rollback_on_error":false,"operations":[
#     {"command":"doc_sync","parameters":{"compact":true}},{"command":"doc_sync","parameters":{"compact":true}}]}}
#   stdout: ONE waiting document whose decision.options lists allow_once, allow_for_task,
#   decline (three) and whose task_id is the ROOT batch task; `decide <id> allow_for_task`
#   exits 0 with grant task and the batch runs both handlers; declined twice, the client
#   prints a SECOND waiting document for the same task (one per decision id)
```

Hint lines on the failure exits (mock `--slow-command ping` +
`--timeout 1`, and `--fail-command create_wall`):

```powershell
# exit 3 transcript gains:
#   Run 'revit-cli task -ti mock-task-1' later to read the outcome Revit reports.
#   next_action: wait_for_task | revit-cli task mock-task-1 --wait 60
# exit 4 transcript gains:
#   next_action: fix_input | revit-cli failures
```

## Gotchas

- The journal lives under `runs\` (a NEW directory beside the cache),
  NOT under `cache\servers` — `RunsDir` was added in the same wave
  (`cache.go:190-194`).
- `--fingerprint` replay and `--request-id` dedup are the same bridge
  mechanism behind two id sources; prove the replay by the mock's log
  (one execute, the second run answering the first's task snapshot).
- The mock cannot produce a decision or a hold, so `wait --human` and
  the 409→5 mappings of `decide`/`task answer` are only observable
  against a real bridge (bridge skill, `features/decisions-and-holds.md`);
  against the mock `decide` proves only the 404→1 mapping (the mock's
  404 body on stdout, live 2026-12-20) and `wait` without `--human`
  only the usage exit 1. The exit-1 rows of PR #412 (`decision_conflict`
  / `decision_expired` / `decision_cancelled`) are likewise real-bridge
  only; the client's own table (`builtin/decisions_test.go:209-216`) is
  the offline proof, the 2026-12-29 bridge drive the live one. The 400
  `unknown_choice` row (a choice the record does not list) is
  real-bridge only too; offline it is just the 400 → 1 branch of
  `decideExit`, with no hint.
- The `--no-wait` form never prints the waiting document (only the
  `task_id:` line). To read the blocking client's waiting document
  WHILE it is parked, launch it with `Start-Process
  -RedirectStandardOutput out.txt`: a `Start-Job { & $cli @a 1> $out }`
  leaves `$out` empty until the job ends (live 2026-12-29: empty 4 s
  into a park, complete afterwards). The job form stays the one for
  args that need quoting (`raw -j` bodies); read its stdout after the
  settle.
- Contract-flag validation precedes URL resolution: a bad `--run` on a
  dead port reports the flag error, not the connection error.
