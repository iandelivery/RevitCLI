using Autodesk.Revit.UI;
using System;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Hosting;

namespace RevitCliBridge.Tasks
{
    public class CliCommandHandler : IExternalEventHandler
    {
        public void Execute(UIApplication app)
        {
            CliBridgeStateManager.SetUIApplication(app);

            while (TaskRegistry.CommandQueue.TryDequeue(out var queuedCommand))
            {
                var existing = TaskRegistry.GetTask(queuedCommand.TaskId);
                if (existing != null && TaskStateMachine.IsTerminal(existing.Status))
                {
                    CliLogger.Warn($"skipped_terminal_task",
                        ("task_id", queuedCommand.TaskId),
                        ("command", queuedCommand.Command),
                        ("status", existing.Status.ToString().ToLowerInvariant()));
                    TaskStateMachine.SetSkipped(existing);
                    continue;
                }

                if (!TaskRegistry.SetRunning(queuedCommand.TaskId))
                {
                    CliLogger.Warn($"skipped_terminal_task",
                        ("task_id", queuedCommand.TaskId),
                        ("command", queuedCommand.Command),
                        ("status", TaskRegistry.GetTask(queuedCommand.TaskId)?.Status.ToString().ToLowerInvariant() ?? "missing"));
                    TaskStateMachine.SetSkipped(TaskRegistry.GetTask(queuedCommand.TaskId));
                    continue;
                }

                string resultJson = "{}";
                try
                {
                    resultJson = CommandRouter.Execute(app, queuedCommand);
                    if (IsErrorResult(resultJson))
                        TaskRegistry.SetFailed(queuedCommand.TaskId, resultJson);
                    else
                        TaskRegistry.SetCompleted(queuedCommand.TaskId, resultJson);
                }
                catch (Exception ex)
                {
                    CliLogger.Error("command_failed",
                        ("command", queuedCommand.Command),
                        ("task_id", queuedCommand.TaskId),
                        ("error_details", ex.ToString()));
                    resultJson = CommandResponse.Error(
                        queuedCommand.TaskId,
                        $"Command execution failed: {ex.Message}",
                        ex.ToString()).ToJson();
                    TaskRegistry.SetFailed(queuedCommand.TaskId, resultJson);
                }
            }

            TaskRegistry.CleanupOldTasks();
        }

        /// <summary>
        /// Reports whether a handler result is a CommandResponse error
        /// (top-level "status": "error"). Non-JSON results are treated as
        /// successful — the shape is controlled by CommandResponse.ToJson.
        /// </summary>
        private static bool IsErrorResult(string resultJson)
        {
            try
            {
                return JObject.Parse(resultJson)?["status"]?.ToString() == "error";
            }
            catch
            {
                return false;
            }
        }

        public string GetName() => "AI_CLI_Command_Handler";

        public void Cancel() { }
    }
}
