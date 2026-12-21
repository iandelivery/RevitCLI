using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Autodesk.Revit.DB;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RevitCliBridge.Models;
using RevitCliBridge.Tasks;
using RevitCliBridge.Discovery;
using RevitCliBridge.Dialogs;
using RevitCliBridge.Decisions;
using RevitCliBridge.Hosting;
using RevitCliBridge.Host;

namespace RevitCliBridge.Transport
{
    public class CliHttpServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly int _port;
        private CancellationTokenSource _cancellationTokenSource;
        private Task? _serverTask;
        private volatile bool _isRunning;
        private SseExecuteHandler? _sseHandler;

        private static readonly SemaphoreSlim _concurrencyLimiter = new SemaphoreSlim(10, 10);

        /// <summary>
        /// Upper bound of <c>?wait=N</c> on the task status endpoints, in seconds.
        /// </summary>
        private const int MaxTaskWaitSeconds = 60;

        private int _revitVersion;
        private int _processId;

        public int Port => _port;
        public bool IsRunning => _isRunning;

        public CliHttpServer(int port)
        {
            _port = port;
            _listener = new HttpListener();
            foreach (var prefix in HttpPrefixes.Compute(port))
            {
                _listener.Prefixes.Add(prefix);
            }
            _cancellationTokenSource = new CancellationTokenSource();
        }

        /// <summary>
        /// Set identity information for this bridge instance.
        /// Called before Start() so the /api/identity endpoint can return it.
        /// </summary>
        public void SetIdentity(int revitVersion, int processId)
        {
            _revitVersion = revitVersion;
            _processId = processId;
        }

        public void Start()
        {
            if (_isRunning) return;

            _cancellationTokenSource = new CancellationTokenSource();
            _sseHandler = new SseExecuteHandler(_cancellationTokenSource.Token);

            _listener.Start();
            _isRunning = true;

            _serverTask = Task.Run(() => ListenLoopAsync(_cancellationTokenSource.Token));
            CliLogger.Info($"CLI HTTP server started on http://localhost:{_port}/ and http://127.0.0.1:{_port}/");
        }

        public void Stop()
        {
            if (!_isRunning) return;

            _isRunning = false;
            _cancellationTokenSource.Cancel();

            try
            {
                _serverTask?.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }

            try
            {
                _listener.Stop();
            }
            catch (Exception ex)
            {
                CliLogger.Warn($"Error stopping HTTP listener: {ex.Message}");
            }

            CliLogger.Info("CLI HTTP server stopped.");
        }

        private async Task ListenLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    _ = Task.Run(async () =>
                    {
                        await _concurrencyLimiter.WaitAsync(cancellationToken);
                        try
                        {
                            await HandleRequestAsync(context);
                        }
                        finally
                        {
                            _concurrencyLimiter.Release();
                        }
                    }, cancellationToken);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (HttpListenerException)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!cancellationToken.IsCancellationRequested)
                        CliLogger.Error($"HTTP listener error: {ex.Message}");
                }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            bool responseHandled = false;
            string requestId = context.Request.Headers["X-Request-Id"];
            if (string.IsNullOrWhiteSpace(requestId))
                requestId = Guid.NewGuid().ToString("N").Substring(0, 8);
            context.Response.Headers["X-Request-Id"] = requestId;

            try
            {
                var request = context.Request;
                var response = context.Response;
                var path = request.Url?.AbsolutePath ?? "";

                CliLogger.Info("request_received",
                    ("request_id", requestId),
                    ("method", request.HttpMethod),
                    ("path", path));

                if (AuthPolicy.IsAuthRequired(path))
                {
                    var authHeader = request.Headers["Authorization"];
                    if (!CliBridgeConfigLoader.ValidateToken(authHeader))
                    {
                        bool tokenPath = AuthPolicy.AcceptsDecisionToken(path, request.HttpMethod)
                            && !string.IsNullOrWhiteSpace(authHeader);
                        if (!tokenPath)
                        {
                            CliLogger.Warn("auth_rejected",
                                ("request_id", requestId), ("path", path));
                            response.StatusCode = 401;
                            response.AddHeader("WWW-Authenticate", "Bearer");
                            await HttpIo.WriteJsonResponseAsync(response, new
                            {
                                error = "Unauthorized. Provide 'Authorization: Bearer <api_key>' header.",
                                auth_enabled = CliBridgeConfigLoader.IsAuthEnabled
                            });
                            return;
                        }
                        CliLogger.Info("auth_decision_token",
                            ("request_id", requestId), ("path", path));
                    }
                }

                if (path == "/api/execute" && request.HttpMethod == "POST")
                {
                    bool isSseRequested = request.Headers["Accept"]?.Contains("text/event-stream") == true;

                    if (isSseRequested)
                    {
                        await _sseHandler!.HandleAsync(request, response, requestId);
                        responseHandled = true;
                        return;
                    }

                    await HandleExecuteRequestAsync(request, response, requestId);
                }
                else if (path == "/api/task" && request.HttpMethod == "GET")
                {
                    var requestIdFilter = request.QueryString["request_id"];
                    if (string.IsNullOrEmpty(requestIdFilter))
                        await HandleTaskListRequestAsync(response);
                    else
                        await HandleTaskByRequestIdAsync(requestIdFilter, request, response);
                }
                else if (path.StartsWith("/api/task/") && path.EndsWith("/skip") && request.HttpMethod == "POST")
                {
                    int idLength = path.Length - "/api/task/".Length - "/skip".Length;
                    var taskId = idLength > 0 ? path.Substring("/api/task/".Length, idLength) : string.Empty;
                    await HandleTaskSkipRequestAsync(taskId, response);
                }
                else if (path.StartsWith("/api/task/") && path.EndsWith("/answer") && request.HttpMethod == "POST")
                {
                    int idLength = path.Length - "/api/task/".Length - "/answer".Length;
                    var taskId = idLength > 0 ? path.Substring("/api/task/".Length, idLength) : string.Empty;
                    await HandleTaskAnswerRequestAsync(taskId, request, response);
                }
                else if (path.StartsWith("/api/task/") && request.HttpMethod == "GET")
                {
                    var taskId = path.Substring("/api/task/".Length);
                    await HandleCliTaskStatusRequestAsync(taskId, request, response);
                }
                else if (path == "/api/decisions" && request.HttpMethod == "POST")
                {
                    await HandleDecisionRaiseRequestAsync(request, response);
                }
                else if (path == "/api/decisions" && request.HttpMethod == "GET")
                {
                    await HandleDecisionsRequestAsync(request, response);
                }
                else if (path.StartsWith("/api/decisions/") && path.EndsWith("/decide") && request.HttpMethod == "POST")
                {
                    int idLength = path.Length - "/api/decisions/".Length - "/decide".Length;
                    var decisionId = idLength > 0 ? path.Substring("/api/decisions/".Length, idLength) : string.Empty;
                    await HandleDecisionDecideRequestAsync(decisionId, request, response);
                }
                else if (path.StartsWith("/api/decisions/") && request.HttpMethod == "GET")
                {
                    var decisionId = path.Substring("/api/decisions/".Length);
                    await HandleDecisionRequestAsync(decisionId, response);
                }
                else if (path == "/api/failures" && request.HttpMethod == "GET")
                {
                    await HandleFailuresRequestAsync(request, response);
                }
                else if (path == "/api/status" && request.HttpMethod == "GET")
                {
                    await HandleStatusRequestAsync(response);
                }
                else if (path == "/api/metrics" && request.HttpMethod == "GET")
                {
                    await HandleMetricsRequestAsync(response);
                }
                else if (path == "/api/health" && request.HttpMethod == "GET")
                {
                    await HandleHealthCheckAsync(request, response);
                }
                else if (path == "/api/host" && request.HttpMethod == "GET")
                {
                    await HandleHostRequestAsync(response);
                }
                else if (path == "/api/host/dialog.png" && request.HttpMethod == "GET")
                {
                    await HandleHostDialogPngRequestAsync(response);
                }
                else if (path == "/api/identity" && request.HttpMethod == "GET")
                {
                    await HandleIdentityRequestAsync(response);
                }
                else if (path == "/api/llms.txt" && request.HttpMethod == "GET")
                {
                    await HandleLlmsTxtRequestAsync(response);
                }
                else if (path == "/api/documents" && request.HttpMethod == "GET")
                {
                    await HandleDocumentsRequestAsync(response);
                }
                else if (path == "/api/commands" && request.HttpMethod == "GET")
                {
                    await HandleCommandsSchemaAsync(request, response);
                }
                else if (path == "/api/catalog" && request.HttpMethod == "GET")
                {
                    await HandleCatalogRequestAsync(request, response);
                }
                else if (path.StartsWith("/api/commands/") && request.HttpMethod == "GET")
                {
                    var commandName = path.Substring("/api/commands/".Length);
                    await HandleCommandSchemaAsync(request, commandName, response);
                }
                else if (path == "/api/raw-mode" && request.HttpMethod == "GET")
                {
                    await HandleRawModeGetAsync(response);
                }
                else if (path == "/api/raw-mode" && request.HttpMethod == "POST")
                {
                    await HandleRawModeSetAsync(request, response);
                }
                else if (path == "/api/read-only" && request.HttpMethod == "GET")
                {
                    await HandleReadOnlyGetAsync(response);
                }
                else if (path == "/api/read-only" && request.HttpMethod == "POST")
                {
                    await HandleReadOnlySetAsync(request, response);
                }
                else if (path == "/api/auth/status" && request.HttpMethod == "GET")
                {
                    await HandleAuthStatusRequestAsync(response);
                }
                else
                {
                    response.StatusCode = 404;
                    await HttpIo.WriteJsonResponseAsync(response, new { error = "Not found" });
                }
            }
            catch (Exception ex)
            {
                CliLogger.Error("request_error",
                    ("request_id", requestId), ("error", ex.Message));
                if (!responseHandled)
                {
                    try
                    {
                        context.Response.StatusCode = 500;
                        await HttpIo.WriteJsonResponseAsync(context.Response, new { error = ErrorSanitizer.Sanitize(ex.Message) });
                    }
                    catch { }
                }
            }
            finally
            {
                if (!responseHandled)
                {
                    try { context.Response.Close(); } catch { }
                }
            }
        }

        private async Task HandleExecuteRequestAsync(HttpListenerRequest request, HttpListenerResponse response, string requestId)
        {
            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;

            CliLogger.Info($"Received CLI request: {body}");

            RevitCommandInput? input;
            try
            {
                input = JsonConvert.DeserializeObject<RevitCommandInput>(body);
                if (input is null || string.IsNullOrEmpty(input.Command))
                {
                    response.StatusCode = 400;
                    await HttpIo.WriteJsonResponseAsync(response,
                        CommandResponse.Error("unknown", "Invalid request: missing 'command' field."));
                    return;
                }
            }
            catch (Exception ex)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error("unknown", $"Invalid JSON: {ex.Message}"));
                return;
            }

            if (string.IsNullOrEmpty(input.TaskId))
                input.TaskId = Guid.NewGuid().ToString();

            if (input.Parameters is not null && input.Parameters.ContainsKey("dry_run"))
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, "dry_run is a top-level request key. Move it out of parameters."));
                return;
            }

            if (input.TimeoutSecondsError() is string timeoutError)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, timeoutError));
                return;
            }

            if (DialogButtonTable.RequestError(input.DialogAnswers, input.DialogWaitSeconds) is string dialogError)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, dialogError));
                return;
            }

            if (input.FingerprintError() is string fingerprintError)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, fingerprintError));
                return;
            }

            if (RefusedWhileWaiting(input, out var pendingDecision))
            {
                response.StatusCode = 409;
                await HttpIo.WriteJsonResponseAsync(response, WaitingRefusal(input, pendingDecision!).ToJson());
                return;
            }

            bool asyncMode = input.Async ?? false;

            var config = CliBridgeConfigLoader.Config;
            if (TaskRegistry.CommandQueue.Count >= config.MaxCommandQueueSize)
            {
                response.StatusCode = 429;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, $"Command queue is full ({config.MaxCommandQueueSize}). Try again later."));
                return;
            }

            TaskInfo taskInfo;
            try
            {
                var (submitted, created) = TaskRegistry.Submit(input.TaskId, input.Command, requestId, input.DryRun);
                if (!created)
                {
                    CliLogger.Info("request_dedup", ("request_id", requestId), ("task_id", submitted.TaskId));
                    await HttpIo.WriteJsonResponseAsync(response, BuildTaskStatusPayload(submitted));
                    return;
                }
                taskInfo = submitted;
            }
            catch (TaskRegistry.LedgerWriteException)
            {
                response.StatusCode = 503;
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, "The operation ledger could not record the task. Nothing was run. Try again."));
                return;
            }

            int timeoutSeconds = input.TimeoutSeconds ?? CliBridgeConfigLoader.Config.TimeoutSeconds;
            taskInfo.ArmDeadline(timeoutSeconds,
                CommandResponse.Error(input.TaskId, "Revit API execution timed out.").ToJson());

            var queuedCommand = new QueuedCommand
            {
                TaskId = input.TaskId,
                Command = input.Command,
                Parameters = input.Parameters,
                DryRun = input.DryRun,
                RequestId = requestId,
                Units = input.Units,
                ExpectedDocument = input.ExpectedDocument,
                DialogAnswers = input.DialogAnswers,
                DialogWaitSeconds = input.DialogWaitSeconds,
                Fingerprint = input.Fingerprint
            };

            TaskRegistry.CommandQueue.Enqueue(queuedCommand);

            if (TaskRegistry.RevitEvent != null)
            {
                TaskRegistry.RevitEvent.Raise();
            }

            if (asyncMode)
            {
                var acceptResult = new
                {
                    task_id = input.TaskId,
                    status = "pending",
                    message = "Task submitted. Poll GET /api/task/{task_id} for status."
                };
                await HttpIo.WriteJsonResponseAsync(response, acceptResult);
            }
            else
            {
                var completedTask = await Task.WhenAny(taskInfo.Tcs.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds)));

                if (completedTask == taskInfo.Tcs.Task)
                {
                    var finalTask = TaskRegistry.GetTask(input.TaskId);
                    if (finalTask != null && finalTask.Status == CliTaskStatus.Failed)
                        response.StatusCode = 500;
                    await HttpIo.WriteJsonResponseAsync(response, taskInfo.Tcs.Task.Result);
                }
                else
                {
                    TaskRegistry.SetTimeout(input.TaskId,
                        CommandResponse.Error(input.TaskId, "Revit API execution timed out.").ToJson());
                    await HttpIo.WriteJsonResponseAsync(response,
                        CommandResponse.Error(input.TaskId, "Revit API execution timed out.").ToJson());
                }
            }
        }

        private async Task HandleCliTaskStatusRequestAsync(string taskId, HttpListenerRequest request, HttpListenerResponse response)
        {
            var task = TaskRegistry.GetTask(taskId);
            if (task == null)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    error = $"Task '{taskId}' not found.",
                    hint = TaskRetentionHint()
                });
                return;
            }

            await WriteTaskStatusAsync(task, request, response);
        }

        private async Task HandleTaskSkipRequestAsync(string taskId, HttpListenerResponse response)
        {
            var task = TaskRegistry.GetTask(taskId);
            if (task == null)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    error = $"Task '{taskId}' not found.",
                    hint = TaskRetentionHint()
                });
                return;
            }

            if (!TaskRegistry.Skip(taskId))
            {
                response.StatusCode = 409;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    error = $"Task '{taskId}' cannot be skipped: its status is '{task.Status.ToWire()}'. Only a pending task can be skipped.",
                    task = BuildTaskStatusPayload(task)
                });
                return;
            }

            CliLogger.Info("task_skipped", ("task_id", taskId), ("command", task.Command));
            await HttpIo.WriteJsonResponseAsync(response, BuildTaskStatusPayload(task));
        }

        private async Task HandleTaskAnswerRequestAsync(string taskId, HttpListenerRequest request, HttpListenerResponse response)
        {
            var task = TaskRegistry.GetTask(taskId);
            if (task == null)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new { error = $"Task '{taskId}' not found.", hint = TaskRetentionHint() });
                return;
            }

            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;
            string? button = null;
            try
            {
                var payload = JsonConvert.DeserializeObject<Dictionary<string, string>>(body);
                if (payload is not null) payload.TryGetValue("button", out button);
            }
            catch (Exception)
            {
                button = null;
            }
            if (string.IsNullOrWhiteSpace(button))
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "Request body must carry 'button': a common caption such as ok or close, commandlink1 to commandlink4, or a result code." });
                return;
            }

            string chosen = button!;
            var outcome = TaskRegistry.Answer(taskId, chosen);
            if (outcome == DialogHold.AnswerOutcome.Answered)
            {
                DialogButtonTable.TryCode(chosen, out int code);
                CliLogger.Info("task_answered", ("task_id", taskId), ("button", chosen), ("code", code));
                CliBridgeStateManager.Decisions?.RecordAnswer(taskId, DialogButtonTable.CaptionOf(code) ?? chosen);
                var answered = BuildTaskStatusPayload(task);
                answered["answered"] = true;
                answered["button"] = chosen;
                answered["code"] = code;
                await HttpIo.WriteJsonResponseAsync(response, answered);
                return;
            }

            response.StatusCode = outcome == DialogHold.AnswerOutcome.UnknownButton ? 400 : 409;
            await HttpIo.WriteJsonResponseAsync(response, new
            {
                error = outcome switch
                {
                    DialogHold.AnswerOutcome.NoHold => $"Task '{taskId}' holds no dialog waiting for an answer.",
                    DialogHold.AnswerOutcome.UnknownButton => $"Unknown button '{chosen}'. Use a common caption such as ok, cancel, yes, no or close, commandlink1 to commandlink4, or a result code.",
                    _ => $"Task '{taskId}' already holds an answer."
                },
                task = BuildTaskStatusPayload(task)
            });
        }

        private async Task HandleTaskByRequestIdAsync(string requestId, HttpListenerRequest request, HttpListenerResponse response)
        {
            var task = TaskRegistry.FindByRequestId(requestId);
            if (task == null)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    error = $"No task holds request_id '{requestId}'.",
                    hint = TaskRetentionHint()
                });
                return;
            }

            await WriteTaskStatusAsync(task, request, response);
        }

        /// <summary>
        /// True when a person is needed and <paramref name="input"/> is a
        /// write, so the request is refused instead of queued behind the
        /// decision. A dry run and a read-only command still pass. The
        /// pending decision comes back through <paramref name="pending"/>.
        /// </summary>
        internal static bool RefusedWhileWaiting(RevitCommandInput input, out DecisionRecord? pending)
        {
            pending = LiveRegistry()?.FirstPending();
            if (pending is null || input.DryRun) return false;
            return CommandRouter.GetHandler(input.Command) is not IReadOnlyCommand;
        }

        /// <summary>
        /// The 409 of a write refused while a person is needed.
        /// </summary>
        internal static CommandResponse WaitingRefusal(RevitCommandInput input, DecisionRecord pending)
        {
            var response = CommandResponse.Error(input.TaskId,
                $"A person is needed for decision '{pending.DecisionId}' ({pending.Kind.ToWire()}) before another write runs. " +
                "Answer it with POST /api/decisions/{id}/decide or wait for it.");
            response.Outcome = CommandResponse.OutcomeNotStarted;
            response.ErrorCode = DecisionHttp.WaitingForUser;
            return response;
        }

        /// <summary>
        /// The pending decision a keyed health read or a heartbeat payload
        /// names, or null when nobody is needed: the oldest pending
        /// decision's id, kind, task and expiry.
        /// </summary>
        internal static object? DecisionSummary()
        {
            var registry = LiveRegistry();
            var first = registry?.FirstPending();
            return first is null ? null : new
            {
                decision_id = first.DecisionId,
                kind = first.Kind.ToWire(),
                task_id = first.TaskId,
                expires_at = first.ExpiresAt.ToString("o")
            };
        }

        /// <summary>
        /// How many decisions wait for a person, or 0 while the bridge is
        /// stopping.
        /// </summary>
        internal static int PendingDecisions() => LiveRegistry()?.PendingCount() ?? 0;

        /// <summary>
        /// The registry with its expired records marked, or null while the
        /// bridge is stopping.
        /// </summary>
        private static DecisionRegistry? LiveRegistry()
        {
            var registry = CliBridgeStateManager.Decisions?.Registry;
            registry?.Expire();
            return registry;
        }

        /// <summary>
        /// POST /api/decisions — raises a decision. 201 with the record and
        /// the single-use token, which is shown here and nowhere else. The
        /// window opens on the Revit thread and the notify hook runs. 400
        /// for a body that names no kind, question or option, an unknown
        /// key, a time to live outside 1 to 3600 seconds, or a fingerprint
        /// that is not a sha256.
        /// </summary>
        private async Task HandleDecisionRaiseRequestAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;

            DecisionRaiseRequest? raise;
            try
            {
                raise = JsonConvert.DeserializeObject<DecisionRaiseRequest>(body);
            }
            catch (Exception ex)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (raise is null)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "Invalid request: the body must be a JSON object." });
                return;
            }
            if (raise.Error() is string error)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error, task_id = raise.TaskId });
                return;
            }
            var host = CliBridgeStateManager.Decisions;
            if (host is null)
            {
                response.StatusCode = 503;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "The bridge is stopping; no decision can be raised." });
                return;
            }

            DecisionEnums.Parse(raise.Kind, out DecisionKind kind);
            var ttl = raise.TtlSeconds is int seconds ? TimeSpan.FromSeconds(seconds) : DecisionRegistry.DefaultTtl;
            var (record, token) = host.Raise(kind, raise.TaskId, raise.RunId, raise.Question.Trim(), raise.Options!,
                ttl, raise.DocumentFingerprint, window: true, answered: host.ApplyAnswer);
            response.StatusCode = 201;
            await HttpIo.WriteJsonResponseAsync(response, new
            {
                decision = DecisionHttp.PublicPayload(record),
                token,
                hint = "The token answers this one decision once, through POST /api/decisions/{id}/decide, and is not shown again."
            });
        }

        /// <summary>
        /// POST /api/decisions/{id}/decide — folds one answer into the
        /// decision. The caller needs the API key or the decision's
        /// single-use token, as the bearer of the request or in the body.
        /// 200 decided; 409 for a decision already decided, expired or
        /// cancelled, with the recorded choice; 401 for a rejected token;
        /// 400 for a choice that is not an option; 403 for a rule that
        /// chose a destructive option without a grant; 404 unknown id. A
        /// decided dialog decision is applied to its hold at once.
        /// </summary>
        private async Task HandleDecisionDecideRequestAsync(string decisionId, HttpListenerRequest request, HttpListenerResponse response)
        {
            var host = CliBridgeStateManager.Decisions;
            if (host is null)
            {
                response.StatusCode = 503;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "The bridge is stopping; no decision can be answered." });
                return;
            }

            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;
            string? bearer = BearerOf(request.Headers["Authorization"]);
            var (parsed, token, error) = DecisionHttp.ParseDecide(body, CliBridgeConfigLoader.ValidateToken(bearer) ? null : bearer);
            if (error is not null || parsed is null)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error });
                return;
            }

            host.Registry.Expire();
            var record = host.Registry.Get(decisionId);
            DecisionEnums.Parse(parsed.By, out DecidedBy by);
            DecisionEnums.Parse(parsed.Channel, out Channel channel);
            var grant = record is null ? DecisionGrant.None : DecisionHttp.GrantOf(parsed, record);
            var outcome = host.Registry.Decide(decisionId, parsed.Choice, parsed.Note, by, channel, grant, token);
            record = host.Registry.Get(decisionId);
            CliLogger.Info("decision_decide",
                ("decision_id", decisionId), ("outcome", outcome.ToString().ToLowerInvariant()),
                ("choice", record?.Choice ?? "-"), ("decided_by", record?.DecidedBy?.ToWire() ?? "-"),
                ("channel", record?.Channel?.ToWire() ?? "-"), ("grant", record?.Grant.ToWire() ?? "-"));
            if (outcome == DecideOutcome.Decided && record is not null) host.ApplyAnswer(record);

            response.StatusCode = DecisionHttp.StatusOf(outcome);
            if (outcome == DecideOutcome.TokenRejected) response.AddHeader("WWW-Authenticate", "Bearer");
            var payload = new Dictionary<string, object?>
            {
                ["outcome"] = OutcomeWire(outcome),
                ["decision"] = record is null ? null : DecisionHttp.PublicPayload(record)
            };
            if (outcome != DecideOutcome.Decided)
            {
                payload["error_code"] = DecisionHttp.ErrorCodeOf(outcome);
                payload["error"] = DescribeDecide(outcome, decisionId, record);
            }
            await HttpIo.WriteJsonResponseAsync(response, payload);
        }

        /// <summary>
        /// GET /api/decisions — the newest records, newest first, at most
        /// <c>?limit=</c> (50 by default, 500 at most) and only those in
        /// <c>?state=</c> when given. With <c>?wait=N</c>, 0 to
        /// <see cref="MaxTaskWaitSeconds"/>, the HTTP thread waits until a
        /// decision is pending and answers the oldest one, or
        /// <c>decision: null</c> with <c>still_waiting: true</c> after the
        /// wait. GET /api/decisions/{id} answers one record, 404 unknown.
        /// </summary>
        private async Task HandleDecisionsRequestAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            var host = CliBridgeStateManager.Decisions;
            if (host is null)
            {
                response.StatusCode = 503;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "The bridge is stopping; no decision can be read." });
                return;
            }

            string? rawWait = request.QueryString["wait"];
            if (rawWait is null)
            {
                DecisionState? state = null;
                if (request.QueryString["state"] is string stateText)
                {
                    if (!DecisionEnums.Parse(stateText, out DecisionState parsedState))
                    {
                        response.StatusCode = 400;
                        await HttpIo.WriteJsonResponseAsync(response, new { error = "Invalid request: state must be pending, decided, expired or cancelled." });
                        return;
                    }
                    state = parsedState;
                }
                int limit = DecisionJournal.DefaultLimit;
                if (request.QueryString["limit"] is string rawLimit
                    && (!int.TryParse(rawLimit, out limit) || limit < 1 || limit > 500))
                {
                    response.StatusCode = 400;
                    await HttpIo.WriteJsonResponseAsync(response, new { error = "Invalid request: limit must be an integer from 1 to 500." });
                    return;
                }
                host.Registry.Expire();
                var records = host.Registry.List(state, limit).Select(DecisionHttp.PublicPayload).ToList();
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    decisions = records,
                    count = records.Count,
                    pending = host.Registry.PendingCount()
                });
                return;
            }

            if (!int.TryParse(rawWait, out int waitSeconds))
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    error = $"Invalid request: wait must be an integer from 0 to {MaxTaskWaitSeconds}."
                });
                return;
            }
            waitSeconds = Math.Max(0, Math.Min(MaxTaskWaitSeconds, waitSeconds));
            var sw = Stopwatch.StartNew();
            await host.Registry.WaitForPending(TimeSpan.FromSeconds(waitSeconds));
            host.Registry.Expire();
            var first = host.Registry.FirstPending();
            var payload = new Dictionary<string, object?>
            {
                ["decision"] = first is null ? null : DecisionHttp.PublicPayload(first),
                ["waited_seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1)
            };
            if (first is null) payload["still_waiting"] = true;
            await HttpIo.WriteJsonResponseAsync(response, payload);
        }

        private async Task HandleDecisionRequestAsync(string decisionId, HttpListenerResponse response)
        {
            var host = CliBridgeStateManager.Decisions;
            if (host is null)
            {
                response.StatusCode = 503;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "The bridge is stopping; no decision can be read." });
                return;
            }
            var record = host.Registry.Get(decisionId);
            if (record is null)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new { error = $"No decision has the id '{decisionId}'." });
                return;
            }
            await HttpIo.WriteJsonResponseAsync(response, DecisionHttp.PublicPayload(record));
        }

        private static string? BearerOf(string? header)
        {
            if (string.IsNullOrWhiteSpace(header)) return null;
            string text = header!.Trim();
            if (text.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) text = text.Substring("Bearer ".Length).Trim();
            return text.Length == 0 ? null : text;
        }

        private static string OutcomeWire(DecideOutcome outcome) => outcome switch
        {
            DecideOutcome.Decided => "decided",
            DecideOutcome.Conflict => "conflict",
            DecideOutcome.Expired => "expired",
            DecideOutcome.Cancelled => "cancelled",
            DecideOutcome.UnknownDecision => "unknown_decision",
            DecideOutcome.UnknownChoice => "unknown_choice",
            DecideOutcome.TokenRejected => "token_rejected",
            DecideOutcome.TokenBurned => "token_burned",
            DecideOutcome.DestructiveNeedsHuman => "destructive_needs_human",
            _ => outcome.ToString().ToLowerInvariant()
        };

        private static string DescribeDecide(DecideOutcome outcome, string decisionId, DecisionRecord? record) => outcome switch
        {
            DecideOutcome.Conflict => $"Decision '{decisionId}' was already answered with '{record?.Choice}'. The first answer stands.",
            DecideOutcome.Expired => $"Decision '{decisionId}' expired before the answer arrived.",
            DecideOutcome.Cancelled => $"Decision '{decisionId}' was cancelled with its task.",
            DecideOutcome.UnknownDecision => $"No decision has the id '{decisionId}'.",
            DecideOutcome.UnknownChoice => "The choice is not one of the decision's options; nothing changed.",
            DecideOutcome.TokenRejected => "The token does not match this decision. Five failures burn it.",
            DecideOutcome.TokenBurned => "The token was already used or burned.",
            DecideOutcome.DestructiveNeedsHuman => "A rule may not choose a destructive option without a live task grant; a person decides.",
            _ => $"The answer was refused: {outcome}."
        };

        private static string TaskRetentionHint() =>
            $"Finished tasks are kept for {CliBridgeConfigLoader.Config.TaskRetentionSeconds} seconds; " +
            $"failed and timed-out tasks for {TaskRegistry.FailedTaskRetentionSeconds} seconds.";

        /// <summary>
        /// Writes a task's status payload. With <c>?wait=N</c>, an integer from
        /// 0 to <see cref="MaxTaskWaitSeconds"/>, the HTTP thread waits up to N
        /// seconds for the task's next outcome and then reads the task again.
        /// The wait observes the completion sources the Revit thread signals,
        /// so it holds no Revit object. The payload gains <c>waited_seconds</c>
        /// and, when the outcome is still open after the wait,
        /// <c>still_waiting: true</c>.
        /// </summary>
        private static async Task WriteTaskStatusAsync(TaskInfo task, HttpListenerRequest request, HttpListenerResponse response)
        {
            string? rawWait = request.QueryString["wait"];
            if (rawWait is null)
            {
                await HttpIo.WriteJsonResponseAsync(response, BuildTaskStatusPayload(task));
                return;
            }

            if (!int.TryParse(rawWait, out int waitSeconds))
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    error = $"Invalid request: wait must be an integer from 0 to {MaxTaskWaitSeconds}."
                });
                return;
            }

            waitSeconds = Math.Max(0, Math.Min(MaxTaskWaitSeconds, waitSeconds));
            var sw = Stopwatch.StartNew();
            var signal = TaskStateMachine.OutcomeSignal(task);
            if (waitSeconds > 0 && signal is not null)
            {
                await Task.WhenAny(signal, Task.Delay(TimeSpan.FromSeconds(waitSeconds)));
            }

            var payload = BuildTaskStatusPayload(task);
            payload["waited_seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
            if (TaskStateMachine.OutcomeSignal(task) is not null)
                payload["still_waiting"] = true;
            await HttpIo.WriteJsonResponseAsync(response, payload);
        }

        /// <summary>
        /// Builds the JSON payload describing a task's current state. Shared by
        /// GET /api/task/{id} and the request-id dedup path so both return the
        /// same shape.
        /// </summary>
        internal static Dictionary<string, object> BuildTaskStatusPayload(TaskInfo task)
        {
            var result = new Dictionary<string, object>
            {
                ["task_id"] = task.TaskId,
                ["command"] = task.Command,
                ["status"] = task.Status.ToWire(),
                ["progress"] = task.Progress
            };

            if (task.Outcome is { } outcome)
                result["outcome"] = outcome.ToWire();

            if (task.Receipt is { } receipt)
                result["receipt"] = JObject.Parse(JsonConvert.SerializeObject(receipt));

            if (task.RequestId != null)
                result["request_id"] = task.RequestId;

            if (task.ProgressMessage != null)
                result["progress_message"] = task.ProgressMessage;

            if (task.StartedAt.HasValue)
                result["started_at"] = task.StartedAt.Value.ToString("o");

            if (task.CompletedAt.HasValue)
                result["completed_at"] = task.CompletedAt.Value.ToString("o");

            if (task.ResultJson != null && TaskStateMachine.IsTerminal(task.Status))
            {
                try
                {
                    result["result"] = JObject.Parse(task.ResultJson);
                }
                catch
                {
                    result["result"] = task.ResultJson;
                }
            }

            if (task.LateOutcomeJson != null)
            {
                try
                {
                    result["late_outcome"] = JObject.Parse(task.LateOutcomeJson);
                }
                catch
                {
                    result["late_outcome"] = task.LateOutcomeJson;
                }
            }

            return result;
        }

        private async Task HandleTaskListRequestAsync(HttpListenerResponse response)
        {
            var tasks = TaskRegistry.Tasks.Values
                .OrderByDescending(t => t.CreatedAt)
                .Take(50)
                .Select(t => new
                {
                    task_id = t.TaskId,
                    command = t.Command,
                    status = t.Status.ToWire(),
                    outcome = t.Outcome?.ToWire(),
                    progress = t.Progress,
                    created_at = t.CreatedAt.ToString("o")
                })
                .ToList();

            await HttpIo.WriteJsonResponseAsync(response, new { tasks = tasks, count = tasks.Count });
        }

        private async Task HandleFailuresRequestAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            var query = FailureQueryParser.Parse(request.QueryString, out string? error);
            if (query is null)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error });
                return;
            }

            var failures = FailureJournal.Default.Query(query);
            await HttpIo.WriteJsonResponseAsync(response, new { failures, count = failures.Count });
        }

        private async Task HandleStatusRequestAsync(HttpListenerResponse response)
        {
            var status = new
            {
                server_running = _isRunning,
                total_tasks = TaskRegistry.Tasks.Count,
                pending_tasks = TaskRegistry.Tasks.Count(t => t.Value.Status == CliTaskStatus.Pending),
                running_tasks = TaskRegistry.Tasks.Count(t => t.Value.Status == CliTaskStatus.Running),
                queue_size = TaskRegistry.CommandQueue.Count
            };
            await HttpIo.WriteJsonResponseAsync(response, status);
        }

        /// <summary>
        /// GET /api/metrics — returns aggregate command metrics (count, errors,
        /// avg duration) for observability. Requires auth like other /api endpoints.
        /// </summary>
        private async Task HandleMetricsRequestAsync(HttpListenerResponse response)
        {
            await HttpIo.WriteJsonResponseAsync(response, MetricsCollector.GetSnapshot());
        }

        /// <summary>
        /// GET /api/health — liveness for anyone: <c>status</c>,
        /// <c>timestamp</c> and <c>read_only</c>. The host state, the
        /// pending count and the oldest pending decision are added for a
        /// caller the API key let through, or while auth is off.
        /// </summary>
        private static async Task HandleHealthCheckAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            bool readOnly = CliBridgeConfigLoader.Config.ReadOnly;
            var payload = CliBridgeConfigLoader.ValidateToken(request.Headers["Authorization"])
                ? HealthPayload.WithHost(HostPayload(), PendingDecisions(), DecisionSummary(), readOnly)
                : HealthPayload.Liveness(readOnly);
            await HttpIo.WriteJsonResponseAsync(response, payload);
        }

        /// <summary>
        /// The published host state, or null while the bridge is stopping.
        /// </summary>
        private static Dictionary<string, object?>? HostPayload() =>
            HostMonitor.Current?.Snapshot is { } state ? HostStateTracker.ToPayload(state) : null;

        /// <summary>
        /// GET /api/host — the last published host state.
        /// </summary>
        private static async Task HandleHostRequestAsync(HttpListenerResponse response)
        {
            var host = HostPayload();
            if (host is null)
            {
                response.StatusCode = 503;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "The bridge is stopping; no host state is published." });
                return;
            }
            await HttpIo.WriteJsonResponseAsync(response, host);
        }

        /// <summary>
        /// GET /api/host/dialog.png — the dialog window as a PNG, or the
        /// main window when the dialog has no readable window. 404 when no
        /// dialog is open, 504 when the window did not render in time.
        /// </summary>
        private static async Task HandleHostDialogPngRequestAsync(HttpListenerResponse response)
        {
            var monitor = HostMonitor.Current;
            var dialog = monitor?.Snapshot?.Dialog;
            var hwnd = dialog is null ? 0 : dialog.Hwnd != 0 ? dialog.Hwnd : monitor!.MainWindowHandle;
            if (hwnd == 0)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "No dialog is open." });
                return;
            }

            var png = DialogScreenshot.CapturePng(hwnd);
            if (png is null)
            {
                response.StatusCode = 504;
                await HttpIo.WriteJsonResponseAsync(response, new { error = "The window did not render in time. Try again." });
                return;
            }

            response.ContentType = "image/png";
            response.Headers.Add("Cache-Control", "no-store");
            response.ContentLength64 = png.Length;
            await response.OutputStream.WriteAsync(png, 0, png.Length);
        }

        /// <summary>
        /// GET /api/identity — returns identity info for this bridge instance.
        /// Enables the CLI client to verify which Revit instance it's talking to.
        /// </summary>
        private async Task HandleIdentityRequestAsync(HttpListenerResponse response)
        {
            var identity = new
            {
                version = _revitVersion,
                pid = _processId,
                port = _port,
                hostname = "localhost",
                bridge_instance_id = HostMonitor.Current?.BridgeInstanceId,
                commands_count = CommandRouter.GetAllHandlers().Count()
            };
            await HttpIo.WriteJsonResponseAsync(response, identity);
        }

        /// <summary>
        /// GET /api/raw-mode — query whether raw execution is currently enabled.
        /// </summary>
        private async Task HandleRawModeGetAsync(HttpListenerResponse response)
        {
            var result = new
            {
                allow_raw_execution = CliBridgeConfigLoader.Config.AllowRawExecution
            };
            await HttpIo.WriteJsonResponseAsync(response, result);
        }

        /// <summary>
        /// POST /api/raw-mode — enable or disable raw execution at runtime.
        /// Request body: {"enabled": true|false}
        /// </summary>
        private async Task HandleRawModeSetAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;

            try
            {
                var payload = JsonConvert.DeserializeObject<Dictionary<string, object>>(body);
                if (payload == null || !payload.TryGetValue("enabled", out var enabledObj))
                {
                    response.StatusCode = 400;
                    await HttpIo.WriteJsonResponseAsync(response, new { error = "Request body must contain 'enabled' field." });
                    return;
                }

                bool enabled;
                if (enabledObj is bool b)
                {
                    enabled = b;
                }
                else
                {
                    response.StatusCode = 400;
                    await HttpIo.WriteJsonResponseAsync(response, new { error = "'enabled' must be a boolean (true/false)." });
                    return;
                }

                CliBridgeConfigLoader.SetAllowRawExecution(enabled);
                CliLogger.Info($"Raw execution mode changed: allow_raw_execution = {enabled}");

                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    allow_raw_execution = enabled,
                    message = enabled
                        ? "Raw execution enabled. execute_raw command is now available."
                        : "Raw execution disabled. execute_raw command is now blocked."
                });
            }
            catch (Exception ex)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error = ErrorSanitizer.Sanitize($"Invalid request: {ex.Message}") });
            }
        }

        /// <summary>
        /// GET /api/read-only — query whether the read-only lock is currently on.
        /// </summary>
        private async Task HandleReadOnlyGetAsync(HttpListenerResponse response)
        {
            var result = new
            {
                read_only = CliBridgeConfigLoader.Config.ReadOnly
            };
            await HttpIo.WriteJsonResponseAsync(response, result);
        }

        /// <summary>
        /// POST /api/read-only — turn the read-only lock on or off at runtime.
        /// Request body: {"enabled": true|false}
        /// </summary>
        private async Task HandleReadOnlySetAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;

            try
            {
                var payload = JsonConvert.DeserializeObject<Dictionary<string, object>>(body);
                if (payload == null || !payload.TryGetValue("enabled", out var enabledObj))
                {
                    response.StatusCode = 400;
                    await HttpIo.WriteJsonResponseAsync(response, new { error = "Request body must contain 'enabled' field." });
                    return;
                }

                bool enabled;
                if (enabledObj is bool b)
                {
                    enabled = b;
                }
                else
                {
                    response.StatusCode = 400;
                    await HttpIo.WriteJsonResponseAsync(response, new { error = "'enabled' must be a boolean (true/false)." });
                    return;
                }

                CliBridgeConfigLoader.SetReadOnly(enabled);
                CliLogger.Info($"Read-only mode changed: read_only = {enabled}");

                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    read_only = enabled,
                    message = enabled
                        ? "Read-only mode enabled. Write commands are now blocked."
                        : "Read-only mode disabled. Write commands are now allowed."
                });
            }
            catch (Exception ex)
            {
                response.StatusCode = 400;
                await HttpIo.WriteJsonResponseAsync(response, new { error = ErrorSanitizer.Sanitize($"Invalid request: {ex.Message}") });
            }
        }

        /// <summary>
        /// GET /api/auth/status — reports whether API key authentication is
        /// active. Public endpoint (no Bearer token required) so clients can
        /// discover auth requirements before sending authenticated requests.
        /// </summary>
        private async Task HandleAuthStatusRequestAsync(HttpListenerResponse response)
        {
            await HttpIo.WriteJsonResponseAsync(response, new
            {
                auth_enabled = CliBridgeConfigLoader.IsAuthEnabled,
                scheme = "Bearer",
                message = CliBridgeConfigLoader.IsAuthEnabled
                    ? "API key authentication is enabled. Send 'Authorization: Bearer <api_key>' header."
                    : "Authentication is disabled. All endpoints are open."
            });
        }

        /// <summary>
        /// GET /api/llms.txt — returns a text reference file describing the raw
        /// Revit API elements, parameters, and classes available in this instance.
        /// Enables AI agents to discover uncovered API structures and pipe them
        /// into the raw/execute_raw fallback commands.
        /// </summary>
        private async Task HandleLlmsTxtRequestAsync(HttpListenerResponse response)
        {
            try
            {
                var uiApp = CliBridgeStateManager.UIApplication;
                string content;

                if (uiApp != null)
                {
                    content = LlmsTxtGenerator.Generate(uiApp, _revitVersion, _port, _processId);
                }
                else
                {
                    content = $"# Revit CLI Bridge - API Reference\n" +
                              $"# Instance: Revit {_revitVersion} | Port: {_port} | PID: {_processId}\n" +
                              $"# Note: Full reference requires at least one command execution.\n\n" +
                              $"## Registered Commands\n";
                    foreach (var handler in CommandRouter.GetAllHandlers())
                    {
                        content += $"  {handler.CommandName} — {handler.Description}\n";
                    }
                    content += "\n## Usage\n";
                    content += "Execute any command first to populate the full reference.\n";
                    content += "  revit-cli.exe ping\n";
                }

                byte[] buffer = Encoding.UTF8.GetBytes(content);
                response.ContentType = "text/plain; charset=utf-8";
                response.ContentLength64 = buffer.Length;
                response.StatusCode = 200;
                await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            }
            catch (Exception ex)
            {
                CliLogger.Error($"Error generating llms.txt: {ex.Message}");
                response.StatusCode = 500;
                await HttpIo.WriteJsonResponseAsync(response, new { error = ErrorSanitizer.Sanitize($"Failed to generate llms.txt: {ex.Message}") });
            }
        }

        /// <summary>
        /// GET /api/documents — lists every open document and the active one.
        /// Reads live Revit state from the HTTP thread, like /api/llms.txt.
        /// The client's `list` command calls this to fill the DOCUMENT column.
        /// </summary>
        private async Task HandleDocumentsRequestAsync(HttpListenerResponse response)
        {
            try
            {
                var uiApp = CliBridgeStateManager.UIApplication;

                var documents = new List<object>();
                string? activePath = null;

                if (uiApp != null)
                {
                    var activeDoc = uiApp.ActiveUIDocument?.Document;
                    var allDocs = uiApp.Application?.Documents;

                    if (allDocs != null)
                    {
                        foreach (Document doc in allDocs)
                        {
                            string? path = doc.PathName;
                            if (string.IsNullOrEmpty(path))
                                path = null;

                            bool isActive = activeDoc != null &&
                                doc.PathName == activeDoc.PathName &&
                                doc.Title == activeDoc.Title;

                            documents.Add(new
                            {
                                title = doc.Title,
                                path,
                                is_active = isActive
                            });

                            if (isActive)
                                activePath = path;
                        }
                    }
                }

                response.StatusCode = 200;
                await HttpIo.WriteJsonResponseAsync(response, new
                {
                    documents,
                    active_path = activePath
                });
            }
            catch (Exception ex)
            {
                CliLogger.Error($"Error listing documents: {ex.Message}");
                response.StatusCode = 500;
                await HttpIo.WriteJsonResponseAsync(response, new { error = ErrorSanitizer.Sanitize($"Failed to list documents: {ex.Message}") });
            }
        }

        /// <summary>
        /// GET /api/commands — returns schema for all registered commands.
        /// Supports ETag/If-None-Match for efficient re-fetching. The schema
        /// and ETag are cached in <see cref="CommandSchemaCache"/> and only
        /// rebuilt when handlers are registered or unregistered.
        /// </summary>
        private async Task HandleCommandsSchemaAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            var etag = CommandSchemaCache.GetEtag();

            var ifNoneMatch = request.Headers["If-None-Match"];
            if (ifNoneMatch != null && ifNoneMatch.Trim('"') == etag)
            {
                response.StatusCode = 304;
                response.Headers["ETag"] = $"\"{etag}\"";
                return;
            }

            response.Headers["ETag"] = $"\"{etag}\"";
            var schema = new CommandSchema
            {
                Version = "2.0.0",
                ServerInfo = new ServerInfo
                {
                    BridgeVersion = CommandSchemaCache.BridgeVersion,
                    Port = _port,
                    Features = new ServerFeatures
                    {
                        DryRun = true,
                        ExecuteRaw = CliBridgeConfigLoader.Config.AllowRawExecution
                    }
                },
                Commands = new List<CommandDef>(CommandSchemaCache.GetDefs())
            };
            await HttpIo.WriteJsonResponseAsync(response, schema);
        }

        /// <summary>
        /// GET /api/commands/{name} — returns schema for a single command.
        /// Supports ETag/If-None-Match so clients can cheaply revalidate
        /// per-command schemas without re-downloading the full payload.
        /// </summary>
        private async Task HandleCommandSchemaAsync(HttpListenerRequest request, string commandName, HttpListenerResponse response)
        {
            var handler = CommandRouter.GetHandler(commandName);
            if (handler == null)
            {
                response.StatusCode = 404;
                await HttpIo.WriteJsonResponseAsync(response, new { error = $"Command '{commandName}' not found." });
                return;
            }

            var commandDef = CommandSchemaCache.BuildDef(handler);
            var etag = CommandSchemaCache.ComputeCommandEtag(commandDef);

            var ifNoneMatch = request.Headers["If-None-Match"];
            if (ifNoneMatch != null && ifNoneMatch.Trim('"') == etag)
            {
                response.StatusCode = 304;
                response.Headers["ETag"] = $"\"{etag}\"";
                return;
            }

            response.Headers["ETag"] = $"\"{etag}\"";
            await HttpIo.WriteJsonResponseAsync(response, commandDef);
        }

        /// <summary>
        /// GET /api/catalog — returns a lightweight command index containing
        /// only names, categories, and one-line summaries. Designed for AI
        /// agent discovery: ~3-5 KB vs ~50-150 KB for the full schema.
        /// Supports ETag/If-None-Match; the ETag is shared with the full
        /// schema cache (same underlying data, same invalidation lifecycle).
        /// </summary>
        private async Task HandleCatalogRequestAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            var etag = CommandSchemaCache.GetEtag();

            var ifNoneMatch = request.Headers["If-None-Match"];
            if (ifNoneMatch != null && ifNoneMatch.Trim('"') == etag)
            {
                response.StatusCode = 304;
                response.Headers["ETag"] = $"\"{etag}\"";
                return;
            }

            var defs = CommandSchemaCache.GetDefs();
            var catalog = new CommandCatalog
            {
                CatalogVersion = CommandSchemaCache.BridgeVersion,
                CommandCount = defs.Count,
                Commands = defs.Select(d => new CatalogEntry
                {
                    Name = d.Name,
                    Category = d.Category,
                    Summary = d.Description
                }).ToList()
            };

            response.Headers["ETag"] = $"\"{etag}\"";
            await HttpIo.WriteJsonResponseAsync(response, catalog);
        }

        public void Dispose()
        {
            try
            {
                Stop();
            }
            catch (Exception ex)
            {
                CliLogger.Warn($"Error during Dispose->Stop: {ex.Message}");
            }

            try
            {
                _cancellationTokenSource?.Dispose();
            }
            catch (Exception ex)
            {
                CliLogger.Warn($"Error disposing CTS: {ex.Message}");
            }

            try
            {
                _listener?.Close();
            }
            catch (Exception ex)
            {
                CliLogger.Error($"Failed to close HTTP listener - http.sys prefix may not be released: {ex.Message}");
                throw;
            }
        }
    }
}
