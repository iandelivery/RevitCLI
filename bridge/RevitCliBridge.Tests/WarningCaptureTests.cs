using System.Linq;
using RevitCliBridge;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class WarningCaptureTests
    {
        [Fact]
        public void NestedScope_KeepsOuterWarnings()
        {
            var outer = WarningCapture.Open();
            WarningCapture.Add("a");

            var inner = WarningCapture.Open();
            WarningCapture.Add("b");

            WarningCapture.Restore(outer);
            WarningCapture.Add("c");

            Assert.Equal(new[] { "a", "c" }, outer);
            Assert.Equal(new[] { "b" }, inner);
        }

        [Fact]
        public void Add_FlattensLineBreaks()
        {
            var list = WarningCapture.Open();
            WarningCapture.Add("x\r\ny");

            Assert.Single(list);
            Assert.Equal("x  y", list.Single());
        }
    }
}
