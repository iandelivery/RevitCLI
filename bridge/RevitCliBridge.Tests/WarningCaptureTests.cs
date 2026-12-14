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

            Assert.Equal(new[] { "a", "c" }, outer.Warnings);
            Assert.Equal(new[] { "b" }, inner.Warnings);
        }

        [Fact]
        public void Add_FlattensLineBreaks()
        {
            var scope = WarningCapture.Open();
            WarningCapture.Add("x\r\ny");

            Assert.Single(scope.Warnings);
            Assert.Equal("x  y", scope.Warnings.Single());
        }

        [Fact]
        public void AddResolvedError_KeepsWarningsAndErrorsApart()
        {
            var scope = WarningCapture.Open();

            WarningCapture.Add("w");
            WarningCapture.AddResolvedError("e1\r\ncontinued");
            WarningCapture.AddResolvedError("e2");

            Assert.Equal(new[] { "w" }, scope.Warnings);
            Assert.Equal(new[] { "e1  continued", "e2" }, scope.ResolvedErrors);
        }

        [Fact]
        public void NestedScope_OuterResolvedErrorsStayOuter()
        {
            var outer = WarningCapture.Open();
            WarningCapture.AddResolvedError("outer");
            var inner = WarningCapture.Open();

            WarningCapture.AddResolvedError("inner");
            WarningCapture.Restore(outer);
            WarningCapture.AddResolvedError("outer-again");

            Assert.Equal(new[] { "outer", "outer-again" }, outer.ResolvedErrors);
            Assert.Equal(new[] { "inner" }, inner.ResolvedErrors);
            Assert.Empty(inner.Warnings);
        }

        [Fact]
        public void AddRollbackFailure_KeepsItsOwnListAndFlattensLineBreaks()
        {
            var scope = WarningCapture.Open();

            WarningCapture.Add("w");
            WarningCapture.AddResolvedError("e");
            WarningCapture.AddRollbackFailure("r1\r\ncontinued");
            WarningCapture.AddRollbackFailure("r2");

            Assert.Equal(new[] { "w" }, scope.Warnings);
            Assert.Equal(new[] { "e" }, scope.ResolvedErrors);
            Assert.Equal(new[] { "r1  continued", "r2" }, scope.RollbackFailures);
        }

        [Fact]
        public void Add_WithoutAnOpenScope_IsDropped()
        {
            WarningCapture.Restore(null);

            WarningCapture.Add("w");
            WarningCapture.AddResolvedError("e");
            WarningCapture.AddRollbackFailure("r");

            Assert.Null(WarningCapture.Current);
        }
    }
}
