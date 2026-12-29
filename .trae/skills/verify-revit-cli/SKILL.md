---
name: verify-revit-cli
description: Drive the revit-cli Go client (client/skills/revit-cli/revit-cli.exe) the way a user does and prove behavior with evidence — built-ins, instance discovery, schema discovery, dynamic command execution over SSE, units flag, semantic exit codes. Use when asked to verify, prove, regression-test, or demo revit-cli client behavior against a mock bridge (no Revit needed) or a real bridge.
---

# Verify revit-cli (the Go client)

> **Sync**: regenerated 2026-11-23 from main `11e58b3`; re-synced
> 2026-11-26 against main `280899b` (PR #122: leading `--dry-run` is a
> usage error with zero HTTP; `list --json` omits `api_key`); maintained
> 2026-12-03 on main `0773441` (all 5 features re-read from source and
> re-driven live against the mock bridge, 34 drives + cache-request-count
> proofs: doc fixes — `commands` down-error text, the four 401 hint
> texts incl. the schema-fetch no-key variant, `eligible_view_types`
> preserved in the cache, `skill show` stale-binary state); maintained
> 2026-12-03 against main `92e1a59` (all 5 features re-read from source
> and re-driven live, ~45 drives: doc fixes — the schema fallback's
> full-schema GET is conditional on the disk cache (warm cache = only
> the 404 request, proven 2-vs-1 by log deltas) and the fallback matches
> schema aliases too (source-read; wall_create itself stays Unknown));
> maintained 2026-12-04 against main `c1b20ba` (churn-scoped pass: only
> the client dispatch moved since the 92e1a59 pass, PR #168 — re-read
> dynamic-commands.md from source and re-driven live against the mock
> bridge; doc fix — the unknown-parameter rejection surface and its
> precedence over required-flag and dry-run errors); maintained
> 2026-12-12 against main `8822ea9` (churn-scoped pass after batch-3
> PRs #229/#230/#233/#234: new global flag `--expect-document`, new
> builtin `read-only`, mock gained `/api/read-only`; all 5 features
> re-read from source, lock cycle + mismatch re-driven live on a real
> bridge); maintained 2026-12-15 on main `fd52689` (all 5 features
> re-read from source and re-driven live against the mock bridge, ~70
> drives, plus a disposable Revit 2019 for the task late-outcome
> probes: doc fixes — `task` `-ti|--request-id|--wait` and the
> late_outcome hints (PRs #292/#298), `--expect-document`
> title-or-full-path texts (PR #306), the heartbeat-fallback poll
> path, pid-0 registry files surviving `list` (System Idle Process
> answers tasklist), the `--revit` miss text, `list` ignoring
> selectors, `execute_raw --dry-run` forwarding (PR #269), the
> `has_more` notice absent from dynamic-commands, the stale
> `int[]`-via-`raw -j` claim, the schema echo re-marshaled not
> verbatim, `schema <name>` dead-bridge no-cache text, the
> configure/skill side-effect and scope notes, and the cold-cache
> recipe in schema-discovery; harness note — an in-script
> `Start-Process` mock dies with its shell command, a mock that must
> span commands needs a background shell); maintained 2026-12-19
> against main `1f4d745` (the dual-skill maintain pass after the u6
> client wave: all 6 features re-read from source, all 6 re-driven live
> against the mock, ~60 drives, plus the first live pass over the
> agent-loop surface. Doc fixes — the exit-code contract grew to 0-7
> (`--help` hint live-verified; 5/6/7 live in `nextaction.go`, surfaced
> by `decide`/`wait`/`task answer`, never by the SSE path); the Flags
> list grew to eight (`--fingerprint`, `--run`); `task answer` subform
> with its 409→5 / 401→2 mapping; the timeout journeys gained the
> `Run 'revit-cli task -ti <id>' later ...` and `next_action:` stderr
> lines (live-captured on exits 3 and 4); the validation order gained
> the contract-flag pre-validation step BEFORE URL resolve (fp/request-id
> clash and bad `--run` are zero-HTTP exit 1); `--fingerprint` replays
> live on the mock (same derived request id, task replayed); the run
> journal's two-line shape (`sent` line + outcome line under the new
> `runs\` dir) live-verified; `failures` 401 moved to stderr in table
> mode (stdout empty), `--json` keeps the body on stdout; the offline
> `schema` fallback now always emits `read_only` (the Go struct gained
> the field without omitempty); the new write probe (`isWrite` →
> `FetchCommand`) can add one schema GET on the builtin path; stale
> line refs rebased. Harness fix: `helpers/mock_bridge.py` now writes a
> 43-char `api_key` into its registry file — before this the client
> could not authenticate against the mock's Bearer-gated
> `/api/failures` and every failures query 401'd. New feature file:
> `features/agent-loop.md`. Not re-driven: the 401 text matrix
> (2026-12-03 stands), the real-bridge late-outcome `--wait` journey
> (2026-12-15 stands; the bridge pass re-proves the endpoint side));
> maintained 2026-12-22 against main `05637b3` (C8 of the command
> contract, the pass after PR #382 merged; all 7 features re-read from
> source, the typed-flag, array, run-journal and schema probes driven
> against a disposable Revit 2019 on the `main` client, the same refusal
> probes run first on the pre-#382 client `b697b31` to prove they
> discriminate: trunk sends `--is_template t` as true and exits 0, prints
> `Warning: cannot parse "abc" as int, skipping` and sends the array,
> answers `Error: --height must be a number`; `main` refuses all three at
> exit 1 with the wire sentence). Doc fixes — the typed refusal is ONE
> line `Error: Parameter '<name>' must be an integer.|a number.|a
> boolean.|one of: ….`, first failing rule only, then `Usage:`, exit 1,
> nothing sent, no run-journal line; `coerce` uses the validator grammars
> (`t`, `T`, `1_000`, `0x1p4`, `" 3 "` stay strings and are refused;
> `3.0` → 3, `1`/`0` → true/false; a string default is normalized);
> `int[]`/`double[]` keep a bad element and the validator refuses the
> whole array by index — the `cannot parse … skipping` warning and
> `"element_ids": null` payload are gone; `bool[]` has no validator case
> on either side, so a bad element is still SENT (product gap, recorded;
> `client/ARCHITECTURE.md` overclaims); enum and `minimum`/`maximum`
> sentences exist in the validator but no handler declares bounds today,
> so they are unit-test-only; a refused run step journals `status failed`
> / `outcome not_started` / `exit_code 4` with no `error_code` field and
> `run resume` plans `fix_input` at exit 4 (exit 6 is the pending-timeout
> resend and `skip_or_wait` only); the schema struct carries
> `minimum`/`maximum` (omitempty) through the cache but no live schema
> shows them; `next` is a third discovery caller. P8 wall time, trunk vs
> `main`, 10 interleaved `get_views --limit 1` each: 646.7 vs 645.9 ms
> (0.999). Evidence: `dist/verify-bridge-evidence/c8-20261222/`.
> maintained 2026-12-20 against main `b599d12` (the dual-skill maintain
> pass after PRs #358-#361: all 7 features re-read from source, 54
> drives against the mock, client vv3.1.0-125-gb599d12. Doc fixes — the
> PR #361 typed-value gate: `Error: --<flag> must be an integer|a
> number|a boolean` + a `Usage: <cmd>` line, exit 1, no request, sitting
> in the order chain AFTER the required check and BEFORE the dry-run
> check, array flags outside it (`cannot parse "abc" as int, skipping`
> warning, command sent); the exit-1 inventory in
> connection-and-exit-codes and agent-loop gained it (an unsent command
> writes no run journal); `--timeout 0` is a client exit 1 before any
> request; the Flags list is nine; `list --json` carries
> `default_timeout_seconds`; the bare `skill uninstall` in a non-TTY
> helper cancels with exit 0 — use `--target`; the `failures` 401 body
> is pretty-printed, `--limit`/`--since` are client-validated and
> `--outcome` is the bridge's 400 text; `--run` rejects a leading dash;
> the `$wall` recipe variable is defined; stale line refs rebased. Not
> re-driven: the 401 text matrix (2026-12-03 stands), the real-bridge
> journeys (2026-12-15 and 2026-12-19 stand).)
> maintained 2026-12-21 against main `357cd72` (the dual-skill maintain
> pass after PRs #365-#370: all 7 features re-read from source, ~60
> drives against the mock, client vv3.1.0-163-g357cd72. Doc fixes —
> PR #367 refused read: a `/api/health` answer WITHOUT a `host` object
> is an error naming both causes ("the key was not accepted, or the
> bridge has no host state yet (starting or stopping)", `host.go:75-77`,
> live-captured); the `health` builtin stays plain-GET exit 0, but
> `next` exits 2 with `next_action: list_instances` and
> `run resume|continue` exit 2 (`HealthRefused` → `bridgeUnreachable`)
> — and the MOCK's health is liveness-only, so every `next`/`run
> resume` drive against the mock now answers exit 2, not 0; PR #366
> charset noted; harness fact — the mock logs TWO lines only for
> schema GETs (`/api/commands*`); `POST /api/execute` and
> `GET /api/task*` log ONE line each (live count: a ping POST = 3 log
> lines total = 2 schema + 1 execute). Not re-driven: the 401 text
> matrix (2026-12-03 stands), the real-bridge late-outcome `--wait`
> journey (2026-12-15/19 stand).)
> maintained 2026-12-29 against main `b1e0496` (PRs #412 and #417 on
> the client, both from the 2026-12-28 merge wave; client
> `v3.1.0-233-gb1e0496` built from that head and driven against the
> bridge skill's disposable Revit 2019.3.1.0, not the mock — the mock
> cannot raise a decision. Doc fixes — `decide` exit mapping: a 409
> whose body carries `decision_conflict`, `decision_expired` or
> `decision_cancelled` exits **1** with `next_action: read_back |
> revit-cli task -ti <task_id>`, read from `error_code` before the
> status (`decideExit`, `builtin/decisions.go:132-154`); live: a
> settled id and an expired id both exit 1, decline exit 0, `next` on a
> park exit 5 `human_decides`. SSE: the `waiting` frame prints its
> decision once on stdout and each heartbeat with a decision rewrites
> one stderr countdown line `waiting for a person: <remaining> s left of
> <ttl> s` (CR-led, no newline; live `284 s left of 300 s`, `12 s left
> of 15 s`); the "heartbeat (ignored)" note is gone. The real-bridge
> drives live in the bridge skill's evidence folder for this date.)
> maintained 2026-12-29 against main `63f9767` (bridge PR #418, the
> two-button window; scoped to the `decide` choice contract and the
> waiting document's options, client `v3.1.0-236-g63f9767` driven
> against the bridge skill's disposable Revit 2019.3.1.0, not the mock.
> Doc fixes: the choice must be the id of one of the RECORD's options,
> `allow_once` or `decline` on a standalone destructive record and
> `allow_for_task` only on a batch's; `decide <id> allow_for_task` on a
> standalone park (and a bare `allow`) answers 400 `unknown_choice`:
> exit 1, the unchanged `pending` record on stdout, no `next_action:`
> line, and a later `decline` still exits 0 (live); the waiting
> document's `decision.options` mirrors the window's buttons, two for a
> standalone ask and three inside a batch. Harness fact: a Start-Job's
> redirected stdout is empty until the job ends, so read the waiting
> document while parked through `Start-Process
> -RedirectStandardOutput`. Not re-driven: the mock journeys (the
> 2026-12-21 pass stands).)

The app under test is the Go CLI client `client\skills\revit-cli\revit-cli.exe`
(built by `client\build.ps1`, version stamped from `git describe`). It is a
one-shot command: parse args → resolve a bridge URL → HTTP/SSE → print → exit.

## Ground truth (from source, cite when asserting)

**Exit codes** (`internal/client/sseclient.go:23-29`): `0` success; `1` usage
error (unknown command, bad flags, missing required params, an
unconvertible typed value — PR #361, `dynamic.go:96-102`, instance
resolution failure); `2` bridge unreachable / auth rejected; `3` timeout
(`"Revit API execution timed out."`); `4` command failed (any other
`failed`/error response). `5` waiting for a human, `6` not started and
`7` host unresponsive complete the 0-7 contract
(`internal/client/nextaction/nextaction.go:11-19`; surfaced by
`decide`/`wait`/`task answer`, never by the SSE path — agent-loop.md;
the `--help` banner lists all eight, live 2026-12-20). `decide` is the
one builtin that also answers **1** on a 409: since PR #412 the body's
`error_code` `decision_conflict`/`decision_expired`/`decision_cancelled`
means the record is settled and nobody is owed, so the hint is
`read_back`, not a wait (live 2026-12-29). A 400 `unknown_choice` (a
choice the record does not list, such as `allow_for_task` on a
standalone destructive record since bridge PR #418) is exit 1 as well,
with no hint, and the decision stays pending (live 2026-12-29).

**Global flags** (`cmd/revit-cli/main.go:81-159`, manual parsing, both
`--flag value` and `--flag=value`): `--url` (highest precedence) > `--pid` >
`--revit` > single auto-discovered instance > exit-1 guidance table
(`internal/instance/discovery.go:136-179`). `--timeout` seconds (min 1;
`--timeout 0` exits 1 `Invalid --timeout value: 0 (expected a positive
number of seconds)` before any request, `main.go:131-136`; without it
the client sends no `timeout_seconds`, so the bridge applies its
`default_timeout_seconds`, and the client's own wait is bounded by the
default the bridge published in its registry — 120 s only as a
never-sent fallback for a bridge that predates the field,
`sseclient.go:31-52`; live 2026-12-20). `--no-wait` (bare token; sends
`async:true`, drops SSE Accept,
prints `task_id:` and exits 0). `--request-id` (sent as `X-Request-Id`;
empty → auto-generated per invocation). `--units` repeatable: `project`
sentinel or `kind=unit` pairs; mixing both or malformed → exit 1 AFTER URL
resolution + schema fetch, BEFORE any execute request (`main.go:244-278`,
called when `makeSend` is built at `:286`/`:499`). `--expect-document <title or path>` (hint-only, like
`--units`): exit 1 on a missing value (`Error: --expect-document requires a
value (a document title or full path)`, `main.go:99-101`) or a blank one
(`...requires a non-empty document title or full path`, `main.go:146-149`) BEFORE
URL resolve; when set, every request payload gains
top-level `expected_document` and the bridge answers exit 4 with a
`document_mismatch` body when it matches neither the active document's
title nor its path. The `task` builtin also takes `--request-id <id>` and
`--wait <0-60>` (`builtin/system.go:164-214`): one held GET to
`/api/task?request_id=` or `?wait=`, exit code purely by HTTP status (a
timeout snapshot is a 200 → exit 0), with stderr hints for
`late_outcome`/`still_waiting` (`system.go:260-283`) — the mock strips query
strings, so both are only observable against a real bridge (live 2026-12-15:
`task -ti <timed-out-id>` exits 0 with the `--wait 30` hint; `--wait 15`
held until `late_outcome` and printed "Revit finished after the timeout.").

**Isolation**: everything the client persists goes under `REVIT_CLI_DATA_DIR`
when set — instance registry scan (`instances\revit-*.json`), schema cache
(`cache\[servers\]schema-cache*.json` + `schema-etag*.txt`), auth keys
(`servers\apikey_*.txt`). Always point it at a scratch dir.

## Launch

From the repo root, once per session:

```powershell
# 1. Build the binary under test (go vet + build + move into skills dir).
& "d:\Repos\revit-cli-opensource\client\build.ps1"     # throws on failure

# 2. Scratch data dir + evidence dir.
$STAMP  = "verify-<date>"                               # unique per run
$SCRATCH= "d:\Repos\revit-cli-opensource\dist\verify-scratch\$STAMP"
$EV     = "d:\Repos\revit-cli-opensource\dist\verify-evidence\$STAMP"
New-Item -ItemType Directory -Force -Path "$SCRATCH","$EV" | Out-Null

# 3. Start the mock bridge as a LONG-RUNNING background process (it blocks).
#    Run it via a .ps1 script file (inline `$env:` in a shell command gets
#    eaten by the outer shell) with:
$env:REVIT_CLI_DATA_DIR = $SCRATCH
python "<repo>\.trae\skills\verify-revit-cli\helpers\mock_bridge.py" `
    --registry-dir "$SCRATCH\instances" `
    --log-file "$EV\bridge.log" `
    --pidfile "$SCRATCH\bridge.pid"
# stdout: "mock bridge listening on http://127.0.0.1:<port> pid=<n>"
```

Mock ports default to the first free port in **25911-25919** (outside the
real bridge ranges 5011-5070, so a mock can never be mistaken for Revit).
The mock also writes a registry file `revit-2022-<pid>.json` so
auto-discovery works. Parse the port from the listening line or the registry
file — never assume.

**Mock lifetime rule**: a mock started inside a short-lived shell command
dies with that command — and so does a mock started with `Start-Process`
inside a drive script once that script's shell command exits (live
2026-12-15: the f3b restart was dead by the next script). Always launch a
mock that must span several scripts as a background/long-running
command (in Trae: Shell tool with `run_in_background`); an in-script
`Start-Process` mock is fine only when started and stopped inside the same
script. Kill mocks via their pidfile in Cleanup — never by process name.

## Doctor

Read-only; run before the first drive and after anything surprising:

```powershell
$cli = "d:\Repos\revit-cli-opensource\client\skills\revit-cli\revit-cli.exe"
& $cli --version                                # banner + v<tag>[-N-g<sha>]
& $cli configure check                          # "Data directory:" MUST equal $SCRATCH
& $cli --url "http://127.0.0.1:$PORT" health    # {"status":"ok"} exit 0
Get-ChildItem "$SCRATCH\instances"              # mock registry file present
```

If `Data directory:` is not the scratch dir, `REVIT_CLI_DATA_DIR` was lost
between commands — re-set it; do not drive against the real data dir.

## Drive

Harness = the terminal. Capture every drive with a transcript helper
(put this in a .ps1 file, not inline):

```powershell
function Run([string]$name, [string[]]$cliArgs) {
  $out  = & $cli @cliArgs 2>&1
  $code = $LASTEXITCODE
  $out  | Set-Content "$EV\$name.txt"
  Add-Content "$EV\$name.txt" "`n[exit code: $code]"
  Write-Host "==> $name exit=$code"
  return ,@($out, $code)
}
```

Since PR #252 a paged command with a cut page prints one stderr line
(`has_more: true. Run again with --offset <offset+count> …`); the `Run`
helper merges both streams, so that line lands in the transcript of any
driven paged command against a real bridge — expected content, not
noise. Against the mock the served schemas never produce `has_more`, so
mock drives stay silent.

The strongest oracle: the mock's `completed` result **echoes the exact
request payload** — parameters, top-level `units`, `dry_run`, `request_id` —
and `bridge.log` records **two lines per schema GET** (`/api/commands`,
`/api/commands/{name}` — one with the status, one without);
`POST /api/execute` and `GET /api/task*` log **one line** each (live
2026-12-21: a `ping` drive added 3 log lines = 2 for the schema GET + 1
for the execute POST, and a dedup replay adds a `request_dedup` line).
Count schema-GET requests as `(lines_after - lines_before) / 2` only
when the window contains no POST or task GET; count POSTs/task GETs
one line each. Cross-check transcripts against the log.

`Run` returns `,@($out, $code)`; when a caller captures that into a
variable the output is an array and a regex over it sees `Length : 12`
rather than the JSON — read the transcript file back (`Get-Content
"$EV\$name.txt" -Raw`) when extracting ids or asserting on text.

Cover the mapped features (one drive each minimum, see `features/`):

1. `features/connection-and-exit-codes.md` — ping/health/status + the full
   exit-code matrix incl. dead-port behavior (ping=2, health=1).
2. `features/instance-discovery.md` — registry discovery, list enrichment,
   dead-PID cleanup, selector precedence, multi-instance guard.
3. `features/schema-discovery.md` — commands/catalog/schema, cache TTL,
   ETag/304, stale fallback, dynamic `--help` with unit kinds, did-you-mean.
4. `features/dynamic-commands.md` — flag parsing, required validation,
   typed-value validation (PR #361: exit 1, unsent), dry-run,
   `--units` injection and pre-connect rejection, SSE execution,
   `--no-wait` + `task -ti`, `--request-id` dedup, failure exit codes.
5. `features/configure-and-skill.md` — the read-only paths only
   (`configure check/port`, `skill show`, `skill install --list`).
6. `features/failures-builtin.md` — the `failures` builtin:
   journaled-failure queries against the mock's `/api/failures`,
   client-side validation, and the no-key 401 journey.
7. `features/agent-loop.md` — the u6 unattended loop: `--run` journal +
   `run resume`, `--fingerprint` request ids, `next`/`decide`/`wait`,
   `task answer`, the `next_action:` hints on exits 2/3/4 and the
   exit-5/6/7 contract (decisions need a real bridge; the fingerprint
   and journal journeys run on the mock — where `next` and `run
   resume` answer exit 2 since PR #367, because the mock's health is
   liveness-only and a refused read is now an error).

Against a **real** bridge, the same drives work with `--pid`/`--revit`
instead of `--url`; only run document-mutating commands with `--dry-run`
first, and never run `configure setup/teardown` or `skill install` outside
scratch targets.

## Evidence

Everything lands in `dist\verify-evidence\<stamp>\` (gitignored, survives
cleanup):

| File | Proves |
|------|--------|
| `NN-*.txt` | Full transcript per drive: stdout+stderr + `[exit code: N]` |
| `bridge.log` | What the client actually sent (paths, bodies, request ids) |
| cache/registry listings | Client-side state changes (schema cache, registry cleanup) |

Proof standards: drive the **built binary** (not `go run`); assert exit codes
explicitly; prove cache behavior by request-count deltas in `bridge.log`,
not by output identity; prove discovery cleanup by the registry file
disappearing; the only mock is at the HTTP boundary.

## Cleanup

Kill what you started; keep the evidence:

```powershell
$mockPid = Get-Content "$SCRATCH\bridge.pid" -ErrorAction SilentlyContinue
if ($mockPid) { Stop-Process -Id $mockPid -Force -ErrorAction SilentlyContinue }
Remove-Item -Recurse -Force $SCRATCH -ErrorAction SilentlyContinue
Get-ChildItem $EV        # evidence must still be here
```

Run this after every failed iteration too.

## Helpers

- `helpers/mock_bridge.py` — the mock bridge (Python 3.8+, stdlib only).
  Implements the routes the client touches, per the bridge source:

  ```powershell
  python mock_bridge.py [--port N]          # default: first free in 25911-25919
                        [--fail-command NAME]   # that command returns a failed event
                        [--no-documents]        # 404 on /api/documents
                        [--slow-command NAME]   # that command exceeds the client budget -> timeout exit 3
                        [--registry-dir DIR] [--revit-version 2022]
                        [--log-file F] [--pidfile F]
  ```

  Routes: `/api/health`, `/api/status`, `/api/identity`, `/api/auth/status`,
  `/api/documents` (404 with `--no-documents`), `/api/llms.txt`,
  `/api/commands` (ETag/304), `/api/commands/{name}` (200/304/404),
  `/api/catalog`, `/api/task[/{id}]`, `/api/raw-mode` (GET/POST),
  `/api/read-only` (GET/POST, mirrors raw-mode so the client's
  `read-only` builtin can be driven against the mock),
  `POST /api/execute` — SSE frames `accepted`/`progress`/`heartbeat`/
  `completed`/`failed`, sync JSON when no SSE Accept, `async:true` pending
  receipt, `X-Request-Id` dedup replay, units-contract validation with
  allowed-list errors, `dry_run` echo without `element_id`. Since
  2026-12-19 the mock writes a random 43-char `api_key` into its
  registry file, so Bearer-gated routes (`/api/failures`) are drivable;
  the client picks the key up from the registry like it does for a real
  bridge.

  Command schemas served: `ping`, `create_wall` (unit_kind length params +
  height default 3000 — the live bridge no longer declares that default;
  the mock keeps it as a defaults-injection oracle), `get_units`
  (supports_dry_run false — the dry-run-unsupported case), `elements`,
  `delete_elements` — plus whatever `--fail-command` / `--slow-command`
  name you pass. Binds `127.0.0.1` only: use `--url http://127.0.0.1:$PORT`.

## Known environment traps

- PowerShell inline `$var`/`$env:` in a shell command gets eaten by the
  outer shell — every script with variables goes in a `.ps1` file.
- A function that both `Write-Output`s diagnostics and returns a value
  pollutes the return — use `Write-Host` for progress lines.
- A `Run` that returns `,@($out,$code)` wraps stderr records as
  `RemoteException` objects; `ForEach-Object { "$_" }` before writing the
  transcript, and read the file back for assertions (see Drive).
- In a `.ps1`, `\"` inside a `-j`/`-d` JSON value reaches the exe as a
  literal backslash (`Invalid JSON` / 400). Write the JSON to a file and
  pass `(Get-Content $file -Raw)` as ONE token; `-f` formatting doubles
  the braces (`{{`/`}}`).
- The schema cache TTL is 30 min: a second `commands` within TTL issues no
  request (prove via the two-lines-per-request log delta), `--refresh`
  forces revalidation (304 when the ETag matches).
