# Dynamic command execution (flags, units, SSE, tasks, dedup)

## Sub-features

- Dynamic dispatch — unknown-to-cobra commands resolve via
  `GET /api/commands/{name}` (per-process cache), then flags parse against
  the schema: `--start-x` ↔ `start_x` (dash/underscore), `-l` short flags,
  coercion for `int`/`double`/`bool` (an unconvertible value is a
  client-side exit 1, unsent — see Typed values below) and comma-split
  `int[]`-style arrays (each element typed-gated since PR #382 — see
  below);
  schema defaults apply (set as the raw schema value in REQUEST units,
  `dynamic.go:211-212`, then type-normalized by the validator like any
  other value since PR #382 — the mock's `height: 3000` lands as the
  number `3000` in the payload; a default that fails its own grammar is a
  client exit 1). **Object-typed params (e.g. `views`, `moves`) stay raw
  strings — nested JSON objects are NOT parsed client-side; pass them via
  `raw -j` when the schema demands an object. Flat arrays coerce client-side:
  `int[]`/`string[]`/`double[]`/`bool[]` params comma-split (`delete_elements
  -ids 12345,12346` arrives as `[12345, 12346]`; live 2026-12-15,
  `dynamic.go:307-345`). A bool param binds a VALUE-LESS flag to true
  (`dynamic.go:209-210`). Since PR #382 a comma-list segment that fails
  coercion is KEPT as a string (`coerce` at `dynamic.go:290-348`, on the
  validator's own grammars) and the validator refuses the WHOLE array by
  index: `zoom_to_fit --element_ids 12345,abc` → `Error: Parameter
  'element_ids[1]' must be an integer.` + `Usage:`, exit 1, nothing sent
  — the `Warning: cannot parse "abc" as int, skipping` line and the
  `"element_ids": null` payload are gone (live 2026-12-22 on a real
  bridge; the 2026-12-20 mock run printed the warning and exited 0).
  `bool[]` is the exception: it has no validator case on either side, so a
  bad `bool[]` element is still SENT as a string (source-read; product gap
  recorded).** Name
  rewriting (alias / domain path / underscore reversal) happens only on
  the bridge: as a typed command name, `wall_create` is "Unknown command"
  client-side (no handler declares it as a schema alias — the full-schema
  fallback DOES match `def.Aliases` since the alias field shipped,
  main.go:513-532, so a declared alias like `duct_create` resolves
  client-side through the fallback; source-read 2026-12-03, not yet
  driven live).
- Required validation — every missing required flag → per-param
  `Error: --X is required` on stderr, exit 1; the schema GET has already
  happened, only `POST /api/execute` is skipped.
- Typed values (PR #361, issue #248; grammar replaced by PR #382, C3) —
  a present `int`/`double`/`bool` flag whose text fails the bridge's
  grammar stays the raw string (`coerce`, `dynamic.go:290-306`), and
  `ValidateParameters` (`validate.go:39-60`, called from `Handle` at
  `dynamic.go:96-102`) walks the schema in order, first failing rule wins,
  and prints ONE line `Error: Parameter '<name>' must be an integer.` /
  `must be a number.` / `must be a boolean.` (the bridge's wire sentence,
  trailing period, `validate.go:77,86,95`) plus `Usage: <command>
  ...` — NO `revit-cli` prefix, the same form as the required-flag line,
  unlike the unknown-parameter and dry-run-support lines — exit 1, after
  the schema GET and the required check, before the dry-run check and
  execute; nothing is sent and no run-journal line is written. The
  per-parameter `Error: --<flag> must be …` loop and `typeNoun` are gone
  (they answered that form until PR #382). The grammars are the shared
  case file's (`contracts/param-validation.json`, 70 cases run by the Go
  test): `t`/`T`, `1_000`, `0x1p4`, `" 3 "` and an exponent on an int are
  refused; `3.0` for an int is accepted and SENT as `3`, `1`/`0` for a bool
  as `true`/`false`; an enum normalizes to its canonical spelling and a
  miss answers `must be one of: a, b.`. Live 2026-12-22 on a real bridge:
  `create_wall ... --level_id abc` → `Error: Parameter 'level_id' must be
  an integer.`, `--height abc` → `Error: Parameter 'height' must be a
  number.`, `get_views --is_template t` → `Error: Parameter 'is_template'
  must be a boolean.`, `get_views --limit 1_000` → `Error: Parameter
  'limit' must be an integer.`, each followed by
  `Usage: create_wall --start_x <double> --start_y <double> --end_x
  <double> --end_y <double> --level_id <int> [--height <double>]
  [--dry-run]` (or the command's own), exit 1, no task on the bridge.
  `create_wall ... --level_id 311.0 --dry-run` → exit 0 with
  `data.level_id: 311` as a JSON number and `dry_run:true`. The
  `minimum`/`maximum` sentences (`must be at least N.` / `must be at most
  N.`, `validate.go:328-336`) exist in the validator and the cached
  schema carries the fields (`models/schema.go:53-54`), but no handler
  declares bounds today, so only the unit tests reach them. The bridge's
  twin of this gate, reached only by `raw` payloads, is exit 4
  `Parameter '<name>' must be an integer.` with the canonical `units`
  echo and journal outcome `refused` (PRs #377/#378 closed issue #362).
- `--dry-run` — only on schemas with `supports_dry_run`; hoisted to a
  top-level `dry_run:true`; on non-supporting commands → `Error: command
  '<name>' does not support --dry-run` + `Usage:` line, exit 1, after the
  schema GET, before execute, and only after the required AND typed-value
  checks pass (`dynamic.go:96-102` runs before the dry-run check at
  `:104-111`; live 2026-12-22: `create_wall ... --height abc --dry-run`
  answers `Error: Parameter 'height' must be a number.` — `--dry-run` does not
  bypass the gate).
  **`--dry-run` written before the command name is a usage error** (fixed
  PR #122): `Error: --dry-run must come after the command name`, exit 1,
  and ZERO HTTP requests (the check runs right after URL resolution, so
  pass `--url`). A `--dry-run` consumed as a global flag's value
  (`--request-id --dry-run create_wall`) is NOT a leading flag.
- `--units` — repeatable `kind=unit` pairs or the `project` sentinel;
  validated after URL resolution + schema fetch, before execute; injected
  as top-level `units`. A shapeless spec (`bogus`) or a mix of `project`
  with pairs → exit 1 client-side; an unknown kind/unit (`length=yard`,
  `mass=kg`) is **sent** and the bridge's `failed` event → exit 4.
  (`--units mass kg` is NOT a pair: the arg splitter
  (`arghelper.go:81-96`) cuts it into `--units mass`
  plus a command named `kg`.) Units errors beat required-flag errors.
- SSE execution — `accepted` (task_id on stderr) → `progress` →
  `heartbeat` → `completed` (result on stdout, exit 0) |
  `failed` (stderr; exit 4, or 3 for the exact timeout message).
  Since PR #417 a `waiting` frame is NOT silent (`sseclient.go:428-431`,
  `:456-467`, `printDecision` `:475`): the client prints the frame's
  `decision` ONCE on STDOUT as one JSON doc
  `{"decision":{decision_id,created_at,expires_at,kind,options,question,
  ttl_seconds},"event":"waiting","status":"waiting_for_user","task_id":…}`
  (once per `decision_id`; a client that attached mid-park prints it
  from the first heartbeat that carries a decision), and every
  heartbeat with a decision rewrites one STDERR line with a leading CR
  and no newline, `waiting for a person: <remaining> s left of <ttl> s`;
  the next heartbeat without a decision, or the terminal frame's
  leading `\n`, ends it. Live 2026-12-29 against the bridge on main
  b1e0496: a `doc_sync --compact true` park printed the doc, then
  `waiting for a person: 284 s left of 300 s` at the first 15 s beat,
  then the declined result on stderr with exit 4 and
  `next_action: fix_input | revit-cli failures`; a 15 s dialog hold
  printed `12 s left of 15 s`. A heartbeat without a decision stays
  silent unless it has to end a countdown line.
- `--no-wait` — sends `async:true`, drops the SSE Accept, prints
  `task_id:` on STDOUT and exits 0; `task -ti <id>` is a single
  `GET /api/task/{id}` (no polling loop). `task` also takes
  `--request-id <id>` and `--wait <0-60>` (PRs #292/#298, usage line at
  `main.go:638`; it now reads `... | task answer <id> --button <b>`,
  `system.go:151`): one held GET to `/api/task?request_id=`/`?wait=N`, exit
  code purely by HTTP status, with stderr hints — `late_outcome`
  completed/failed → "Revit finished after the timeout. The response is
  in late_outcome.result.", bare timeout → "No outcome yet. Do not resend
  until the model is read back. Run again with --wait 30.", a `skipped`
  late outcome → "Never started. The request can be sent again.", and a
  `still_waiting` snapshot prints its own hint
  (`system.go:260-279`, the last two at `:274-277`; source-read
  2026-12-17;
  live 2026-12-15 on a real bridge: `task -ti <timed-out-id>` exits **0**
  with the wait hint, `--wait 15` held until the late outcome).
  `--wait` without an id and `--wait` out of range are client-side
  exit-1 usage errors (`system.go:246-252`). The mock strips query
  strings (`mock_bridge.py`), so both flags are only observable against
  a real bridge. PRODUCT OBSERVATION (source-read 2026-12-21): the
  `next_action` table's pending-task row hints
  `revit-cli task skip <id>` (`nextaction.go:126`), but the client has
  NO `task skip` subcommand — `task skip t1` falls through to the
  task-list path (`system.go:164-181`), silently answering the task
  LIST with exit 0 instead of skipping anything. Only the bridge's
  `POST /api/task/{id}/skip` skips; drive it raw.
- `has_more` notice (PRs #252/#253) — a completed/failed/timeout result
  whose `data.has_more` is true prints one stderr line: `has_more: true.
  Run again with --offset <offset+count> for the next page.` (no offset
  in the response → "with a higher --offset";
  `internal/abstractions/pagenotice.go:11-24`,
  wired on the SSE, polling, legacy and `task` paths). Not observable
  against the mock: its served schemas declare no paging params.
- `next_action:` hint (u6) — every dynamic/raw execute ending 2, 3 or 4
  prints one stderr line `next_action: <action> | <command>`
  (`main.go:332-335`, the table in `nextaction.go:186-206`); exit 0
  prints none. Live 2026-12-19 on the mock: exit 4 gained
  `next_action: fix_input | revit-cli failures`, exit 3 gained
  `next_action: wait_for_task | revit-cli task <id> --wait 60` after the
  `Run 'revit-cli task -ti <id>' later ...` line. Any recipe asserting
  exact stderr on a failure drive must expect the extra line(s).
- `--request-id` — sent as `X-Request-Id`; the bridge (and mock) dedups:
  a second request with the same id replays the first task's status as
  plain JSON instead of executing again. Precedence (`requestIDFor`,
  `main.go:361-372`): a step's own id (run resume) > `--request-id` >
  the id `--fingerprint` derives (see features/agent-loop.md) > a fresh
  random id.
- `raw -j '<json>'` — send an arbitrary payload: every top-level key other
  than `command`/`parameters` is forwarded (the escape hatch for nested
  object params and exotic top-level fields). In a pwsh script, pass the
  JSON from a file as ONE token (`(Get-Content $file -Raw)`); inline
  `\"` reaches the exe with literal backslashes. Top-level members the
  bridge's strict binding does not know are refused as
  `Invalid JSON: Could not find member '<name>' on object of type
  'RevitCommandInput'.` — live 2026-12-19 for a body-level `request_id`
  (the id rides the `X-Request-Id` HEADER, never the body).
- `execute_raw --dry-run` (PR #269) — the builtin sets `params["dry_run"]=true`
  (`executeraw.go:90-92`) and the payload builder hoists it to a top-level
  `dry_run` (`sseclient.go:203-211`); no `supports_dry_run` gate applies
  because `execute_raw` never consults the schema. Live on a real bridge
  2026-12-15: exit 0, `dry_run:true` in the response, no code executed.

## How to get to it (user POV)

The core loop: "create a wall in feet", "submit and poll", "retry safely".
Everything an agent actually runs goes through here.

## Driving it with the terminal + mock bridge

```powershell
Run "wall" @("--url","http://127.0.0.1:$PORT","create_wall",
    "--start-x","0","--start-y","0","--end-x","5000","--end-y","0","-l","3001")
# exit 0; echo shows start_x/end_x/level_id + element_id  -> flag-mapping oracle

Run "wall-dry" (...,"--dry-run")      # echo dry_run:true, NO element_id
Run "wall-missing" @(...,"create_wall","-l","3001")   # exit 1, Error: --start_x is required (schema GET logged, no execute)
Run "wall-neg" (...,"--end-x","-5",...)               # -5 parsed as value (known past regression)
# C3 probes (PR #382), live 2026-12-22 on a real bridge (disposable Revit 2019); each was first run on the
# pre-#382 client b697b31 to prove it discriminates: trunk sent --is_template t as true (exit 0), printed
# `Warning: cannot parse "abc" as int, skipping` and sent the array (exit 4 "No valid elements found."),
# and answered `Error: --height must be a number`
Run "l3-1-typed-int"  @("--pid","<PID>","create_wall","--start-x","0","--start-y","0","--end-x","5000","--end-y","0","--level_id","311","--height","abc")   # exit 1 "Error: Parameter 'height' must be a number." + Usage, nothing sent
Run "l3-1-typed-bool" @("--pid","<PID>","get_views","--is_template","t","--limit","1")   # exit 1 "Error: Parameter 'is_template' must be a boolean." (same for T and 2)
Run "l3-1-typed-grammar" @("--pid","<PID>","get_views","--limit","1_000")                 # exit 1 "Error: Parameter 'limit' must be an integer." (same for 0x10 and " 3 ")
Run "l3-1-array-index" @("--pid","<PID>","zoom_to_fit","--element_ids","12345,abc")       # exit 1 "Error: Parameter 'element_ids[1]' must be an integer.", no Warning line, nothing sent
Run "l3-2-canonical"  @("--pid","<PID>","--units","length=mm","create_wall","--start-x","0","--start-y","40000","--end-x","5000","--end-y","40000","--level_id","311.0","--dry-run")   # exit 0, data.dry_run true and data.level_id 311 as a JSON number
Run "l3-2-dry-after-refusal" @("--pid","<PID>","create_wall",...,"--height","abc","--dry-run")   # same exit 1 as l3-1-typed-int: the validator precedes the dry-run gate
Run "l3-1-task-count" @("--pid","<PID>","task")   # none of the refused commands above appears in the list

# leading --dry-run (fixed PR #122, live 2026-11-26):
$n0 = (Get-Content "$EV\bridge.log").Count
Run "dry-leading" @("--url","http://127.0.0.1:$PORT","--dry-run","create_wall",...)
# exit 1; stderr exactly "Error: --dry-run must come after the command name"
"requests: " + (((Get-Content "$EV\bridge.log").Count - $n0) / 2)    # 0 (the mock logs 2 lines per request)
Run "dry-unsupported" @("--url","http://127.0.0.1:$PORT","get_units","--dry-run")
# exit 1; "Error: command 'get_units' does not support --dry-run" + "Usage: revit-cli get_units"; schema GET logged, no execute

Run "units-ft" @("--url","http://127.0.0.1:$PORT","--units","length=ft","create_wall",...)
# bridge.log execute line shows units={"length": "ft"}; echo carries units
Run "units-project" @("--url",...,"--units","project","get_units")   # canonical matrix echo
Run "units-bogus" @("--url",...,"--units","bogus","ping")          # exit 1 "invalid --units value: bogus ..." (schema GET logged, no execute)
Run "units-badkind" @("--url",...,"--units","mass=kg","ping")
# SENT to the mock: failed event "Unknown unit kind 'mass' in 'units'. Allowed kinds: length, area, volume, angle." -> exit 4
Run "units-badunit" @("--url",...,"--units","length=yard","ping")  # exit 4 "Unit 'yard' is not allowed for kind 'length'. Allowed units: mm, cm, m, ft, in."

Run "nowait" @("--url","http://127.0.0.1:$PORT","--no-wait","create_wall",...)
# exit 0; "task_id: mock-task-N" on stdout
Run "task-poll" @("--url","http://127.0.0.1:$PORT","task","-ti","mock-task-N")  # completed result (single GET)
Run "task-list" @("--url","http://127.0.0.1:$PORT","task")                     # recent tasks

Run "dedup-1" @("--url","http://127.0.0.1:$PORT","--request-id","dedup-probe","create_wall",...)
Run "dedup-2" @("--url","http://127.0.0.1:$PORT","--request-id","dedup-probe","create_wall",...)
# dedup-2 replays dedup-1's task (bridge.log: request_dedup line); only ONE execute happened

Run "raw-nested" @("--url","http://127.0.0.1:$PORT","raw","-j",
    '{"command":"create_wall","parameters":{"start_x":0,"start_y":0,"end_x":9,"end_y":0,"level_id":3001}}')
# exit 0; proves the raw escape hatch

Run "fail"   (against a --fail-command mock)  # exit 4 + exact failure message on stderr
Run "timeout" (against a --slow-command mock) # exit 3 ("Revit API execution timed out.")
#   plus the stderr hint line: Run 'revit-cli task -ti <id>' later to read
#   the outcome Revit reports.  (sseclient.go:441; the polling
#   fallback's timeout prints a DIFFERENT hint —
#   Run 'revit-cli task -ti <id> --wait 30' to wait for the outcome Revit
#   reports. — sseclient.go:553)
# the `failures` builtin (journaled-failure queries, validation, auth)
# has its own map entry: features/failures-builtin.md

Run "expect-doc" @("--url","http://127.0.0.1:$PORT","--expect-document","A.rvt","get_units")
# exit 0 — proves the flag parses and the request goes out (injected by
#   makeSend for dynamic commands AND built-ins, main.go:297-305); the
#   checked-in mock neither echoes nor logs `expected_document`, so the
#   payload's top-level field is NOT observable here — drive it against a
#   real bridge (document_mismatch) or trust the client-side injection.
Run "expect-blank" @("--url","http://127.0.0.1:$PORT","ping","--expect-document")
# exit 1, "Error: --expect-document requires a value (a document title or
#   full path)" (main.go:100); a blank inline value exits 1 with
#   "...requires a non-empty document title or full path" (main.go:148;
#   PR #306 texts, live 2026-12-15, zero HTTP, before URL resolve)
```

## Gotchas

- The echo oracle proves what the client SENT — model-mutating claims need
  a real bridge (see the bridge skill) or `--dry-run` observation.
- Validation order for a dynamic command: contract-flag pre-validation
  (u6: `--fingerprint` beside `--request-id`, or a bad `--run` id —
  `contractFlagError`, `main.go:164-172`, exit 1, zero HTTP, BEFORE URL
  resolve) → URL resolve → leading
  `--dry-run` check (zero HTTP) → schema GET → `--units` shape (exit 1) →
  unknown parameters (exit 1, PR #168) → required flags (exit 1,
  `dynamic.go:80-94`) → typed values (exit 1, `:96-102`) → dry-run
  support (exit 1, `:104-111`) → execute. So a bogus `--run` on a dead port
  reports the flag error, not `Unknown command`; a bogus spec or a missing flag
  on a dead port reports `Unknown command` instead (the schema GET failed
  first), and an unknown flag beats a missing required flag (live
  2026-12-04: `create_wall --bogus` reports the unknown parameter, not
  `--start_x is required`). "Pre-connect" holds only for built-ins like
  `ping`.
- Unknown-parameter rejection (PR #168; live 2026-12-04) — a flag-like
  arg matching no schema parameter fails client-side with exit 1 and no
  execute: one `Error: unknown parameter '<flag>' for '<name>'` line per
  flag, then `Known parameters: <all declared names>`, then — only when
  the full schema knows the name — `Commands accepting '<param>':
  <up to 3 commands>`, then the usage line. Matching is exact against
  the normalized name (`--element-ids` → `element_ids`); inline
  `--flag=value` is judged by name; negative numbers stay values.
  Excluded from the check: globals in both spellings, `--help`/`-h`,
  `--dry-run`, `--no-wait`, and bound long/dashed/short forms. A
  parameter no command declares skips the suggestion line (live:
  `--colour`). The suggestion fetch uses the TTL-cached full schema, at
  most one request on the error path.
- The mock writes two log lines per request (one with status, one
  without) — divide the line-count delta by 2 to count requests.
- `raw -j` needs valid JSON with a `"command"` key — in a .ps1 script,
  single-quote a literal or read the JSON from a file; inline `$var`
  interpolation still requires a .ps1 script.
- Dedup replay arrives as plain JSON on the SSE path (Content-Type
  dispatch) — the client prints it and exits by the embedded status.
- Exit code 2 is reserved for connection/auth failures
  (`sseclient.go:23-29`); a `--pid` that matches nothing is exit 1.
