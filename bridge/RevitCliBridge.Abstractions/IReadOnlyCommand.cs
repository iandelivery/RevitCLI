namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Optional capability for an <see cref="IBridgeCommand"/> that changes
    /// no model, document, view, selection, or file. The schema publishes it
    /// as <c>read_only</c>. Without the marker a command counts as a write
    /// while the bridge runs in read-only mode.
    /// </summary>
    public interface IReadOnlyCommand
    {
    }
}
