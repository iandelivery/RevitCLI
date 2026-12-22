# Schema discovery: commands / catalog / schema, cache, help

## Sub-features

- `commands` — full schema via the cache-aware fetcher; prints bridge
  version + one line per command. `--refresh` forces HTTP revalidation.
  Bridge down with no cache → exit 1 "Cannot fetch command schema from
  bridge." (no URL in the text; the URL form is catalog/llms only).
  Per-command defs carry `eligible_view_types` (schema-declared view
  gates) and the field survives the disk-cache round-trip. Since PR #382
  the Go struct also carries `minimum`/`maximum` per parameter
  (`models/schema.go:53-54`, omitempty) through the same round-trip and
  the Go-marshalled offline `schema <n>` fallback (`commands.go:90`), but
  no handler declares bounds today (0 hits under the bridge's `Handlers`),
  so a live schema and the cached file show neither key, and `--help`
  renders no bounds (`dynamic.go:235-245`; live 2026-12-22:
  `schema create_wall` → only `unit_kind` lines, the cache file has 0
  `minimum`/`maximum` matches).
- `catalog` — lightweight `GET /api/catalog` (name/category/summary),
  grouped by category; never cached; exit 1 when the bridge is down.
- `schema <name>` — per-command `GET /api/commands/{name}` first (a raw
  GET: no cache, no ETag), then falls back to a full-schema match on
  `cmd.Name` ONLY (no alias matching here); both miss → exit 1
  `Command '<n>' not found in schema.` When the bridge is down and no
  cache exists at all, the fallback `Fetch` returns nothing and the
  exit-1 text is instead `Cannot fetch command schema from bridge.`
  (live 2026-12-15 against a 401 mock; on that path the text stays
  generic even for a 401, `commands.go:82-87`, while dynamic dispatch
  prints 401-specific guidance, `main.go:561-573`, invoked at
`main.go:505` and `:534`). The fallback's
  full-schema GET
  is CONDITIONAL on the disk cache (fetcher.go returns the fresh cache
  without a request); keep the three cache states DISTINCT (live
  2026-12-17; `cache.go:137-145`, `fetcher.go:121-127,140-146`):
  COLD — no cache json and no ETag file → 404 + full schema 200
  (2 requests); WARM — json mtime inside the 30-min TTL → only the 404
  fires (1 request; a data dir that already ran `commands` counts as
  warm); EXPIRED — json mtime past the TTL → 404 + 304 (2 requests):
  revalidation triggers on the CACHE JSON's staleness, while the
  If-None-Match gate is the ETag file's EXISTENCE, not its freshness.
  (The earlier "cold/expired → 404 + 200" claim was wrong.)
  The
  process cache in `FetchCommand` serves dynamic
  dispatch only and never survives between CLI invocations.
- Cache — per-server files under `<data-dir>\cache\servers\`:
  `schema-cache_{host_port}.json` + `schema-etag_{host_port}.txt` (host
  dots and the port colon → `_`; auto-discovery keys as `localhost_<port>`,
  `--url http://127.0.0.1:<port>` as `127_0_0_1_<port>` — different
  files). TTL 30 min; `Load` enforces mtime ≤ TTL; 304 responses
  `Touch()` the cache (extend TTL); network failure falls back to stale
  cache; atomic tmp+rename save. A 304 needs both files: an orphan ETag
  yields a 200.
- Dynamic `--help` — rendered from the schema: usage line, per-param
  `--name <type>` + `(required)`/`(default: v)` + `[unit kind: <kind>]` +
  `[-short]`, dry-run note, examples. Usage prints underscore names while
  examples use dashes; `[--dry-run]` ends the usage line. Works offline
  from stale cache, exit 0; online it issues the per-command
  `GET /api/commands/{name}` via `FetchCommand` (only `/api/execute` is
  skipped; the full-schema GET fires only when that misses).
- Did-you-mean — unknown command after full-schema resolution prints up to
  3 Levenshtein suggestions (`Did you mean: a, b, or c?`, distance ≤
  len/2, alphabetical ties, aliases scored but the primary name printed)
  and exits 1. Purely client-side; no suggestions when the schema is
  unavailable (dead port → `Unknown command: <name>` + the generic hint).

## How to get to it (user POV)

"What can this bridge do, and what flags does `create_wall` take?" — the
schema surface; `--help` is the per-command cheat sheet an agent reads
before executing.

## Driving it with the terminal + mock bridge

```powershell
$n0 = (Get-Content "$EV\bridge.log").Count          # the mock logs 2 lines per request
Run "commands"  @("--url","http://127.0.0.1:$PORT","commands")   # exit 0; GET /api/commands 200 in log
"requests: " + (((Get-Content "$EV\bridge.log").Count - $n0) / 2)  # 1
Run "commands-cached" @("--url","http://127.0.0.1:$PORT","commands")
"requests: " + (((Get-Content "$EV\bridge.log").Count - $n0) / 2)  # still 1 (TTL cache: zero new requests)
Test-Path "$SCRATCH\cache\servers\schema-cache_127_0_0_1_$PORT.json"   # True
Get-Content "$SCRATCH\cache\servers\schema-etag_127_0_0_1_$PORT.txt"   # the mock ETag, quote-stripped

Run "commands-refresh" @("--url","http://127.0.0.1:$PORT","commands","--refresh")
# log shows GET /api/commands 304 (If-None-Match matched the mock ETag); cache mtime bumped

Run "catalog" @("--url","http://127.0.0.1:$PORT","catalog")       # grouped index under "Bridge version: <catalog_version>"
Run "catalog-json" @("--url","http://127.0.0.1:$PORT","catalog","--json")

Run "schema-wall" @("--url","http://127.0.0.1:$PORT","schema","create_wall")  # params incl. unit_kind; ONE GET
Run "schema-404-warm" @("--url","http://127.0.0.1:$PORT","schema","definitely_not_a_command")  # exit 1; log: ONLY the 404 (the `commands` run above warmed this data dir)
# the three cache states are DISTINCT (live 2026-12-17):
# COLD cache = a FRESH REVIT_CLI_DATA_DIR (no cache json, no ETag file):
$env:REVIT_CLI_DATA_DIR = "<fresh-dir>"
Run "schema-404-cold" @("--url","http://127.0.0.1:$PORT","schema","definitely_not_a_command")  # exit 1; log: 404 + full schema 200 (2 requests)
# EXPIRED cache = the json mtime backdated past the 30-min TTL: log: 404 + 304
#   (revalidation fires on the CACHE JSON's staleness; the If-None-Match gate is
#    the ETag file's EXISTENCE, not its freshness)

Run "help-wall" @("--url","http://127.0.0.1:$PORT","create_wall","--help")
# shows: --height <double> (default: 3000)  [unit kind: length]   (the MOCK schema; the live bridge no longer sets a default)
# log: GET /api/commands/create_wall, no execute

Run "did-you-mean" @("--url","http://127.0.0.1:$PORT","creat_wall")  # exit 1 + "Did you mean: create_wall?"
```

## Gotchas

- Cache proof = request-count delta in `bridge.log`; identical stdout does
  not distinguish 200-from-cache vs 304.
- The per-command GET (`schema <name>`, dynamic dispatch) sends no
  `If-None-Match` — only the full-schema fetch revalidates.
- Stale-cache fallback: kill the mock, then `commands` still prints the
  cached list (proving offline resilience); `create_wall --help` likewise.
  `catalog` has no cache and exits 1 when the mock is down.
- Auto-discovery caches as `localhost_<port>` while `--url 127.0.0.1`
  caches as `127_0_0_1_<port>` — the two do not share a cache file.
- `read_only` visibility is uneven by design (live 2026-12-12; CHANGED by
  the u6 wave, live 2026-12-19): the real bridge publishes `read_only` on
  every CommandDef, and `schema <name>` shows `"read_only": true` — but not
  verbatim: the client unmarshals the
  GET body into `interface{}` and re-marshals with `MarshalIndent`
  (`builtin/system.go:41-47`), so indentation and key order differ from
  the wire (Go sorts map keys). The Go `CommandDef` struct now HAS the
  field — `ReadOnly bool \`json:"read_only"\`` with NO omitempty
  (`models/schema.go:36`, added by the u6 write probe) — so the
  Go-marshalled offline fallback (`schema <name>` against a dead bridge,
  `commands.go:90`) now ALWAYS emits `"read_only": true|false`: `true`
  when the cached wire JSON carried it, `false` otherwise. What still
  holds: the online `schema <name>` path re-marshals `interface{}`
  (not the struct), the `commands` listing prints only name+description
  (`commands.go:42-48`), and the mock's schemas don't serve the field.
- The u6 write probe is a second caller of the discovery package:
  `makeSend`'s `isWrite` calls `FetchCommand(cmd)` on every execute
  (`main.go:377-380`, called at `:316`) to decide what the journal
  records. Since PR #367 `next` is a third: `builtin/next.go:250-251`
  builds its own `SchemaFetcher` and calls `FetchCommand(task.Command)`
  when a task carries no receipt — one more possible
  `GET /api/commands/{cmd}` the request-count gotcha has to allow
  (source-read 2026-12-22). Request counts are unchanged on the dynamic path
  (dispatch populates the per-process cache before the probe reads it),
  but on the BUILTIN path an execute can add one
  `GET /api/commands/{cmd}` when `isWrite` is the first in-process
  FetchCommand. `--help` is unaffected (`Handle` returns before `send`).
