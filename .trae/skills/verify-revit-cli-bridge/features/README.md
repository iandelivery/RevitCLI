# RevitCliBridge Feature Map

Verification source of truth for the bridge (`bridge\`). Each file describes
one user-facing feature: what it is, how a user reaches it, how to drive it
with the harness (disposable Revit 2019 + the revit-cli client + `dotnet
test`), and what observable end state proves it works.

Harness setup (Launch/Doctor/Evidence/Cleanup, safety rules) is defined in
[../SKILL.md](../SKILL.md). `$cli` = built client, `$U` = `@('--pid',
'<OUR-pid>')`, `$SCRATCH` = throwaway model copies, `$EV` = evidence dir,
`Run` = transcript helper.

| Feature | File | Revit needed |
|---------|------|--------------|
| HTTP route matrix (public probes, 401, ETag/304, 404, shapes, /api/read-only) | [http-protocol.md](http-protocol.md) | yes |
| SSE execution and task lifecycle (frames, no-wait, poll, dedup, late_outcome) | [sse-and-tasks.md](sse-and-tasks.md) | yes |
| The units contract (vocabulary, conversion, echo, get_units) | [units-contract.md](units-contract.md) | yes |
| Document commands (doc_open, levels, rooms, selection, create_wall, create_walls, create_grid, undo, dry-run) | [document-commands.md](document-commands.md) | yes |
| Sheet viewport commands (place/move/offset/remove/check/query, symbol instances) | [sheet-viewports.md](sheet-viewports.md) | yes |
| Auth, raw-mode, the read-only lock, and config | [auth-and-config.md](auth-and-config.md) | yes |
| Annotation commands (text note, detail lines, filled region, spot dimensions, dimensions) | [annotation-commands.md](annotation-commands.md) | yes |
| View commands (create/duplicate/activate/zoom, template, section box, exports, hide/isolate) | [view-commands.md](view-commands.md) | yes |
| Failure journal: /api/failures, day files, retention, the failures builtin | [failures-journal.md](failures-journal.md) | yes |
| Decisions and holds (destructive gate, decision window, dialog holds, answer endpoint, host state) | [decisions-and-holds.md](decisions-and-holds.md) | yes |

List commands page (PR #231/#232, then the #237/#238/#240 stack,
PRs #254-#257, then #202 in PR #260): `count` is the page size and the
envelope carries `total_count`, `offset`, `limit` and `has_more` on the
23 commands whose schema lists `limit` (measured 2026-12-13 from
`/api/commands`): `get_elements`, `get_levels`, `get_sheets`,
`get_views`, `get_rooms`, `get_selected_elements`,
`get_symbol_instances`, `get_family_symbols`, `search_elements`, the
`get_pipes`/`get_ducts`/… family, the three sheet reads
`get_sheet_viewports`, `check_sheet_bounds` and
`check_viewport_overlaps`, and `select_elements` without `element_ids`.
Rows are ordered by a stable key (element id or viewport id).
`limit` is 1 to 5000 and `offset` 0 or more. Any other value is status
`error`: client exit 4, raw sync HTTP 500, a `--no-wait` task that
later reads `failed`, and `/api/metrics` books it as an error in
`total_errors` and `by_command.<name>.errors` (PR #290; live 2026-12-14).
That is the RANGE error, which carries the units echo (live 2026-12-20:
`--units area=ft2 get_views --limit 0` answers exit 4 with
`units.area ft2`). A NON-INTEGER value never reaches the range check:
the typed client refuses it before sending — `--limit 5o0` -> exit 1
`Error: --limit must be an integer`, no request (PR #361) — and a raw
`{"limit":"abc"}` answers the router pre-flight type refusal, exit 4
`Parameter 'limit' must be an integer.` with `outcome:"not_started"`,
the CANONICAL units echo (the validator runs before units prepare) and
journal outcome `refused` (PRs #377/#378 closed issue #362; live
2026-12-22). A page
whose rows weigh more than `max_page_size_bytes` (config, default 4
MiB) is cut and answers `has_more: true`, and the client prints
`has_more: true. Run again with --offset <count> for the next page.`
on stderr (PR #252). Of the list-like commands this map drives, only
`get_element_boxes` and `apply_view_template` stay unpaged (a typed
`--limit` on them is a client exit 1). A `Query` command may skip
paging only when `PagedHandlerTests.UnpagedQueryCommands` lists it with
a reason (issue #241, `bridge/docs/testing.md`).
`get_levels`/`get_rooms`/`get_selected_elements` live in
document-commands.md, `get_sheets`/`get_symbol_instances` and the three
sheet reads in sheet-viewports.md, `get_views` and `select_elements` in
view-commands.md.

Rule: a proof that drives one convenient entry point is incomplete when
this map lists others — cover the mapped journeys, and record failures
honestly in the feature's Gotchas instead of weakening the journey.

`get_views` hides view templates by default; `--is_template true`
returns TEMPLATES ONLY (not "default plus templates" — the filter is
`v.IsTemplate == isTemplate.Value`, so non-templates are dropped; rac_basic
has nine templates, e.g. 9599 "Architectural Reflected Ceiling Plan"; live
2026-12-15: 43 views flagless, 9 all-true rows with `--is_template true`);
a template
id passed as any guarded command's `view_id` fails AT the policy with
the shared `View <id> is a view template. Pass a view that is not a
template.` and a `rejection` {kind:"Product",reason:"Template"} (live
2026-12-03 for `create_text_note` and `get_element_boxes`) — `View with
ID N not found.` (kind NotFound) means the id is not a View at all.
