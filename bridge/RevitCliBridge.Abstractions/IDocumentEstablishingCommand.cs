namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// A command that establishes which document is active, such as
    /// <c>doc_open</c>, and so cannot name one in advance. While
    /// <c>require_expected_document</c> is on, every command that carries
    /// neither this marker nor <c>IReadOnlyCommand</c> must name the active
    /// document in <c>expected_document</c>.
    /// </summary>
    public interface IDocumentEstablishingCommand
    {
    }
}
