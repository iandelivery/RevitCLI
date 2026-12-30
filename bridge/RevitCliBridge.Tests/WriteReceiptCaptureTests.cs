using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class WriteReceiptCaptureTests
    {
        [Fact]
        public void RecordChange_AccumulatesIdsIntoTheOpenScope_AndNowhereWithoutOne()
        {
            WriteReceiptCapture.RecordChange(new[] { 1L }, new[] { 2L }, new[] { 3L });
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(new[] { 10L }, new long[0], new[] { 30L });

            Assert.Equal(new[] { 10L }, scope.Receipt.Created);
            Assert.Empty(scope.Receipt.Deleted);
            Assert.Equal(new[] { 30L }, scope.Receipt.Modified);
            WriteReceiptCapture.Restore(null);
        }

        [Fact]
        public void RecordCommit_Committed_KeepsTheIdsAndNamesTheLastCommit()
        {
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(new[] { 10L }, new long[0], new long[0]);

            WriteReceiptCapture.RecordCommit("Create Wall", false, WriteReceipt.Committed, "rac", @"C:\rac.rvt");

            Assert.True(scope.AnyCommit);
            Assert.Equal("committed", scope.Receipt.CommitStatus);
            Assert.Equal("Create Wall", scope.Receipt.TransactionName);
            Assert.Equal(new[] { 10L }, scope.Receipt.Created);
            Assert.Equal("rac", scope.Receipt.DocumentTitle);
            Assert.False(scope.Receipt.IsEmpty);
            WriteReceiptCapture.Restore(null);
        }

        [Fact]
        public void RecordCommit_RolledBack_ClearsTheIdsARollbackAlsoRaised()
        {
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(new[] { 10L }, new[] { 11L }, new[] { 12L });

            WriteReceiptCapture.RecordCommit("Create Wall", false, WriteReceipt.RolledBack, "rac", null);

            Assert.True(scope.Receipt.IsEmpty);
            Assert.Equal("rolled_back", scope.Receipt.CommitStatus);
            WriteReceiptCapture.Restore(null);
        }

        [Fact]
        public void Restore_PutsThePreviousScopeBack()
        {
            var outer = WriteReceiptCapture.Open();
            var inner = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(new[] { 1L }, new long[0], new long[0]);

            WriteReceiptCapture.Restore(outer);

            Assert.Same(outer, WriteReceiptCapture.Current);
            Assert.Empty(outer.Receipt.Created);
            WriteReceiptCapture.Restore(null);
        }

        [Fact]
        public void LedgerLine_SerializesTheReceiptWithItsWireNames()
        {
            var line = OperationLine.Transition("t", "r", "create_wall", CliTaskStatus.Completed,
                TaskOutcome.Applied, false, "rac", new WriteReceipt
                {
                    CommitStatus = WriteReceipt.Committed,
                    TransactionName = "Create Wall",
                    DocumentTitle = "rac",
                    Created = { 12345L }
                });

            var json = Newtonsoft.Json.JsonConvert.SerializeObject(line);

            Assert.Contains("\"receipt\":{\"commit_status\":\"committed\",\"transaction_name\":\"Create Wall\",\"dry_run\":false,\"document_title\":\"rac\",\"created\":[12345]", json);
        }

        [Fact]
        public void RecordChange_HundredThousandIds_CountsEveryId_AndKeepsTheFirstTwoHundred()
        {
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(HundredThousandIds(), new long[0], new long[0]);

            string json = JsonConvert.SerializeObject(scope.Receipt);
            var wire = JObject.Parse(json);

            int bytes = Encoding.UTF8.GetByteCount(json);
            Assert.True(bytes < 65_536, $"the receipt is {bytes} bytes");
            Assert.Equal((long?)100_000, (long?)wire["created_count"]);
            Assert.Equal(200, ((JArray)wire["created"]!).Count);
            Assert.Equal(HundredThousandIds().Take(200), scope.Receipt.Created);
            Assert.False(scope.Receipt.IsEmpty);
            WriteReceiptCapture.Restore(null);
        }

        [Fact]
        public void Receipt_WithoutAChange_SerializesZeroCounts_AndIsEmpty()
        {
            var scope = WriteReceiptCapture.Open();

            string json = JsonConvert.SerializeObject(scope.Receipt);

            Assert.Contains("\"created\":[],\"deleted\":[],\"modified\":[],\"created_count\":0,\"deleted_count\":0,\"modified_count\":0", json);
            Assert.True(scope.Receipt.IsEmpty);
            WriteReceiptCapture.Restore(null);
        }

        [Fact]
        public void RecordCommit_RolledBack_ClearsTheCountsOfACappedReceipt()
        {
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(HundredThousandIds(), Enumerable.Range(1, 300).Select(i => (long)i), new[] { 7L });

            WriteReceiptCapture.RecordCommit("Create Wall", false, WriteReceipt.RolledBack, "rac", null);

            Assert.Contains("\"created_count\":0,\"deleted_count\":0,\"modified_count\":0", JsonConvert.SerializeObject(scope.Receipt));
            Assert.Empty(scope.Receipt.Created);
            Assert.True(scope.Receipt.IsEmpty);
            WriteReceiptCapture.Restore(null);
        }

        private static IEnumerable<long> HundredThousandIds() =>
            Enumerable.Range(1, 100_000).Select(i => (long)i);
    }
}
