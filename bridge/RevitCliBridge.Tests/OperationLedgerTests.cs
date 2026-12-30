using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    public sealed class OperationLedgerTests : IDisposable
    {
        private readonly string _directory;
        private readonly ITestOutputHelper _output;

        public OperationLedgerTests(ITestOutputHelper output)
        {
            _output = output;
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-operation-ledger-" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Fact]
        public void Append_ThreeTransitions_WritesOneFlushedLineEach_InOrder()
        {
            var ledger = new OperationLedger(_directory);

            var accepted = ledger.Append(OperationLine.Accepted("t1", "r1", "create_wall"));
            var running = ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Running, null));
            var done = ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Completed, TaskOutcome.Applied));

            string[] lines = File.ReadAllLines(TheDayFile());
            Assert.Equal(3, lines.Length);
            Assert.Equal(new long[] { 1, 2, 3 }, new[] { accepted.Seq, running.Seq, done.Seq });
            Assert.Equal(new long[] { 1, 2, 3 }, lines.Select(l => JsonConvert.DeserializeObject<OperationLine>(l)!.Seq));
            Assert.All(new[] { accepted, running, done }, line => Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}[+-]\d{2}:\d{2}$", line.Timestamp));
            var last = JsonConvert.DeserializeObject<OperationLine>(lines[2])!;
            Assert.Equal("completed", last.Status);
            Assert.Equal("applied", last.Outcome);
            Assert.Equal("create_wall", last.Command);
        }

        [Fact]
        public void Append_AfterATornLastLine_StartsANewLineSoTheTornOneStaysAlone()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(OperationLine.Accepted("t1", "r1", "ping"));

            File.AppendAllText(TheDayFile(), "{\"seq\":99,\"task_id\":\"torn\"");

            var next = ledger.Append(OperationLine.Accepted("t2", "r2", "ping"));

            Assert.Equal(3, File.ReadAllLines(TheDayFile()).Length);
            Assert.Equal(2, next.Seq);
        }

        [Fact]
        public void Append_AfterATerminalLineWithAHundredThousandIdReceipt_ContinuesTheSeq()
        {
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(Enumerable.Range(1, 100_000).Select(i => (long)i), new long[0], new long[0]);
            var ledger = new OperationLedger(_directory);

            var terminal = ledger.Append(OperationLine.Transition("t1", "r1", "create_wall", CliTaskStatus.Completed,
                TaskOutcome.Applied, false, "rac", scope.Receipt));
            WriteReceiptCapture.Restore(null);
            var next = ledger.Append(OperationLine.Accepted("t2", "r2", "ping"));

            Assert.Equal(terminal.Seq + 1, next.Seq);
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_Append_TerminalLineWithAHundredThousandIdReceipt()
        {
            var scope = WriteReceiptCapture.Open();
            WriteReceiptCapture.RecordChange(Enumerable.Range(1, 100_000).Select(i => (long)i), new long[0], new long[0]);
            var receipt = scope.Receipt;
            WriteReceiptCapture.Restore(null);
            var ledger = new OperationLedger(_directory);
            var samples = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                var line = OperationLine.Transition("t1", "r1", "create_wall", CliTaskStatus.Completed,
                    TaskOutcome.Applied, false, "rac", receipt);
                var sw = Stopwatch.StartNew();
                ledger.Append(line);
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            string[] lines = File.ReadAllLines(TheDayFile());
            string last = lines[lines.Length - 1];
            int bytes = Encoding.UTF8.GetByteCount(last) + 1;

            _output.WriteLine($"Perf Append terminal line, 100,000-id receipt: {bytes} bytes; median {samples[2]:F3} ms; min {samples[0]:F3}; max {samples[4]:F3}");
            Assert.Equal(5, lines.Length);
            Assert.Equal(100_000L, (long)JObject.Parse(last)["receipt"]!["created_count"]!);
            Assert.True(bytes < 65_536, $"the terminal line is {bytes} bytes");
        }

        [Fact]
        public void Query_ByRequestId_KeepsOnlyThatRequest_AndReturnsNewestFirst()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Running, null));
            ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Completed, TaskOutcome.Applied));
            ledger.Append(Line("t2", "r2", "ping", CliTaskStatus.Completed, TaskOutcome.Applied));

            var lines = ledger.QueryByRequestId("r1");

            Assert.Equal(new long[] { 2, 1 }, lines.Select(l => l.Seq));
        }

        [Fact]
        public void Query_ByRequestId_AfterARestart_FindsTheTerminalLine()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Running, null));
            ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Completed, TaskOutcome.Applied));

            var reopened = new OperationLedger(_directory);

            Assert.Equal("completed", reopened.QueryByRequestId("r1")[0].Status);
        }

        [Fact]
        public void Query_SkipsBlankAndUnparsableLines_AndTheTornLastLine()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(OperationLine.Accepted("t1", "r1", "ping"));
            ledger.Append(OperationLine.Accepted("t2", "r2", "ping"));
            File.AppendAllText(TheDayFile(), "\n\nnot json\n{\"seq\":50,\"task_id\":\"torn\"");
            var reopened = new OperationLedger(_directory);

            var lines = reopened.QueryByRequestId("r2");

            Assert.Equal("t2", Assert.Single(lines).TaskId);
        }

        [Fact]
        public void StartupScan_OpenLines_ReturnTheNewestLineOfEachOpenTask_AndNoneOfTheEndedOnes()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(Line("t1", "r1", "create_wall", CliTaskStatus.Running, null));
            ledger.Append(Line("t2", "r2", "ping", CliTaskStatus.Completed, TaskOutcome.Applied));
            ledger.Append(Line("t3", "r3", "create_wall", CliTaskStatus.WaitingForUser, null));

            var open = ledger.StartupScan().OpenLines;

            Assert.Equal(new[] { "t1", "t3" }, open.Select(l => l.TaskId).OrderBy(id => id));
            Assert.All(open, line => Assert.Equal(CliTaskStatus.Lost, line.StatusAfterRestart()));
        }

        [Fact]
        public void PurgeOldDays_DeletesOnlyDayFilesOlderThanRetention()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(OperationLine.Accepted("t1", "r1", "ping"));
            string old = Path.Combine(_directory, DateTime.Today.AddDays(-31).ToString("yyyy-MM-dd") + ".jsonl");
            File.WriteAllText(old, "{}\n");
            string edge = Path.Combine(_directory, DateTime.Today.AddDays(-30).ToString("yyyy-MM-dd") + ".jsonl");
            File.WriteAllText(edge, "{}\n");

            int deleted = ledger.PurgeOldDays(DateTime.Today);

            Assert.Equal(1, deleted);
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(edge));
            Assert.True(File.Exists(TheDayFile()));
        }

        private static OperationLine Line(string taskId, string requestId, string command,
            CliTaskStatus status, TaskOutcome? outcome) =>
            OperationLine.Transition(taskId, requestId, command, status, outcome, false, null);

        private string TheDayFile() =>
            Path.Combine(_directory, DateTime.Now.ToString("yyyy-MM-dd") + ".jsonl");
    }
}
