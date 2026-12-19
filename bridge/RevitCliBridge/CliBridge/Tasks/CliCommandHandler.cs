using Autodesk.Revit.UI;
using System;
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
                        ("status", existing.Status.ToWire()));
                    TaskStateMachine.SetSkipped(existing);
                    continue;
                }

                var task = TaskRegistry.GetTask(queuedCommand.TaskId);
                if (task != null)
                    task.DocumentTitle = app.ActiveUIDocument?.Document?.Title;

                if (!TaskRegistry.SetRunning(queuedCommand.TaskId))
                {
                    CliLogger.Warn($"skipped_terminal_task",
                        ("task_id", queuedCommand.TaskId),
                        ("command", queuedCommand.Command),
                        ("status", TaskRegistry.GetTask(queuedCommand.TaskId)?.Status.ToWire() ?? "missing"));
                    TaskStateMachine.SetSkipped(TaskRegistry.GetTask(queuedCommand.TaskId));
                    continue;
                }

                string resultJson = "{}";
                try
                {
                    CliBridgeStateManager.DialogGate?.EnterCommand(queuedCommand);
                    resultJson = CommandRouter.Execute(app, queuedCommand);
                    if (CommandResponse.IsError(resultJson))
                        TaskRegistry.SetFailed(queuedCommand.TaskId, resultJson,
                            CommandResponse.OutcomeOf(resultJson).ToTaskOutcome().RefinedByReceipt(task?.Receipt));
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
                    TaskRegistry.SetFailed(queuedCommand.TaskId, resultJson, TaskOutcome.Unknown);
                }
                finally
                {
                    CliBridgeStateManager.DialogGate?.EnterCommand(null);
                }
            }

            TaskRegistry.CleanupOldTasks();
        }

        public string GetName() => "AI_CLI_Command_Handler";

        public void Cancel() { }
    }
}
