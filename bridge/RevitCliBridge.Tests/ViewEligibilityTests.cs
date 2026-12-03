using RevitCliBridge.Abstractions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class ViewEligibilityTests
    {
        private static ViewFacts Facts(string type = "FloorPlan", bool template = false, bool printable = true, bool sheet = false, bool persp = false) =>
            new ViewFacts(type, template, printable, sheet, persp);

        public class Template
        {
            [Theory]
            [InlineData(ViewPolicy.AnyPrintableView)]
            [InlineData(ViewPolicy.Annotation2DWithSheet)]
            [InlineData(ViewPolicy.SpotDimensionView)]
            public void EveryPolicy_RejectsTemplates(ViewPolicy policy)
            {
                Assert.Equal(ViewRejection.Template, ViewEligibility.Evaluate(policy, Facts(template: true, printable: false)));
            }
        }

        public class Annotation2D
        {
            [Fact]
            public void Plan_IsEligible()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.Annotation2D, Facts()));
            }

            [Fact]
            public void Sheet_IsRejected()
            {
                Assert.Equal(ViewRejection.Sheet, ViewEligibility.Evaluate(ViewPolicy.Annotation2D, Facts("DrawingSheet", sheet: true)));
            }

            [Theory]
            [InlineData(false)]
            [InlineData(true)]
            public void ThreeD_IsRejected_OrthoAndPerspective(bool persp)
            {
                Assert.Equal(ViewRejection.ThreeD, ViewEligibility.Evaluate(ViewPolicy.Annotation2D, Facts("ThreeD", persp: persp)));
            }

            [Fact]
            public void Schedule_IsRejectedAsNotPrintable()
            {
                Assert.Equal(ViewRejection.NotPrintable, ViewEligibility.Evaluate(ViewPolicy.Annotation2D, Facts("Schedule", printable: false)));
            }
        }

        public class Annotation2DWithSheet
        {
            [Fact]
            public void Plan_IsEligible()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.Annotation2DWithSheet, Facts()));
            }

            [Fact]
            public void Sheet_IsEligible()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.Annotation2DWithSheet, Facts("DrawingSheet", sheet: true)));
            }

            [Theory]
            [InlineData(false)]
            [InlineData(true)]
            public void ThreeD_IsRejected_OrthoAndPerspective(bool persp)
            {
                Assert.Equal(ViewRejection.ThreeD, ViewEligibility.Evaluate(ViewPolicy.Annotation2DWithSheet, Facts("ThreeD", persp: persp)));
            }

            [Fact]
            public void Schedule_IsRejectedAsNotPrintable()
            {
                Assert.Equal(ViewRejection.NotPrintable, ViewEligibility.Evaluate(ViewPolicy.Annotation2DWithSheet, Facts("Schedule", printable: false)));
            }
        }

        public class SpotDimensionView
        {
            [Fact]
            public void Ortho3D_IsEligible()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.SpotDimensionView, Facts("ThreeD")));
            }

            [Fact]
            public void Perspective_IsRejected()
            {
                Assert.Equal(ViewRejection.Perspective, ViewEligibility.Evaluate(ViewPolicy.SpotDimensionView, Facts("ThreeD", persp: true)));
            }

            [Fact]
            public void Sheet_IsRejected()
            {
                Assert.Equal(ViewRejection.Sheet, ViewEligibility.Evaluate(ViewPolicy.SpotDimensionView, Facts("DrawingSheet", sheet: true)));
            }

            [Fact]
            public void Schedule_IsRejectedAsNotPrintable()
            {
                Assert.Equal(ViewRejection.NotPrintable, ViewEligibility.Evaluate(ViewPolicy.SpotDimensionView, Facts("Schedule", printable: false)));
            }
        }

        public class AnyPrintableView
        {
            [Fact]
            public void Sheet_IsEligible()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.AnyPrintableView, Facts("DrawingSheet", sheet: true)));
            }

            [Fact]
            public void Perspective3D_IsEligible()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.AnyPrintableView, Facts("ThreeD", persp: true)));
            }

            [Fact]
            public void Schedule_IsRejectedAsNotPrintable()
            {
                Assert.Equal(ViewRejection.NotPrintable, ViewEligibility.Evaluate(ViewPolicy.AnyPrintableView, Facts("Schedule", printable: false)));
            }
        }
    }
}
