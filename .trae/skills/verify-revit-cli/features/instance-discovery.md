# Instance discovery, list enrichment, targeting

## Sub-features

- Registry discovery — reads `revit-*.json` files from
  `<data-dir>\instances`; each carries `pid, version, port, document?,
  started_at, hostname, commands_count, default_timeout_seconds?,
  api_key?`.
- Liveness + dead-PID cleanup — every discovered PID is checked via
  `tasklist`; a dead PID means the registry file is **deleted** and the
  entry dropped. A registry file that fails to PARSE is skipped but NOT
  deleted. A parseable file whose pid is dead is deleted — **except pid
  0 on the CLIENT side**: the client preserves pid 0
  (`discovery.go:111-116,216-227` — `tasklist` answers for the System
  Idle Process), so a `pid: 0` file survives `list`'s cleanup and shows
  as a `- (unreachable)` row (live 2026-12-15). The BRIDGE has no such
  exception: its `CleanupStale` deletes dead-PID registry files at
  STARTUP (`InstanceRegistry.cs:77-80,174-191`), so a pid-0 file only
  survives until a bridge restarts. If `tasklist` itself fails
  the PID counts as alive. Sort: version desc, pid asc.
- `list` enrichment — per instance, concurrent `GET /api/documents`
  (2 s timeout, auth header) merges `documents`, `active_path`,
  `reachable`. DOCUMENT column: unreachable → `- (unreachable)`;
  active path ( + ` (N open)` when more docs); docs without active →
  `- (N open)`; else `-`. `--json` prints the enriched array with the
  registry's `api_key` **stripped** (blanked before encoding, `omitempty`
  drops the key — fixed PR #122, live 2026-11-26): the only keys are
  `pid, version, port, started_at, hostname, commands_count, reachable`
  plus `document`/`documents`/`active_path` when known, plus
  `default_timeout_seconds` when the registry file carries a non-zero
  value (`omitempty` on `InstanceInfo`, `discovery.go:32`; live
  2026-12-20: a planted entry printed `"default_timeout_seconds": 240`,
  the mock's own file carries none and printed no such key). The registry
  FILE still holds the key and `APIKeyFor` still reads it for auth.
  Empty list still exits 0 with a plain-text notice, also under `--json`.
- Targeting precedence — `--url` > `--pid` (exact registry match) >
  `--revit` (first matching version, no ambiguity error) > auto-select when
  exactly one live instance. Multiple live instances without a selector →
  instance table on **stdout** (`fmt.Printf`), only the "Multiple Revit
  instances detected." header and the "Use --pid ..." hint on stderr, exit 1;
  zero instances → guidance + exit 1. `--pid` with no match → exit 1 "No
  running Revit instance with PID N found."; `--revit` with no match →
  exit 1 "No running Revit N instance found." (live 2026-12-15);
  `--revit` outside 2019-2099
  or a non-positive `--pid` → exit 1 before discovery. `list` itself
  ignores all three selectors (`needsURL=false`, `main.go:749`): a typed
  `list --pid N` still lists every instance rather than erroring.

## How to get to it (user POV)

"Which Revits are running and which will my commands hit?" — `list` answers
it; the selectors pin one.

## Driving it with the terminal + mock bridge

The mock writes its own registry file (live PID, port chosen from
25911-25919) and THAT file is the discovered instance; every other row in
these drives is a planted entry. Give a planted live-PID entry a port
OUTSIDE the mock's range (1 below — nothing listens there), or the row
can point at the mock itself (live 2026-12-20: pid 4 planted on 25918,
inside the range, showed `reachable: false` while the mock had drawn
25911; the same plant on the mock's own port would have probed the
mock). A `--pid` probe needs a registry file to match: 999999 has none
(the miss case below); the planted pid-4 rows are for `list` only — no
drive pings them. Plant extra entries for the guard journeys:

```powershell
Run "list"      @("list")                          # mock row; DOCUMENT shows the mock's active path (a mock-only value, live /api/documents)
Run "list-json" @("list","--json")                 # enriched JSON array incl. reachable:true; NO api_key key on any row
Run "ping-auto" @("ping")                          # exit 0 — single-instance auto-selection
Run "ping-pid"  @("--pid","<mockpid>","ping")      # exit 0
Run "ping-revit" @("--revit","2022","ping")        # exit 0 (mock registers as 2022)
Run "ping-pid-miss" @("--pid","999999","ping")     # exit 1 "No running Revit instance with PID 999999 found." (live 2026-12-20)

# api_key canary (fixed PR #122, live 2026-11-26): plant a registry file
# with a key; PID 4 is alive, port 1 has no listener -> reachable:false
# (live 2026-12-20 re-run with a planted default_timeout_seconds of 240)
Set-Content "$env:REVIT_CLI_DATA_DIR\instances\revit-2023-4.json" '{"pid":4,"version":2023,"port":1,"started_at":"2026-11-26T00:00:00Z","hostname":"localhost","commands_count":0,"default_timeout_seconds":240,"api_key":"LEAK-CANARY"}'
Run "list-json-canary" @("list","--json")
# the pid-4 row: "reachable": false and "default_timeout_seconds": 240; output contains NEITHER "LEAK-CANARY" NOR "api_key"; the registry file still contains the canary
Remove-Item "$env:REVIT_CLI_DATA_DIR\instances\revit-2023-4.json"

# multi-instance guard: PID 4 (System) is always alive
Set-Content "$env:REVIT_CLI_DATA_DIR\instances\revit-2020-4.json" '{"pid":4,"version":2020,"port":1}'
Run "ping-multi" @("ping")                          # exit 1; table on stdout, header + "Use --pid" hint on stderr
Remove-Item "$env:REVIT_CLI_DATA_DIR\instances\revit-2020-4.json"

# dead-PID cleanup
Set-Content "$env:REVIT_CLI_DATA_DIR\instances\revit-2021-999999.json" '{"pid":999999,"version":2021,"port":25914}'
Run "list-stale" @("list")                          # 2021 row absent AND the file is gone from instances\
Test-Path "$env:REVIT_CLI_DATA_DIR\instances\revit-2021-999999.json"   # False

# unreachable enrichment: restart nothing — point a fake-but-alive entry at a dead port
Set-Content "$env:REVIT_CLI_DATA_DIR\instances\revit-2022-4.json" '{"pid":4,"version":2022,"port":1}'
Run "list-unreachable" @("list")                    # DOCUMENT shows `- (unreachable)` for that row
Remove-Item "$env:REVIT_CLI_DATA_DIR\instances\revit-2022-4.json"
```

With `--no-documents` on the mock, `list` shows `- (unreachable)` for the
mock itself and still exits 0 — the pre-documents bridge behavior.

## Gotchas

- Fake registry entries must use a **live** PID (4 on Windows) or they are
  cleaned before the assertion runs.
- `--revit` picks the first match silently when several instances share a
  version — pin with `--pid` in every drive that mutates state.
- Discovery happens inside the CLI process: isolation depends on
  `REVIT_CLI_DATA_DIR` being set in the exact shell that runs the exe.
  Without it the data dir cascades `%LOCALAPPDATA%\revit-cli` →
  `%USERPROFILE%\.revit-cli` → exe dir (creating dirs as a side effect);
  the bridge's cascade ends at `%APPDATA%\revit-cli` instead of the exe
  dir (`cache.go:203-231` vs `CliDataDirectory.cs:53-55`).
- `list --json` prints plain text (not JSON) when zero instances — guard
  the `ConvertFrom-Json`.
- `client/internal/client/discovery/instances.go` holds an unused
  `ResolveBaseURL` that errors on `--revit` ambiguity; the live path is
  `instance.ResolveURL`, which picks the first match. Do not "fix" the
  doc to match the dead code.
