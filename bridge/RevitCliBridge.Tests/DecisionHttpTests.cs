using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Decisions;
using RevitCliBridge.Models;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DocumentFingerprintTests
    {
        [Fact]
        public void Of_IsTheLowercaseHexSha256_OfTitleBarPath()
        {
            var fingerprint = DocumentFingerprint.Of("Project1", @"C:\work\Project1.rvt");

            Assert.Equal(DocumentFingerprint.Length, fingerprint.Length);
            Assert.Equal(fingerprint, fingerprint.ToLowerInvariant());
            Assert.Matches("^[0-9a-f]{64}$", fingerprint);
            Assert.Equal(DocumentFingerprint.Of("Project1", @"C:\work\Project1.rvt"), fingerprint);
        }

        [Fact]
        public void Of_ChangesWithTheTitleOrThePath_SoAGrantDiesAfterSaveAs()
        {
            var before = DocumentFingerprint.Of("Project1", @"C:\work\Project1.rvt");

            Assert.NotEqual(before, DocumentFingerprint.Of("Project2", @"C:\work\Project1.rvt"));
            Assert.NotEqual(before, DocumentFingerprint.Of("Project1", @"C:\work\Project2.rvt"));
            Assert.NotEqual(DocumentFingerprint.Of(null, @"C:\a.rvt"), DocumentFingerprint.Of("", @"C:\a\b.rvt"));
            Assert.Equal(DocumentFingerprint.Of(null, null), DocumentFingerprint.Of("", ""));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("9A8E0A7C7A4D1E7F8FF1D0F6C6D3A5E3C3E4C9A5A4B8E2A7F1B3D6E0C5A9E2B4A")]
        [InlineData("9a8e0a7c7a4d1e7f8ff1d0f6c6d3a5e3c3e4c9a5a4b8e2a7f1b3d6e0c5a9e2b4g")]
        public void IsValid_RefusesEverythingBut_64LowercaseHex(string? text)
        {
            Assert.False(DocumentFingerprint.IsValid(text));
        }

        [Fact]
        public void IsValid_AcceptsTheShapeOfWrites()
        {
            Assert.True(DocumentFingerprint.IsValid(DocumentFingerprint.Of("a", "b")));
        }
    }

    public sealed class DecisionHttpTests
    {
        private static readonly DecisionOption Allow = new("allow", "Allow", true);
        private static readonly DecisionOption Decline = new("decline", "Decline");

        private static DecisionRecord Record(DecisionState state = DecisionState.Pending) => new()
        {
            DecisionId = "d_1",
            Kind = DecisionKind.Destructive,
            Question = "Overwrite?",
            Options = new() { Allow, Decline },
            State = state,
            TokenHash = "secret-hash",
            TokenFailures = 3,
            CreatedAt = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 12, 19, 12, 5, 0, TimeSpan.Zero)
        };

        [Theory]
        [InlineData(DecideOutcome.Decided, 200, "decide_failed")]
        [InlineData(DecideOutcome.Conflict, 409, "decision_conflict")]
        [InlineData(DecideOutcome.Expired, 409, "decision_expired")]
        [InlineData(DecideOutcome.Cancelled, 409, "decision_cancelled")]
        [InlineData(DecideOutcome.UnknownDecision, 404, "decision_not_found")]
        [InlineData(DecideOutcome.UnknownChoice, 400, "unknown_choice")]
        [InlineData(DecideOutcome.TokenRejected, 401, "token_rejected")]
        [InlineData(DecideOutcome.TokenBurned, 409, "token_burned")]
        [InlineData(DecideOutcome.DestructiveNeedsHuman, 403, "destructive_needs_human")]
        public void StatusAndErrorCodes_MapEveryOutcome(DecideOutcome outcome, int status, string code)
        {
            Assert.Equal(status, DecisionHttp.StatusOf(outcome));
            Assert.Equal(code, DecisionHttp.ErrorCodeOf(outcome));
        }

        [Fact]
        public void PublicPayload_KeepsEveryWireField_ButTheTokenHashAndTheFailures()
        {
            var full = JObject.Parse(Record().ToJson());
            var payload = DecisionHttp.PublicPayload(Record());

            Assert.Equal(full.Count - 2, payload.Count);
            Assert.Null(payload["token_hash"]);
            Assert.Null(payload["token_failures"]);
            Assert.Equal("d_1", payload["decision_id"]);
            Assert.Equal("destructive", payload["kind"]);
            Assert.Equal("pending", payload["state"]);
            Assert.Equal("Overwrite?", payload["question"]);
            Assert.Equal(2, ((JArray)payload["options"]!).Count);
            Assert.DoesNotContain("secret-hash", DecisionHttp.PublicJson(Record()));
        }

        [Fact]
        public void SummaryAt_CarriesTheSummary_TheTask_AndWholeSecondsElapsedAndLeft_NeverBelowZero()
        {
            var record = Record();
            record.TaskId = "t1";

            var midway = DecisionHttp.SummaryAt(record, record.CreatedAt.AddSeconds(60.9));
            var early = DecisionHttp.SummaryAt(record, record.CreatedAt.AddSeconds(-30));
            var late = DecisionHttp.SummaryAt(record, record.ExpiresAt.AddSeconds(30));

            Assert.Equal(new[] { "decision_id", "kind", "question", "options", "created_at", "expires_at", "ttl_seconds", "task_id", "elapsed_seconds", "remaining_seconds" },
                midway.Properties().Select(property => property.Name));
            Assert.Equal("t1", (string)midway["task_id"]!);
            Assert.Equal(300, (int)midway["ttl_seconds"]!);
            Assert.Equal(60, (int)midway["elapsed_seconds"]!);
            Assert.Equal(239, (int)midway["remaining_seconds"]!);
            Assert.Equal(0, (int)early["elapsed_seconds"]!);
            Assert.Equal(330, (int)early["remaining_seconds"]!);
            Assert.Equal(330, (int)late["elapsed_seconds"]!);
            Assert.Equal(0, (int)late["remaining_seconds"]!);
        }

        [Fact]
        public void ParseDecide_ReadsChoiceNoteGrantAndToken_AndLetsTheBodyTokenWin()
        {
            var (request, token, error) = DecisionHttp.ParseDecide(
                "{\"choice\":\"allow\",\"note\":\"ok\",\"grant\":\"task\",\"token\":\"from-body\"}", "from-bearer");

            Assert.Null(error);
            Assert.Equal("allow", request!.Choice);
            Assert.Equal("ok", request.Note);
            Assert.Equal("task", request.Grant);
            Assert.Equal("from-body", token);
        }

        [Fact]
        public void ParseDecide_FallsBackToTheBearer_AndToNoToken()
        {
            Assert.Equal("from-bearer", DecisionHttp.ParseDecide("{\"choice\":\"decline\"}", "from-bearer").Token);
            Assert.Null(DecisionHttp.ParseDecide("{\"choice\":\"decline\"}", null).Token);
            Assert.Null(DecisionHttp.ParseDecide("{\"choice\":\"decline\"}", "   ").Token);
        }

        [Fact]
        public void ParseDecide_DefaultsByToHumanAndChannelToCli_AndKeepsWhatIsGiven()
        {
            var plain = DecisionHttp.ParseDecide("{\"choice\":\"allow\"}", null).Request!;
            Assert.Equal("human", plain.By);
            Assert.Equal("cli", plain.Channel);
            Assert.Null(plain.Grant);

            var given = DecisionHttp.ParseDecide("{\"choice\":\"allow\",\"by\":\"rule\",\"channel\":\"remote\",\"grant\":\"once\"}", null).Request!;
            Assert.Equal("rule", given.By);
            Assert.Equal("remote", given.Channel);
            Assert.Equal("once", given.Grant);
        }

        [Fact]
        public void GrantOf_TheBodyWins_ElseTheChosenOptionGives()
        {
            var gate = new DecisionRecord
            {
                Options = new()
                {
                    new DecisionOption(DecisionGate.AllowOnce, "Allow once", true),
                    new DecisionOption(DecisionGate.AllowForTask, "Allow for this task", true),
                    new DecisionOption(DecisionGate.Decline, "Decline")
                }
            };
            var review = Record();
            var allow = new DecisionDecideRequest { Choice = "allow" };

            Assert.Equal(DecisionGrant.Task, DecisionHttp.GrantOf(new DecisionDecideRequest { Choice = DecisionGate.AllowForTask }, gate));
            Assert.Equal(DecisionGrant.Once, DecisionHttp.GrantOf(new DecisionDecideRequest { Choice = DecisionGate.AllowOnce }, gate));
            Assert.Equal(DecisionGrant.None, DecisionHttp.GrantOf(new DecisionDecideRequest { Choice = DecisionGate.Decline }, gate));
            Assert.Equal(DecisionGrant.None, DecisionHttp.GrantOf(new DecisionDecideRequest { Choice = "no_such_option" }, gate));
            Assert.Equal(DecisionGrant.None, DecisionHttp.GrantOf(allow, review));
            Assert.Equal(DecisionGrant.Task, DecisionHttp.GrantOf(new DecisionDecideRequest { Choice = DecisionGate.Decline, Grant = "task" }, gate));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{\"choice\":\" \"}")]
        [InlineData("{\"choice\":\"allow\",\"unknown\":1}")]
        [InlineData("{\"choice\":\"allow\",\"grant\":\"forever\"}")]
        [InlineData("{\"choice\":\"allow\",\"by\":\"machine\"}")]
        [InlineData("{\"choice\":\"allow\",\"channel\":\"pigeon\"}")]
        public void ParseDecide_RefusesABodyThatDoesNotNameAChoiceOrAKnownKey(string body)
        {
            var (request, token, error) = DecisionHttp.ParseDecide(body, null);

            Assert.Null(request);
            Assert.Null(token);
            Assert.NotNull(error);
        }

        [Fact]
        public void RaiseRequest_Error_NamesTheFirstProblem()
        {
            var request = new DecisionRaiseRequest { Kind = "destructive", Question = "Overwrite?", Options = new() { Allow, Decline } };
            Assert.Null(request.Error());

            request.Kind = "maybe";
            Assert.Contains("kind", request.Error());
            request.Kind = "destructive";
            request.Question = " ";
            Assert.Contains("question", request.Error());
            request.Question = "Overwrite?";
            request.Options = new List<DecisionOption>();
            Assert.Contains("options", request.Error());
            request.Options = new() { Allow, new DecisionOption("allow", "Again") };
            Assert.Contains("repeated", request.Error());
            request.Options = new() { Allow, new DecisionOption("", "Blank") };
            Assert.Contains("non-blank", request.Error());
            request.Options = new() { Allow, Decline };
            request.TtlSeconds = 0;
            Assert.Contains("ttl_seconds", request.Error());
            request.TtlSeconds = DecisionRaiseRequest.MaxTtlSeconds + 1;
            Assert.Contains("ttl_seconds", request.Error());
            request.TtlSeconds = DecisionRaiseRequest.MaxTtlSeconds;
            request.DocumentFingerprint = "ABC";
            Assert.Contains("document_fingerprint", request.Error());
            request.DocumentFingerprint = DocumentFingerprint.Of("a", "b");
            Assert.Null(request.Error());
        }

        [Fact]
        public void RaiseRequest_UnknownKey_IsRefusedByTheSerializer()
        {
            Assert.ThrowsAny<JsonException>(() =>
                JsonConvert.DeserializeObject<DecisionRaiseRequest>("{\"kind\":\"review\",\"question\":\"q\",\"options\":[{\"id\":\"a\",\"label\":\"A\"}],\"token\":\"no\"}"));
        }
    }
}
