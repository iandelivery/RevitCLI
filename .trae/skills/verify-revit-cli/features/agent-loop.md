# The agent loop (run journal, fingerprint ids, decisions, next actions)

## Sub-features

- `--run <id>` — journal every execute of the invocation to
  `<data dir>\runs\<id>.jsonl` (`ValidRunID`: 1-64 letters, digits,
  dots, underscores, dashes — `runjournal/journal.go:65`). `makeSend`
  probes the bridge instance and active document first, writes a `sent`
  line BEFORE the POST (`main.go:312-331`, `journalSent` :417-424), and
  an outcome line after (`journalStep` :429-445); the outcome line
  carries `task_id`, `status`, `outcome`, `exit_code` and the sent
  line's step number. `run journal|resume|continue <id>` reads it
  (`builtin/run.go:45`; `resume` plans exits, `continue` resends steps
  through the send func at `run.go:204`).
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
  answers a pending decision; a 403 or 409 maps to exit **5**
  (`builtin/decisions.go:114-123`).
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
  a new request id), **7** host unresponsive — defined in
  `nextaction.go:11-20`, surfaced by `decide`/`wait`/`task answer`/`next`
  and run-resume planning; the SSE execute path itself only ever exits
  0-4 (`sseclient.go:23-29`).

## How to get to it (user POV)

An unattended agent journals every step, crashes, resumes the run from
the journal, and anything that needs a person — a destructive decision,
a held dialog — is named by `next` and answered by `decide`/`task
answer`; a rerun derives the same request id from `--fingerprint` so the
bridge replays instead of duplicating.

## Driving it with the terminal + mock bridge

Live 2026-12-19 against the mock (v3.1.0-97):

```powershell
Run "fp-clash" @("--url","http://127.0.0.1:$PORT","--fingerprint","k","--request-id","r","ping")
# exit 1 "Error: --fingerprint and --request-id are mutually exclusive"; zero HTTP
Run "fp-1" ($wall + @("--fingerprint","probe1"))   # exit 0
Run "fp-2" ($wall + @("--fingerprint","probe1"))   # exit 0; same derived request id -> the mock replays task 1
Run "run-bad" @("--url","http://127.0.0.1:$PORT","--run","bad id!","ping")
# exit 1 "--run needs a run id of 1 to 64 letters, digits, dots, underscores or dashes"; zero HTTP
Run "run-step" (@("--url","http://127.0.0.1:$PORT","--run","probe9") + $wall)   # exit 0
Get-Content "$env:REVIT_CLI_DATA_DIR\runs\probe9.jsonl"
# TWO lines: the sent line (request_id, write:true, document_title) and the
# outcome line (same step, + task_id/status/exit_code)
Run "run-resume" @("--run","probe9","run","resume","probe9")   # exit 0; plans the next step
Run "run-journal" @("--run","probe9","run","journal","probe9") # exit 0; prints the lines
Run "next" @("next")                                           # exit 0; host next action
Run "task-answer-404" @("--url","http://127.0.0.1:$PORT","task","answer","mock-task-1","--button","ok")
# exit 1; the mock has no answer route, so this only proves the subform exists
# against a real bridge a 409 (nothing held) is exit 5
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
- The mock cannot produce a decision or a hold, so `decide`, `wait
  --human` and the 409→5 mapping of `task answer` are only observable
  against a real bridge (bridge skill, `features/decisions-and-holds.md`).
- Contract-flag validation precedes URL resolution: a bad `--run` on a
  dead port reports the flag error, not the connection error.
