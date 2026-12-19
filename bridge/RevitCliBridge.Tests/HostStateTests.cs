using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Host;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DialogTrackerTests
    {
        private static WindowSighting Window(long hwnd, string cls, string title, params string[] buttons) =>
            new(hwnd, cls, title, "text of " + title, buttons);

        [Fact]
        public void OnEvent_StartsADialogFromTheEvent_BeforeAnyWindowExists()
        {
            var tracker = new DialogTracker();

            var dialog = tracker.OnEvent("TaskDialog_1", "Overwrite the file?", "doc_save");

            Assert.Equal("event", dialog!.Source);
            Assert.Equal("TaskDialog_1", dialog.DialogId);
            Assert.Equal("Overwrite the file?", dialog.Text);
            Assert.Equal("doc_save", dialog.InCommand);
            Assert.Equal(0, dialog.Hwnd);
        }

        [Fact]
        public void OnProbe_EnrichesTheEventDialogWithHandleTextAndButtons()
        {
            var tracker = new DialogTracker();
            tracker.OnEvent("TaskDialog_1", "Overwrite?", null);

            var dialog = tracker.OnProbe(new[] { Window(77, "#32770", "Revit 2019", "Yes", "No") }, null);

            Assert.Same(tracker.Current, dialog);
            Assert.Equal(77, dialog!.Hwnd);
            Assert.Equal("Revit 2019", dialog.Title);
            Assert.Equal(new[] { "Yes", "No" }, dialog.Buttons);
            Assert.Equal("event", dialog.Source);
        }

        [Fact]
        public void OnProbe_SkipsExcludedWindows_AndTakesTheFirstRealDialog()
        {
            var tracker = new DialogTracker((cls, title) => title.Contains("Progress") || title.StartsWith("Revit CLI Bridge"));

            var dialog = tracker.OnProbe(new[]
            {
                Window(1, "HwndWrapper", "Exporting... Progress 50%"),
                Window(2, "HwndWrapper", "Revit CLI Bridge"),
                Window(3, "#32770", "Revit", "OK")
            }, null);

            Assert.Equal(3, dialog!.Hwnd);
        }

        [Fact]
        public void OnProbe_KeepsAnUnseenDialogForOneTick_ThenClearsIt()
        {
            var tracker = new DialogTracker();
            tracker.OnProbe(new[] { Window(3, "#32770", "Revit", "OK") }, null);

            Assert.NotNull(tracker.OnProbe(Array.Empty<WindowSighting>(), null));
            Assert.Null(tracker.OnProbe(Array.Empty<WindowSighting>(), null));
        }

        [Fact]
        public void OnProbe_ANewWindowReplacesTheOldDialog()
        {
            var tracker = new DialogTracker();
            tracker.OnProbe(new[] { Window(3, "#32770", "First", "OK") }, null);

            var dialog = tracker.OnProbe(new[] { Window(4, "#32720", "Second", "OK") }, null);

            Assert.Equal(4, dialog!.Hwnd);
            Assert.Equal("Second", dialog.Title);
        }

        [Fact]
        public void OnProbe_AnEventOnlyDialogSurvivesElevenEmptyTicks_NotTwelve()
        {
            var tracker = new DialogTracker();
            tracker.OnEvent("TaskDialog_1", "Overwrite?", null);

            for (int i = 0; i < 11; i++)
                Assert.NotNull(tracker.OnProbe(Array.Empty<WindowSighting>(), null));
            Assert.Null(tracker.OnProbe(Array.Empty<WindowSighting>(), null));
        }

        [Fact]
        public void OnProbe_TheProbeTextReplacesTheEventText_OnlyWhenItHasOne()
        {
            var tracker = new DialogTracker();
            tracker.OnEvent("TaskDialog_1", "Overwrite?", null);

            var dialog = tracker.OnProbe(new[] { new WindowSighting(9, "#32770", "Revit", "", Array.Empty<string>()) }, null);
            Assert.Equal("Overwrite?", dialog!.Text);

            dialog = tracker.OnProbe(new[] { new WindowSighting(9, "#32770", "Revit", "Read from the window", Array.Empty<string>()) }, null);
            Assert.Equal("Read from the window", dialog!.Text);
        }

        [Theory]
        [InlineData("Delete", true)]
        [InlineData("Yes, overwrite it", true)]
        [InlineData("Discard Changes", true)]
        [InlineData("OK", false)]
        [InlineData("Cancel", false)]
        [InlineData("", false)]
        public void IsDestructive_ReadsTheCaption(string caption, bool expected)
        {
            Assert.Equal(expected, DialogTracker.IsDestructive(caption));
        }

        [Fact]
        public void OnProbe_MarksADialogWithADestructiveButton()
        {
            var tracker = new DialogTracker();

            var dialog = tracker.OnProbe(new[] { Window(3, "#32770", "Revit", "OK", "Delete") }, null);

            Assert.True(dialog!.Destructive);
        }
    }

    public sealed class HostStateTrackerTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

        private static HostState Tick(HostStateTracker t, HostUiState expect, DialogInfo? dialog = null,
            string? active = null, long pumpMs = 0, int hangMs = 60_000, int offsetSeconds = 0)
        {
            var state = t.Compose(dialog, active, 2, pumpMs, hangMs, "inst-1", T0.AddSeconds(offsetSeconds));
            Assert.Equal(expect, state.UiState);
            return state;
        }

        [Fact]
        public void Compose_Idle_WithNoTaskAndNoDialog()
        {
            var state = Tick(new HostStateTracker(), HostUiState.Idle);
            Assert.Equal(2, state.QueueDepth);
            Assert.Equal("inst-1", state.BridgeInstanceId);
            Assert.Equal(T0, state.Since);
        }

        [Fact]
        public void Compose_Running_WithATaskAndAPumpingUi()
        {
            Tick(new HostStateTracker(), HostUiState.Running, active: "t1", pumpMs: 40);
        }

        [Fact]
        public void Compose_WaitingForUser_WinsOverRunningAndUnresponsive()
        {
            var dialog = new DialogInfo { Title = "Revit" };
            Tick(new HostStateTracker(), HostUiState.WaitingForUser, dialog, active: "t1", pumpMs: 999_999);
        }

        [Fact]
        public void Compose_Unresponsive_OnlyWithATaskNoDialogAndASilentPump()
        {
            var tracker = new HostStateTracker();
            Tick(tracker, HostUiState.Running, active: "t1", pumpMs: 59_999);
            Tick(tracker, HostUiState.Unresponsive, active: "t1", pumpMs: 60_000);
            Tick(tracker, HostUiState.Idle, active: null, pumpMs: 60_000);
        }

        [Fact]
        public void Compose_Since_MovesOnlyWhenTheStateChanges()
        {
            var tracker = new HostStateTracker();
            var a = Tick(tracker, HostUiState.Idle, offsetSeconds: 0);
            var b = Tick(tracker, HostUiState.Idle, offsetSeconds: 10);
            var c = Tick(tracker, HostUiState.Running, active: "t1", offsetSeconds: 20);
            var d = Tick(tracker, HostUiState.Running, active: "t1", offsetSeconds: 30);

            Assert.Equal(a.Since, b.Since);
            Assert.Equal(T0.AddSeconds(20), c.Since);
            Assert.Equal(c.Since, d.Since);
        }

        [Fact]
        public void Compose_WaitingForUser_ForATaskParkedOnAPersonWithoutADialog()
        {
            var tracker = new HostStateTracker();
            var parked = tracker.Compose(null, "t1", 0, 40, 60_000, "inst-1", T0, taskWaiting: true);

            Assert.Equal(HostUiState.WaitingForUser, parked.UiState);
            Assert.Null(parked.Dialog);
            Assert.Equal("t1", parked.ActiveTask);
            var resumed = tracker.Compose(null, "t1", 0, 40, 60_000, "inst-1", T0.AddSeconds(5));
            Assert.Equal(HostUiState.Running, resumed.UiState);
            Assert.Equal(T0.AddSeconds(5), resumed.Since);
        }

        [Fact]
        public void Compose_RespectsTheHangThresholdItIsGiven()
        {
            var tracker = new HostStateTracker();
            Tick(tracker, HostUiState.Running, active: "t1", pumpMs: 5_000, hangMs: 10_000);
            Tick(tracker, HostUiState.Unresponsive, active: "t1", pumpMs: 5_000, hangMs: 5_000);
        }

        [Theory]
        [InlineData(HostUiState.Idle, "idle")]
        [InlineData(HostUiState.Running, "running")]
        [InlineData(HostUiState.WaitingForUser, "waiting_for_user")]
        [InlineData(HostUiState.Unresponsive, "unresponsive")]
        public void ToWire_MatchesTheClientContract(HostUiState state, string wire)
        {
            Assert.Equal(wire, HostStateTracker.ToWire(state));
        }

        [Fact]
        public void ToPayload_WritesEveryKeyWithTheWireNames()
        {
            var state = new HostState
            {
                UiState = HostUiState.WaitingForUser,
                ActiveTask = "t1",
                QueueDepth = 2,
                Dialog = new DialogInfo { DialogId = "TaskDialog_1", Title = "Revit", Buttons = new[] { "Delete" }, Destructive = true, InCommand = "t1" },
                LastPumpMs = 42,
                BridgeInstanceId = "inst-1",
                Since = T0
            };

            var payload = HostStateTracker.ToPayload(state);

            Assert.Equal("waiting_for_user", payload["ui_state"]);
            Assert.Equal("t1", payload["active_task"]);
            Assert.Equal(2, payload["queue_depth"]);
            Assert.Equal(42L, payload["last_pump_ms"]);
            Assert.Equal("inst-1", payload["bridge_instance_id"]);
            Assert.Equal(T0.ToString("o"), payload["since"]);
            var dialog = Assert.IsType<Dictionary<string, object?>>(payload["dialog"]);
            Assert.Equal("probe", dialog["source"]);
            Assert.Equal("TaskDialog_1", dialog["dialog_id"]);
            Assert.Equal(0L, dialog["hwnd"]);
            Assert.Equal("Revit", dialog["title"]);
            Assert.Equal(new[] { "Delete" }, dialog["buttons"]);
            Assert.Equal(true, dialog["destructive"]);
            Assert.Equal("t1", dialog["in_command"]);
        }

        [Fact]
        public void ToPayload_KeepsTheKeysAPersonOrDialogIsMissingFrom()
        {
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(HostStateTracker.ToPayload(new HostState()));

            Assert.Contains("\"active_task\":null", json);
            Assert.Contains("\"dialog\":null", json);
            Assert.Contains("\"ui_state\":\"idle\"", json);
        }
    }
}
