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
| Document commands (doc_open, levels, create_wall, undo, dry-run) | [document-commands.md](document-commands.md) | yes |
| Sheet viewport commands (place/move/remove/check/query, symbol instances) | [sheet-viewports.md](sheet-viewports.md) | yes |
| Auth, raw-mode, the read-only lock, and config | [auth-and-config.md](auth-and-config.md) | yes |
| Annotation commands (text note, detail lines, filled region, spot dimensions, dimensions) | [annotation-commands.md](annotation-commands.md) | yes |
| View commands (create/duplicate/activate/zoom, template, section box, exports, hide/isolate) | [view-commands.md](view-commands.md) | yes |

List commands page (PR #231/#232): `count` is the page size and the
envelope gains `offset`/`limit`/`has_more` (default 500) on
`get_levels`, `get_sheets`, `get_views`, `get_rooms`,
`get_selected_elements`, `get_symbol_instances` (besides the older
`get_elements`/`get_pipes`/… family); rows are ordered by element id.
The per-sheet commands and `select_elements` deliberately stay unpaged.
`get_levels`/`get_rooms`/`get_selected_elements` live in
document-commands.md, `get_sheets`/`get_symbol_instances` in
sheet-viewports.md, `get_views` in sheet-viewports.md and
view-commands.md.

Rule: a proof that drives one convenient entry point is incomplete when
this map lists others — cover the mapped journeys, and record failures
honestly in the feature's Gotchas instead of weakening the journey.

`get_views` hides view templates unless `--is_template true` (rac_basic
has nine, e.g. 9599 "Architectural Reflected Ceiling Plan"); a template
id passed as any guarded command's `view_id` fails AT the policy with
the shared `View <id> is a view template. Pass a view that is not a
template.` and a `rejection` {kind:"Product",reason:"Template"} (live
2026-12-03 for `create_text_note` and `get_element_boxes`) — `View with
ID N not found.` (kind NotFound) means the id is not a View at all.
