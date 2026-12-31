# Changelog

All notable, user-visible changes are documented here. A new section is
added at release time summarizing the notable changes (the Release
workflow generates the GitHub release description from conventional
commits — feat/fix only). Do not edit released sections. Historical
releases before v1.12.0 live on the
[GitHub Releases page](https://github.com/iandelivery/RevitCLI/releases).

## Unreleased

## v3.2.0 (unreleased)

### Fixes

- **`isolate_elements` refuses its own target view in `element_ids`** with
  exit 4 and `View 'Level 1' (312) cannot isolate itself; remove it from
  element_ids.`, the same answer `hide_elements` gives. Before, the command
  answered exit 0 with the view counted among the isolated elements (#457).

- **`active_tasks` in `GET /api/metrics` counts the running tasks.** The
  field is the number of tasks whose status is `running`, the same number as
  `running_tasks` in `GET /api/status`. Before, it always read 0 because no
  code ever changed the counter behind it (#456).

### Settings

- **Every setting has a level, plugin or instance, and the settings window
  has two tabs.** `trusted_publishers` and `allow_unsigned_plugins` are
  plugin-level. The other 15 keys are instance-level: the file's value is
  the default a Revit instance starts from, and the window's **Instance**
  tab, the `read-only` toggle or the `raw-mode` toggle sets this instance's
  value in memory, where it stays through every reload until Revit exits.
  The **Plugin** tab edits the file's defaults as before. A key that
  carries an instance value is marked on both tabs.

### Docs

- **The thread model names every actor and states five rules.**
  `bridge/docs/threading.md` carries an Actors table — every thread,
  timer and watcher with where it starts, what it may block on and what
  it never does — and a Rules table: no file I/O under a lock (the arch
  lint enforces it), the UI thread's file writes bounded at 200 ms, the
  mutex release shape, failed paths that leave nothing held, and one
  owner per state change, each rule tied to the test that proves it.

### Response contract

- **Every response carries the units echo.** The bridge now stamps `units`,
  the dry-run mark and `resolved_failures` on every path through
  `CommandRouter.Execute`, including refusals, throws and policy rollbacks,
  so an error body always names the units its values are in.
- **A policy rollback keeps `data`.** Under `warning_policy=rollback` the
  rolled-back error is rebuilt in place: `data`, the dry-run mark and the
  units echo survive, `error_details`, `error_code`, `rejection`,
  `document_mismatch` and `resolved_failures` are removed, and the body
  carries `outcome: rolled_back`.
- **Upgrade:** date-like strings and long decimals inside `data` keep their
  spelling on every path. A string such as
  `2024-01-01T00:00:00+00:00` is no longer shifted to the host's local time
  zone, and a decimal keeps up to the 28 significant digits of the .NET
  `decimal` type instead of the 17 of a double. A response the bridge cannot
  parse as JSON passes through unchanged, and a stamping failure is counted
  in `MetricsCollector.finalization_failures` without changing the response.

### Parameter validation

- **Parameters are validated against their schema before anything runs.**
  `CommandRouter.Execute` checks required parameters, types, enum values
  and `minimum`/`maximum` bounds before the destructive gate raises a
  decision, so an invalid request never reaches a person. The
  integer grammar accepts `3`, `"3"`, `3.0`, `"3.0"` and `+3` and rejects
  fractions, exponent strings, hex, padded text and anything outside the
  Int32 range. The boolean set accepts `true` and `false` in any case and
  trimmed, the numbers `0` and `1`, the strings `"0"` and `"1"`, and the
  integral `1.0`/`0.0`; `t`, `f`, `yes`, `no` and `0.5` are refused. The
  double grammar is invariant-culture `NumberStyles.Float`; `NaN`, `Inf`,
  underscores and padding are refused. Enum values are matched
  case-insensitively and normalized to the canonical spelling, and arrays
  are checked element by element with the index in the message.
- **A value a handler cannot map refuses instead of falling back to a
  default.** Bad `dpi`, `file_type` and `shadow_file_type` in the export
  commands, a bad duplicate-view `mode`, bad text-note alignments and a
  bad `search_elements` operator now answer `Parameter 'x' must be one
  of: ...` from the handler's mapping arms — the same sentence the router
  uses — instead of silently exporting png at 300 dpi, duplicating
  without detailing or comparing with `eq`. The jpg, tga and tif spellings
  the schema never declared are refused too. `create_wall` with a
  `level_id` no level has names the parameter and the id and points at
  `get_levels` for the ids.
- **Upgrade:** the bridge now refuses values that previously slipped
  through: `Convert.ToInt32(3.7)` rounded to 4 and
  `Convert.ToBoolean(0.5)` returned true; both are refused now. The case
  file (`contracts/param-validation.json`) drives the bridge's xUnit suite,
  and the Go client reads the same file from its pre-validation unit, so
  the two sides cannot drift.
- **A refusal is journaled as `refused`.** A command refused before the
  handler ran, one that answers `outcome: not_started`, journals one line
  with the new `refused` outcome instead of `failed`, and
  `failures --outcome refused` selects them. The resume planner plans such
  a step as input to fix, not as a resend; only a timeout carrying
  `not_started` is still resent.
- A batch sub-operation whose second or later operation carries a
  unit-bearing nested object no longer fails with `Could not determine
  JSON object type`.

### Failure journal

- **The failure journal** records every command that warned, resolved a
  failure, rolled back, threw or answered with an error. One JSON record
  per line goes to a day file under the revit-cli data directory, kept for
  30 days.
- **`GET /api/failures`** lists the journal newest first, with `since`,
  `command`, `outcome` and `limit` filters.
- The client gains `revit-cli failures` with the same filters and a
  `--json` flag.

### Logging

- **The bridge log no longer goes silent for the rest of the session
  after one failed write.** When the day rolled over and another program
  held the new log file without sharing write access, the open failed,
  left a disposed writer in place, and every later line was dropped. A
  failed open, write or flush now drops the writer, so the next line
  opens the file again. `GET /api/metrics` counts each lost line in
  `log_write_failures`, and the first failure after a written line also
  goes to `System.Diagnostics.Trace`.
- **The bridge log stays correct when threads log at once and after a
  Revit process ends while holding the log mutex.** `FormatLine` built
  every structured line in one static `StringBuilder` outside the lock,
  so two threads logging at once could write a line with its fields
  missing. Each call now formats into its own builder. When a thread ends
  without releasing the named file mutex, the next `WaitOne` throws
  `AbandonedMutexException`, and the calling thread owns the mutex. The
  logger counted that as a write failure and never released the mutex. The
  line was dropped, and every other thread or process waited 5 s per line
  and then wrote without the mutex. The logger now treats the abandoned
  mutex as owned, writes the line and releases the mutex.
- **The bridge log is written by one background thread, so no command
  thread waits on the log file.** Every caller wrote its line on its own
  thread under the log mutex, so a Revit or HTTP thread paid the seek,
  the write and the flush per line, and lost the line when the 200 ms
  wait ran out. A caller now hands its line to a queue of 10,000 entries
  and returns at once. The writer waits for the mutex as long as it
  takes and adopts one a process abandoned, so a line logged behind a
  held mutex lands after the release instead of being dropped. A line
  that does not fit the queue is dropped and counted in
  `log_write_failures`, and the first line written after a loss states
  how many were lost, so a gap in a day file explains itself. On open, a file that does not end in a line
  break gets one first, so a line torn by a crash stays alone on its
  line, the file carries no byte order mark, and the day files older
  than 30 days are deleted. A bridge that ends loses at most the lines
  still in the queue; `Shutdown` drains them for up to 2 s. A log value
  or message that carries a line break, a tab, a backslash or a quote is
  escaped so one event stays one physical line; a reader that split
  quoted values on `\"` alone now also meets `\\\\`, `\\r`, `\\n` and
  `\\t`.
- **The build fails on file I/O inside any lock region.** The arch tests
  walk every Monitor region in the compiled bridge and refuse a file
  read or write, a stream flush, `Process.WaitForExit` or a journal
  append reached from one, with seven deliberate sites on an allowlist
  that names its reason and fails when a listed method is gone. The
  old DecisionRegistry-only lint is replaced by the general one, and a
  second fact keeps the list of blocking waits closed: the two
  file-mutex writers and the three event waiters, each with its role.
- **The build fails on a mutex release outside its finally.** Every
  `Mutex.ReleaseMutex` call must run in the finally of the try that
  holds the wait, behind the `if (held)` branch, and the two writers
  are a closed inventory, so a new named-mutex site holds the release
  shape the abandoned-mutex adoption depends on.

### Task truth and the operation ledger

- **Every task carries an `outcome`** — `applied`, `rolled_back`,
  `not_started` or `unknown` — written under the same lock as its
  status. A task parked on a person (`waiting_for_user`) is never ended
  by a deadline, and a task still open when the bridge starts again
  reads `lost`.
- **The operation ledger** appends one line per task transition to a day
  file under the revit-cli data directory before the transition is
  reported; a task whose arrival line cannot be written is refused with
  503 and nothing runs. `POST /api/task/{id}/skip` ends a pending task
  as not started and releases its request id, and a write's `receipt`
  names the elements it created, deleted and modified.
- **A skip can no longer end a running task.** `POST /api/task/{id}/skip`
  checked that the task was pending outside the task lock and then ended
  it through the timeout path, so a task the Revit thread started in
  between answered 200 and read `timeout` with outcome `unknown` while
  the command ran. The pending check and the transition are now one step
  under the lock, and such a request answers 409.
- **A deadline that fires as a task starts is no longer dropped.** The
  task's deadline watcher read the status outside the task lock and
  picked one outcome from it, so a task the Revit thread started between
  that read and the attempt refused the pair and kept running with no
  deadline. The outcome is now chosen under the lock, and such a task
  reads `timeout` with outcome `unknown`.
- **A client disconnect no longer times out a running task.** The SSE
  execute handler ran a second budget tied to the client's token and read
  the token's cancellation, on any failed frame write, as the deadline:
  `TaskRegistry.SetTimeout` wrote a running task `timeout` with outcome
  `unknown` while Revit still ran it, so `next --task` answered
  `wait_for_task` early and the ledger recorded a timeout that never
  happened. The handler now only waits for the task to end; the task's own
  watcher owns the budget, and a disconnect ends the request alone.
- **A write's `receipt` caps its id lists and counts every change.**
  `created`, `deleted` and `modified` keep the first 200 element ids each
  and no longer grow with the write. `created_count`, `deleted_count` and
  `modified_count` are new and carry the full numbers. The ledger line of
  a bulk write over tens of thousands of elements stays under 64 KB, and
  the next line's `seq` continues. **Upgrade:** a reader that measured a
  write by the length of a list reads the count instead. The revit-cli
  client reads only whether a list is empty and needs no change.
- **Every decision journal line names its schema version.** The line now
  starts with `"version":"1"`, as the ledger's and the failure journal's
  lines already do. **Upgrade:** a reader of the decision journal that
  matches line prefixes reads the new first key; a line written by an
  older bridge still reads back with `version` set to `"1"`, so nothing
  breaks in the other direction.
- **A large journal no longer loads into Revit's memory, and a locked
  old day file no longer stops the purge.** The decision journal, the
  failure journal and the operation ledger read their queries through
  the day files line by line, newest first, so a query that stops at its
  limit reads only the chunks behind the lines it answers, instead of
  every byte of every day file at once. The purge that deletes the day
  files older than 30 days deletes the ones it can and leaves one another
  process still holds, logged as `journal_purge_skipped`, instead of
  stopping at it.
- **A `run` step's submit no longer reads the operation ledger.** Every
  submit that carried a request id rebuilt its task from every retained
  day file under the submit lock, so each step of a `run` journal paid a
  full ledger read that grew with the journal's history. The bridge now
  reads the ledger once when it starts and keeps every request id the
  ledger names. A submit with a fresh id creates its task without opening
  a day file, and `GET /api/task?request_id=` for a task only the ledger
  knows answers from the registry after its first read.
- **The failure journal and a ledger transition wait 200 ms for their
  mutex, and every journal's mutex follows its folder.** Both had one
  mutex for the whole machine and waited five seconds, so a sibling
  bridge writing under another data directory stalled a Revit thread or
  an HTTP thread for five seconds and the line was then lost. The arrival
  line still waits 5 s and still refuses the task with 503. A transition
  behind a held mutex is logged as `operation_ledger_write_failed`
  within 200 ms and the task still reports. A failure record behind a
  held mutex is logged as `failure_journal_write_failed` within 200 ms
  instead of after five seconds. Every lost line is counted per journal
  in `journal_write_failures` on `GET /api/metrics`. **Upgrade:** a
  bridge build before this change and one after do not exclude each
  other on one data folder, so update every Revit's bridge on one
  machine together.
- **`GET /api/health` shows where the journals live and which lines were
  lost.** With the API key it now carries a `journals` object with
  `data_dir` and `log_dir` as absolute folders and `write_failures`
  counting the lines each writer could not persist — `decisions`,
  `failures`, `operations` and `log` — so a loss behind a held mutex is
  visible without opening the bridge log. The bridge logs one
  `data_directory` line at startup with both folders. The public answer
  still carries liveness only.
- **`configure check` shows the bridge's journal health.** The
  Connectivity section sends the API key and, when the bridge reports
  lost lines, prints one line — `journal write failures: decisions N
  failures N operations N log N` — where the healthy line used to be the
  whole story. The locations section prints the bridge's `Log directory:`
  beside `Data directory:`, so a loss names the folder to open. Without
  an API key, or for an unreachable instance, the output is unchanged.

### Host state and the dialog ladder

- **Host state** on `GET /api/host`, `GET /api/health` and every SSE
  heartbeat: `ui_state`, the active task, the queue depth, the dialog,
  the pump age and a `bridge_instance_id` that changes on every load; a
  silent UI thread past `hang_threshold_seconds` reads `unresponsive`,
  which is advisory only.
- **The dialog ladder** answers a dialog through a deny list, rules in
  `dialog_rules.json`, answers declared with `dialog_answers`, or a hold
  (`dialog_wait_seconds`) that raises a decision for
  `POST /api/task/{id}/answer`; a hold nobody answers goes native, and
  destructive commands pass the same gate.
- **The public `GET /api/health` answers liveness only**: `status`,
  `timestamp` and `read_only`. The `host` state with the dialog text, the
  active task, `pending_decisions` and the pending `decision` id are added
  only when the request carries the API key, as `GET /api/host` always
  required. The client sends its key on the read and treats an answer
  without the host state as a refused health check.
- **The dialog gate never throws into Revit.** The ladder lookup and the
  `dialog_rules.json` stamp ran before the gate's first try, so a data
  directory that could not be resolved, or an IO error on the file, threw
  out of `DialogBoxShowing` instead of letting Revit show the dialog. Both
  now log (`dialog_gate_failed`, `dialog_rules_unreadable`) and the dialog
  goes native; a hold that fails ends with code 0, so the host state does
  not stay `waiting_for_user` for a hold that is not open.
- **`GET /api/host/dialog.png` keeps one capture in flight.** While the
  UI thread is stuck, a request that arrives during a pending capture
  waits for that capture for up to three seconds instead of starting
  another thread and bitmap per retry, so a client that retries on 504
  no longer grows the Revit process. The three second limit and the 504
  text are unchanged. A capture that throws now reaches the request as
  a 500 instead of escaping on its thread.

### Human decisions

- **Decisions** are records with a TTL, allowed choices, a channel and
  an optional grant (`once` or `task`). `GET /api/decisions?wait=N`
  long-polls, `revit-cli decide <id> <choice>` answers, a single-use
  token from `REVIT_CLI_DECISION_TOKEN` answers one decision without
  the API key, and `revit-cli wait --human` returns the first pending
  one. A destructive operation, an unknown outcome or a change to review
  raises one; a refusal ends the task `failed` with
  `error_code: declined_by_human`.
- **The decide path admits only a token-shaped bearer** without the API
  key. Any non-empty bearer used to pass the auth gate there and every
  mismatch counted, so five requests with an arbitrary bearer burned the
  token the remote channel holds; with the pending decision id now behind
  the key on `GET /api/health`, a caller who has neither the key nor the
  token can no longer reach the registry's failure count.
- **A restart no longer cancels a decision a person made.** The token's
  burned line can land in the journal after the decided line, because
  two racing decides append in the order they get the file mutex; a
  restart then read the newest event as `token_burned` and cancelled
  the decided decision. `MarkLostOnStartup` now keys on the terminal
  lines (`decided`, `expired`, `cancelled`) and cancels only a record
  the journal holds no terminal line for, so the inverted order is
  harmless and a burned token without an answer is still cancelled.
  The TLA+ model checks the repaired contract over its whole reachable
  space, and a replay test drives the real registry with the inverted
  file.
- **The `doc_close --all` question names every document it will close.**
  The destructive decision used to ask about the active document and then
  close all the others. It now lists each non-active, non-linked document
  by name, and a modified document carries the note that its unsaved
  changes will be discarded, so a person never allows more than the
  question showed.
- **`execute_raw` no longer raises the destructive question.** The
  script runs what was sent; the operator who sends raw code already
  owns the decision. The other destructive commands
  (`doc_save_as` with `overwrite`, `doc_close` without `save`) keep
  the gate, and `--dry-run` still compiles without executing.
- **`delete_element` no longer raises the destructive question.** The
  delete runs as sent; undo restores the deleted ids.
- **`doc_sync` with `compact` or `relinquish` raises the destructive
  question.** Compaction rewrites the central file in place and
  relinquish hands all ownership back to the team, so a person decides
  before either runs; a plain sync stays ungated.
- **A decision answered from the client closes its window before the
  handler runs.** The destructive gate now closes the decision window
  itself when the wait ends, whatever the verdict. The window used to
  close on its own timer, which ticks five times slower than the poll
  that releases the parked task, so a remote `revit-cli decide` left the
  window on screen, on top of Revit with a frozen countdown, for as long
  as the handler ran.
- **The `waiting` event and every heartbeat name the decision.** The
  `waiting` SSE event of a task that parks on a person carried only the
  task id and its status, and the heartbeat's `decision` named the id,
  the kind, the task and the expiry. Both now carry the decision's public
  summary: `decision_id`, `kind`, `question`, `options`, `created_at`,
  `expires_at` and `ttl_seconds`, and no token. The health read and every
  heartbeat add `task_id`, `elapsed_seconds` and `remaining_seconds`,
  whole seconds on the bridge's clock and never below zero. A dialog hold
  and a destructive command both go through the same park.
- **The blocking path prints the decision a person owes.** On the
  `waiting` event the client writes one JSON document to stdout,
  `{"event": "waiting", "task_id", "status": "waiting_for_user",
  "decision": {...}}`, so stdout is a stream of documents in order: each
  decision, then the result. A client that attached mid-park prints the
  first heartbeat's decision the same way, once per decision id. While a
  heartbeat carries a decision, stderr shows `waiting for a person: 240 s
  left of 300 s`, overwritten each beat and ended by the first beat
  without one.
- **A standalone destructive question offers no "Allow for this task".**
  The window and the decision record now list `allow_once` and `decline`
  only, because a command that runs on its own cannot ask again and a
  task grant would cover nothing. A destructive sub-command inside a
  batch, which can be followed by another, still lists
  `allow_for_task`, and the grant it gives covers the batch's other
  destructive sub-commands. The decide endpoint still accepts a choice
  only from the record's own options, so `allow_for_task` is refused with
  `unknown_choice` on a standalone decision.
- **No journal write holds the decision registry's lock, and a busy
  journal costs Revit at most 200 ms.** `Raise`, `Expire` and
  `CancelForTask` wrote their journal line while holding the registry
  lock, so an expiry on an HTTP thread kept the lock for the whole
  write, and every poll of the Revit UI thread waited on it for as
  long as a second Revit's bridge held the journal mutex. Each method
  now builds its lines under the lock and appends them once the lock
  is released; a long poll is released only after the `raised` line
  has been written or skipped. The journal waits at most 200 ms for
  its mutex instead of five seconds, so a line that a sibling process
  blocks for longer is skipped and logged as
  `decision_journal_write_failed` rather than stalling the Revit UI
  thread that raises, expires or cancels.
- **Each decision journal folder has its own mutex.** The journal's mutex
  had one name for the whole machine, so a bridge writing the journal
  under one `REVIT_CLI_DATA_DIR` waited behind a write under another and
  skipped its line as `decision_journal_write_failed` when the wait
  outlasted 200 ms. The mutex is now named for the journal's folder, so
  only bridges that write the same day file contend.
- **A decision journal mutex follows the folder as the OS opens it.**
  Two spellings of one folder, such as `d:/rc-data/decisions` and
  `D:\rc-data\Decisions`, hashed two mutex names, so two bridges could
  append to the same day file at the same time. The name now folds the
  drive case, the slashes, a `.` segment and a trailing separator. A
  data directory the OS refuses still builds the journal and fails inside
  the first write, as before.
- **A Revit whose sibling holds the log mutex drops that line instead of
  writing it unlocked.** The log's mutex had one name for the whole
  machine and a five-second wait, and a line that outlasted the wait was
  written without the mutex, where it could land in the middle of a
  sibling's line; a mutex another user had already created under the
  same name degraded to the same unlocked write. The mutex is now named
  for the log folder like the journals', waits 200 ms, and a line it
  cannot take in time is dropped and counted in `log_write_failures`.

### The agent contract in the client

- **`revit-cli next`** maps the bridge's facts to one `next_action` and
  its exit code, and every dynamic command's non-zero exit prints one
  `next_action:` line. Exit codes 5 (waiting for a human), 6 (not
  started) and 7 (host unresponsive) join 0 to 4.
- **`revit-cli decide` no longer exits 5 for a decision nobody waits
  for.** A 409 whose body carries `error_code` `decision_conflict`,
  `decision_expired` or `decision_cancelled` exits 1 and prints one
  stderr line, `next_action: read_back | revit-cli task -ti <task_id>`,
  so a harness that follows the exit code reads the task back instead
  of running `wait --human`. The 403 of a rule without a grant keeps
  exit 5.
- **The run journal** under `--run <id>` records every step when it is
  sent and again when the bridge answers; `revit-cli run resume <id>`
  is read-only,
  `revit-cli run continue <id>` resends a not-started step with a new
  request id and `expected_document`, and `--fingerprint <key>` derives
  the request id from the key, the command and its parameters.

### Parameter schema

- **Handlers read only keys their schema declares.** `export_view`
  declares `shadow_file_type` and `export_range`; `set_active_view`
  declares `view_name` and no longer requires `view_id` when a view name
  is given. `undo` stops reading the undeclared `steps` alias of `count`,
  so a raw request that sends `steps` now undoes one step, and
  `zoom_to_fit` no longer reads a `view_id` its schema does not declare.
  A new architecture test fails when a handler reads an undeclared key.

### Commands

- `doc_sync` honours `compact` and `save_local_before`, which the schema
  declared and the handler ignored. The response adds `compacted`,
  `saved_local_before` and `saved_local_after`; `saved_local` keeps its
  value.
- `create_dimensions` refuses an `element_ids` list that names one grid
  twice, and a dimension line whose ends coincide, with a plain error
  instead of a stack in `error_details`.
- `create_wall`, `create_grid`, `create_walls` and `create_filled_region`
  refuse coincident points with a plain error that names them, and the
  handler base answers Revit's `ArgumentsInconsistentException` the same
  way, so no stack lands in `error_details`.
- **An export verifies the file it wrote.** `export_view`,
  `export_element_snapshot`, `batch_export` and `doc_save_as` check the
  reported path exists and is non-empty before they report success; a
  missing or empty file answers `Revit reported success but no file was
  written at '<path>'.` instead of success with a zero size.
  `file_type` is derived from the output path's extension when the
  caller omits it (`.jpg` and `.jpeg` both mean jpeg, `.tif` and
  `.tiff` mean tiff), an extension with no mapping refuses with the
  declared set named, and `shadow_file_type` follows the derived type.
- `export_view` and `export_element_snapshot` refuse a `file_type`
  that contradicts the `output_path` extension before Revit runs:
  `Parameter 'output_path' must end in .png for file_type png. Got
  '<path>'.` Revit wrote the image under the declared type's extension,
  so the requested path stayed empty, a sibling file appeared, and the
  written check could only report that no file was written. The same
  rename stranded a correct call: a `.jpeg` or `.tiff` path with no
  `file_type`, and the snapshot's default `.jpeg` name, wrote `.jpg` or
  `.tif` and answered exit 4. Both handlers now hand Revit the path it
  writes and report that path in `output_path`.
- `export_element_snapshot` leaves nothing on the undo stack. It hid the
  other elements of the view and restored them in committed transactions,
  so one `undo` after a snapshot re-hid them for good, and the next
  `create_spot_elevation` on one of them answered "not visible in view"
  until the document was reopened. The hide, the section box and the
  export now run inside one transaction group that is rolled back, so
  `undo` reaches only the caller's own changes.
- `export_element_snapshot` isolates the view in one transaction. The bulk
  hide threw when one element of the view could not be hidden, and the
  fallback hid the other elements in one transaction each. The handler
  now filters the hide set through `Element.CanBeHidden(view)` and skips
  the hide when the set is empty. The response adds
  `isolation_transactions`: 1 for the bulk hide, the number of per-element
  commits when the fallback still runs, and 0 when the view has nothing
  else to hide.
- **`execute_raw` returns the script result as JSON.** The handler used to
  answer `result` and `output` with `ToString()`, so an anonymous object
  came back as `{ id = 123, name = demo }` and a list as its type name.
  Both keys now carry the same JSON value: a string stays a string, `null`
  stays `null`, numbers and booleans stay numbers and booleans, an enum is
  its name, a collection is an array and an object is an object. An
  `ElementId` is its integer value, an `Element` is `{ id, name, category }`,
  `XYZ`, `UV`, `Transform`, `BoundingBoxXYZ` and `Color` are their
  coordinates, and every other Revit object is `{ "type": "<full name>" }`
  and is never walked: the API hands out a fresh wrapper for the same
  native object on every access, so a graph walk over `Document`,
  `Category` or `Transform.Inverse` found no cycle and overflowed the
  stack, taking Revit down with it. A reference loop inside a plain CLR
  object is skipped; a getter that throws fails the command with the
  serializer's error instead of dropping the member. The command's return
  convention and C# notes describe the shapes.

### Configuration

- **The integer settings carry minimums.** `port`,
  `default_timeout_seconds`, `max_command_queue_size`,
  `task_retention_seconds`, `hang_threshold_seconds`,
  `decision_ttl_seconds` and `dialog_wait_seconds` each refuse a value
  below their minimum with a named error: the first load fails naming
  the key, the minimum and the value, and a reload keeps the last good
  file. `dialog_wait_seconds` may be 0, which holds nothing; the other
  six are 1 or greater. The two byte budgets keep their fallback at
  load, and a negative `dialog_wait_seconds` no longer silently
  disables the dialog hold.

### Typed parameters

- **A typed parameter that cannot convert now fails instead of silently
  running without it.** `create_view --template_id abc` created the view
  without the template and exited 0. The client now prints
  `Error: --template_id must be an integer` and exits 1 without sending.
  A raw request or a direct API call gets
  `Parameter 'template_id' must be an integer.` from the bridge and exits
  4. The same check covers every `int`, `double` and `bool` parameter:
  `undo --count abc` no longer undoes one step, and
  `get_rooms --level_id abc` no longer returns every room. A non-numeric
  `limit` or `offset` is refused the same way.
- **Upgrade:** requests that only worked by accident now fail. A name or a
  blank where a number or a boolean belongs used to read as absent, so fix
  the value. A value that converted before still converts, and an omitted
  parameter keeps its default.

### Request encoding

- **A JSON body without a charset is read as UTF-8.** The bridge read it
  with the ANSI codepage of its machine, so a Chinese family template
  path arrived as mojibake and was not found. The client now names
  `charset=utf-8` on every JSON body, and the bridge honors a charset the
  Content-Type does name.

### Docs

- **The api-reference names both ledger refusals.** A request whose
  arrival line cannot be written answers 503 on `POST /api/execute`, and
  HTTP 200 `application/json` with no frames on the SSE path, where the
  stream has not started; the page promised a 503 the SSE path never
  sends.
- **`warning_policy` and `require_expected_document` are no longer marked
  restart required.** The bridge reloads both live; only `schema_version`,
  `enabled`, `api_key` and `allow_unsigned_plugins` keep their startup
  value until Revit restarts, which the README and the api-reference now
  say.

## v3.1.0 (2026-12-16)

### Configuration and the settings window

- **The config file hot-reloads** — a watcher with a 250 ms trailing
  debounce picks up edits to every live key without restarting Revit. Four
  restart-only keys (`enabled`, `api_key`, `schema_version`,
  `allow_unsigned_plugins`) keep their startup values and say so in the
  log; runtime overrides (`read_only`, `allow_raw_execution`) survive a
  reload. The legacy `timeout_seconds` key is renamed to
  `default_timeout_seconds` on load. (#317)
- **The status dialog became a settings window** — a searchable panel in
  the language of the window itself (English, 简体中文, 繁體中文,
  日本語) with editable values, checkboxes instead of JSON keys, and one
  confirmed **Reset to default**. The ribbon button is now **Setting**
  and toggles the same window instead of stacking copies. (#317)

### Safety gates

- **`warning_policy: "rollback"`** — a write that Revit warns about rolls
  back instead of committing, and the command answers with the warning
  texts. A success whose commit resolved a Revit error reports
  `resolved_failures`. A misspelled policy resolves to `rollback`.
  (#293, #299, #303)
- **`require_expected_document: true`** refuses every write that names no
  `expected_document`, and the client's `--expect-document` flag pins a
  write to the active document's title or full path. (#229, #230, #289)
- **Read-only mode is visible and reachable everywhere** — every command
  definition publishes `read_only`, the client gains a
  `read-only [--enable | --disable]` command, and the settings window
  carries the toggle. (#233, #234, #235)
- **Local paths are redacted from error text** — `CommandResponse.Error`
  collapses paths to their basename, and the ViewRejected and transport
  error bodies are sanitized. (#226, #288)

### Tasks and timeouts

- **`timeout_seconds` is enforced on the task itself**, so `async` and
  `--no-wait` submissions time out too: a task-owned deadline watcher ends
  the task when no HTTP thread is waiting, and a task Revit finishes after
  the timeout keeps the real outcome in `late_outcome` instead of losing
  it. (#227, #314)
- **`GET /api/task?wait=N`** holds the response up to N seconds for a
  terminal or late state, and `?request_id=` looks one task up by its
  retry key. The client gains `task --wait` and `task --request-id` plus
  guidance to read `late_outcome` before resending. (#291, #292)
- The command queue cap is checked before the task is created on the JSON
  execute path as well as the SSE path, so a queue-full refusal leaves no
  task and stores no request id. (#218, #245)

### Paging

- **Every list command pages** — `count` is the page size and the envelope
  carries `total_count`, `offset`, `limit` and `has_more` on 23 commands,
  with rows ordered by a stable key. Default page 500, maximum 5000; a
  `limit` or `offset` outside its range is refused instead of clamped.
  (#231, #254, #255, #256, #260)
- **A page heavier than `max_page_size_bytes` is cut** — rows are dropped
  from the end of the page after the last row that fits (at least one row
  stays), the response answers `has_more: true`, and the client prints the
  continuation offset on stderr. (#252, #257)
- `check_sheet_bounds` answers an unmeasured label as `null` with
  `label_error` and `unmeasured_label_count`, `select_elements` reports
  `data.mode`, the `check_*` messages name the page, and the paged
  envelope is built in one place with every paged command declaring its
  sort key. (#259, #294, #296, #297)

### Commands

- **`offset_viewport`** moves viewports by a relative `dx`/`dy` and the
  single-object `moves` trap is fixed — a non-array token now answers the
  clean usage error. (#275)
- **`execute_raw --dry-run` compiles the code without executing it** — a
  compile failure is an ordinary failed task, and a misplaced or
  misspelled `dry_run` request key is refused. The client forwards the
  typed flag. (#269, #270, #271)
- `create_sheet` fails before the transaction when an explicit
  `titleblock_id` does not resolve, `export_view` refuses an ambiguous
  view name and switches the active view outside its transaction, and
  `create_view` / `duplicate_view` fail on an unresolved `template_id`.
  (#205, #208, #187, #243)
- `doc_sync` wires `save_local_after` and declares `wait_for_lock`,
  boolean flags in the document handlers are read by value, `batch` passes
  the request units to every sub-command, `tag_rooms` reports tag-type
  misses and its view scope honestly, and only printable view types are
  published for `AnyPrintableView`. (#242, #207, #206, #209, #215)
- `create_dimensions` catches its Revit exception, and a Revit exception
  while measuring a viewport label no longer breaks the sheet reads.
  (#244, #217)
- `/api/metrics` books envelope errors as errors, and the config loader
  falls back to the default size limits. (#290)

## v3.0.0 (2026-12-08)

- **`--dry-run` works on every command that declares it** — 28 handlers
  failed with `InvalidObjectException` because they read the element after
  `DryRunTransaction.Commit()` rolled the transaction back, and 7 more
  returned the reverted state instead of the preview. All 35 now build the
  result before the rollback, so a dry-run response shows what would
  happen: `create_pipe`, `create_duct`, `create_cable_tray`, `create_grid`,
  `create_door`, `create_window`, `create_family_instance`, `create_room`,
  `create_sheet`, all 18 fitting commands, `create_mep_fitting`,
  `duplicate_view`, `modify_pipe`, `modify_duct`, `modify_cable_tray`,
  `modify_beam`, `modify_structural_column`, `move_element` and
  `move_viewport`.
- **`duplicate_view --dry-run` with `activate: true`** answers
  `activated: false` instead of activating a view the rollback deleted.
- **`create_walls` height is applied** — the handler parsed the value but
  never set `WALL_USER_HEIGHT_PARAM`, and the schema advertised a `3000`
  default the code ignored. Omitting `height` uses the wall type height.
- **`create_text_note --width` honours the request length unit** — the
  width was read in the request unit but applied as millimeters.
- **The docs teach the one array-of-objects parsing pattern** — a pure
  parser under `HandlerSupport` with `SheetPlacementParser` as the
  template; item types stay private to their handler.
- **Two new architecture rules** — every `Models` type must be referenced
  from outside the handlers, and every dry-run handler must build its
  result before the commit; both fail CI naming the offending handler.

### Breaking change

- **`JsonExtensions.ToJson` is removed.** The public extension in
  `RevitCliBridge.Models` had no production caller; responses go through
  `CommandResponse.ToJson()` or `HttpIo.WriteJsonResponseAsync`. An
  `execute_raw` script or plugin that called it must switch to
  `JsonConvert.SerializeObject(obj, Formatting.Indented)`.

## v2.3.0 (2026-12-04)

- **Structured view rejections** — every view-guard refusal carries a
  `rejection` object (`kind`, `reason`, `policy`, `view_type`, `view_id`,
  `eligible_view_types`) telling the caller why the view was refused and
  what to pass instead (`kind` is `Crash`, `Throws`, `Product`,
  `NotFound` or `NoActiveView`).
- **`eligible_view_types` in the schema** — every view-gated command
  publishes the view types it accepts, derived from the same tables the
  run-time guard enforces; the client preserves the field in its schema
  cache.
- **View guards fail closed** — an unrecognised `ViewPolicy` refuses
  instead of passing, templates are rejected with a dedicated message
  instead of "not found", and every view-taking command (zoom, hide,
  isolate, duplicate, snapshot, dimensions, text notes and more) shares
  one guard.
- **`units: "project"` volume units are exact** — a cm3 or in3 document
  previously converted volumes 1000x too small or 61x too large; both
  units now join the allowed volume vocabulary and can also be requested
  explicitly (`volume=cm3`).
- **`apply_view_template` schema is complete** — `template_name`,
  `view_id`, `view_type`, `all_views` and `all_non_template` are declared,
  so the Go client can bind them; `all_non_template` is read as an alias
  of `all_views` and `template_id` is optional.
- **The client rejects unknown parameters** — a flag the command does not
  declare now fails with the known parameters and up to three commands
  that accept it, instead of silently running unfiltered.

## v2.2.0 (2026-12-02)

- **`create_text_note`** — places a text note on a view.
- **`create_detail_lines`** — draws detail lines on a view.
- **`create_filled_region`** — creates a filled region with nested loops
  supported in the line-array parameters (lengths are unit-converted).
- **`create_spot_elevation` and `create_spot_coordinate`** — place spot
  elevation and spot coordinate markers on a view.
- **View commands reject ineligible views up front** — sheets and other
  views that cannot carry view commands are rejected before the
  transaction; `create_detail_lines` and `create_filled_region` share
  the same guard.
- **`create_dimensions` result is built before the dry-run rollback** —
  dry runs report the created dimensions instead of an empty result.
- **`ViewPlan.Create` receives the ViewFamilyType before the Level** —
  fixes argument-order failures and snapshots the created plan.

## v2.1.0 (2026-11-26)

- **Revit 2023 and 2024** — the bridge builds for both versions (ports
  5051-5059 and 5061-5069), and the client's `configure setup` and
  instance discovery accept them.
- **`create_wall --height` is applied** — the handler sets the wall height
  inside the transaction and echoes the value read back from the wall. An
  omitted `--height` keeps the wall type height; the schema no longer
  promises a 3000 default.
- **`undo --count` is honored** — the handler reads `count` (`steps` is
  still accepted) and reports `steps_posted` / `steps_requested` instead
  of `steps_executed`. Revit accepts one queued undo per call, so
  `undo --count 2` posts one and the message says so; repeat the command.
- **Units survive a rewritten command name** — `wall_create`,
  `elements.create_wall` and `wall_create@v1` convert and echo the same
  `units` as `create_wall`.
- **`--dry-run` before the command name is a usage error** — the client
  used to drop the flag and run the command for real; it now exits 1
  before any bridge call.
- **`list --json` omits the API key** — the key stays in the registry file
  for authentication and no longer appears in the JSON output.
- **Schema cache cannot strand a stale list** — the client saves the
  cache list before its ETag and sends a stored ETag only when the list
  file exists, so a failed write no longer pins a stale list behind
  endless 304s.
- **Task outcome cannot flip after it ends** — terminal transitions are
  atomic; a timed-out task no longer becomes completed after its command
  committed, and a completed task is not overwritten as timed out.

## v2.0.1 (2026-11-22)

- **`get_units` answers without a document** — a cold-start agent (no RVT
  open) no longer gets "No active document."; the command returns the
  canonical and allowed matrices with `project: null` until a document
  opens.
- **Unit errors list what is valid** — an unknown kind or unit in the
  `units` field now names the allowed values in the error message, so an
  agent can self-correct in one round trip.
- **Client help shows unit kinds** — dynamic `--help` annotates every
  dimensional parameter with `[unit kind: <kind>]`.

## v2.0.0 (2026-11-22)

- **The units contract — an agent never sees a Revit internal unit.** Every
  dimensional value a command takes or returns is expressed in the request
  unit of its kind, and every response carries a `units` echo naming the
  units used. Canonical defaults: `length=mm`, `area=m2`, `volume=m3`,
  `angle=deg`; a request may choose any allowed unit per kind or the string
  `project` to follow the active document's decimal display units. Outputs
  round to 3 decimals; inputs are never rounded. Conversion happens at one
  middleware choke point (schema `unit_kind` inputs, `ResponseFieldKinds`
  outputs, `ParameterUnits` for spec-driven parameter commands); raw C#
  scripts via `execute_raw` are unchanged.
- **Client `--units` flag** — `--units length=ft --units angle=rad`
  (repeatable kind=unit pairs) or `--units project` selects the units of an
  invocation; invalid specs fail with a usage error before connecting.
- **`get_units`** — new Query command returning the document's unit matrix
  (what `project` resolves to), the canonical defaults, and the units
  allowed per kind.
- **`get_parameters` reports `unit_kind` per parameter** and converts double
  values through the request units; `set_parameter`/`batch_set_param`
  convert double inputs from the request units — the parameter commands no
  longer leak bare internal feet.
- **Suffixed field names removed** — `diameter_mm`, `width_mm`, `height_mm`,
  `offset_mm`, `length_mm`, `base_offset_mm`, `rotation_deg`,
  `overlap_area_mm2` and their kin rename to unsuffixed names; the `units`
  echo replaces suffixes as the contract. **Breaking:** update any parser
  that keyed on the old names or assumed raw feet.
- **Handlers are unit-blind** — geometry, modification, structural, MEP
  (piping, mechanical, electrical, fittings), and view/sheet commands
  declare kinds instead of converting by hand; `create_walls`-style nested
  arrays and JSON-string payloads convert the same as scalars.

## v1.19.1 (2026-11-20)

- **`http://127.0.0.1:{port}` no longer rejected** — the bridge bound only
  the `http://localhost:{port}/` prefix, so requests addressed to the raw
  loopback IP were answered by HTTP.sys with 400 "Invalid Hostname" — an
  error indistinguishable from the bridge not being there at all, which
  derailed troubleshooting toward discovery and auth. The listener now
  registers both loopback prefixes (still loopback-only, nothing
  external); `localhost` keeps working unchanged.

## v1.19.0 (2026-11-19)

- **Raw execution on by default** — every installed bridge now ships
  `allow_raw_execution: true`: the `configure setup` installer, local
  builds (`build.ps1`), and release artifacts all write the enabled
  default (previously the C# default said enabled while every generated
  config disabled it). The `raw-mode` command still toggles it at
  runtime, and the toggle remains in-memory — restart resets to the
  config value.
- **Multi-instance auth just works** — a second bridge instance of the
  same Revit version auto-allocates the next port in the version's
  range, and the instance registry file now carries that instance's
  `api_key` next to its port, so the client authenticates against every
  running instance without re-running `configure setup`.
- **Clearer 401 errors** — auth failures no longer hide behind
  "Unknown command": the client prints the URL plus the matching remedy
  (no key sent → run `configure setup`; key sent and refused → re-sync
  the rotated config; old bridge that publishes no key → restart Revit
  after an add-in update) and exits with code 2.
- **Docs** — install and skill-install examples no longer `cd` to a
  fixed `C:\revit-cli` path, and every doc that claimed the raw-mode
  default now agrees with the code.

## v1.18.0 (2026-11-17)

- **Retry-safe commands** — pass `--request-id <id>` on any command and the
  bridge returns the existing task instead of running it twice. A timed-out
  task now stays `timeout` permanently (previously it could flip back to
  `completed` when Revit finished the work late, so a retried command could
  run twice).
- **Detached long tasks** — `--no-wait` submits a command, prints
  `task_id: <id>`, and exits 0 immediately; poll later with
  `revit-cli.exe task -ti <id>`. `--timeout <seconds>` raises the
  per-command budget (default 120) for long `batch_export` or `execute_raw`
  runs. The `task_id` is also printed on the SSE `accepted` event, so a
  killed process leaves its ID behind.
- **Documented exit codes** — 0 success, 1 usage error, 2 bridge
  unreachable or auth rejected, 3 timed out, 4 command failed. stdout now
  carries the result JSON only; progress, `task_id`, and errors go to
  stderr, so `revit-cli.exe <command> 2>$null` yields parseable JSON.
- **Self-service discovery** — dynamic commands answer `--help` with their
  schema (description, parameters, defaults, examples), unknown names get
  up to three "Did you mean" suggestions from both the client (offline via
  the schema cache) and the bridge, and `--dry-run` is rejected locally for
  commands whose schema says unsupported.
- **`execute_raw --stdin`** — pipe a C# script instead of fighting shell
  quoting on Windows (`Get-Content script.cs -Raw | revit-cli.exe
  execute_raw --stdin`).
- **`resolved_failures` reporting** — when Revit auto-resolves model errors
  during a `create_walls` commit, the response now carries a
  `resolved_failures` array so agents can tell a clean commit from a
  corrected one.
- **Configurable task retention** — `task_retention_seconds` in
  `cli_bridge_setting.json` (default 900) controls how long finished task
  results stay queryable; failed and timed-out tasks are kept for an hour,
  and the task 404 response explains the window.
- **Docs** — SKILL.md now documents the exit-code/stream contract, the
  correct `raw-mode` command name, and `--stdin`; the READMEs cover the
  new global flags; Dependabot no longer opens nuget PRs against the
  Revit-pinned bridge.

## v1.17.2 (2026-11-16)

- **Skill installs default to user level** — `skill install` now roots
  candidate directories at the user profile (`~\.claude`, `~\.trae`, ...)
  instead of the current working directory, so a plain install no longer
  drops `SKILL.md` inside the folder the terminal happened to be in
  (e.g. the extracted release zip). `--project` opts into project-level
  (cwd) installs and replaces the `--global` flag, which is removed —
  passing it is harmless: it now behaves as the user-level default.
- **Build**: local bridge builds (`bridge\build.ps1`) stamp the real
  semantic version from the latest reachable `v*` tag instead of the
  stale csproj placeholder, matching release binaries.
- **Docs**: documented third-party plugin registration and deployment
  (register via `BridgeRegistration`, never ship local
  `RevitCliBridge.Abstractions.dll` / `Newtonsoft.Json.dll` copies,
  verify with `revit-cli catalog`), added `/api/catalog` to the API
  table, and synced README Go-version references to 1.26.

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.17.1...v1.17.2

## v1.17.1 (2026-11-13)

Maintenance release — no feature or behavior changes.

- **Toolchain**: Go floor raised from EOL 1.22 to 1.26.11 (go.mod, CI,
  release build, READMEs), shipping binaries against a fully patched
  standard library.
- **Supply-chain hardening**: CI now runs golangci-lint, govulncheck,
  NuGet vulnerability scans, and gitleaks on every PR; all third-party
  GitHub Actions are pinned by commit SHA; Dependabot keeps Go, NuGet,
  and action dependencies current.
- **Dependency updates**: Newtonsoft.Json 13.0.4, xunit 2.9.3,
  xunit.runner.visualstudio 4.0.1, Microsoft.NET.Test.Sdk 18.12.0,
  XMLDoc2Markdown 6.0.0, and GitHub Actions major bumps (checkout v4,
  cache v6, upload-artifact v7, download-artifact v8, paths-filter v4,
  action-gh-release v3, golangci-lint-action v9).

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.17.0...v1.17.1

## v1.17.0 (2026-11-13)

### What's Changed
#### Features
- [feat(bridge): enable raw execution by default, drop Python mode](https://github.com/iandelivery/RevitCLI/commit/a7b3737)

#### Bug Fixes
- [fix(bridge): reference the bridge assembly in execute_raw compilation](https://github.com/iandelivery/RevitCLI/commit/335bb33)
- [fix(bridge): drop Python mention from execute_raw description](https://github.com/iandelivery/RevitCLI/commit/ab4cb5b)
- [fix(bridge): serialize shared log writes across bridge processes](https://github.com/iandelivery/RevitCLI/commit/4bec6ee)
- [fix(bridge): compare search_elements parameters by storage type](https://github.com/iandelivery/RevitCLI/commit/539c0b7)
- [fix(bridge): reject non-boolean values for strict bool parameters](https://github.com/iandelivery/RevitCLI/commit/b5b71e8)
- [fix(bridge): clear all build warnings and enforce zero-warning builds](https://github.com/iandelivery/RevitCLI/commit/b5a6788)

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.16.0...v1.17.0

## v1.16.0 (2026-11-12)

### What's Changed
#### Features
- [feat(bridge): query elements in linked documents](https://github.com/iandelivery/RevitCLI/commit/d5eb6f6)
- [feat(client): show live open documents in list command](https://github.com/iandelivery/RevitCLI/commit/c4e6a6c)
- [feat(bridge): add GET /api/documents endpoint](https://github.com/iandelivery/RevitCLI/commit/27d2bd2)

#### Bug Fixes
- [fix(bridge): name the selector when no placed link matches](https://github.com/iandelivery/RevitCLI/commit/0cbbb42)
- [fix(bridge): recover linked docs GetLinkDocument misses on Revit 2019](https://github.com/iandelivery/RevitCLI/commit/652a4e4)
- [fix(build): preserve deployed api_key during -Deploy](https://github.com/iandelivery/RevitCLI/commit/f34ebec)
- [fix(client): treat bare bool flags on dynamic commands as true](https://github.com/iandelivery/RevitCLI/commit/d38e290)

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.15.0...v1.16.0

## v1.15.0 (2026-11-10)

### What's Changed
#### Features
- [feat(bridge): extend DryRunTransaction with rollback, snapshot commit and message helper](https://github.com/iandelivery/RevitCLI/commit/39b65cc)

#### Bug Fixes
- [fix(bridge): use language key in llms.txt execute_raw examples](https://github.com/iandelivery/RevitCLI/commit/ac33582)
- [fix(client): match execute_raw flags and language param to bridge schema](https://github.com/iandelivery/RevitCLI/commit/d597d45)
- [fix(client): accept global flags before schema/configure/skill sub-commands](https://github.com/iandelivery/RevitCLI/commit/eff6645)
- [fix(bridge): make error responses behave like errors end to end](https://github.com/iandelivery/RevitCLI/commit/307b58f)
- [fix(bridge): build create_wall result via snapshot commit and report dry_run](https://github.com/iandelivery/RevitCLI/commit/cc35642)
- [fix(bridge): make dry-run roll back in all handlers declaring SupportsDryRun](https://github.com/iandelivery/RevitCLI/commit/ded08dd)

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.14.0...v1.15.0

## v1.14.0 (2026-11-02)

### What's Changed
#### Features
- [feat(client): hint skill install after configure setup](https://github.com/iandelivery/RevitCLI/commit/4ad6520)
- [feat(client): add skill command to install SKILL.md into agent harnesses](https://github.com/iandelivery/RevitCLI/commit/a1a6f24)

#### Bug Fixes
- [fix(client): surface and deregister exe-dir ghost installs everywhere](https://github.com/iandelivery/RevitCLI/commit/239a41d)
- [fix(client): deregister the exe-dir install on uninstall instead of skipping](https://github.com/iandelivery/RevitCLI/commit/96b1809)
- [fix(client): refuse skill targets that alias the running executable's own files](https://github.com/iandelivery/RevitCLI/commit/e4ccd1f)
- [fix(client): copy skill references when target nests inside the source](https://github.com/iandelivery/RevitCLI/commit/5389b3f)

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.13.0...v1.14.0

## v1.13.0 (2026-10-30)

### What's Changed
#### Features
- [feat(bridge): add level and offset constraint parameters to structural handlers](https://github.com/iandelivery/RevitCLI/commit/5bad5c3)
- [feat(bridge): add structural columns and beams create/modify handlers](https://github.com/iandelivery/RevitCLI/commit/1ad2a8f)

#### Bug Fixes
- [fix(client): forward top-level payload fields such as dry_run](https://github.com/iandelivery/RevitCLI/commit/1469505)
- [fix(client): accept negative values and --flag=value form in FindArg](https://github.com/iandelivery/RevitCLI/commit/556844a)
- [fix(bridge): use STRUCTURAL_BEAM_END0/1_ELEVATION for beam level offsets](https://github.com/iandelivery/RevitCLI/commit/5a736cc)

**Full Changelog**: https://github.com/iandelivery/RevitCLI/compare/v1.12.1...v1.13.0

## v1.12.1 (2026-10-26)

See the [v1.12.1 release notes](https://github.com/iandelivery/RevitCLI/releases/tag/v1.12.1).

## v1.12.0 (2026-10-26)

See the [v1.12.0 release notes](https://github.com/iandelivery/RevitCLI/releases/tag/v1.12.0).
