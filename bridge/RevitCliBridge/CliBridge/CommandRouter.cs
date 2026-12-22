using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RevitCliBridge.Tasks;
using RevitCliBridge.Discovery;
using RevitCliBridge.Decisions;
using RevitCliBridge.Hosting;
using RevitCliBridge.Models;
using RevitCliBridge.Units;
namespace RevitCliBridge
{
    /// <summary>
    /// The documents a destructive command will close besides the active
    /// one, read by the router's destructive gate without a reference to
    /// the Handlers module. <see cref="Handlers.Documents.DocCloseHandler"/>
    /// implements it.
    /// </summary>
    internal interface IClosesDocuments
    {
        /// <summary>
        /// The non-active, non-linked documents this request closes when a
        /// person allows it, each with whether closing it discards unsaved
        /// changes. Read before the decision is raised.
        /// </summary>
        IReadOnlyList<DocumentToClose> DocumentsToClose(UIApplication app, QueuedCommand command);
    }

    /// <summary>
    /// Routes CLI commands to specific command handler implementations.
    /// Auto-discovers all IBridgeCommand implementations from the executing assembly.
    /// Uses lazy initialization instead of a static constructor to avoid
    /// TypeInitializationException that cannot be recovered from.
    /// </summary>
    public static class CommandRouter
    {
        private static readonly ConcurrentDictionary<string, IBridgeCommand> _handlers =
            new ConcurrentDictionary<string, IBridgeCommand>();

        private static bool _initialized;
        private static bool _initializing;
        private static readonly object _initLock = new();

        /// <summary>
        /// Ensures handlers are discovered. Uses lazy initialization with error
        /// handling so a single bad handler doesn't make the entire type unusable.
        /// A re-entrancy guard prevents StackOverflow if Assembly.GetTypes()
        /// triggers a type initializer that calls back into CommandRouter.
        /// </summary>
        private static void EnsureInitialized()
        {
            if (_initialized) return;
            lock (_initLock)
            {
                if (_initialized) return;
                if (_initializing) return;

                _initializing = true;
                try
                {
                    var handlerTypes = Assembly.GetExecutingAssembly()
                        .GetTypes()
                        .Where(t => typeof(IBridgeCommand).IsAssignableFrom(t)
                                 && !t.IsAbstract
                                 && !t.IsInterface);

                    foreach (var handlerType in handlerTypes)
                    {
                        try
                        {
                            var cmd = (IBridgeCommand)Activator.CreateInstance(handlerType);
                            var versionedKey = $"{cmd.CommandName}@{cmd.Version}";
                            Register(versionedKey, cmd);

                            if (cmd.Version == CommandNameResolver.DefaultVersion)
                            {
                                _handlers[cmd.CommandName] = cmd;
                            }

                            foreach (var alias in cmd.Aliases)
                            {
                                _handlers[$"{alias}@{cmd.Version}"] = cmd;
                                if (cmd.Version == CommandNameResolver.DefaultVersion)
                                    _handlers[alias] = cmd;
                            }
                        }
                        catch (Exception ex)
                        {
                            CliLogger.Warn($"Failed to register command handler {handlerType.Name}: {ex.Message}");
                    }
                    }

                    _initialized = true;
                }
                finally
                {
                    _initializing = false;
                }
            }
        }

        public static void Register(string commandName, IBridgeCommand handler)
        {
            EnsureInitialized();
            _handlers[commandName] = handler;

            if (_initialized)
            {
                CommandSchemaCache.Invalidate();
            }
        }

        /// <summary>
        /// Returns all registered primary command handlers (excludes alias entries).
        /// Used by the schema discovery endpoint to build command metadata.
        /// Deduplicates by (CommandName, Version) so a v1 and v2 handler of
        /// the same command both appear.
        /// </summary>
        public static IEnumerable<IBridgeCommand> GetAllHandlers()
        {
            EnsureInitialized();
            var seenKeys = new HashSet<string>();
            foreach (var kvp in _handlers)
            {
                var dedupKey = $"{kvp.Value.CommandName}@{kvp.Value.Version}";
                if (seenKeys.Add(dedupKey))
                    yield return kvp.Value;
            }
        }

        /// <summary>
        /// Returns a specific handler by primary command name, or null if not found.
        /// </summary>
        public static IBridgeCommand? GetHandler(string commandName)
        {
            EnsureInitialized();
            _handlers.TryGetValue(commandName, out var handler);
            return handler;
        }

        public static string Execute(UIApplication app, QueuedCommand queuedCommand)
        {
            EnsureInitialized();

            var resolvedCommand = ResolveCommandName(queuedCommand.Command);
            if (resolvedCommand != queuedCommand.Command)
            {
                queuedCommand.Command = resolvedCommand;
            }

            queuedCommand.ProgressReporter =
                (percent, message) => TaskRegistry.SetProgress(queuedCommand.TaskId, percent, message);

            var previousCapture = WarningCapture.Current;
            var capture = WarningCapture.Open();
            var previousReceipt = WriteReceiptCapture.Current;
            var receipt = WriteReceiptCapture.Open();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string resultJson;
            Exception? handlerFailure = null;
            bool handlerRan = false;
            string? documentTitle = null;
            IBridgeCommand? handler = null;
            try
            {
                resultJson = PreflightAndRun(app, queuedCommand, ref handlerRan, ref documentTitle, out handler);
            }
            catch (Exception ex)
            {
                handlerFailure = ex;
                var errorDetails = ex.ToString();
                CliLogger.Error("command_failed",
                    ("command", queuedCommand.Command),
                    ("task_id", queuedCommand.TaskId),
                    ("error_details", errorDetails));
                resultJson = CommandResponse.Error(
                    queuedCommand.TaskId,
                    $"Command '{queuedCommand.Command}' failed: {ex.Message}",
                    errorDetails).ToJson();
            }
            finally
            {
                WarningCapture.Restore(previousCapture);
                WriteReceiptCapture.Restore(previousReceipt);
            }

            var receiptTask = TaskRegistry.GetTask(queuedCommand.TaskId);
            if (receiptTask != null && receipt.AnyCommit)
                receiptTask.Receipt = receipt.Receipt;

            sw.Stop();
            var finalized = ResponseFinalizer.Run(queuedCommand, resultJson,
                (handler as IResponseFieldKinds)?.ResponseFieldKinds,
                capture.RollbackFailures, capture.ResolvedErrors);
            resultJson = finalized.Json;
            var success = !finalized.IsError;
            MetricsCollector.RecordCommand(queuedCommand.Command, sw.ElapsedMilliseconds, success);
            CliLogger.Info("command_executed",
                ("command", queuedCommand.Command),
                ("duration_ms", sw.ElapsedMilliseconds),
                ("status", success ? "success" : "error"),
                ("task_id", queuedCommand.TaskId),
                ("warnings", capture.Warnings.Count),
                ("warning_texts", string.Join(" | ", capture.Warnings.Distinct())),
                ("resolved_errors", capture.ResolvedErrors.Count),
                ("resolved_error_texts", string.Join(" | ", capture.ResolvedErrors.Distinct())),
                ("rollback_failures", capture.RollbackFailures.Count),
                ("rollback_texts", string.Join(" | ", capture.RollbackFailures.Distinct())));
            JournalFailure(handlerFailure, handlerRan, finalized, queuedCommand, documentTitle, capture);
            return resultJson;
        }

        /// <summary>
        /// The pre-flight phases in their fixed order, name, parameters,
        /// units, document, read-only, then the destructive gate or the
        /// handler. Every phase returns its response, refusal or handler
        /// result alike, through the one epilogue of <see cref="Execute"/>,
        /// so a refusal carries the units echo and journals like any other
        /// command. Sets <paramref name="handlerRan"/> when the handler ran
        /// and <paramref name="documentTitle"/> from the host before the
        /// phases run.
        /// </summary>
        private static string PreflightAndRun(UIApplication app, QueuedCommand queuedCommand,
            ref bool handlerRan, ref string? documentTitle, out IBridgeCommand? handler)
        {
            documentTitle = app.ActiveUIDocument?.Document?.Title;

            if (!_handlers.TryGetValue(queuedCommand.Command, out var resolved))
            {
                handler = null;
                var suggestions = CommandSuggestor.SuggestCloseNames(
                    queuedCommand.Command,
                    GetAllHandlers().Select(h => h.CommandName));
                var message = $"Unknown command: {queuedCommand.Command}";
                if (suggestions.Count > 0)
                    message += $". Did you mean: {string.Join(", ", suggestions)}?";
                return Refused(queuedCommand, message, "unknown_command").ToJson();
            }
            handler = resolved;

            var validation = ParamValidator.Validate(handler.Parameters, queuedCommand.Parameters);
            if (!validation.Ok)
            {
                CliLogger.Warn("parameters_refused",
                    ("task_id", queuedCommand.TaskId), ("command", queuedCommand.Command),
                    ("error", validation.Error ?? string.Empty));
                return Refused(queuedCommand, validation.Error!, "invalid_parameter").ToJson();
            }
            queuedCommand.Parameters = validation.Parameters;

            if (queuedCommand.DryRun && !handler.SupportsDryRun)
                return Refused(queuedCommand,
                    $"Command '{queuedCommand.Command}' does not support --dry-run", "unsupported_dry_run").ToJson();

            var units = UnitsContext.Prepare(app, queuedCommand);
            if (units.ErrorJson is not null)
                return units.ErrorJson;
            UnitsContext.ApplyInputs(queuedCommand, units, handler.Parameters);

            var active = app.ActiveUIDocument?.Document;
            if ((handler as IDocumentRequirement)?.RequiresDocument == true && active is null)
                return Refused(queuedCommand, "No active document.", "no_document").ToJson();

            if (!queuedCommand.ExpectsDocument(active?.Title, active?.PathName))
            {
                CliLogger.Warn("document_mismatch", ("task_id", queuedCommand.TaskId), ("command", queuedCommand.Command),
                    ("expected", queuedCommand.ExpectedDocument!), ("actual_title", active?.Title ?? string.Empty));
                return CommandResponse.DocumentMismatched(queuedCommand.TaskId, queuedCommand.ExpectedDocument!,
                    active?.Title, active?.PathName).ToJson();
            }

            if (CliBridgeConfigLoader.Config.RequireExpectedDocument
                && string.IsNullOrEmpty(queuedCommand.ExpectedDocument)
                && handler is not IReadOnlyCommand
                && handler is not IDocumentEstablishingCommand)
            {
                CliLogger.Warn("document_unconfirmed",
                    ("task_id", queuedCommand.TaskId), ("command", queuedCommand.Command));
                return Refused(queuedCommand,
                    $"Command '{queuedCommand.Command}' modifies the document but the request named no expected_document. " +
                    "Pass --expect-document <title or path> from document_info, or set require_expected_document to false.",
                    "document_unconfirmed").ToJson();
            }

            if (CliBridgeConfigLoader.Config.ReadOnly && handler is not IReadOnlyCommand)
                return Refused(queuedCommand,
                    $"Command '{queuedCommand.Command}' is blocked: the bridge is in read-only mode.", "read_only").ToJson();

            if (handler is IDestructiveCommand destructive && !queuedCommand.DryRun && destructive.IsDestructive(queuedCommand))
                return AuthorizeDestructive(app, queuedCommand, handler, active, ref handlerRan);

            handlerRan = true;
            return handler.Handle(app, queuedCommand);
        }

        /// <summary>
        /// The one refusal shape of the pre-flight phases: outcome
        /// not_started on the body, a machine-readable error code, and the
        /// message. The finalizer stamps the units echo.
        /// </summary>
        private static CommandResponse Refused(QueuedCommand queuedCommand, string message, string errorCode)
        {
            var response = CommandResponse.Error(queuedCommand.TaskId, message);
            response.Outcome = CommandResponse.OutcomeNotStarted;
            response.ErrorCode = errorCode;
            return response;
        }

        /// <summary>
        /// The destructive gate, on the UI thread. A request whose
        /// fingerprint names another document than the active one is
        /// refused before a person is asked. Otherwise the decision service
        /// raises a destructive decision unless a live grant covers the
        /// task and the document, waits for the answer, and the handler
        /// runs only when the answer allowed it and the document active
        /// after the wait is still the one the decision named. The
        /// question names the active document, and every document a
        /// command that closes others will close. The active document is
        /// read from the host again, because Revit stays usable while a
        /// person is waited for. Every refusal carries outcome not_started
        /// and an error code. Sets <paramref name="handlerRan"/> when the
        /// handler ran.
        /// </summary>
        private static string AuthorizeDestructive(UIApplication app, QueuedCommand queuedCommand, IBridgeCommand handler,
            Autodesk.Revit.DB.Document? active, ref bool handlerRan)
        {
            string Refused(string message, string errorCode)
            {
                var response = CommandResponse.Error(queuedCommand.TaskId, message);
                response.Outcome = CommandResponse.OutcomeNotStarted;
                response.ErrorCode = errorCode;
                return response.ToJson();
            }

            string command = queuedCommand.Command;
            var activeFingerprint = DocumentFingerprint.Of(active?.Title, active?.PathName);
            if (queuedCommand.Fingerprint is not null && queuedCommand.Fingerprint != activeFingerprint)
                return Refused(
                    $"Command '{command}' is destructive and its document_fingerprint names another document than the active one. Read document_info again; a grant is bound to the document it was given for.",
                    "document_mismatch");

            var decisions = CliBridgeStateManager.Decisions;
            if (decisions is null)
                return Refused(
                    $"Command '{command}' is destructive and the decision service is not running, so nobody could allow it.",
                    "decision_service_down");

            var documentsToClose = (handler as IClosesDocuments)?.DocumentsToClose(app, queuedCommand);
            var (verdict, record) = decisions.AuthorizeDestructive(queuedCommand.TaskId, command, active?.Title, activeFingerprint, documentsToClose);
            if (verdict != DecisionGate.Verdict.Allowed)
                return DecisionGate.Refusal(queuedCommand.TaskId, command, verdict, record).ToJson();
            var current = app.ActiveUIDocument?.Document;
            if (DocumentFingerprint.Of(current?.Title, current?.PathName) != activeFingerprint)
                return Refused(
                    $"Command '{command}' was allowed for the document that was active when the decision was raised, and the active document changed while the decision was pending.",
                    "document_mismatch");
            if (CliBridgeConfigLoader.Config.ReadOnly && handler is not IReadOnlyCommand)
                return Refused(
                    $"Command '{command}' is blocked: the bridge entered read-only mode while the decision was pending.",
                    "read_only");

            handlerRan = true;
            return handler.Handle(app, queuedCommand);
        }

        private static void JournalFailure(Exception? failure, bool handlerRan, FinalizedResponse finalized,
            QueuedCommand queuedCommand, string? documentTitle, WarningCapture.Scope capture)
        {
            try
            {
                bool hasResolvedErrors = capture.ResolvedErrors.Count > 0;
                bool hasRollbackFailures = capture.RollbackFailures.Count > 0;
                bool threw = failure is not null;
                bool rolledBack = hasRollbackFailures && !queuedCommand.DryRun;
                bool refused = !threw && !rolledBack && finalized.Outcome == CommandResponse.OutcomeNotStarted;
                bool answeredError = handlerRan && !threw && !rolledBack && !refused && finalized.IsError;
                if (!threw && !rolledBack && !answeredError && !refused && capture.Warnings.Count == 0
                    && !hasResolvedErrors && !hasRollbackFailures)
                    return;

                FailureOutcome outcome = refused
                    ? FailureOutcome.Refused
                    : FailureOutcomeExtensions.Classify(threw, rolledBack, answeredError, queuedCommand.DryRun);
                List<string> warnings;
                List<string> resolvedFailures;
                if (outcome == FailureOutcome.Failed)
                {
                    warnings = capture.Warnings;
                    resolvedFailures = capture.ResolvedErrors;
                }
                else if (outcome == FailureOutcome.DryRun)
                {
                    warnings = capture.Warnings.Concat(capture.RollbackFailures).Distinct().ToList();
                    resolvedFailures = new List<string>();
                }
                else if (outcome == FailureOutcome.RolledBack)
                {
                    warnings = capture.RollbackFailures;
                    resolvedFailures = new List<string>();
                }
                else
                {
                    warnings = capture.Warnings;
                    resolvedFailures = capture.ResolvedErrors;
                }

                string? error = null;
                if (outcome == FailureOutcome.Failed)
                {
                    error = failure is not null
                        ? $"{failure.GetType().FullName}: {failure.Message}"
                        : finalized.Message;
                }
                else if (outcome == FailureOutcome.Refused)
                {
                    error = finalized.Message ?? "Command was refused.";
                }
                if (string.IsNullOrEmpty(error) && outcome == FailureOutcome.Failed)
                    error = "Command answered with an error.";
                FailureJournal.Default.Append(FailureRecord.Capture(DateTimeOffset.Now, outcome,
                    queuedCommand.TaskId, queuedCommand.RequestId, queuedCommand.Command,
                    CliBridgeConfigLoader.Config.RollbackOnFailures ? "rollback" : "suppress",
                    documentTitle, warnings, resolvedFailures, error));
            }
            catch (Exception ex)
            {
                CliLogger.Warn("failure_journal_record_failed",
                    ("command", queuedCommand.Command),
                    ("task_id", queuedCommand.TaskId),
                    ("error", ex.Message));
            }
        }

        /// <summary>
        /// Resolves domain path notation to a command name.
        /// "elements.walls.create" → tries "elements.walls.create", then "walls.create", then "create"
        /// Also converts underscores: "wall_create" → tries "wall_create", then "create_wall"
        /// </summary>
        private static string ResolveCommandName(string input)
        {
            return CommandNameResolver.Resolve(input, _handlers.Keys);
        }
    }
}
