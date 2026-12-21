# Configure and skill management (read-only paths)

## Sub-features

- `configure check` — running instances (registry discovery), installed
  Revit add-ins, per-instance `/api/health` probe (the route is public and
  the status code is not checked, so an authenticated bridge prints
  `healthy`), then `Data directory:` / `Schema cache:` / `Instance
  registry:` / `Client binary:` (three states: `not staged`, `(vX —
  stale, run 'revit-cli.exe skill update')`, or the bare path).
  `Running instances: none` when empty; a `Connectivity:` block only with
  live instances. Arguments are ignored (`check --json` prints text).
  Exit 0, but not side-effect-free: the registry scan inside check/port
  deletes dead-PID files as usual (`discovery.go:111-114`).
  Read-only otherwise.
- `configure port` — table (or `--json`) of supported versions **2019-2024**
  with base ports 5011/5021/5031/5041/5051/5061 and live port/PID from
  discovery (`-` when no instance). Header `VERSION BASE PORT ACTUAL
  PORT PID`; JSON keys `version,base_port` (+ `port,pid` only when live).
  Read-only; exit 0.
- `skill show` — version, exe path, SKILL.md source, staged binary state
  (`Binary copy: not staged` / a path — current, `(vX — stale, run
  'revit-cli.exe skill update')`, or `(version unknown — run ...)`),
  candidate dirs
  under `Project targets (cwd)` / `User targets (home)` and `Installed
  locations`. Supports `--json`. Read-only; exit 0 even when the source
  is missing.
- `skill install --list` — ALL NINE registered agent directories (claude,
  cursor, codex, trae, trae-cn, codebuddy, workbuddy, kimi-work,
  kimi-code), each labeled `installed vX` / `detected` / `not detected`
  (the set is the whole registry, not only detected ones;
  `skill_registry.go:233-242`); `--json` →
  `{version,scope,candidates}`; `--project` = cwd scope; a `--target
  <dir>` install pins the scope to `custom` regardless of `--project`
  (`skill.go:244`); the printed `scope` field only ever says
  `user`/`project` while a candidate can carry `custom`
  (`skill.go:401,244`, source-read 2026-12-17). Prints
  candidates, writes nothing. Read-only. `skill show` always shows both
  scopes at once plus a `source` pseudo-agent when the exe dir carries a
  manifest (`skill.go:421-422`, `skill_registry.go:348-352`).
- MUTATING (out of scope for routine drives): `configure setup`/`teardown`
  (installs/removes the user's bridge add-in under
  `%APPDATA%\Autodesk\Revit\Addins`, regenerates `api_key` when absent),
  `skill install/update/uninstall` (writes SKILL.md into agent dirs and
  stages the binary at `<data-dir>\bin\revit-cli.exe` +
  `revit-cli.version` — never into the agent dirs). `update`/`uninstall`
  on the running exe's own dir only deregister it (manifest + index
  removed, files kept): the JSON result is `status: deregistered` with
  `detail` a sentence — `directory of the running revit-cli.exe — files
  left in place, install tracking removed` (`skill.go:179-180`); text
  mode prints that sentence after the path, `[✓] <agent> <dir> —
  <detail>` (`skill.go:534,664`). Drive them only against
  scratch `--target` dirs with explicit `--force` awareness.

## How to get to it (user POV)

"Is my install healthy?" — check; "which agents can I register?" — list;
"where is my skill installed?" — show.

## Driving it with the terminal (scratch data dir)

```powershell
$env:REVIT_CLI_DATA_DIR = $SCRATCH        # MUST be set: check prints DataDir
Run "configure-check" @("configure","check")   # exit 0; "Data directory:" == $SCRATCH; "Client binary:         not staged (created by 'revit-cli.exe skill install')"
Run "configure-port"  @("configure","port")    # exit 0; 6 rows 2019->5011 ... 2024->5061
Run "configure-port-json" @("configure","port","--json")   # array of 6; keys version,base_port only
Run "skill-show"  @("skill","show")             # exit 0; "Binary copy:  not staged"; "Installed locations:" -> "(none"
Run "skill-list"  @("skill","install","--list") # exit 0; candidate agent dirs only, each installed/detected/not detected
Run "skill-list-json" @("skill","install","--list","--json")   # {version,scope:"user",candidates{agent,detected,...}}
```

Optional (mutating, scratch-scoped; live 2026-12-20): `skill install
--target "$SCRATCH\agents\claude"` works — exit 0, printing `Skill
source:`, `Binary copy:` (the staged `<data-dir>\bin\revit-cli.exe`),
`Installing...`, one `[✓] custom     <target>\revit-cli` line and `Done!
Restart your AI agent to load the skill.`; the skill lands in
`<target>\revit-cli` (`skill.go:237-249`). Then assert the manifest
`.revit-cli-skill.json`, the staged binary under `<data-dir>\bin\`, and
the rewritten binary-path line in the installed SKILL.md. Take it down
with `skill uninstall --target "$SCRATCH\agents\claude"` — exit 0,
`Uninstalling...`, `[✓] custom     <target>\revit-cli`, `Uninstall
complete.` (`skill.go:576-584,678-682`; `status: removed` under
`--json`). NOT a bare `skill uninstall`: from the Run helper it printed
the whole installed-target list — the machine's REAL user installs plus
the scratch one — then `Select (e.g. 1,3 | all | Enter to cancel):
Cancelled.` and exit 0 while removing NOTHING (live 2026-12-20: the
prompt path read EOF, `skill.go:214-216,624-629`; the source's non-TTY
refusal with exit 1 at `skill.go:614-623` did not fire because the
helper's stdin satisfied `stdinIsTTY`, `skill_registry.go:442-445`).
A `--target` uninstall leaves the staged binary copy in place while
other installs exist (`skill.go:687-695`). Never point install at the
user-level dirs from a verification run.

## Gotchas

- `configure check`'s health probe hits the public `/api/health` without
  an auth header and never checks the status code — against a real
  authenticated bridge it prints `healthy`. That is the design, not drift.
- All configure/skill state keys off `REVIT_CLI_DATA_DIR` — but only
  `cache\`, `instances\`, `bin\`, the API-key store
  (`servers\apikey_*.txt`, `auth\auth.go:72`, the data-dir scoping at
`auth.go:33`) and
  `skill-installs.json` follow it.
  Skill candidates live under `~\<agent>\skills\revit-cli` (or
  `.<agent>\skills` depending on the agent) and `configure setup/teardown`
  touch `%APPDATA%\Autodesk\Revit\Addins`; both are the user's real
  install regardless of the data dir. A check run without the variable
  inspects (and reports) the real user install — assert the printed
  `Data directory:` matches scratch before trusting anything else.
- The skill registry maps agent ids to dot-dirs (`.claude`, `.cursor`,
  `.trae`, ...); `--list` output is the authoritative candidate set on
  this machine.
