using System;
using System.Linq;
using System.Threading;
using RevitCliBridge.Host;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class HostMonitorTests
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

        private sealed class Rig
        {
            public long Clock = 10_000;
            public HostTaskFacts Facts = new(null, 0);
            public int Threshold = 60;
            public readonly HostMonitor Monitor;

            public Rig(Func<string, string, bool>? excluded = null)
            {
                Monitor = new HostMonitor(() => throw new InvalidOperationException("the loop is not under test"),
                    () => Facts, () => Threshold, excluded, () => Clock);
            }

            public ProbeResult Modal(params WindowSighting[] windows) =>
                new() { MainWindow = 1, MainWindowEnabled = false, PumpAnswered = true, Windows = windows };

            public ProbeResult Idle(params WindowSighting[] windows) =>
                new() { MainWindow = 1, MainWindowEnabled = true, PumpAnswered = true, Windows = windows };
        }

        private static WindowSighting Dialog(long hwnd, string title) =>
            new(hwnd, "#32770", title, "the text", new[] { "OK", "Cancel" });

        [Fact]
        public void Tick_ADisabledMainWindow_MakesTheTopmostWindowTheDialog()
        {
            var rig = new Rig();
            rig.Facts = new HostTaskFacts("t1", 2);

            var state = rig.Monitor.Tick(rig.Modal(Dialog(11, "Revit"), Dialog(12, "Behind")), T0);

            Assert.Equal(HostUiState.WaitingForUser, state.UiState);
            Assert.Equal(11, state.Dialog!.Hwnd);
            Assert.Equal("Revit", state.Dialog.Title);
            Assert.Equal(new[] { "OK", "Cancel" }, state.Dialog.Buttons);
            Assert.Equal("t1", state.Dialog.InCommand);
            Assert.Equal("t1", state.ActiveTask);
            Assert.Equal(2, state.QueueDepth);
            Assert.Same(state, rig.Monitor.Snapshot);
        }

        [Fact]
        public void Tick_AnEnabledMainWindow_MakesNoWindowADialog()
        {
            var rig = new Rig();

            var state = rig.Monitor.Tick(rig.Idle(Dialog(11, "Project Browser - Building A.rvt")), T0);

            Assert.Equal(HostUiState.Idle, state.UiState);
            Assert.Null(state.Dialog);
        }

        [Fact]
        public void Tick_AModalWindowTheProbeCannotRead_StillNeedsAPerson()
        {
            var rig = new Rig();

            var state = rig.Monitor.Tick(rig.Modal(), T0);

            Assert.Equal(HostUiState.WaitingForUser, state.UiState);
            Assert.Equal(0, state.Dialog!.Hwnd);
        }

        [Fact]
        public void Tick_AProgressDialogIsNeverTheDialog()
        {
            var rig = new Rig();

            var state = rig.Monitor.Tick(rig.Modal(new WindowSighting(5, "HwndWrapper", "Exporting... Progress 50%", "", Array.Empty<string>())), T0);

            Assert.Equal(HostUiState.WaitingForUser, state.UiState);
            Assert.Equal(0, state.Dialog!.Hwnd);
            Assert.True(HostMonitor.IsNeverADialog("HwndWrapper", "Revit CLI Bridge v2019.1.11.0"));
            Assert.False(HostMonitor.IsNeverADialog("#32770", "Revit CLI Bridge - Revit"));
            Assert.False(HostMonitor.IsNeverADialog("#32770", "Revit"));
        }

        [Fact]
        public void Tick_PumpSilenceAccumulatesToUnresponsive_ThenRecovers()
        {
            var rig = new Rig();
            rig.Facts = new HostTaskFacts("t1", 0);

            var running = rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = false }, T0);
            Assert.Equal(HostUiState.Running, running.UiState);
            Assert.Equal(0, running.LastPumpMs);

            rig.Clock += 59_000;
            Assert.Equal(HostUiState.Running, rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = false }, T0).UiState);

            rig.Clock += 1_000;
            var hung = rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = false }, T0);
            Assert.Equal(HostUiState.Unresponsive, hung.UiState);
            Assert.Equal(60_000, hung.LastPumpMs);

            rig.Clock += 500;
            var back = rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = true }, T0);
            Assert.Equal(HostUiState.Running, back.UiState);
            Assert.Equal(0, back.LastPumpMs);
        }

        [Fact]
        public void Tick_NoMainWindow_IsNotEvidenceOfAnything()
        {
            var rig = new Rig();
            rig.Facts = new HostTaskFacts("t1", 0);
            rig.Clock += 500_000;

            var state = rig.Monitor.Tick(new ProbeResult { MainWindow = 0, PumpAnswered = false, MainWindowEnabled = false }, T0);

            Assert.Equal(HostUiState.Running, state.UiState);
            Assert.Null(state.Dialog);
        }

        [Fact]
        public void Tick_SilenceWithoutATask_IsIdleNotUnresponsive()
        {
            var rig = new Rig();
            rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = true }, T0);
            rig.Clock += 120_000;

            var state = rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = false }, T0);

            Assert.Equal(HostUiState.Idle, state.UiState);
            Assert.Equal(120_000, state.LastPumpMs);
        }

        [Fact]
        public void Tick_ReadsTheHangThreshold_AndFallsBackToSixtySeconds()
        {
            var rig = new Rig();
            rig.Facts = new HostTaskFacts("t1", 0);
            rig.Threshold = 5;
            rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = true }, T0);
            rig.Clock += 5_000;
            Assert.Equal(HostUiState.Unresponsive, rig.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = false }, T0).UiState);

            var other = new Rig { Threshold = 0, Facts = new HostTaskFacts("t1", 0) };
            other.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = true }, T0);
            other.Clock += 59_000;
            Assert.Equal(HostUiState.Running, other.Monitor.Tick(new ProbeResult { MainWindow = 1, PumpAnswered = false }, T0).UiState);
        }

        [Fact]
        public void OnDialogBoxShowing_HoldsTheEventDialogUntilTheWindowAppears()
        {
            var rig = new Rig();
            rig.Facts = new HostTaskFacts("t1", 0);
            rig.Monitor.OnDialogBoxShowing("TaskDialog_1", "Overwrite?");

            for (int i = 0; i < 11; i++)
                Assert.Equal(HostUiState.WaitingForUser, rig.Monitor.Tick(rig.Idle(), T0).UiState);

            var seen = rig.Monitor.Tick(rig.Modal(Dialog(11, "Revit")), T0);
            Assert.Equal(11, seen.Dialog!.Hwnd);
            Assert.Equal("TaskDialog_1", seen.Dialog.DialogId);
            Assert.Equal("the text", seen.Dialog.Text);
            Assert.Equal("event", seen.Dialog.Source);
            Assert.Equal("t1", seen.Dialog.InCommand);

            Assert.NotNull(rig.Monitor.Tick(rig.Idle(), T0).Dialog);
            Assert.Null(rig.Monitor.Tick(rig.Idle(), T0).Dialog);
        }

        [Fact]
        public void OnDialogBoxShowing_AfterElevenTicksAlone_TheEventDialogIsGoneAtTwelve()
        {
            var rig = new Rig();
            rig.Monitor.OnDialogBoxShowing("TaskDialog_1", "Overwrite?");

            for (int i = 0; i < 10; i++)
                rig.Monitor.Tick(rig.Idle(), T0);
            Assert.Equal(HostUiState.WaitingForUser, rig.Monitor.Tick(rig.Idle(), T0).UiState);
            Assert.Equal(HostUiState.Idle, rig.Monitor.Tick(rig.Idle(), T0).UiState);
        }

        [Fact]
        public void Since_MovesOnlyWhenTheUiStateChanges()
        {
            var rig = new Rig();

            var a = rig.Monitor.Tick(rig.Idle(), T0);
            var b = rig.Monitor.Tick(rig.Modal(Dialog(11, "Revit")), T0.AddSeconds(1));
            var c = rig.Monitor.Tick(rig.Modal(Dialog(11, "Revit")), T0.AddSeconds(2));
            var d = rig.Monitor.Tick(rig.Idle(), T0.AddSeconds(3));
            var e = rig.Monitor.Tick(rig.Idle(), T0.AddSeconds(4));
            var f = rig.Monitor.Tick(rig.Idle(), T0.AddSeconds(5));

            Assert.Equal(T0, a.Since);
            Assert.Equal(T0.AddSeconds(1), b.Since);
            Assert.Equal(b.Since, c.Since);
            Assert.Equal(HostUiState.WaitingForUser, d.UiState);
            Assert.Equal(b.Since, d.Since);
            Assert.Equal(HostUiState.Idle, e.UiState);
            Assert.Equal(T0.AddSeconds(4), e.Since);
            Assert.Equal(e.Since, f.Since);
        }

        [Fact]
        public void BridgeInstanceId_IsANewGuidPerMonitor()
        {
            var a = new Rig().Monitor.BridgeInstanceId;
            var b = new Rig().Monitor.BridgeInstanceId;

            Assert.NotEqual(a, b);
            Assert.Equal(32, a.Length);
            Assert.Equal(32, b.Length);
            Assert.True(Guid.TryParseExact(a, "N", out _));
        }

        [Fact]
        public void Start_Stop_PublishesSnapshots_AndEndsTheThread()
        {
            int ticks = 0;
            var monitor = new HostMonitor(() => { Interlocked.Increment(ref ticks); return new ProbeResult { MainWindow = 1 }; },
                () => new HostTaskFacts(null, 0));

            monitor.Start();
            HostState? first = null;
            for (int i = 0; i < 100 && first is null; i++)
            {
                Thread.Sleep(50);
                first = monitor.Snapshot;
            }
            Assert.NotNull(first);
            Assert.Same(monitor, HostMonitor.Current);

            monitor.Stop();

            Assert.False(monitor.IsRunning);
            Assert.Null(HostMonitor.Current);
            int after = ticks;
            Thread.Sleep(400);
            Assert.Equal(after, Volatile.Read(ref ticks));
        }
    }
}
