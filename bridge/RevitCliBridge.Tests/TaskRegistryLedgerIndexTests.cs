using System;
using System.IO;
using System.Linq;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The ledger's startup scan, the one read that gives the task registry
    /// every request id the ledger names and the open lines to mark lost.
    /// </summary>
    public sealed class TaskRegistryLedgerIndexTests : IDisposable
    {
        private readonly string _directory;

        public TaskRegistryLedgerIndexTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-registry-index-" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Fact]
        public void StartupScan_ReturnsTheOpenLinesOpenOperationsAnswers_AndEveryRequestIdOnce()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(Line("t-running", "r-running", CliTaskStatus.Running, null));
            ledger.Append(Line("t-done", "r-done", CliTaskStatus.Completed, TaskOutcome.Applied));
            ledger.Append(Line("t-waiting", "r-waiting", CliTaskStatus.WaitingForUser, null));
            ledger.Append(Line("t-failed", "r-failed", CliTaskStatus.Failed, TaskOutcome.RolledBack));
            ledger.Append(Line("t-no-id", null, CliTaskStatus.Pending, null));
            File.AppendAllText(TodayFile(), "\n\nnot json\n{\"seq\":50,\"task_id\":\"torn\",\"request_id\":\"r-torn\"}");

            var (open, requestIds) = ledger.StartupScan();

            Assert.Equal(new[] { "t-no-id", "t-running", "t-waiting" }, open.Select(line => line.TaskId).OrderBy(id => id));
            Assert.Equal(ledger.OpenOperations().Select(line => line.TaskId), open.Select(line => line.TaskId));
            Assert.Equal(new[] { "r-done", "r-failed", "r-running", "r-waiting" }, requestIds.OrderBy(id => id));
        }

        [Fact]
        public void StartupScan_ReadsEveryDayFile_AndKeepsTheOpenLinesAcrossThem()
        {
            var ledger = new OperationLedger(_directory);
            ledger.Append(Line("t-1", "r-1", CliTaskStatus.Completed, TaskOutcome.Applied));
            File.Move(TodayFile(), Path.Combine(_directory, DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd") + ".jsonl"));
            ledger.Append(Line("t-2", "r-2", CliTaskStatus.Running, null));

            var (open, requestIds) = ledger.StartupScan();

            Assert.Equal(new[] { "t-2" }, open.Select(line => line.TaskId));
            Assert.Equal(new[] { "r-1", "r-2" }, requestIds.OrderBy(id => id));
            Assert.Equal(new[] { "t-2" }, ledger.OpenOperations().Select(line => line.TaskId));
        }

        private static OperationLine Line(string taskId, string? requestId, CliTaskStatus status, TaskOutcome? outcome) =>
            OperationLine.Transition(taskId, requestId, "ping", status, outcome, false, null);

        private string TodayFile() =>
            Path.Combine(_directory, DateTime.Now.ToString("yyyy-MM-dd") + ".jsonl");
    }
}
