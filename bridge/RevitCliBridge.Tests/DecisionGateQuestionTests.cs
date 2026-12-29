using System;
using RevitCliBridge.Decisions;
using RevitCliBridge.Models;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionGateQuestionTests
    {
        private const string Discarded = "(modified; its unsaved changes will be discarded)";

        private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public void Question_WithTwoDocumentsToClose_OneLosingChanges_NamesBoth_AndSaysSoForThatOne()
        {
            var question = DecisionGate.Question("doc_close", "Active",
                new[] { new DocumentToClose("A", false), new DocumentToClose("B", true) });

            Assert.Equal($"Command 'doc_close' will close 2 other open documents: 'A', 'B' {Discarded}. Allow it?", question);
        }

        [Fact]
        public void Question_WithOneDocumentLosingChanges_NamesItAlone()
        {
            var question = DecisionGate.Question("doc_close", "Active", new[] { new DocumentToClose("B", true) });

            Assert.Equal($"Command 'doc_close' will close 1 other open document: 'B' {Discarded}. Allow it?", question);
        }

        [Fact]
        public void Question_WithOnlySavedDocumentsToClose_NamesThemWithoutTheDiscardSentence()
        {
            var question = DecisionGate.Question("doc_close", null, new[] { new DocumentToClose("A", false) });

            Assert.Equal("Command 'doc_close' will close 1 other open document: 'A'. Allow it?", question);
        }

        [Fact]
        public void Question_WithoutDocumentsToClose_KeepsTheActiveDocumentSentence()
        {
            Assert.Equal(DecisionGate.Question("doc_close", "Active"), DecisionGate.Question("doc_close", "Active", null));
            Assert.Equal(DecisionGate.Question("doc_close", null), DecisionGate.Question("doc_close", null, Array.Empty<DocumentToClose>()));
        }

        [Fact]
        public void Authorize_TheRecordsQuestionIsTheOneBuiltFromTheDocumentsToClose()
        {
            var registry = new DecisionRegistry(() => T0);
            var question = DecisionGate.Question("doc_close", "Active",
                new[] { new DocumentToClose("A", false), new DocumentToClose("B", true) });

            var (_, record) = DecisionGate.Authorize(registry, "t1", null, question, TimeSpan.FromSeconds(300),
                DecisionGate.DestructiveOptions(0, false), id => registry.Get(id), null, null);

            Assert.Equal($"Command 'doc_close' will close 2 other open documents: 'A', 'B' {Discarded}. Allow it?", record!.Question);
        }
    }
}
