# The failures builtin (journaled-failure queries, validation, auth)

## Sub-features

- `failures` — GET builtin (`main.go:682-690`, `failures.go:56`)
  querying `/api/failures`: `failures [--since <RFC 3339 with offset>]
  [--command|-c <name>] [--outcome <committed|rolled_back|dry_run|failed>]
  [--limit|-l <1-500>] [--json|-j]`. Default output is a table; `--json`
  prints the `{"failures":[...],"count":N}` envelope only. The bridge
  side (journal files, retention, outcomes) is mapped in the bridge
  skill, `features/failures-journal.md`.
- Client-side validation — a `--since` without a UTC offset and a
  `--limit` outside 1-500 are refused BEFORE any HTTP request: exit 1
  with text naming RFC 3339 / the 1-500 range (prove by the mock's
  log-timeline: zero new lines). `--outcome` is NOT validated
  client-side — a bogus value is SENT and the server 400 text is
  printed, exit 1.
- Auth — a 401 is exit 1 with NO key hint, but the BODY CHANNEL
  DEPENDS ON THE MODE (live 2026-12-19): table mode prints
  `Error: <error text>` on STDERR and stdout stays EMPTY
  (`failures.go:65-67`), while `--json` prints the raw 401 body on
  STDOUT (`failures.go:61-64`). That differs from the sibling GET
  built-ins (`health`/`status`/`task`), which print the body on stdout
  at any status (`system.go:97-105,:124-132,:173-180`); `task answer`
  maps 401 to exit 2, unlike `failures`.

## How to get to it (user POV)

"Which of my commands got rolled back or failed on this bridge?" — the
journal query, with validation that never needs a server.

## Driving it with the terminal + mock bridge

The mock serves `/api/failures` with a two-record fixture (seq 2
`rolled_back`, seq 1 `committed`, both `execute_raw`) behind the same
Bearer gate as the real bridge (`helpers/mock_bridge.py`). The mock
writes a 43-char `api_key` into its registry file (harness fix live
2026-12-19 — before it the client could not authenticate against
`/api/failures` at all). All drives live-proven 2026-12-19:

```powershell
Run "fail-json" @("--url","http://127.0.0.1:$PORT","failures","--json")
# exit 0; {"failures":[...],"count":2} newest first (seq 2 rolled_back, seq 1 committed)
Run "fail-table" @("--url","http://127.0.0.1:$PORT","failures")   # the same two records as a table
Run "fail-outcome" @("--url","http://127.0.0.1:$PORT","failures","--outcome","rolled_back","--json")   # exit 0, count 1
Run "fail-badoutcome" @("--url","http://127.0.0.1:$PORT","failures","--outcome","bogus")
# exit 1; the SERVER 400 text: "Invalid request: outcome must be one of
# committed, rolled_back, dry_run, failed."
Run "fail-nomatch" @("--url","http://127.0.0.1:$PORT","failures","--command","document_info")
# exit 0; "No journaled failures." (table mode)
$n0 = (Get-Content "$EV\bridge.log").Count
Run "fail-badsince" @("--url","http://127.0.0.1:$PORT","failures","--since","2026-12-16T00:00:00")
# exit 1; the text names RFC 3339; "requests: " + (((log count) - $n0) / 2) -> 0 (zero HTTP)
Run "fail-badlimit" @("--url","http://127.0.0.1:$PORT","failures","--limit","0")   # exit 1, zero HTTP
Run "fail-since-ok" @("--url","http://127.0.0.1:$PORT","failures","--since","2026-12-16T00:00:00+08:00","--limit","1","--json")
# exit 0; count 1
```

No-key journey (a FRESH `REVIT_CLI_DATA_DIR` with no registry file and
no key file — the mock's 401 body is `{"error": "Unauthorized"}`):

```powershell
$env:REVIT_CLI_DATA_DIR = "<fresh-dir>"
Run "fail-nokey" @("--url","http://127.0.0.1:$PORT","failures")
# exit 1; stdout EMPTY, stderr "Error: Unauthorized"; NO exit-2, NO "No API key is available" hint
Run "fail-nokey-j" @("--url","http://127.0.0.1:$PORT","failures","--json")
# exit 1; the raw 401 body {"error":"Unauthorized"} on stdout
```

## Gotchas

- `--json` prints the empty envelope only — the "No journaled
  failures." line belongs to table mode; assert per mode.
- Flag binding is exact-match (`FindArg`), so the aliases are explicit
  pairs: `-c` works only where the builtin declares it (`--command`),
  `-l` only for `--limit`.
- The client-side `--since`/`--limit` validation needs no server —
  drive it against a dead port and the exit codes and texts are
  identical.
