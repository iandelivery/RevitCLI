using System;
using System.Collections.Specialized;
using RevitCliBridge.Transport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class FailureQueryParserTests
    {
        private const string InvalidSince =
            "Invalid request: since must be an RFC 3339 timestamp with a UTC offset, such as 2026-12-16T00:00:00+08:00.";
        private const string InvalidLimit = "Invalid request: limit must be an integer from 1 to 500.";
        private const string InvalidOutcome =
            "Invalid request: outcome must be one of committed, rolled_back, dry_run, failed, refused.";

        [Fact]
        public void Parse_OutcomeRefused_SelectsTheRefusals()
        {
            var query = RevitCliBridge.Transport.FailureQueryParser.Parse(
                new NameValueCollection { ["outcome"] = "refused" }, out var error);

            Assert.Null(error);
            Assert.Equal(RevitCliBridge.FailureOutcome.Refused, query!.Outcome);
        }

        [Fact]
        public void Parse_WithoutParameters_ReturnsTheDefaults()
        {
            var query = RevitCliBridge.Transport.FailureQueryParser.Parse(new NameValueCollection(), out var error);

            Assert.Null(error);
            Assert.NotNull(query);
            Assert.Equal(50, query!.Limit);
            Assert.Null(query.Since);
            Assert.Null(query.Command);
            Assert.Null(query.Outcome);
        }

        [Theory]
        [InlineData("2026-12-16T00:00:00Z", 16, 0, 0, 0, 0, 0, 0)]
        [InlineData("2026-12-16T00:00:00z", 16, 0, 0, 0, 0, 0, 0)]
        [InlineData("2026-12-16T00:00:00+08:00", 16, 0, 0, 0, 0, 8, 0)]
        [InlineData("2026-12-15T23:59:59.5-05:00", 15, 23, 59, 59, 500, -5, 0)]
        [InlineData("2026-12-15T23:59:59.5-05:30", 15, 23, 59, 59, 500, -5, -30)]
        public void Parse_SinceWithAUtcOffset_KeepsTheInstantAndItsOffset(
            string since, int day, int hour, int minute, int second, int millisecond, int offsetHours, int offsetMinutes)
        {
            var query = Parse(("since", since));

            var offset = TimeSpan.FromHours(offsetHours) + TimeSpan.FromMinutes(offsetMinutes);
            Assert.Equal(new DateTimeOffset(2026, 12, day, hour, minute, second, millisecond, offset), query.Since);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("50")]
        [InlineData("500")]
        public void Parse_LimitFromOneToFiveHundred_IsKept(string limit)
        {
            var query = Parse(("limit", limit));

            Assert.NotNull(query);
            Assert.Equal(int.Parse(limit), query!.Limit);
        }

        [Theory]
        [InlineData("committed", FailureOutcome.Committed)]
        [InlineData("rolled_back", FailureOutcome.RolledBack)]
        [InlineData("dry_run", FailureOutcome.DryRun)]
        [InlineData("failed", FailureOutcome.Failed)]
        public void Parse_Outcome_IsTheMatchingValue(string outcome, FailureOutcome expected)
        {
            var query = Parse(("outcome", outcome));

            Assert.NotNull(query);
            Assert.Equal(expected, query!.Outcome);
        }

        [Fact]
        public void Parse_Command_IsKeptForAnExactMatch()
        {
            var query = Parse(("command", "walls.move"));

            Assert.NotNull(query);
            Assert.Equal("walls.move", query!.Command);
        }

        [Fact]
        public void Parse_AllParametersTogether_ReturnsEveryFilter()
        {
            var query = Parse(("since", "2026-12-16T00:00:00+08:00"), ("limit", "5"), ("outcome", "failed"), ("command", "get_parameters"));

            Assert.NotNull(query);
            Assert.Equal(new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.FromHours(8)), query!.Since);
            Assert.Equal(5, query.Limit);
            Assert.Equal(FailureOutcome.Failed, query.Outcome);
            Assert.Equal("get_parameters", query.Command);
        }

        [Theory]
        [InlineData("2026-12-16T00:00:00")]
        [InlineData("2026-12-16T00:00:00.123")]
        [InlineData("2026-12-16")]
        [InlineData("2026-12-16T00:00:00+0800")]
        [InlineData("2026-12-16T00:00:00 08:00")]
        [InlineData("yesterday")]
        [InlineData("")]
        public void Parse_SinceWithoutAUtcOffset_IsRejected(string since)
        {
            AssertRejected(InvalidSince, ("since", since));
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("501")]
        [InlineData("abc")]
        [InlineData("1.5")]
        [InlineData("")]
        public void Parse_LimitOutsideOneToFiveHundred_IsRejected(string limit)
        {
            AssertRejected(InvalidLimit, ("limit", limit));
        }

        [Theory]
        [InlineData("Committed")]
        [InlineData("COMMITTED")]
        [InlineData("success")]
        [InlineData("rolled back")]
        [InlineData("")]
        public void Parse_UnknownOutcome_IsRejected(string outcome)
        {
            AssertRejected(InvalidOutcome, ("outcome", outcome));
        }

        [Fact]
        public void Parse_WithSeveralInvalidParameters_ReportsTheFirstOne()
        {
            AssertRejected(InvalidSince, ("limit", "0"), ("outcome", "nope"), ("since", "nope"));
            AssertRejected(InvalidLimit, ("outcome", "nope"), ("limit", "0"));
        }

        private static FailureQuery Parse(params (string Key, string Value)[] parameters)
        {
            var query = FailureQueryParser.Parse(Collection(parameters), out var error);

            Assert.Null(error);
            Assert.NotNull(query);
            return query!;
        }

        private static void AssertRejected(string expectedError, params (string Key, string Value)[] parameters)
        {
            var query = FailureQueryParser.Parse(Collection(parameters), out var error);

            Assert.Null(query);
            Assert.Equal(expectedError, error);
        }

        private static NameValueCollection Collection(params (string Key, string Value)[] parameters)
        {
            var collection = new NameValueCollection();
            foreach (var (key, value) in parameters)
                collection.Add(key, value);
            return collection;
        }
    }
}
