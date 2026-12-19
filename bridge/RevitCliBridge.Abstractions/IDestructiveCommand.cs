namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Marks a command that can destroy or overwrite work: deleting
    /// elements, overwriting a file, or running a raw script. Before the
    /// handler runs, the router asks <see cref="IsDestructive"/> and, for
    /// a request that is, raises a destructive decision unless the request
    /// is a dry run or a live grant covers the task and the document. A
    /// person answers allow once or allow for this task; there is no grant
    /// that lasts longer.
    /// </summary>
    public interface IDestructiveCommand
    {
        /// <summary>
        /// True when this request can destroy or overwrite work. A handler
        /// whose destructiveness depends on a parameter, such as an
        /// overwrite flag, reads it here.
        /// </summary>
        bool IsDestructive(QueuedCommand command);
    }
}
