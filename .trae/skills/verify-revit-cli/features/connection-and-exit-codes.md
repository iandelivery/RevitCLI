# Connection commands and the exit-code contract

## Sub-features

- `ping` — builtin that forwards `{"command":"ping"}` over SSE; consumes
  `accepted` (prints `task_id:` to stderr) → `progress` (stderr, `\r`) →
  `completed` (result JSON on stdout, exit 0) or `failed` (stderr; exit 4,
  or exit 3 when the message is exactly `"Revit API execution timed out."`).
- `health` / `status` — plain GET pretty-print JSON, exit 0; these never use
  the SSE path and never produce codes 2-4 — connect failure is exit 1.
  Since PR #367 a 200 `/api/health` whose body has NO `host` object is a
  refused read for the host-consuming commands (`next`, `run resume`,
  the journal probe): `FetchHost` errors with "GET /api/health answered
  without the host state: the key was not accepted, or the bridge has no
  host state yet (starting or stopping)" (`host.go:75-77`; live
  2026-12-21 against the liveness-only mock) — the `health` BUILTIN
  itself still prints the body and exits 0, so the same liveness-only
  answer yields `health` exit 0 but `next` exit 2 (`nextaction.go:121-122`,
  see agent-loop.md). PR #366: every JSON POST body the client sends
  names `charset=utf-8` (`contenttype.go`), invisible to the mock (it
  logs no headers) — pinned by the Go tests.
  `read-only` without flags joins this GET family (it queries
  `/api/read-only`, exit 0; on the mock and the real bridge alike); with
  `--enable`/`--disable` it POSTs instead (still plain HTTP, exit 0), and
  `--enable --disable` together is a usage error (exit 1, zero HTTP).
- Dead port — `ping` (SSE transport failure) exits **2**; `health`/`status`
  (builtin GET path) exit **1**. Error text goes to stderr on both.
- Auth rejection — a 401 on execute (`ping`, dynamic commands) or on the
  schema fetch prints key guidance and exits 2. On the GET built-ins
  (`health`/`status`/`task`) a 401 is **exit 1** with the body on stdout
  and no hint. Three client-side texts: no key found → "No API key is
  available for this bridge. Run 'revit-cli configure setup' to sync
  keys, or update the bridge add-in and restart Revit so it publishes
  its key."; wrong key → "The API key was rejected. Run 'revit-cli
  configure setup' to re-sync keys, or restart Revit if you just updated
  the bridge add-in."; schema fetch with no key at all → "The bridge at
  <url> rejected the request: no API key is available (401)." + the
  sync-keys hint (all exit 2). Schema fetch with a wrong key → "The
  bridge at <url> rejected the API key (401)." + the same hint, exit 2.
- Timeout — `--timeout` (min 1; the DEFAULT is 0 = not sent, so the
  bridge's `default_timeout_seconds` — 180 — governs, falling back to
  120 s only when the registry field is absent — the flag help at
  `main.go:224`, the registry default at `main.go:284`,
  `sseclient.go:34,47-58`, `waitSeconds` at `sseclient.go:154-162`) is
  sent as `timeout_seconds`
  and enforced only in the polling fallback (`Task <id> timed out after
  N seconds.`, exit 3). An EXPLICIT `--timeout 0` — like any non-integer
  or negative value — never leaves the client: `parseGlobalOptions`
  exits 1 with `Invalid --timeout value: <value> (expected a positive
  number of seconds)` on stderr (no `Error:` prefix) before URL resolve
  and any request (`main.go:131-136`; live 2026-12-20: `--timeout 0` →
  exit 1 with exactly `Invalid --timeout value: 0 (expected a positive
  number of seconds)`). The bridge's own timeout arrives as a `failed`
  event with the exact message below. Separately, a live SSE stream that
  sees no frame for 30 s is aborted and the client polls the last
  accepted task
  (`sseclient.go:340,349-357,468-474,479-555`) — that path can
  produce exit 3 (client-side timeout message) or exit 2 when no task_id
  was accepted. Since the u6 wave the timeout journeys print two extra
  stderr lines (live 2026-12-19): the SSE `failed` frame adds
  `Run 'revit-cli task -ti <id>' later to read the outcome Revit reports.`
  (`sseclient.go:441`), the polling timeout adds
  `Run 'revit-cli task -ti <id> --wait 30' ...` (`sseclient.go:553`),
  and both close with a `next_action:` hint (see the agent loop,
  features/agent-loop.md).
- `task` — `task [-ti <id> | --request-id <id>] [--wait <0-60>] [--json]`
  and since the u6 wave `task answer <id> --button <b>`:
  the query form is
  one GET (`/api/task/{id}`, `/api/task?request_id=`, optionally held up
  to 60 s by the bridge's `wait` param). The client exits purely by HTTP
  status — a timeout snapshot is a 200 → **exit 0**, with stderr hints
  for `late_outcome`/`still_waiting` (PRs #292/#298; live 2026-12-15 on
  a real bridge: `task -ti <timed-out-id>` exits 0 with "No outcome yet.
  Do not resend until the model is read back. Run again with --wait 30.",
  and `--wait 15` held ~2 s until the late outcome and printed "Revit
  finished after the timeout. The response is in late_outcome.result.";
  a `skipped` late outcome gained its own "Never started. The request
  can be sent again." line, `system.go:269-278`).
  connect failure or non-2xx → exit 1 (a 404 task prints the body).
  The ANSWER form maps 409 (nothing held) → exit **5**, 401/503 → exit
  **2**, 400/404 → exit 1 (`system.go:204-209`) — only observable
  against a real bridge (the mock has no answer route).
- `failures` — GET builtin (`main.go:682-690`, `failures.go:56`)
  querying `/api/failures` with `--since`, `--command|-c`, `--outcome`,
  `--limit|-l`, `--json|-j`; a 401 is exit 1 with no hint — table mode
  prints `Error: <text>` on STDERR (stdout empty), `--json` keeps the
  body on stdout (full drives in features/failures-builtin.md).
- `--version` — banner + `revit-cli <git describe>` + `Author: Ian Chan`
  + the skill-install hint (`main.go:212`).
  Bare/`--help` prints the banner and the exit-code contract hint; the
  Flags list shows NINE entries — cobra's `-h, --help` plus the eight
  persistent flags `--url --pid --revit --timeout --no-wait
  --request-id --fingerprint --run` (`main.go:221-228`; live
  2026-12-20: `--fingerprint`, `-h, --help`, `--no-wait`, `--pid`,
  `--request-id`, `--revit`, `--run`, `--timeout`, `--url`);
  `--units` and `--expect-document` appear only in the hint text, whose
  exit-code line now reads "0 success, 1 usage error, 2 bridge
  unreachable or auth rejected, 3 timed out and the command still runs,
  4 command failed, rolled back or an unknown write, 5 waiting for a
  human, 6 not started (resend with a new request id), 7 host
  unresponsive" (`main.go:186-187`, live 2026-12-19). Codes 5-7 are
  defined in `nextaction/nextaction.go:11-20` and surfaced by `decide`,
  `wait --human`, `task answer` and `next` — never by the SSE execute
  path, which still exits only 0-4. One `decide` refinement since PR
  #412 (`decideExit`, `builtin/decisions.go:132-154`): a 409 whose body
  carries `decision_conflict`, `decision_expired` or
  `decision_cancelled` is exit **1**, not 5, with the stderr hint
  `next_action: read_back | revit-cli task -ti <task_id>` — nobody is
  owed any more, so 5 would send a person to a settled record (live
  2026-12-29 against the bridge: conflict and expired both exit 1).
  The hint's exit-6 wording predates
  PR #378: since then 6 is only the pending-timeout resend (and
  `skip_or_wait` for a still-pending step), while a step the bridge
  REFUSED (`status failed` + `outcome not_started`) plans `fix_input` at
  exit 4 on `next`/`run resume` (`nextaction.go:127-128,149-150`; live
  2026-12-22) — the help string itself was not updated (product
  observation, recorded). `--expect-document <title or path>`
  is a global value flag like `--units` — a missing value exits 1 with
  "Error: --expect-document requires a value (a document title or full
  path)" (`main.go:100`) and a blank one with "...requires a non-empty
  document title or full path" (`main.go:148`, PR #306 texts, zero
  HTTP); a mismatched document turns any
  command (including `ping`) into exit 4 with a `document_mismatch` body
  (live 2026-12-12: `--expect-document no-such-doc ping` → 4,
  `--expect-document model document_info` → 0). The other client-side
  exit 1 of the dynamic path is the typed-value validator (PR #361,
  issue #248; grammar replaced by PR #382): an `int`/`double`/`bool`
  flag whose text fails the bridge grammar prints ONE line `Error:
  Parameter '<name>' must be an integer.` / `must be a number.` / `must
  be a boolean.` (or `must be one of: …` for an enum) plus a
  `Usage: <command> ...` line with NO `revit-cli` prefix, after the
  schema GET and before any `/api/execute` (`dynamic.go:96-102`; live
  2026-12-22 on a real bridge: `create_wall ... --height abc` → `Error:
  Parameter 'height' must be a number.`, `get_views --is_template t` →
  `Error: Parameter 'is_template' must be a boolean.`, exit 1, no task on
  the bridge). Array flags ARE gated element by element since PR #382:
  `zoom_to_fit --element_ids 12345,abc` → `Error: Parameter
  'element_ids[1]' must be an integer.`, exit 1, nothing sent —
  features/dynamic-commands.md.

## How to get to it (user POV)

The first thing after install: point the CLI at a bridge and run `ping`;
`health`/`status` are the diagnostics when ping misbehaves.

## Driving it with the terminal + mock bridge

```powershell
Run "ping"   @("--url","http://127.0.0.1:$PORT","ping")    # exit 0; stdout result JSON
Run "health" @("--url","http://127.0.0.1:$PORT","health")  # exit 0; {"status":"ok"}
Run "status" @("--url","http://127.0.0.1:$PORT","status")  # exit 0; {"server_running":true,...}
Run "ping-dead"   @("--url","http://127.0.0.1:25999","ping")   # exit 2
Run "health-dead" @("--url","http://127.0.0.1:25999","health") # exit 1
```

Timeout path (exit 3): start a second mock with `--slow-command ping`, then
`ping` against it returns a `failed` event carrying the exact bridge timeout
message → exit 3. Failure path (exit 4): `--fail-command create_wall` mock +
any VALID create_wall drive (exit 4 + `next_action: fix_input | revit-cli
failures`; live 2026-12-20) — a bad typed value (`--height abc`) exits 1
unsent, so the `--fail-command` setting never fires for it.

401 paths (live 2026-11-26) — a stdlib 401 mock is enough, no real bridge:

```powershell
@'
import json,sys
from http.server import BaseHTTPRequestHandler,HTTPServer
class H(BaseHTTPRequestHandler):
	def log_message(self,*a): pass
	def _r(self):
		b=json.dumps({"error":"Unauthorized.","auth_enabled":True}).encode()
		self.send_response(401); self.send_header("Content-Type","application/json")
		self.send_header("Content-Length",str(len(b))); self.end_headers(); self.wfile.write(b)
	do_GET=do_POST=_r
HTTPServer(("127.0.0.1",int(sys.argv[1])),H).serve_forever()
'@ | Set-Content "$SCRATCH\m401.py"
$p401 = Start-Process python "$SCRATCH\m401.py 25998" -WindowStyle Hidden -PassThru
Run "401-ping-nokey"  @("--url","http://127.0.0.1:25998","ping")        # exit 2 + "No API key is available" hint
Run "401-health"      @("--url","http://127.0.0.1:25998","health")      # exit 1, body on stdout, no hint
"wrong" | Set-Content "$SCRATCH\servers\apikey_localhost_25998.txt"
Run "401-ping-wrong"  @("--url","http://127.0.0.1:25998","ping")        # exit 2 + "The API key was rejected" hint
Run "401-create_wall" @("--url","http://127.0.0.1:25998","create_wall") # exit 2 "rejected the API key (401)" (schema fetch)
Remove-Item "$SCRATCH\servers\apikey_localhost_25998.txt"; Stop-Process -Id $p401.Id -Force
```

## Gotchas

- `ping` prints the result on stdout after a `\n`; progress lines live on
  stderr with `\r` — capture with `2>&1` and assert on the exit code, not on
  stdout purity.
- Both loopback spellings work against the real bridge (it binds both
  prefixes); the mock binds `127.0.0.1` only — use `127.0.0.1` with `--url`
  in every mock drive.
- Exit codes are the contract: the SSE execute path defines 0-4
  (`sseclient.go:23-29`) and the agent-loop builtins add 5/6/7
  (`nextaction.go:11-20`) — the `--help` hint lists all seven; any doc
  or assertion that says "failed = exit 1" is wrong — that is
  usage-error territory.
