# Changelog

All notable, user-facing changes are documented here. This file is a
release index; each version's full notes live in
[release-notes/](release-notes/), and the
[GitHub Releases page](https://github.com/iandelivery/RevitCLI/releases)
carries the published announcements with the download assets.

During development, notable user-facing changes collect under
`Unreleased`. When a release is cut, its section moves to
`release-notes/vX.Y.Z.md`, the index below gains one entry, and the
Release workflow publishes that notes file as the GitHub release
description. Released sections are not edited. Historical releases
before v1.12.0 live on the GitHub Releases page.

## Unreleased

- Nothing yet.

## v3.2.0 — unreleased

- The destructive gate, the decision window and the notify hook: a person
  answers what the bridge cannot decide alone, from Revit, the CLI or an
  outbound `notify_command`.
- The host monitor and the dialog ladder: `ui_state`, dialog screenshots
  and rule-based answers for unattended runs.
- The operation ledger, task outcomes and the run journal: every write
  carries an outcome, every transition is journaled before it is
  reported, and a killed client resumes where it stopped.
- Shared parameter validation, the failure journal, and the logging and
  journal rework.

[Full notes](release-notes/v3.2.0.md)

## v3.1.0 — 2026-12-16

- Configuration hot reload and the settings window.
- Safety gates: the destructive gate, document fingerprints and the
  decision service.
- Task timeout enforcement with late outcomes.
- The paging stack for large queries.

[Full notes](release-notes/v3.1.0.md)

## v3.0.0 — 2026-12-08

- `--dry-run` works on every command that declares it (35 handlers
  fixed).
- `warning_policy=rollback` so a warned write rolls back instead of
  committing.
- Typed parameter validation shared with the client's grammar.

[Full notes](release-notes/v3.0.0.md)

## v2.3.0 — 2026-12-04

- Structured view rejections: every view-guard refusal carries a
  `rejection` object naming why and what to pass instead.

[Full notes](release-notes/v2.3.0.md)

## v2.2.0 — 2026-12-02

- Annotation commands: text notes, detail lines, filled regions, spot
  elevations and coordinates, room tagging.

[Full notes](release-notes/v2.2.0.md)

## v2.1.0 — 2026-11-26

- Revit 2023 and 2024 support.
- `create_wall --height` applied inside the transaction.

[Full notes](release-notes/v2.1.0.md)

## v2.0.1 — 2026-11-22

- `get_units` answers without a document; unit errors list what is
  valid.

[Full notes](release-notes/v2.0.1.md)

## v2.0.0 — 2026-11-22

- The units contract: an agent never sees a Revit internal unit, and
  every response carries a `units` echo.

[Full notes](release-notes/v2.0.0.md)

## v1.19.1 — 2026-11-20

- `http://127.0.0.1:{port}` requests no longer answered 400.

[Full notes](release-notes/v1.19.1.md)

## v1.19.0 — 2026-11-19

- Raw execution enabled by default in every install path.

[Full notes](release-notes/v1.19.0.md)

## v1.18.0 — 2026-11-17

- `--request-id` makes commands retry-safe; a timed-out task stays
  `timeout`.

[Full notes](release-notes/v1.18.0.md)

## v1.17.2 — 2026-11-16

- Skill installs default to the user profile, not the working
  directory.

[Full notes](release-notes/v1.17.2.md)

## v1.17.1 — 2026-11-13

- Maintenance: Go floor raised to 1.26.11, golangci-lint and
  govulncheck in CI.

[Full notes](release-notes/v1.17.1.md)

## v1.17.0 — 2026-11-13

- Raw execution enabled by default; the Python scripting mode is gone.

[Full notes](release-notes/v1.17.0.md)

## v1.16.0 — 2026-11-12

- Query elements in linked documents; `list` shows live open documents.

[Full notes](release-notes/v1.16.0.md)

## v1.15.0 — 2026-11-10

- `DryRunTransaction` gains rollback, snapshot commit and message
  helpers.

[Full notes](release-notes/v1.15.0.md)

## v1.14.0 — 2026-11-02

- The `skill` command installs `SKILL.md` into agent harnesses.

[Full notes](release-notes/v1.14.0.md)

## v1.13.0 — 2026-10-30

- Structural columns and beams create/modify handlers; level and offset
  constraint parameters.

[Full notes](release-notes/v1.13.0.md)

## v1.12.1 — 2026-10-26

- See the [GitHub release](https://github.com/iandelivery/RevitCLI/releases/tag/v1.12.1).

## v1.12.0 — 2026-10-26

- See the [GitHub release](https://github.com/iandelivery/RevitCLI/releases/tag/v1.12.0).
