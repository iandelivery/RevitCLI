using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RevitCliBridge.Host;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DialogScreenshotTests
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47 };

        private sealed class Held
        {
            public int Entered;
            public readonly ManualResetEventSlim Release = new(false);

            public byte[]? Capture(long hwnd)
            {
                Interlocked.Increment(ref Entered);
                Release.Wait(TimeSpan.FromSeconds(30));
                return Png;
            }
        }

        [Fact]
        public async Task CapturePngAsync_CallersThatArriveWhileACaptureIsPending_ShareThatCapture()
        {
            var held = new Held();
            var sut = new DialogScreenshot(held.Capture);
            using var start = new ManualResetEventSlim(false);
            using var atTheGate = new CountdownEvent(8);

            var callers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                start.Wait(TimeSpan.FromSeconds(10));
                var pending = sut.CapturePngAsync(11);
                atTheGate.Signal();
                return await pending;
            })).ToArray();

            start.Set();
            Assert.True(atTheGate.Wait(TimeSpan.FromSeconds(10)));
            held.Release.Set();

            var pngs = await Task.WhenAll(callers);
            Assert.All(pngs, png => Assert.Same(Png, png));
            Assert.Equal(1, Volatile.Read(ref held.Entered));
        }

        [Fact]
        public async Task CapturePngAsync_ACaptureThatOutlastsTheTimeout_AnswersNull_WithoutAnotherCapture()
        {
            var held = new Held();
            var sut = new DialogScreenshot(held.Capture);

            var first = sut.CapturePngAsync(11);
            var second = sut.CapturePngAsync(11);

            Assert.Null(await first);
            Assert.Null(await second);
            Assert.Equal(1, Volatile.Read(ref held.Entered));
            held.Release.Set();
        }

        [Fact]
        public async Task CapturePngAsync_AfterACaptureIsDone_TheNextCallCapturesAgain()
        {
            int calls = 0;
            var sut = new DialogScreenshot(_ => new[] { (byte)Interlocked.Increment(ref calls) });

            Assert.Equal(new byte[] { 1 }, await sut.CapturePngAsync(11));
            Assert.Equal(new byte[] { 2 }, await sut.CapturePngAsync(11));
        }

        [Fact]
        public async Task CapturePngAsync_AFaultedCapture_SurfacesItsException_AndTheNextCallCapturesAgain()
        {
            int calls = 0;
            var boom = new InvalidOperationException("PrintWindow failed");
            var sut = new DialogScreenshot(_ => Interlocked.Increment(ref calls) == 1 ? throw boom : Png);

            Assert.Same(boom, await Assert.ThrowsAsync<InvalidOperationException>(() => sut.CapturePngAsync(11)));
            Assert.Same(Png, await sut.CapturePngAsync(11));
        }
    }
}
