using Newtonsoft.Json;
using RevitCliBridge.Abstractions;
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

            var duplicate = TaskRegistry.FindByRequestId(requestId);
            if (duplicate != null)
            {
                CliLogger.Info("request_dedup",
                    ("request_id", requestId), ("task_id", duplicate.TaskId));
                await HttpIo.WriteJsonResponseAsync(response, CliHttpServer.BuildTaskStatusPayload(duplicate));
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

            response.ContentType = "text/event-stream";
            response.Headers.Add("Cache-Control", "no-cache");
            response.Headers.Add("Connection", "keep-alive");
            response.Headers.Add("X-Accel-Buffering", "no");
            response.StatusCode = 200;

            try
            {
                await HttpIo.WriteSseEventAsync(response.OutputStream, "accepted",
                    JsonConvert.SerializeObject(new { task_id = input.TaskId, status = "pending", command = input.Command }));
            }
            catch (Exception)
            {
                CliLogger.Warn("sse_client_gone_before_enqueue",
                    ("request_id", requestId), ("task_id", input.TaskId));
                return;
            }

            TaskInfo taskInfo;
            try
            {
                taskInfo = TaskRegistry.CreateTask(input.TaskId, input.Command, requestId, input.DryRun);
            }
            catch (TaskRegistry.LedgerWriteException)
            {
                await HttpIo.WriteSseEventAsync(response.OutputStream, "failed",
                    CommandResponse.Error(input.TaskId, "The operation ledger could not record the task. Nothing was run. Try again.").ToJson());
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
                ExpectedDocument = input.ExpectedDocument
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
                            await HttpIo.WriteSseEventAsync(response.OutputStream, "heartbeat", "{}");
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
    }
}
