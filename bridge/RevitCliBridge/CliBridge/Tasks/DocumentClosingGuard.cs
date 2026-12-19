using System;

namespace RevitCliBridge.Tasks
{
    /// <summary>
    /// Refuses closing the document a held command runs against, so a
    /// hold cannot lose its document while it waits for a person. Any other
    /// document, and the same one once the task is no longer parked or
    /// running, closes as usual.
    /// </summary>
    public static class DocumentClosingGuard
    {
        /// <summary>
        /// True when the document titled <paramref name="title"/> is the
        /// one the parked or running command recorded as its document.
        /// </summary>
        public static bool Refuse(string? title)
        {
            if (string.IsNullOrEmpty(title)) return false;
            var taskId = TaskRegistry.WaitingTaskId() ?? TaskRegistry.ActiveTaskId();
            var task = taskId is null ? null : TaskRegistry.GetTask(taskId);
            var running = task?.DocumentTitle;
            return !string.IsNullOrEmpty(running)
                && string.Equals(running, title, StringComparison.OrdinalIgnoreCase);
        }
    }
}
