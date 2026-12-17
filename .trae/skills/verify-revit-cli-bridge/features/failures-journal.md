# Failure journal (/api/failures, day files, retention, the failures builtin)

## Sub-features

- The journal — `FailureJournal`
  (`bridge\RevitCliBridge\CliBridge\FailureJournal.cs`) appends one JSON
  record per line to a DAY file under the data root's `failures\`
  folder: `yyyy-MM-dd.jsonl` (local date), UTF-8 without BOM, `seq`
  numbered from 1 within each file. The router journals AFTER the
  warning policy, so the record carries the final outcome;
  `StartBridge` purges day files older than 30 days. Outcome order in
  `FailureOutcome.Classify`: a thrown exception → `failed`; a rollback
  capture → `rolled_back`; a handler error answer → `failed`; a dry
  run → `dry_run`; anything else → `committed`. A refused command (the
  read-only lock and every refusal that returns before the handler
  runs) journals NOTHING — the count is unchanged. A failed journal
  write logs a WARN and never changes the command result.
- Reach — `GET /api/failures?since=<RFC 3339 with offset>&command=<name>
  &outcome=<committed|rolled_back|dry_run|failed>&limit=<1-500>` →
  `{"failures":[...],"count":N}`, newest first, default limit 50; the
  400 texts come from `Transport\FailureQueryParser.cs`; without a
  Bearer header it is 401 + `WWW-Authenticate: Bearer` like every
  protected route. Client: `revit-cli failures [--since]
  [--command|-c] [--outcome] [--limit|-l] [--json|-j]` (the client-side
  map entry lives in the revit-cli skill, `features/failures-builtin.md`).

## How to get to it (user POV)

"What did this bridge roll back, fail, or warn about?" — every warned,
rolled-back, failed and dry-run outcome lands in a queryable journal
the client reads with `failures`.

## Driving it with the revit-cli client

All expected values live-proven 2026-12-17 on a disposable Revit 2019.
Journaling is driven through the warning-policy journeys of
auth-and-config.md: `create_wall` 0,0→1000,0 on Level 1 overlaps an
existing wall — the "Highlighted walls overlap." class.

```powershell
Run "fail-json" ($U + @("failures","--json"))
# {"failures":[...],"count":N}, newest first; under suppress the newest
# record is outcome "committed" and carries the warning text EXACTLY:
#   "Highlighted walls overlap. One of them may be ignored when Revit finds
#    room boundaries. Use Cut Geometry to embed one wall within the other."
# flip warning_policy to rollback (config restore must be byte-identical
# afterwards); the hot reload logs config_reloaded changed=warning_policy
# and the SAME probe exits 4 "Rolled back by warning_policy=rollback: ..."
# — the newest record now reads outcome "rolled_back"
Run "fail-rb" ($U + @("failures","--outcome","rolled_back","--json"))   # exactly one
Run "fail-cm" ($U + @("failures","--outcome","committed","--json"))     # exactly one
Run "ro-then-count" ($U + @("get_levels")); Run "fail-count" ($U + @("failures","--json"))
# a read-only command changes no count — nothing journaled
# a raw -j probe whose code throws InvalidOperationException journals
# outcome "failed" with error "C# execution error: <text>"
Run "fail-docmd" ($U + @("failures","--command","document_info","--json"))
# {"failures":[],"count":0} — --json prints the envelope ONLY, no extra
# message (the "No journaled failures." line is table mode)
# day file shape: the first bytes of failures\<yyyy-MM-dd>.jsonl are
# 7B 22 76 (`{"v`) and EVERY line parses as JSON
# persistence: restart OUR Revit, `failures --json` count unchanged
# (live 2026-12-17: 31 -> 31)
```

## Gotchas

- Do NOT probe journaling with a `doc.Create.NewRoom` RoomNotEnclosed
  raw probe: it raises a MODAL Revit warning dialog the bridge cannot
  auto-resolve and the session hangs on it. Drive the wall-overlap
  class instead (live 2026-12-17).
- A zero-document `doc_close` answers the base refusal and journals
  nothing — the handler never runs.
- A `+` in a raw `since` value must be percent-encoded in curl
  (`since=2026-12-16T00:00:00%2B08:00`) or the server reads a space;
  the client encodes it for you.
- The config edit that flips `warning_policy` must be restored
  BYTE-IDENTICALLY in cleanup, and the journal files persist across
  restarts BY DESIGN — delete the evidence records afterwards or the
  next maintenance run starts with a dirty count.
