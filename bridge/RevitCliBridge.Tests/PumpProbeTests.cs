using System.Threading;
using RevitCliBridge.Host;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class PumpProbeTests
    {
        [Fact]
        public void TrySend_AProbeLeftUnansweredByAnotherInstance_DoesNotBlockTheNextInstance()
        {
            var stopped = new PumpProbe();
            Assert.True(stopped.TrySend());

            var restarted = new PumpProbe();

            Assert.True(restarted.TrySend());
        }

        [Fact]
        public void TrySend_OneProbeAtATime_UntilAnswered()
        {
            var probe = new PumpProbe();
            Assert.True(probe.TrySend());
            Assert.False(probe.TrySend());

            probe.Answered();

            Assert.True(probe.TrySend());
        }

        [Fact]
        public void TrySend_AfterAFailedSend_SucceedsAgain()
        {
            var probe = new PumpProbe();
            Assert.True(probe.TrySend());

            probe.SendFailed();

            Assert.True(probe.TrySend());
        }

        [Fact]
        public void SinceAnswerMs_CountsFromCreationUntilTheFirstAnswer_ThenFromTheAnswer()
        {
            var probe = new PumpProbe();
            Assert.InRange(probe.SinceAnswerMs(), 0, 60_000);
            Thread.Sleep(50);
            Assert.True(probe.SinceAnswerMs() >= 40);

            probe.Answered();

            Assert.True(probe.SinceAnswerMs() < 40);
        }
    }
}
