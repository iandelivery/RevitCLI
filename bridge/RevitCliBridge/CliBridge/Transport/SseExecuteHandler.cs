using Newtonsoft.Json;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Dialogs;
using RevitCliBridge.Host;
using RevitCliBridge.Models;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using RevitCliBridge.Tasks;

namespace RevitCliBridge.Transport
{
    /// <summary>
    /// Handles the SSE mode execute request: the client opts in with
    /// Accept: text/event-stream, the server keeps the connection open and
    /// pushes real-time events (accepted, progress, heartbeat) until the task
    /// ends, the client disconnects, or the timeout fires. The terminal frame
    /// is the task's own completed or failed broadcast, so a stream carries
    /// exactly one, with status "timeout" when the task timed out. One
    /// instance per server; the server token cancels pending streams when
    /// the bridge stops.
    /// </summary>
    public class SseExecuteHandler
    {
        private readonly CancellationToken _serverToken;

        public SseExecuteHandler(CancellationToken serverToken)
        {
            _serverToken = serverToken;
        }

        public async Task HandleAsync(HttpListenerRequest request, HttpListenerResponse response, string requestId)
        {
            string body = await HttpIo.ReadRequestBodyAsync(request, response);
            if (string.IsNullOrEmpty(body) && response.StatusCode == 413) return;

            CliLogger.Info($"Received SSE CLI request: {body}");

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

            if (CliHttpServer.RefusedWhileWaiting(input, out var pendingDecision))
            {
                response.StatusCode = 409;
                await HttpIo.WriteJsonResponseAsync(response, CliHttpServer.WaitingRefusal(input, pendingDecision!).ToJson());
                return;
            }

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
                    await HttpIo.WriteJsonResponseAsync(response, CliHttpServer.BuildTaskStatusPayload(submitted));
                    return;
                }
                taskInfo = submitted;
            }
            catch (TaskRegistry.LedgerWriteException)
            {
                await HttpIo.WriteJsonResponseAsync(response,
                    CommandResponse.Error(input.TaskId, "The operation ledger could not record the task. Nothing was run. Try again."));
                return;
            }

            response.ContentType = "text/event-stream";
            response.Headers.Add("Cache-Control", "no-cache");
            response.Headers.Add("Connection", "keep-alive");
            response.Headers.Add("X-Accel-Buffering", "no");
            response.StatusCode = 200;

            try
            {
                await HttpIo.WriteSseEventAsync(response.OutputStream, "accepted",
                    JsonConvert.SerializeObject(new
                    {
                        task_id = input.TaskId,
                        status = "pending",
                        command = input.Command,
                        queue_position = TaskRegistry.PositionBehind(input.TaskId)
                    }));
            }
            catch (Exception)
            {
                CliLogger.Warn("sse_client_gone_before_enqueue",
                    ("request_id", requestId), ("task_id", input.TaskId));
                TaskRegistry.Skip(input.TaskId);
                return;
            }

            int timeoutSeconds = input.TimeoutSeconds ?? CliBridgeConfigLoader.Config.TimeoutSeconds;
            taskInfo.ArmDeadline(timeoutSeconds,
                CommandResponse.Error(input.TaskId, "Revit API execution timed out.").ToJson());

            var sseCts = CancellationTokenSource.CreateLinkedTokenSource(_serverToken);
            bool clientDisconnected = false;
            Task lastFrame = Task.CompletedTask;

            taskInfo.OnSseEvent += (eventName, dataJson) =>
            {
                if (clientDisconnected) return;
                lastFrame = SendFrameAsync(eventName, dataJson);
            };

            async Task SendFrameAsync(string eventName, string dataJson)
            {
                try
                {
                    await HttpIo.WriteSseEventAsync(response.OutputStream, eventName, dataJson);
                }
                catch (Exception)
                {
                    clientDisconnected = true;
                    sseCts.Cancel();
                }
            }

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
            TaskRegistry.RevitEvent?.Raise();

            var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(sseCts.Token);
            var heartbeatTask = Task.Run(async () =>
            {
                try
                {
                    while (!heartbeatCts.IsCancellationRequested)
                    {
                        await Task.Delay(15000, heartbeatCts.Token);
                        if (clientDisconnected) return;
                        try
                        {
                            await HttpIo.WriteSseEventAsync(response.OutputStream, "heartbeat", HeartbeatPayload());
                        }
                        catch
                        {
                            heartbeatCts.Cancel();
                        }
                    }
                }
                catch (OperationCanceledException) { }
            }, heartbeatCts.Token);

            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(timeoutSeconds), sseCts.Token);

            var completedTask = await Task.WhenAny(taskInfo.Tcs.Task, timeoutTask);

            if (completedTask == timeoutTask)
            {
                TaskRegistry.SetTimeout(input.TaskId,
                    CommandResponse.Error(input.TaskId, "Revit API execution timed out.").ToJson());
            }

            heartbeatCts.Cancel();
            try { await heartbeatTask; } catch { }
            await lastFrame;

            taskInfo.ClearSseSubscribers();

            try { heartbeatCts.Dispose(); } catch { }
            try { sseCts.Dispose(); } catch { }
        }

        /// <summary>
        /// What every heartbeat carries: the running task, the published
        /// host state and the pending decision, so a parked caller reads
        /// what it waits behind and whether a person is needed, without
        /// another request.
        /// </summary>
        internal static string HeartbeatPayload() =>
            JsonConvert.SerializeObject(new
            {
                active_task = TaskRegistry.ActiveTaskId(),
                host = HostMonitor.Current?.Snapshot is { } state ? HostStateTracker.ToPayload(state) : null,
                pending_decisions = CliHttpServer.PendingDecisions(),
                decision = CliHttpServer.DecisionSummary()
            });
    }
}
