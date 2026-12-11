using RevitCliBridge.Abstractions;
using System;
using System.Linq;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class ViewEligibilityTests
    {
        private static readonly string[] RevitViewTypes =
        {
            "FloorPlan", "CeilingPlan", "AreaPlan", "EngineeringPlan", "Section", "Elevation",
            "Detail", "DraftingView", "ThreeD", "DrawingSheet", "Schedule", "Legend",
            "Rendering", "Walkthrough", "ColumnSchedule", "PanelSchedule", "PresureLossReport",
            "LoadsReport", "CostReport", "Report"
        };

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

            [Fact]
            public void TemplateMessage_NamesTheTemplate()
            {
                var msg = ViewEligibility.TemplateMessage(9599);
                Assert.Contains("9599", msg);
                Assert.Contains("template", msg);
                Assert.DoesNotContain("not found", msg);
            }
        }

        public class Ambiguity
        {
            [Fact]
            public void AmbiguousNameMessage_NamesViewAndCandidates()
            {
                var msg = ViewEligibility.AmbiguousNameMessage("Level 1",
                    new[] { "312 Level 1 (FloorPlan)", "960621 Level 1 (ThreeD)", "99 Level 1 (Section)" });
                Assert.Contains("Level 1", msg);
                Assert.Contains("312 Level 1 (FloorPlan)", msg);
                Assert.Contains("960621 Level 1 (ThreeD)", msg);
                Assert.Contains("99 Level 1 (Section)", msg);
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

        public class EligibleViewTypes
        {
            [Fact]
            public void AnyPrintableView_IsEveryViewType()
            {
                Assert.Equal(RevitViewTypes, ViewEligibility.EligibleViewTypes(ViewPolicy.AnyPrintableView, RevitViewTypes));
            }

            [Fact]
            public void Annotation2DWithSheet_KeepsSheets_Drops3D()
            {
                var eligible = ViewEligibility.EligibleViewTypes(ViewPolicy.Annotation2DWithSheet, RevitViewTypes);
                Assert.Contains("FloorPlan", eligible);
                Assert.Contains("DrawingSheet", eligible);
                Assert.DoesNotContain("ThreeD", eligible);
            }

            [Fact]
            public void Annotation2D_DropsSheetsAnd3D()
            {
                var eligible = ViewEligibility.EligibleViewTypes(ViewPolicy.Annotation2D, RevitViewTypes);
                Assert.Contains("FloorPlan", eligible);
                Assert.DoesNotContain("DrawingSheet", eligible);
                Assert.DoesNotContain("ThreeD", eligible);
            }

            [Fact]
            public void SpotDimensionView_Keeps3D_DropsSheets()
            {
                var eligible = ViewEligibility.EligibleViewTypes(ViewPolicy.SpotDimensionView, RevitViewTypes);
                Assert.Contains("ThreeD", eligible);
                Assert.Contains("FloorPlan", eligible);
                Assert.DoesNotContain("DrawingSheet", eligible);
            }

            [Fact]
            public void AnyPrintableView_AdmitsEveryPrintableType()
            {
                Assert.Equal(RevitViewTypes, ViewEligibility.EligibleViewTypes(ViewPolicy.AnyPrintableView, RevitViewTypes));
            }

            [Theory]
            [InlineData(ViewPolicy.Annotation2D)]
            [InlineData(ViewPolicy.Annotation2DWithSheet)]
            [InlineData(ViewPolicy.SpotDimensionView)]
            public void ConstrainedPolicies_ListOnlyMeasuredTypes(ViewPolicy policy)
            {
                var eligible = ViewEligibility.EligibleViewTypes(policy, RevitViewTypes);
                Assert.DoesNotContain("Schedule", eligible);
                Assert.DoesNotContain("Legend", eligible);
                Assert.DoesNotContain("Rendering", eligible);
                Assert.DoesNotContain("Walkthrough", eligible);
                Assert.DoesNotContain("Report", eligible);
            }

            [Theory]
            [InlineData(ViewPolicy.Annotation2D, new[] { "FloorPlan", "Section", "Detail" })]
            [InlineData(ViewPolicy.Annotation2DWithSheet, new[] { "FloorPlan", "DrawingSheet" })]
            [InlineData(ViewPolicy.SpotDimensionView, new[] { "FloorPlan", "ThreeD" })]
            public void ConstrainedPolicies_KeepMeasuredTypes(ViewPolicy policy, string[] keep)
            {
                var eligible = ViewEligibility.EligibleViewTypes(policy, RevitViewTypes);
                Assert.Equal(keep, keep.Where(k => eligible.Contains(k)).ToArray());
            }
        }

        public class RejectionKind
        {
            [Fact]
            public void UnknownPolicy_Throws()
            {
                Assert.ThrowsAny<ArgumentOutOfRangeException>(() =>
                    ViewEligibility.Evaluate((ViewPolicy)99, Facts()));
            }

            [Fact]
            public void Spot_Perspective_IsCrash()
            {
                Assert.Equal(ViewRejectionKind.Crash, ViewEligibility.KindOf(ViewPolicy.SpotDimensionView, ViewRejection.Perspective));
            }

            [Fact]
            public void Spot_Sheet_IsThrows()
            {
                Assert.Equal(ViewRejectionKind.Throws, ViewEligibility.KindOf(ViewPolicy.SpotDimensionView, ViewRejection.Sheet));
            }

            [Theory]
            [InlineData(ViewPolicy.SpotDimensionView, ViewRejection.NotPrintable)]
            [InlineData(ViewPolicy.Annotation2D, ViewRejection.Sheet)]
            [InlineData(ViewPolicy.Annotation2D, ViewRejection.ThreeD)]
            [InlineData(ViewPolicy.Annotation2DWithSheet, ViewRejection.ThreeD)]
            [InlineData(ViewPolicy.AnyPrintableView, ViewRejection.NotPrintable)]
            public void EverythingElse_IsProduct(ViewPolicy policy, ViewRejection rejection)
            {
                Assert.Equal(ViewRejectionKind.Product, ViewEligibility.KindOf(policy, rejection));
            }
        }
    }
}
