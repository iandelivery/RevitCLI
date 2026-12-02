using RevitCliBridge;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class TextNoteWidthTests
    {
        [Fact]
        public void ToFeet_300MmIsJustUnderOneFoot()
        {
            Assert.Equal(0.984251968503937, TextNoteWidth.ToFeet(300.0), 12);
        }

        [Fact]
        public void ToMm_OneFootIs304Point8()
        {
            Assert.Equal(304.8, TextNoteWidth.ToMm(1.0), 9);
        }

        [Fact]
        public void ToFeetToMm_RoundTrips()
        {
            Assert.Equal(2133.6, TextNoteWidth.ToMm(TextNoteWidth.ToFeet(2133.6)), 9);
        }

        [Fact]
        public void IsWithinLimits_AcceptsThePhase1Limits()
        {
            Assert.True(TextNoteWidth.IsWithinLimits(1.0, 0.001, 7.0));
            Assert.True(TextNoteWidth.IsWithinLimits(2133.6, 0.001, 7.0));
        }

        [Fact]
        public void IsWithinLimits_RejectsOutsideTheRange()
        {
            Assert.False(TextNoteWidth.IsWithinLimits(0.2, 0.001, 7.0));
            Assert.False(TextNoteWidth.IsWithinLimits(5000.0, 0.001, 7.0));
            Assert.False(TextNoteWidth.IsWithinLimits(-10.0, 0.001, 7.0));
        }
    }
}
