using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for CommandResponse factory methods and JSON serialization.
    /// These cover the public contract used by every command handler
    /// to format success/error payloads.
    /// </summary>
    public class CommandResponseTests
    {
        [Fact]
        public void Success_SetsStatusAndMessage()
        {
            var resp = CommandResponse.Success("task-1", new { count = 3 });
            Assert.Equal("task-1", resp.TaskId);
            Assert.Equal("success", resp.Status);
            Assert.Equal("Success", resp.Message);
            Assert.NotNull(resp.Data);
        }

        [Fact]
        public void Error_SetsErrorStatusAndDetails()
        {
            var resp = CommandResponse.Error("task-2", "boom", "stack");
            Assert.Equal("task-2", resp.TaskId);
            Assert.Equal("error", resp.Status);
            Assert.Equal("boom", resp.Message);
            Assert.Equal("stack", resp.ErrorDetails);
        }

        [Fact]
        public void ToJson_IncludesTaskIdAndStatus()
        {
            var resp = CommandResponse.Success("task-3", null, "ok");
            var json = resp.ToJson();
            Assert.Contains("\"task_id\":\"task-3\"", json);
            Assert.Contains("\"status\":\"success\"", json);
            Assert.Contains("\"message\":\"ok\"", json);
        }

        [Fact]
        public void ToJson_OmitsNullDataAndErrorDetails()
        {
            var resp = CommandResponse.Success("task-4", null);
            var json = resp.ToJson();
            Assert.DoesNotContain("\"data\"", json);
            Assert.DoesNotContain("\"error_details\"", json);
        }

        [Fact]
        public void Success_WithCustomMessage_PropagatesMessage()
        {
            var resp = CommandResponse.Success("t", new { x = 1 }, "Done");
            Assert.Equal("Done", resp.Message);
        }

        [Fact]
        public void Success_WithNullTaskId_AllowsNullAndSerializesAsNull()
        {
            var resp = CommandResponse.Success(null!, null);
            var json = resp.ToJson();
            Assert.Contains("\"task_id\":null", json);
        }

        [Fact]
        public void Error_WithoutErrorDetails_LeavesErrorDetailsNull()
        {
            var resp = CommandResponse.Error("t", "fail");
            Assert.Null(resp.ErrorDetails);
            Assert.Null(resp.Data);
        }

        [Fact]
        public void Error_WithEmptyMessage_PreservesEmptyString()
        {
            var resp = CommandResponse.Error("t", "");
            Assert.Equal("", resp.Message);
            Assert.Equal("error", resp.Status);
        }

        [Fact]
        public void ToJson_ErrorIncludesErrorDetails_WhenNonNull()
        {
            var resp = CommandResponse.Error("t", "fail", "trace@1");
            var json = resp.ToJson();
            Assert.Contains("\"error_details\":\"trace@1\"", json);
            Assert.DoesNotContain("\"data\"", json);
        }

        [Fact]
        public void ToJson_SerializesComplexDataPayload()
        {
            var resp = CommandResponse.Success("t", new
            {
                items = new[] { 1, 2, 3 },
                meta = new { total = 10, page = 1 }
            });
            var json = resp.ToJson();
            Assert.Contains("\"data\":", json);
            Assert.Contains("\"items\":[1,2,3]", json);
            Assert.Contains("\"meta\":", json);
            Assert.Contains("\"total\":10", json);
            Assert.Contains("\"page\":1", json);
        }

        [Fact]
        public void ToJson_ProducesStableKeyOrdering()
        {
            var resp = CommandResponse.Success("t", new { x = 1 }, "m");
            var json = resp.ToJson();

            int idxTaskId = json.IndexOf("\"task_id\"");
            int idxStatus = json.IndexOf("\"status\"");
            int idxMessage = json.IndexOf("\"message\"");
            int idxData = json.IndexOf("\"data\"");

            Assert.True(idxTaskId < idxStatus, "task_id must precede status");
            Assert.True(idxStatus < idxMessage, "status must precede message");
            Assert.True(idxMessage < idxData, "message must precede data");
        }

        [Fact]
        public void ToJson_OmitsResolvedFailures_WhenNull()
        {
            var resp = CommandResponse.Success("t", new { x = 1 });
            var json = resp.ToJson();
            Assert.DoesNotContain("\"resolved_failures\"", json);
        }

        [Fact]
        public void ToJson_IncludesResolvedFailures_WhenSet_WithStableData()
        {
            var data = new[] { 1, 2 };
            var resp = CommandResponse.Success("t", data, "ok", new[] { "joined geometry" });
            var json = resp.ToJson();

            Assert.Contains("\"resolved_failures\":[\"joined geometry\"]", json);
            Assert.Contains("\"data\":[1,2]", json);
        }

        [Fact]
        public void SuccessWithResolvedFailures_EmptyList_IsPlainSuccess()
        {
            var resp = CommandResponse.SuccessWithResolvedFailures("t", new { x = 1 }, "Created 2 walls.", new List<string>());
            Assert.Equal("Created 2 walls.", resp.Message);
            Assert.Null(resp.ResolvedFailures);
            Assert.DoesNotContain("\"resolved_failures\"", resp.ToJson());
        }

        [Fact]
        public void SuccessWithResolvedFailures_WithFailures_ComposesMessageAndKeepsData()
        {
            var data = new[] { 1, 2 };
            var resp = CommandResponse.SuccessWithResolvedFailures("t", data, "Created 2 walls.",
                new List<string> { "joined geometry" });

            Assert.Equal("Created 2 walls. Revit auto-resolved 1 error(s), see resolved_failures.", resp.Message);
            Assert.NotNull(resp.ResolvedFailures);
            var json = resp.ToJson();
            Assert.Contains("\"resolved_failures\":[\"joined geometry\"]", json);
            Assert.Contains("\"data\":[1,2]", json);
        }

        [Fact]
        public void ToJson_RoundTripsThroughDeserialization()
        {
            var original = CommandResponse.Error("t-rt", "fail", "details-here");
            var json = original.ToJson();
            var deserialized = Newtonsoft.Json.JsonConvert.DeserializeObject<CommandResponse>(json);

            Assert.NotNull(deserialized);
            Assert.Equal("t-rt", deserialized!.TaskId);
            Assert.Equal("error", deserialized.Status);
            Assert.Equal("fail", deserialized.Message);
            Assert.Equal("details-here", deserialized.ErrorDetails);
        }

        [Theory]
        [InlineData(@"\\fs01\bid\tower\model.rvt", "model.rvt")]
        [InlineData("/home/ada/tower/model.rvt", "model.rvt")]
        [InlineData("file:///C:/Users/ada/tower/model.rvt", "model.rvt")]
        [InlineData(@"C:\\Users\\ada\\tower\\model.rvt", "model.rvt")]
        [InlineData(@"C:\Users\Ada Lovelace\tower model.rvt", "tower model.rvt")]
        public void Error_RedactsPaths_InErrorDetails(string details, string expected)
        {
            var resp = CommandResponse.Error("t", "fail", details);
            Assert.Equal(expected, resp.ErrorDetails);
        }

        [Fact]
        public void Error_RedactsPaths_InMessage_KeepsFrameLine()
        {
            var resp = CommandResponse.Error("t",
                "Failed to open document: could not open 'C:\\Users\\ada\\tower\\model.rvt'.",
                "Autodesk.Revit.Exceptions.InvalidOperationException: attempt\r\n   in D:\\src\\bridge\\DocOpenHandler.cs:line 99");

            Assert.EndsWith("'model.rvt'.", resp.Message);
            Assert.EndsWith("in DocOpenHandler.cs:line 99", resp.ErrorDetails);
            Assert.DoesNotContain("ada", resp.ToJson());
        }

        [Fact]
        public void Error_RedactsEscapedPath_KeepsJsonEscapes()
        {
            var details = "{\"failed_message\":\"C# compilation failed:\\nLine 14: ; expected\",\"path\":\"D:\\\\a\\\\b.rvt\"}";
            var resp = CommandResponse.Error("t", "fail", details);

            Assert.Equal("{\"failed_message\":\"C# compilation failed:\\nLine 14: ; expected\",\"path\":\"b.rvt\"}",
                resp.ErrorDetails);
        }

        [Fact]
        public void ViewRejected_RedactsPaths_InMessage()
        {
            var rejection = new ViewRejectionInfo(ViewRejectionKind.Product, ViewRejection.Template,
                ViewPolicy.AnyPrintableView, new[] { "FloorPlan" });
            var resp = CommandResponse.ViewRejected("t",
                "View guard threw while reading 'C:\\Users\\ada\\tower\\model.rvt'.", rejection);

            Assert.Equal("View guard threw while reading 'model.rvt'.", resp.Message);
            Assert.DoesNotContain("ada", resp.ToJson());
            Assert.Same(rejection, resp.Rejection);
        }

        [Fact]
        public void DocumentMismatched_SetsStatusAndKeepsPathsVerbatim()
        {
            var resp = CommandResponse.DocumentMismatched("t", "A.rvt", "B", @"C:\M\B.rvt");
            var json = JObject.Parse(resp.ToJson());

            Assert.Equal("error", (string?)json["status"]);
            var mismatch = json["document_mismatch"];
            Assert.NotNull(mismatch);
            Assert.Equal("A.rvt", (string?)mismatch!["expected"]);
            Assert.Equal("B", (string?)mismatch["actual_title"]);
            Assert.Equal(@"C:\M\B.rvt", (string?)mismatch["actual_path"]);
            Assert.Contains("Pass the title or path from document_info.", (string?)json["message"]);
            Assert.Contains(@"C:\M\B.rvt", resp.Message);

            var noDoc = CommandResponse.DocumentMismatched("t2", "A.rvt", null, null);
            Assert.Contains("no document is open", noDoc.Message);
            var bare = JObject.Parse(noDoc.ToJson());
            Assert.Equal("A.rvt", (string?)bare["document_mismatch"]?["expected"]);
            Assert.Null((string?)bare["document_mismatch"]?["actual_title"]);
            Assert.Null(bare["document_mismatch"]?["actual_path"]);
        }

        [Fact]
        public void MarkDryRun_SetsTheKeyOnSuccessDataAndKeepsEveryOtherField()
        {
            var json = CommandResponse.Success("t", new
            {
                element_id = 7,
                dry_run = false,
                nested = new { count = 2 }
            }, "ok").ToJson();

            var marked = JObject.Parse(CommandResponse.MarkDryRun(json));

            Assert.Equal("success", (string?)marked["status"]);
            Assert.Equal("ok", (string?)marked["message"]);
            Assert.Equal(7, (int)marked["data"]!["element_id"]!);
            Assert.Equal(2, (int)marked["data"]!["nested"]!["count"]!);
            Assert.True((bool)marked["data"]!["dry_run"]!);
        }

        [Fact]
        public void MarkDryRun_AddsDataToASuccessThatCarriesNone()
        {
            var marked = JObject.Parse(CommandResponse.MarkDryRun(CommandResponse.Success("t", null, "ok").ToJson()));

            Assert.Equal("ok", (string?)marked["message"]);
            Assert.True((bool)marked["data"]!["dry_run"]!);
            Assert.Single(marked["data"]!);
        }

        [Fact]
        public void MarkDryRun_ReplacesAnExplicitNullDataWithTheKey()
        {
            var json = "{\"task_id\":\"t\",\"status\":\"success\",\"message\":\"ok\",\"data\":null}";

            var marked = JObject.Parse(CommandResponse.MarkDryRun(json));

            Assert.True((bool)marked["data"]!["dry_run"]!);
            Assert.Single(marked["data"]!);
        }

        [Fact]
        public void MarkDryRun_LeavesAnErrorResponseUnchanged()
        {
            var json = CommandResponse.Error("t", "boom").ToJson();

            Assert.Equal(json, CommandResponse.MarkDryRun(json));
        }

        [Theory]
        [InlineData("\"text\"")]
        [InlineData("[1,2]")]
        [InlineData("42")]
        public void MarkDryRun_LeavesDataThatIsNotAnObjectUnchanged(string data)
        {
            var json = "{\"task_id\":\"t\",\"status\":\"success\",\"message\":\"ok\",\"data\":" + data + "}";

            Assert.Equal(json, CommandResponse.MarkDryRun(json));
        }

        [Fact]
        public void MarkDryRun_ReturnsTextThatIsNotJsonUnchanged()
        {
            Assert.Equal("not json", CommandResponse.MarkDryRun("not json"));
        }

        [Fact]
        public void IsError_IsTrueForEveryErrorFactory()
        {
            var rejection = new ViewRejectionInfo(ViewRejectionKind.Product, ViewRejection.Template,
                ViewPolicy.AnyPrintableView, new[] { "FloorPlan" });

            Assert.True(CommandResponse.IsError(CommandResponse.Error("t", "boom").ToJson()));
            Assert.True(CommandResponse.IsError(CommandResponse.ViewRejected("t", "refused", rejection).ToJson()));
            Assert.True(CommandResponse.IsError(CommandResponse.DocumentMismatched("t", "A.rvt", "B", null).ToJson()));
        }

        [Fact]
        public void IsError_IsFalseForSuccessWhateverDataHolds()
        {
            var json = CommandResponse.Success("t", new { status = "error", message = "boom" }).ToJson();

            Assert.False(CommandResponse.IsError(json));
            Assert.False(CommandResponse.IsError(CommandResponse.Success("t", null, "ok").ToJson()));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[{\"status\":\"error\"}]")]
        [InlineData("42")]
        public void IsError_IsFalseForTextThatIsNotAJsonObject(string? json)
        {
            Assert.False(CommandResponse.IsError(json));
        }

        [Fact]
        public void MessageOf_ReturnsTheMessageOfEveryErrorFactory()
        {
            var rejection = new ViewRejectionInfo(ViewRejectionKind.Product, ViewRejection.Template,
                ViewPolicy.AnyPrintableView, new[] { "FloorPlan" });

            Assert.Equal("boom", CommandResponse.MessageOf(CommandResponse.Error("t", "boom").ToJson()));
            Assert.Equal("refused", CommandResponse.MessageOf(CommandResponse.ViewRejected("t", "refused", rejection).ToJson()));
            Assert.Equal("Document mismatch: expected 'A.rvt', but no document is open.",
                CommandResponse.MessageOf(CommandResponse.DocumentMismatched("t", "A.rvt", null, null).ToJson()));
        }

        [Fact]
        public void MessageOf_ReturnsTheTopLevelMessageOfASuccessWhateverDataHolds()
        {
            var json = CommandResponse.Success("t", new { message = "inner" }, "ok").ToJson();

            Assert.Equal("ok", CommandResponse.MessageOf(json));
        }

        [Theory]
        [InlineData(@"{""task_id"":""t"",""status"":""error""}")]
        [InlineData(@"{""task_id"":""t"",""status"":""error"",""message"":null}")]
        public void MessageOf_IsNullWhenTheResponseNamesNoMessage(string json)
        {
            Assert.Null(CommandResponse.MessageOf(json));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[{\"message\":\"boom\"}]")]
        [InlineData("42")]
        public void MessageOf_IsNullForTextThatIsNotAJsonObject(string json)
        {
            Assert.Null(CommandResponse.MessageOf(json));
        }

        [Fact]
        public void WithResolvedFailures_AddsTheFieldAndTheSuffixToASuccess()
        {
            var json = CommandResponse.Success("t", new { count = 2 }, "Created.").ToJson();

            var marked = JObject.Parse(CommandResponse.WithResolvedFailures(json, new List<string> { "Overlapping", "Short" }));

            Assert.Equal("success", (string?)marked["status"]);
            Assert.Equal("Created. Revit auto-resolved 2 error(s), see resolved_failures.", (string?)marked["message"]);
            Assert.True(JToken.DeepEquals(new JArray("Overlapping", "Short"), marked["resolved_failures"]));
            Assert.Equal(2, (int)marked["data"]!["count"]!);
        }

        [Fact]
        public void WithResolvedFailures_MatchesSuccessWithResolvedFailures()
        {
            var failures = new List<string> { "Overlapping" };

            var rewritten = JObject.Parse(CommandResponse.WithResolvedFailures(
                CommandResponse.Success("t", new { n = 1 }, "Done.").ToJson(), failures));
            var built = JObject.Parse(CommandResponse.SuccessWithResolvedFailures("t", new { n = 1 }, "Done.", failures).ToJson());

            Assert.True(JToken.DeepEquals(built, rewritten));
        }

        [Fact]
        public void WithResolvedFailures_OnASuccessWithoutAMessage_UsesTheSuffixAlone()
        {
            var marked = JObject.Parse(CommandResponse.WithResolvedFailures(
                "{\"task_id\":\"t\",\"status\":\"success\"}", new List<string> { "Overlapping" }));

            Assert.Equal("Revit auto-resolved 1 error(s), see resolved_failures.", (string?)marked["message"]);
        }

        [Fact]
        public void WithResolvedFailures_LeavesAResponseThatNamesItsFailuresUnchanged()
        {
            var json = CommandResponse.SuccessWithResolvedFailures("t", null, "Done.", new List<string> { "first" }).ToJson();

            Assert.Equal(json, CommandResponse.WithResolvedFailures(json, new List<string> { "second" }));
        }

        [Fact]
        public void WithResolvedFailures_LeavesAnErrorResponseUnchanged()
        {
            var json = CommandResponse.Error("t", "boom").ToJson();

            Assert.Equal(json, CommandResponse.WithResolvedFailures(json, new List<string> { "resolved" }));
        }

        [Fact]
        public void WithResolvedFailures_WithNothingToAdd_ReturnsTheInputUnchanged()
        {
            var json = CommandResponse.Success("t", null, "ok").ToJson();

            Assert.Equal(json, CommandResponse.WithResolvedFailures(json, null));
            Assert.Equal(json, CommandResponse.WithResolvedFailures(json, new List<string>()));
            Assert.Equal("not json", CommandResponse.WithResolvedFailures("not json", new List<string> { "resolved" }));
        }

        [Fact]
        public void RolledBackByPolicy_ListsEachTextOnceAndCountsThem()
        {
            var resp = CommandResponse.RolledBackByPolicy("t", new List<string> { "Room Not Enclosed", "Overlapping", "Room Not Enclosed" });

            Assert.Equal("error", resp.Status);
            Assert.Equal("t", resp.TaskId);
            Assert.Equal("Rolled back by warning_policy=rollback: 2 warning(s): Room Not Enclosed | Overlapping", resp.Message);
            Assert.Null(resp.Data);
            Assert.True(CommandResponse.IsError(resp.ToJson()));
        }

        [Fact]
        public void ApplyWarningPolicy_TurnsASuccessIntoTheRollbackErrorAndKeepsTheTaskId()
        {
            var json = CommandResponse.Success("t-7", new { element_id = 123 }, "Created.").ToJson();

            var rewritten = JObject.Parse(CommandResponse.ApplyWarningPolicy(json, new List<string> { "Room Not Enclosed" }));

            Assert.Equal("error", (string?)rewritten["status"]);
            Assert.Equal("t-7", (string?)rewritten["task_id"]);
            Assert.Equal("Rolled back by warning_policy=rollback: 1 warning(s): Room Not Enclosed", (string?)rewritten["message"]);
            Assert.Null(rewritten["data"]);
            Assert.Null(rewritten["resolved_failures"]);
        }

        [Fact]
        public void ApplyWarningPolicy_LeavesAnErrorResponseUnchanged()
        {
            var json = CommandResponse.Error("t", "Transaction rolled back.").ToJson();

            Assert.Equal(json, CommandResponse.ApplyWarningPolicy(json, new List<string> { "Room Not Enclosed" }));
        }

        [Fact]
        public void ApplyWarningPolicy_WithNothingToRollBack_ReturnsTheInputUnchanged()
        {
            var json = CommandResponse.Success("t", null, "ok").ToJson();

            Assert.Equal(json, CommandResponse.ApplyWarningPolicy(json, null));
            Assert.Equal(json, CommandResponse.ApplyWarningPolicy(json, new List<string>()));
            Assert.Equal("not json", CommandResponse.ApplyWarningPolicy("not json", new List<string> { "Room Not Enclosed" }));
        }

        [Fact]
        public void RolledBackByPolicy_CarriesOutcomeRolledBack()
        {
            var response = CommandResponse.RolledBackByPolicy("t", new List<string> { "Room Not Enclosed" });

            Assert.Equal(CommandResponse.OutcomeRolledBack, response.Outcome);
            Assert.Equal(CommandResponse.OutcomeRolledBack, CommandResponse.OutcomeOf(response.ToJson()));
        }

        [Fact]
        public void ApplyWarningPolicy_ResultCarriesOutcomeRolledBack()
        {
            var rewritten = CommandResponse.ApplyWarningPolicy(
                "{\"task_id\":\"t\",\"status\":\"success\",\"message\":\"ok\"}", new List<string> { "Room Not Enclosed" });

            Assert.Equal(CommandResponse.OutcomeRolledBack, CommandResponse.OutcomeOf(rewritten));
        }

        [Fact]
        public void OutcomeOf_ReturnsNullWhenAbsentOrNotJson()
        {
            Assert.Null(CommandResponse.OutcomeOf("{\"task_id\":\"t\",\"status\":\"error\",\"message\":\"x\"}"));
            Assert.Null(CommandResponse.OutcomeOf("not json"));
        }

        [Fact]
        public void DocumentMismatched_CarriesOutcomeNotStarted()
        {
            Assert.Equal(CommandResponse.OutcomeNotStarted,
                CommandResponse.DocumentMismatched("t", "rac_basic", "other", "p").Outcome);
        }
    }
}
