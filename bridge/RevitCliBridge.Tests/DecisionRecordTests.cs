using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionRecordTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        public static IEnumerable<object[]> WireNames()
        {
            yield return new object[] { DecisionKind.Dialog, "dialog" };
            yield return new object[] { DecisionKind.Destructive, "destructive" };
            yield return new object[] { DecisionKind.UnknownOutcome, "unknown_outcome" };
            yield return new object[] { DecisionKind.Review, "review" };
            yield return new object[] { DecisionState.Pending, "pending" };
            yield return new object[] { DecisionState.Decided, "decided" };
            yield return new object[] { DecisionState.Expired, "expired" };
            yield return new object[] { DecisionState.Cancelled, "cancelled" };
            yield return new object[] { DecidedBy.Human, "human" };
            yield return new object[] { DecidedBy.Rule, "rule" };
            yield return new object[] { Channel.Revit, "revit" };
            yield return new object[] { Channel.Cli, "cli" };
            yield return new object[] { Channel.Remote, "remote" };
            yield return new object[] { DecisionGrant.None, "none" };
            yield return new object[] { DecisionGrant.Once, "once" };
            yield return new object[] { DecisionGrant.Task, "task" };
            yield return new object[] { FollowUp.Accept, "accept" };
            yield return new object[] { FollowUp.Rollback, "rollback" };
            yield return new object[] { FollowUp.Retry, "retry" };
        }

        [Theory]
        [MemberData(nameof(WireNames))]
        public void ToWire_Parse_RoundTripsEveryWireName(object value, string wire)
        {
            string written = DecisionEnums.ToWire(value);
            Assert.Equal(wire, written);
            Assert.True(DecisionEnums.Parse(written, value.GetType(), out var parsed));
            Assert.Equal(value, parsed);
        }

        [Fact]
        public void Parse_OfATextThatIsNotAWireName_ReturnsFalse()
        {
            Assert.False(DecisionEnums.Parse("always", out DecisionGrant _));
            Assert.False(DecisionEnums.Parse("Pending", out DecisionState _));
            Assert.False(DecisionEnums.Parse(null, out DecidedBy _));
            Assert.False(DecisionEnums.Parse(string.Empty, out DecisionKind _));
        }

        [Fact]
        public void ToJson_FromJson_RoundTripsEveryField()
        {
            var record = new DecisionRecord
            {
                DecisionId = "d_0123456789abcdef0123456789abcdef",
                TaskId = "t1",
                RunId = "r1",
                Kind = DecisionKind.UnknownOutcome,
                Question = "Did the import finish?",
                Options = new List<DecisionOption> { new("retry", "Retry again"), new("decline", "Leave it", destructive: true) },
                State = DecisionState.Decided,
                Choice = "decline",
                Note = "the model looked wrong",
                DecidedBy = DecidedBy.Rule,
                Channel = Channel.Remote,
                Grant = DecisionGrant.Task,
                DocumentFingerprint = "fp-1",
                TokenHash = new string('a', 64),
                TokenBurned = true,
                TokenFailures = 5,
                FollowUp = FollowUp.Rollback,
                CreatedAt = T0,
                ExpiresAt = T0.AddMinutes(5),
                DecidedAt = T0.AddMinutes(1)
            };

            var back = DecisionRecord.FromJson(record.ToJson());

            Assert.Equal(record.DecisionId, back.DecisionId);
            Assert.Equal(record.TaskId, back.TaskId);
            Assert.Equal(record.RunId, back.RunId);
            Assert.Equal(DecisionKind.UnknownOutcome, back.Kind);
            Assert.Equal(record.Question, back.Question);
            Assert.Equal(new[] { "retry", "decline" }, back.Options.Select(o => o.Id));
            Assert.Equal(new[] { "Retry again", "Leave it" }, back.Options.Select(o => o.Label));
            Assert.Equal(new[] { false, true }, back.Options.Select(o => o.Destructive));
            Assert.Equal(DecisionState.Decided, back.State);
            Assert.Equal("decline", back.Choice);
            Assert.Equal("the model looked wrong", back.Note);
            Assert.Equal(DecidedBy.Rule, back.DecidedBy);
            Assert.Equal(Channel.Remote, back.Channel);
            Assert.Equal(DecisionGrant.Task, back.Grant);
            Assert.Equal("fp-1", back.DocumentFingerprint);
            Assert.Equal(record.TokenHash, back.TokenHash);
            Assert.True(back.TokenBurned);
            Assert.Equal(5, back.TokenFailures);
            Assert.Equal(FollowUp.Rollback, back.FollowUp);
            Assert.Equal(T0, back.CreatedAt);
            Assert.Equal(T0.AddMinutes(5), back.ExpiresAt);
            Assert.Equal(T0.AddMinutes(1), back.DecidedAt);
        }

        [Fact]
        public void ToJson_WritesTheSnakeCaseWireNamesInOrder()
        {
            var record = new DecisionRecord
            {
                DecisionId = "d_1",
                Kind = DecisionKind.Review,
                Question = "q",
                Options = new List<DecisionOption> { new("accept", "Accept") },
                State = DecisionState.Pending,
                DecidedBy = DecidedBy.Human,
                Channel = Channel.Cli,
                Grant = DecisionGrant.Once,
                FollowUp = FollowUp.Retry,
                CreatedAt = T0,
                ExpiresAt = T0
            };

            string json = record.ToJson();

            Assert.StartsWith("{\"decision_id\":\"d_1\",\"task_id\":null,\"run_id\":null,\"kind\":\"review\",", json);
            Assert.Contains("\"state\":\"pending\"", json);
            Assert.Contains("\"decided_by\":\"human\"", json);
            Assert.Contains("\"channel\":\"cli\"", json);
            Assert.Contains("\"grant\":\"once\"", json);
            Assert.Contains("\"follow_up\":\"retry\"", json);
            Assert.Contains("\"options\":[{\"id\":\"accept\",\"label\":\"Accept\",\"destructive\":false}]", json);
            Assert.EndsWith("\"created_at\":\"2026-12-19T10:00:00+00:00\",\"expires_at\":\"2026-12-19T10:00:00+00:00\",\"decided_at\":null}", json);
        }

        [Fact]
        public void ToJson_OfAPendingRecord_WritesEveryEmptyFieldAsNull()
        {
            string json = new DecisionRecord { DecisionId = "d_1", CreatedAt = T0, ExpiresAt = T0 }.ToJson();

            Assert.Contains("\"task_id\":null", json);
            Assert.Contains("\"choice\":null", json);
            Assert.Contains("\"note\":null", json);
            Assert.Contains("\"decided_by\":null", json);
            Assert.Contains("\"channel\":null", json);
            Assert.Contains("\"document_fingerprint\":null", json);
            Assert.Contains("\"follow_up\":null", json);
            Assert.Contains("\"decided_at\":null", json);
            Assert.Contains("\"grant\":\"none\"", json);
        }

        [Fact]
        public void FromJson_OfAnUnknownWireName_Throws()
        {
            Assert.Throws<JsonSerializationException>(() =>
                DecisionRecord.FromJson("{\"decision_id\":\"d_1\",\"kind\":\"maybe\",\"state\":\"pending\"}"));
            Assert.Throws<JsonSerializationException>(() =>
                DecisionRecord.FromJson("{\"decision_id\":\"d_1\",\"kind\":\"dialog\",\"state\":\"closed\"}"));
        }

        [Fact]
        public void FromJson_OfNull_Throws()
        {
            Assert.Throws<JsonSerializationException>(() => DecisionRecord.FromJson("null"));
        }
    }
}
