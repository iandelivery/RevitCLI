using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Dialogs;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DialogButtonTableTests
    {
        [Theory]
        [InlineData("Close", 8)]
        [InlineData("&Close", 8)]
        [InlineData("ok", 1)]
        [InlineData("Cancel", 2)]
        [InlineData("Yes", 6)]
        [InlineData("No", 7)]
        [InlineData("try again", 10)]
        [InlineData("commandlink2", 1002)]
        [InlineData("1002", 1002)]
        public void TryCode_ReadsCaptionsAcceleratorsLinksAndCodes(string button, int expected)
        {
            Assert.True(DialogButtonTable.TryCode(button, out int code));
            Assert.Equal(expected, code);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("maybe")]
        [InlineData("0")]
        [InlineData("-1")]
        public void TryCode_RefusesUnknownButtons(string? button)
        {
            Assert.False(DialogButtonTable.TryCode(button, out _));
        }

        [Fact]
        public void RequestError_AcceptsAValidRequest()
        {
            var answers = new Dictionary<string, string> { ["P4_Links"] = "close", ["TaskDialog_Walls"] = "1002" };

            Assert.Null(DialogButtonTable.RequestError(answers, 0));
            Assert.Null(DialogButtonTable.RequestError(null, null));
            Assert.Null(DialogButtonTable.RequestError(null, 30));
        }

        [Fact]
        public void RequestError_NamesTheRefusedValue()
        {
            Assert.Contains("dialog_wait_seconds", DialogButtonTable.RequestError(null, -1));
            Assert.Contains("unknown button 'maybe'", DialogButtonTable.RequestError(new Dictionary<string, string> { ["x"] = "maybe" }, null));
            Assert.Contains("empty dialog key", DialogButtonTable.RequestError(new Dictionary<string, string> { [" "] = "ok" }, null));
        }

        [Theory]
        [InlineData(1, "ok")]
        [InlineData(8, "close")]
        [InlineData(1002, "commandlink2")]
        [InlineData(10, "tryagain")]
        public void CaptionOf_NamesTheFirstCommonCaptionOfACode(int code, string caption)
        {
            Assert.Equal(caption, DialogButtonTable.CaptionOf(code));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-8)]
        [InlineData(1005)]
        [InlineData(99)]
        public void CaptionOf_HasNoCaptionForACodeTheTableDoesNotName(int code)
        {
            Assert.Null(DialogButtonTable.CaptionOf(code));
        }
    }

    public sealed class DialogDenyListTests
    {
        [Theory]
        [InlineData("TaskDialog_Save", null)]
        [InlineData(null, "Overwrite the file?")]
        [InlineData(null, "Discard your changes?")]
        [InlineData("TaskDialog_DataFile", "")]
        public void IsDenied_TheDataSaveDiscardOverwriteFamily(string? id, string? message)
        {
            Assert.True(DialogDenyList.IsDenied(id, message));
        }

        [Theory]
        [InlineData("TaskDialog_ModifyElements", "Keep going?")]
        [InlineData("", "")]
        [InlineData(null, null)]
        public void IsDenied_NothingElse(string? id, string? message)
        {
            Assert.False(DialogDenyList.IsDenied(id, message));
        }
    }

    public sealed class DialogRulesTests
    {
        [Fact]
        public void Load_KeepsValidRules_AndDropsTheOnesWithAnUnknownButton()
        {
            var path = Path.Combine(Path.GetTempPath(), "dialog_rules_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, "[{\"dialog\":\"TaskDialog_Walls\",\"button\":\"ok\"},{\"dialog\":\"Keep going\",\"button\":\"maybe\"},{\"dialog\":\" \",\"button\":\"ok\"}]");
                var rules = DialogRules.Load(path);
                Assert.Single(rules.Rules);
                Assert.Equal("TaskDialog_Walls", rules.Rules[0].Dialog);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Load_AMissingOrBrokenFile_YieldsNoRules()
        {
            Assert.Empty(DialogRules.Load(null).Rules);
            Assert.Empty(DialogRules.Load(Path.Combine(Path.GetTempPath(), "no_such_rules_" + Guid.NewGuid().ToString("N") + ".json")).Rules);

            var path = Path.Combine(Path.GetTempPath(), "dialog_rules_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, "{ not json");
                Assert.Empty(DialogRules.Load(path).Rules);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void Find_MatchesTheIdExactly_AndTheMessageAsAFragment()
        {
            var rules = new DialogRules(new List<DialogRule> { new("TaskDialog_Walls", "ok"), new("keep going", "no") });

            Assert.Equal("ok", rules.Find("taskdialog_walls", null)!.Button);
            Assert.Equal("no", rules.Find("", "Do you want to Keep Going?")!.Button);
            Assert.Null(rules.Find("TaskDialog_Other", "Something else"));
        }
    }

    public sealed class DialogLadderTests
    {
        private static readonly DialogRules Rules = new(new List<DialogRule>
        {
            new("TaskDialog_Walls", "ok"),
            new("Keep going", "yes"),
            new("Delete them", "Delete"),
        });

        private static DialogLadder Ladder(DialogRules? rules = null, int defaultHold = 15) =>
            new(() => rules ?? Rules, () => TimeSpan.FromSeconds(defaultHold));

        private static List<DialogRule> Declared(params (string Dialog, string Button)[] answers) =>
            answers.Select(a => new DialogRule(a.Dialog, a.Button)).ToList();

        [Fact]
        public void Resolve_TheDenyListWinsOverARuleAndADeclaredAnswer()
        {
            var decision = Ladder().Resolve("TaskDialog_Save", "Save the project?", Declared(("TaskDialog_Save", "yes")), null, false);

            Assert.Equal(LadderAction.Deny, decision.Action);
            Assert.Equal("deny", decision.Source);
        }

        [Fact]
        public void Resolve_ARuleAnswers_ByIdOrByMessage()
        {
            var byId = Ladder().Resolve("TaskDialog_Walls", null, null, null, false);
            Assert.Equal(LadderAction.Answer, byId.Action);
            Assert.Equal(1, byId.Code);
            Assert.Equal("rule", byId.Source);

            var byText = Ladder().Resolve("", "Do you want to keep going?", null, null, false);
            Assert.Equal(LadderAction.Answer, byText.Action);
            Assert.Equal(6, byText.Code);
        }

        [Fact]
        public void Resolve_ADestructiveRuleIsNeverAnswered_AndFallsToTheHold()
        {
            var decision = Ladder().Resolve("", "Delete them all?", null, null, false);

            Assert.Equal(LadderAction.Hold, decision.Action);
            Assert.Equal(TimeSpan.FromSeconds(15), decision.Hold);
        }

        [Fact]
        public void Resolve_ADeclaredAnswerWinsOverTheHold_AndADestructiveOneDoesNot()
        {
            var answered = Ladder().Resolve("", "Pick one", Declared(("Pick", "commandlink2")), null, false);
            Assert.Equal(LadderAction.Answer, answered.Action);
            Assert.Equal(1002, answered.Code);
            Assert.Equal("declared", answered.Source);

            var destructive = Ladder().Resolve("", "Remove the walls", Declared(("Remove", "Delete")), null, false);
            Assert.Equal(LadderAction.Hold, destructive.Action);
        }

        [Fact]
        public void Resolve_TheHoldUsesTheRequestedLength_ThenTheDefault_AndZeroHoldsNothing()
        {
            Assert.Equal(TimeSpan.FromSeconds(5), Ladder().Resolve("", "Anything?", null, TimeSpan.FromSeconds(5), false).Hold);
            Assert.Equal(TimeSpan.FromSeconds(15), Ladder().Resolve("", "Anything?", null, null, false).Hold);
            Assert.Equal(LadderAction.Native, Ladder().Resolve("", "Anything?", null, TimeSpan.Zero, false).Action);
            Assert.Equal(LadderAction.Native, Ladder(defaultHold: 0).Resolve("", "Anything?", null, null, false).Action);
        }

        [Fact]
        public void Resolve_ANestedDialogGetsTheDenyListAndTheRulesOnly()
        {
            var rule = Ladder().Resolve("", "Keep going?", null, null, true);
            Assert.Equal(LadderAction.Answer, rule.Action);

            var declared = Ladder().Resolve("", "Pick one", Declared(("Pick", "ok")), TimeSpan.FromSeconds(5), true);
            Assert.Equal(LadderAction.Native, declared.Action);

            var denied = Ladder().Resolve("TaskDialog_Discard", null, null, null, true);
            Assert.Equal(LadderAction.Deny, denied.Action);
        }

        [Fact]
        public void DeclaredAnswers_MapsTheQueuedCommand_AndIsEmptyWithoutOne()
        {
            var command = new QueuedCommand { DialogAnswers = new Dictionary<string, string> { ["Pick"] = "ok" } };

            var answers = DialogLadder.DeclaredAnswers(command);

            Assert.Single(answers);
            Assert.Equal("Pick", answers[0].Dialog);
            Assert.Equal("ok", answers[0].Button);
            Assert.Empty(DialogLadder.DeclaredAnswers(new QueuedCommand()));
            Assert.Empty(DialogLadder.DeclaredAnswers(null));
        }
    }
}
