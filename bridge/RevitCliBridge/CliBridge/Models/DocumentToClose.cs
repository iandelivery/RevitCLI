namespace RevitCliBridge.Models
{
    /// <summary>
    /// A document a destructive command will close besides the active one,
    /// and whether closing it discards unsaved changes. A handler declares
    /// the list; the destructive question names every entry.
    /// </summary>
    public sealed class DocumentToClose
    {
        public string Title { get; }
        public bool ChangesDiscarded { get; }

        public DocumentToClose(string title, bool changesDiscarded)
        {
            Title = title;
            ChangesDiscarded = changesDiscarded;
        }
    }
}
