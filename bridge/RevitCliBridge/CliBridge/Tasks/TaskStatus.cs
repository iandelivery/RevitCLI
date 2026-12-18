namespace RevitCliBridge.Tasks
{
    /// <summary>
    /// Status of a CLI bridge task. Named CliTaskStatus to avoid conflict
    /// with System.Threading.Tasks.TaskStatus.
    /// </summary>
    public enum CliTaskStatus
    {
        Pending,
        Running,
        Completed,
        Failed,
        Timeout,
        WaitingForUser,
        Lost
    }

    /// <summary>
    /// What Revit did to the model for one task, as far as the bridge can
    /// tell. Null until the task ends or times out.
    /// </summary>
    public enum TaskOutcome
    {
        Applied,
        RolledBack,
        NotStarted,
        Unknown
    }

    /// <summary>
    /// The wire names of the two task enumerations.
    /// </summary>
    public static class CliTaskStatusExtensions
    {
        /// <summary>
        /// The name the client reads on the wire.
        /// </summary>
        public static string ToWire(this CliTaskStatus status) => status switch
        {
            CliTaskStatus.WaitingForUser => "waiting_for_user",
            _ => status.ToString().ToLowerInvariant()
        };

        /// <summary>
        /// The name the client reads on the wire.
        /// </summary>
        public static string ToWire(this TaskOutcome outcome) => outcome switch
        {
            TaskOutcome.RolledBack => "rolled_back",
            TaskOutcome.NotStarted => "not_started",
            _ => outcome.ToString().ToLowerInvariant()
        };

        /// <summary>
        /// The task outcome a response's <c>outcome</c> names, or unknown
        /// when the response names none or an unknown one.
        /// </summary>
        public static TaskOutcome ToTaskOutcome(this string? outcome) => outcome switch
        {
            Abstractions.CommandResponse.OutcomeRolledBack => TaskOutcome.RolledBack,
            Abstractions.CommandResponse.OutcomeNotStarted => TaskOutcome.NotStarted,
            _ => TaskOutcome.Unknown
        };
    }
}
