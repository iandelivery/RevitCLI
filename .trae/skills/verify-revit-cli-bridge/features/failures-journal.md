# Failure journal (/api/failures, day files, retention, the failures builtin)

## Sub-features

- The journal — `FailureJournal`
  (`bridge\RevitCliBridge\CliBridge\FailureJournal.cs`) appends one JSON
  record per line to a DAY file under the data root's `failures\`
  folder: `yyyy-MM-dd.jsonl` (local date), UTF-8 without BOM, `seq`
  numbered from 1 within each file. The router journals from the ONE
  epilogue after `ResponseFinalizer.Run` (`CommandRouter.cs:195-197`, the
  `JournalFailure` call at `:212`; the
  rollback rebuild moved into the finalizer, `ApplyWarningPolicy` is
  gone) — so the
  record carries the final outcome;
  `StartBridge` purges day files older than 30 days. Outcome order in
  `FailureOutcome.Classify`: a thrown exception → `failed`; a rollback
  capture → `rolled_back`; a handler error answer → `failed`; a dry
  run → `dry_run`; anything else → `committed`. Since PR #378 a command
  refused BEFORE the handler runs (the router pre-flight refusals:
  unknown-command, `invalid_parameter`, `unsupported_dry_run`,
  `invalid_units`, `no_document`, `document_mismatch`,
  `document_unconfirmed`, the read-only lock, and the declined/expired
  decision refusals — everything with `outcome:"not_started"` on the
  body and `handlerRan=false`) journals outcome `refused` and its
  record KEEPS the error text (`FailureOutcome.Refused` is wired as
  `"refused"`; `JournalFailure` at `CommandRouter.cs:369` puts the
  refusal message in `error` at `:417-419`) — live 2026-12-22:
  raw `no_such_cmd` and a raw `get_units` with `units length=yard`
  both listed as `"outcome": "refused"` with their texts, and a
  declined decision landed a `refused` record with
  `declined_by_human` (the 2026-12-22 probe used `delete_element`,
  then still gated; live 2026-12-28 the same journey on
  `doc_sync --compact` — declined d_5d962a58…, journal seq with
  outcome `refused` naming it) while the same probe on the 2026-12-19
  build added none. An error
  answered INSIDE the handler is still journaled as `failed`:
  `handlerRan` is set at the `Execute` call and the journal counts an
  answered error, so a live handler error — `Element with ID N not
  found.` after an undo, a range-refused page (the handler's own
  `PagedResultBuilder` check, which declares no `minimum`) — lands a
  `failed` record (live 2026-12-22: both visible in one
  `failures` listing). The typed client never writes the type-gate
  record — it exits 1 before sending; the raw twin's refusal carries
  the CANONICAL units echo and journals `refused` (issue #362 closed
  by PRs #377/#378). A clean dry
  run journals nothing too: the journal guard returns
  unless the command threw, was rolled back, answered an error, was
  refused, or
  captured a warning, a resolved failure or a rollback failure — so
  `dry_run` records exist only when the dry run captured something (live
  2026-12-19: `failures --outcome dry_run --json` → `count: 0` after
  several clean dry runs in the same session). A failed journal
  write logs a WARN and never changes the command result. A DIFFERENT
  store: the operation ledger under `operations\` (`OperationLedger.cs`,
  PR #336) writes one line per task transition for EVERY task and is
  read only by `TaskRegistry` — the request-id lookup
  (`TaskRegistry.cs:101`) and the restart marking (`:224`);
  `/api/failures` never reads it, and `FailureRecord` carries no
  `receipt` (`FailureRecord.cs:15-95`) — only `OperationLine` does
  (`OperationLine.cs:45-46`).
- Reach — `GET /api/failures?since=<RFC 3339 with offset>&command=<name>
  &outcome=<committed|rolled_back|dry_run|failed|refused>&limit=<1-500>` →
  `{"failures":[...],"count":N}`, newest first, default limit 50; the
  400 texts of a RAW query come from `Transport\FailureQueryParser.cs`
  (`Invalid request: limit must be an integer from 1 to 500.`,
  `Invalid request: since must be an RFC 3339 timestamp with a UTC
  offset, such as 2026-12-16T00:00:00+08:00.`, `Invalid request:
  outcome must be one of committed, rolled_back, dry_run, failed,
  refused.` — `refused` added by PR #378);
  the CLIENT pre-validates `--limit` and `--since` with its own texts
  and exit 1, sending nothing
  (`client\internal\client\builtin\failures.go:87-92`, `:99-105`) —
  live 2026-12-20: `failures --limit 0` → `Error: --limit must be an
  integer from 1 to 500, got "0"`; a `--since` without an offset →
  `--since must be an RFC 3339 timestamp with an offset, such as
  2026-12-16T00:00:00+08:00, got "<value>"` (source-read). `--outcome`
  is NOT pre-validated: its bridge 400 text is printed with exit 1
  (live 2026-12-22, `--outcome bogus` → `... one of committed,
  rolled_back, dry_run, failed, refused.`). Without a
  Bearer header it is 401 + `WWW-Authenticate: Bearer` like every
  protected route. Client: `revit-cli failures [--since]
  [--command|-c] [--outcome] [--limit|-l] [--json|-j]` (the client-side
  map entry lives in the revit-cli skill, `features/failures-builtin.md`).

## How to get to it (user POV)

"What did this bridge roll back, fail, refuse, or warn about?" — every
warned, rolled-back, failed, refused and dry-run outcome that CAPTURED
something lands in a queryable journal the client reads with
`failures`; a clean dry run journals nothing.

## Driving it with the revit-cli client

All expected values live-proven 2026-12-17 on a disposable Revit 2019;
the 2026-12-19 refresh is marked in the block.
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
# live 2026-12-19 (the same wall-overlap probe under warning_policy=rollback):
# create_wall 0,0 -> 1000,0 on Level 1 -> exit 4 "Rolled back by warning_policy=rollback: 1 warning(s): Highlighted walls overlap. One of them may be ignored when Revit finds room boundaries. Use Cut Geometry to embed one wall within the other."
#   response outcome "rolled_back"; since PR #377 the policy rebuilds the SUCCESS
#   body IN PLACE (ResponseFinalizer.cs:121-137), so `data` and the CANONICAL-units
#   echo survive (no-units + no-data live 2026-12-19, changed by PRs #377/#378 —
#   re-drive this probe on the current build before quoting counts); the command_executed line reads
#   status=error ... warnings=0 ... rollback_failures=2
#   newest record: outcome "rolled_back", policy "rollback", the warning text
#   TWICE (the journal keeps the raw rollback capture,
#   ResponseFinalizer.cs:121-137, while the message counts distinct texts), seq 103
Run "fail-json-19" ($U + @("failures","--json"))                          # count 50 (the default limit), newest first
Run "fail-rb-19"   ($U + @("failures","--outcome","rolled_back","--json")) # count 15
Run "fail-cm-19"   ($U + @("failures","--outcome","committed","--json"))   # count 49; the newest committed record is a batch sub-wall (task_id suffixed _0) that committed WITH warnings under suppress
# the raw-mode refusal "Raw execution is disabled. Set 'allow_raw_execution: true' in cli_bridge_setting.json to enable." is a handler-returned error -> journaled as failed under suppress
# since PRs #377/#378 (re-proven live 2026-12-22): raw -j {"command":"get_views","parameters":{"limit":"abc"}} -> exit 4
#   "Parameter 'limit' must be an integer." as a ROUTER invalid_parameter refusal, outcome "not_started",
#   canonical units echo, journal outcome "refused" (was: failed record, no echo, issue #362);
#   `get_views --limit 0` (typed, range-refused IN the handler) -> exit 4 "Parameter 'limit'
#   must be an integer from 1 to 5000. Got '0'." WITH the units echo, journaled failed;
#   `get_views --limit abc` (typed) -> client exit 1 "Error: --limit must be an integer" + a Usage line,
#   no request, nothing journaled
# raw HTTP: GET /api/failures?outcome=rolled_back&limit=1 -> 200 {"failures":[...],"count":1}; the same without the Bearer key -> 401
```

## Gotchas

- Do NOT probe journaling with a `doc.Create.NewRoom` RoomNotEnclosed
  raw probe: it raises a MODAL Revit warning dialog the bridge cannot
  auto-resolve and the session hangs on it. Drive the wall-overlap
  class instead (live 2026-12-17).
- A zero-document `doc_close` answers "No active
  document." — since PR #378 that answer is the ROUTER's `no_document`
  phase (`CommandRouter.cs:264-265`, before the gate and before
  `Handle`), so it is journaled as `refused` with `outcome:"not_started"`
  (live 2026-12-22 via `get_levels` with no document open; the
  handler-side branch in `DocumentCommandBase` survives only for
  `doc_open`, which does not require a document). The base's own
  `--dry-run`-unsupported and units-prepare answers moved to pre-flight
  the same way (`unsupported_dry_run` at `CommandRouter.cs:254-256`,
  `invalid_units` after prepare at `:258-260`) — every refusal that returns
  before `Handle` now journals `refused`, never nothing.
- A `+` in a raw `since` value must be percent-encoded in curl
  (`since=2026-12-16T00:00:00%2B08:00`) or the server reads a space;
  the client encodes it for you.
- The config edit that flips `warning_policy` must be restored
  BYTE-IDENTICALLY in cleanup, and the journal files persist across
  restarts BY DESIGN — delete the evidence records afterwards or the
  next maintenance run starts with a dirty count.
