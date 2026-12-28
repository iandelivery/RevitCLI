using Newtonsoft.Json.Linq;
using RevitCliBridge;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Tasks;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class BatchEnvelopeTests
    {
        private const string Refused =
            "{\"task_id\":\"t_1\",\"status\":\"error\",\"message\":\"Parameter 'moves[0].x' must be a number.\"," +
            "\"outcome\":\"not_started\",\"error_code\":\"invalid_parameter\"}";

        private static readonly string Threw = CommandResponse.Error("t_1",
            "Command 'move_viewport' threw exception: boom", "System.Exception: boom").ToJson();

        [Fact]
        public void RolledBack_RefusedOperation_CarriesNotStartedAndItsCode()
        {
            var envelope = BatchEnvelope.RolledBack("t", "CLI Batch", 1, "move_viewport",
                JToken.Parse(Refused), new object[0]);

            Assert.Equal(CommandResponse.OutcomeNotStarted, envelope.Outcome);
            Assert.Equal("invalid_parameter", envelope.ErrorCode);
            Assert.Contains("Operation 1 ('move_viewport')", envelope.Message);
            Assert.Contains("Parameter 'moves[0].x' must be a number.", envelope.Message);

            var finalized = ResponseFinalizer.Run(
                new QueuedCommand { TaskId = "t", Command = "batch" }, envelope.ToJson(), null, null, null);

            Assert.Equal(TaskOutcome.NotStarted, finalized.Outcome.ToTaskOutcome());
            var wire = JObject.Parse(finalized.Json);
            Assert.Equal("not_started", (string?)wire["outcome"]);
            Assert.Equal("invalid_parameter", (string?)wire["error_code"]);
        }

        [Fact]
        public void RolledBack_OperationThatThrew_KeepsTheEnvelopeWithoutOutcomeOrCode()
        {
            var envelope = BatchEnvelope.RolledBack("t", "CLI Batch", 1, "move_viewport",
                JToken.Parse(Threw), new object[0]);

            Assert.Equal("error", envelope.Status);
            Assert.Null(envelope.Outcome);
            Assert.Null(envelope.ErrorCode);
            Assert.Equal("Operation 1 ('move_viewport') failed. Transaction group 'CLI Batch' rolled back. " +
                "All 1 previously committed operations have been undone.", envelope.Message);

            var finalized = ResponseFinalizer.Run(
                new QueuedCommand { TaskId = "t", Command = "batch" }, envelope.ToJson(), null, null, null);
            Assert.Equal(TaskOutcome.Unknown, finalized.Outcome.ToTaskOutcome());
        }

        [Fact]
        public void RolledBack_NotStartedWithoutACode_KeepsTheEnvelopeWithoutOutcomeOrCode()
        {
            var envelope = BatchEnvelope.RolledBack("t", "CLI Batch", 1, "move_viewport",
                JToken.Parse("{\"status\":\"error\",\"message\":\"refused\",\"outcome\":\"not_started\"}"), new object[0]);

            Assert.Null(envelope.Outcome);
            Assert.Null(envelope.ErrorCode);
        }
    }
}
