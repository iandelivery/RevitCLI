using System;
using RevitCliBridge;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class FailureOutcomeTests
    {
        [Theory]
        [InlineData(false, false, false, false, FailureOutcome.Committed)]
        [InlineData(false, false, false, true, FailureOutcome.DryRun)]
        [InlineData(false, false, true, false, FailureOutcome.Failed)]
        [InlineData(false, false, true, true, FailureOutcome.Failed)]
        [InlineData(false, true, false, false, FailureOutcome.RolledBack)]
        [InlineData(false, true, false, true, FailureOutcome.RolledBack)]
        [InlineData(false, true, true, false, FailureOutcome.RolledBack)]
        [InlineData(false, true, true, true, FailureOutcome.RolledBack)]
        [InlineData(true, false, false, false, FailureOutcome.Failed)]
        [InlineData(true, false, false, true, FailureOutcome.Failed)]
        [InlineData(true, false, true, false, FailureOutcome.Failed)]
        [InlineData(true, false, true, true, FailureOutcome.Failed)]
        [InlineData(true, true, false, false, FailureOutcome.Failed)]
        [InlineData(true, true, false, true, FailureOutcome.Failed)]
        [InlineData(true, true, true, false, FailureOutcome.Failed)]
        [InlineData(true, true, true, true, FailureOutcome.Failed)]
        public void Classify_TakesTheFirstRuleThatHolds_ThrewThenRolledBackThenAnsweredErrorThenDryRun(
            bool threw, bool rolledBack, bool answeredError, bool dryRun, FailureOutcome expected)
        {
            Assert.Equal(expected, FailureOutcomeExtensions.Classify(threw, rolledBack, answeredError, dryRun));
        }

        [Fact]
        public void Refused_WiresAsRefused_AndParsesBack()
        {
            Assert.Equal("refused", FailureOutcome.Refused.ToWireName());
            Assert.True(FailureOutcomeExtensions.Parse("refused", out var parsed));
            Assert.Equal(FailureOutcome.Refused, parsed);
        }

        [Fact]
        public void Capture_KeepsTheErrorText_ForARefusal()
        {
            var record = FailureRecord.Capture(DateTimeOffset.Now, FailureOutcome.Refused,
                "t1", "req-1", "delete_element", "suppress", "model",
                System.Array.Empty<string>(), System.Array.Empty<string>(), "Parameter 'element_id' must be an integer.");

            Assert.Equal("refused", record.Outcome);
            Assert.Equal("Parameter 'element_id' must be an integer.", record.Error);

            var committed = FailureRecord.Capture(DateTimeOffset.Now, FailureOutcome.Committed,
                "t2", "req-2", "get_elements", "suppress", "model",
                System.Array.Empty<string>(), System.Array.Empty<string>(), "ignored");
            Assert.Null(committed.Error);
        }
    }
}
