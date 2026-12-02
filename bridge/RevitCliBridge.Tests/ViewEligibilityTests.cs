using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using RevitCliBridge;
using RevitCliBridge.Abstractions;
using ViewEligibilityGen;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class ViewEligibilityTests
    {
        private static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "ViewCapability");
        private static readonly PolicySet Policies = PolicySet.Load(Path.Combine(DataDir, "view-policies.json"));
        private static readonly string[] Matrices = Directory.GetFiles(DataDir, "view-capability-*.json").OrderBy(p => p, StringComparer.Ordinal).ToArray();
        private static readonly DecisionTable Table = DecisionTableBuilder.Build(Matrices.Select(Matrix.Load).ToList(), Policies);

        public static IEnumerable<object[]> AllPoliciesData() => Enum.GetValues(typeof(ViewPolicy)).Cast<ViewPolicy>().Select(p => new object[] { p });

        private static ViewFacts Facts(string type, bool template = false, bool perspective = false, bool sheet = false, bool printable = true, bool locked = false) =>
            new ViewFacts(type, template, printable, sheet, perspective, locked);

        private static CommandDef SchemaEntryFor(DecisionTable table, string policy)
        {
            return new CommandDef
            {
                Name = Policies.Policies.Single(p => p.Name == policy).Commands[0],
                EligibleViewTypes = table.ViewTypes.Where(v => table.Decide(policy, v, false, false, false) == Decision.None).ToArray()
            };
        }

        public class Generated
        {
            [Fact]
            public void CommittedOutput_IsExactlyWhatTheGeneratorEmits()
            {
                var committed = File.ReadAllText(Path.Combine(DataDir, "ViewEligibility.cs"));
                Assert.Equal(Emitter.Emit(Table, Policies), committed);
            }

            [Fact]
            public void DeclaredStrictness_HoldsAcrossTheWholeFactsDomain()
            {
                Assert.Empty(Table.StrictnessViolations);
            }

            [Fact]
            public void Matrices_ArePresent()
            {
                Assert.Contains(Matrices, m => Path.GetFileName(m).Contains("2019"));
                Assert.Equal(Table.Versions, ViewEligibility.MeasuredVersions);
            }

            [Fact]
            public void FlippingOneMatrixRow_ChangesTheSchemaEtag()
            {
                var flippedMatrix = Matrix.Load(Matrices[0]);
                foreach (var cell in flippedMatrix.Cells.Where(c => c.Op == "TextNote.Create" && c.ViewType == "ThreeD" && !c.IsTemplate))
                {
                    cell.Outcome = "throws";
                    cell.ExceptionType = "InvalidOperationException";
                }
                var flipped = DecisionTableBuilder.Build(new[] { flippedMatrix }, Policies);

                Assert.Equal(Decision.None, Table.Decide("TextNote", "ThreeD", false, false, false));
                Assert.Equal(Decision.Throws, flipped.Decide("TextNote", "ThreeD", false, false, false));

                var before = SchemaHash.Compute(JsonConvert.SerializeObject(SchemaEntryFor(Table, "TextNote")));
                var after = SchemaHash.Compute(JsonConvert.SerializeObject(SchemaEntryFor(flipped, "TextNote")));
                Assert.NotEqual(before, after);
                Assert.Equal(before, SchemaHash.Compute(JsonConvert.SerializeObject(SchemaEntryFor(DecisionTableBuilder.Build(Matrices.Select(Matrix.Load).ToList(), Policies), "TextNote"))));
            }
        }

        public class Exhaustive
        {
            public static IEnumerable<object[]> AllFacts()
            {
                foreach (var policy in Enum.GetValues(typeof(ViewPolicy)).Cast<ViewPolicy>())
                    foreach (var type in Table.ViewTypes)
                        foreach (var template in new[] { false, true })
                            foreach (var perspective in new[] { false, true })
                                foreach (var locked in new[] { false, true })
                                    foreach (var sheet in new[] { false, true })
                                        foreach (var printable in new[] { false, true })
                                            yield return new object[] { policy, type, template, perspective, locked, sheet, printable };
            }

            [Theory]
            [MemberData(nameof(AllFacts))]
            public void EveryCombination_DecidesWithinTheKnownKinds(ViewPolicy policy, string type, bool template, bool perspective, bool locked, bool sheet, bool printable)
            {
                var result = ViewEligibility.Evaluate(policy, Facts(type, template, perspective, sheet, printable, locked));
                Assert.True(Enum.IsDefined(typeof(ViewRejection), result));
                Assert.Equal(Table.Decide(policy.ToString(), type, template, perspective, locked), (Decision)result);
            }

            [Theory]
            [MemberData(nameof(AllPoliciesData), MemberType = typeof(ViewEligibilityTests))]
            public void Templates_AreRejectedByEveryPolicyForEveryViewType(ViewPolicy policy)
            {
                foreach (var type in Table.ViewTypes)
                    foreach (var perspective in new[] { false, true })
                        Assert.Equal(ViewRejection.Template, ViewEligibility.Evaluate(policy, Facts(type, template: true, perspective: perspective)));
            }

            [Theory]
            [MemberData(nameof(AllPoliciesData), MemberType = typeof(ViewEligibilityTests))]
            public void UnmeasuredViewTypes_FailClosed(ViewPolicy policy)
            {
                var measured = Matrices.SelectMany(p => Matrix.Load(p).Cells).Select(c => c.ViewType).Distinct().ToHashSet();
                var unmeasured = Table.ViewTypes.Where(t => !measured.Contains(t)).ToList();
                Assert.NotEmpty(unmeasured);
                foreach (var type in unmeasured)
                    Assert.Equal(ViewRejection.UnsupportedViewType, ViewEligibility.Evaluate(policy, Facts(type)));
                Assert.Equal(ViewRejection.UnsupportedViewType, ViewEligibility.Evaluate(policy, Facts("NotAViewType")));
            }

            [Theory]
            [MemberData(nameof(AllPoliciesData), MemberType = typeof(ViewEligibilityTests))]
            public void EveryPolicy_OpensWithATemplateRow_AndClosesWithACatchAll(ViewPolicy policy)
            {
                var rows = ViewEligibility.PolicyRows(policy);
                Assert.True(rows[0].IsTemplate);
                Assert.Null(rows[0].ViewTypes);
                Assert.Equal(ViewRejection.Template, rows[0].Rejection);
                var last = rows[rows.Count - 1];
                Assert.False(last.IsTemplate);
                Assert.Null(last.ViewTypes);
                Assert.Null(last.IsPerspective);
                Assert.Equal(ViewRejection.UnsupportedViewType, last.Rejection);
            }

            [Theory]
            [MemberData(nameof(AllPoliciesData), MemberType = typeof(ViewEligibilityTests))]
            public void ViewTypes_AreListedOncePerModifierCombination_SoTheFirstHitIsTheOnlyHit(ViewPolicy policy)
            {
                var rows = ViewEligibility.PolicyRows(policy).Where(r => !r.IsTemplate).ToList();
                foreach (var type in Table.ViewTypes)
                    foreach (var perspective in new[] { false, true })
                        foreach (var locked in new[] { false, true })
                        {
                            var matching = rows.Count(r => r.ViewTypes is not null && r.ViewTypes.Contains(type)
                                && (!r.IsPerspective.HasValue || r.IsPerspective.Value == perspective)
                                && (!r.IsLocked.HasValue || r.IsLocked.Value == locked));
                            Assert.InRange(matching, 0, 1);
                        }
            }
        }

        public class AgainstTheMatrix
        {
            public static IEnumerable<object[]> MeasuredCells()
            {
                foreach (var path in Matrices)
                {
                    var matrix = Matrix.Load(path);
                    foreach (var cell in matrix.Cells.Where(c => c.ViewType != "*"))
                    {
                        var policies = Policies.Policies.Where(p => p.Ops.Contains(cell.Op)).Select(p => (ViewPolicy)Enum.Parse(typeof(ViewPolicy), p.Name)).ToList();
                        if (policies.Count == 1)
                            yield return new object[] { path, cell, policies[0] };
                    }
                }
            }

            [Theory]
            [MemberData(nameof(MeasuredCells))]
            public void AcceptedVariant_IsAccepted_RejectedVariant_IsNotSilentlyAccepted(string path, MatrixCell cell, ViewPolicy policy)
            {
                var matrix = Matrix.Load(path);
                var perspective = cell.ViewType == "ThreeD" && cell.IsPerspective == true;
                var locked = cell.ViewType == "ThreeD" && cell.IsLocked == true;
                var result = ViewEligibility.Evaluate(policy, Facts(cell.ViewType, cell.IsTemplate, perspective, cell.ViewType == "DrawingSheet", locked: locked));
                if (cell.IsTemplate)
                {
                    Assert.Equal(ViewRejection.Template, result);
                    return;
                }

                bool SameVariant(MatrixCell c) =>
                    c.ViewType == cell.ViewType && !c.IsTemplate
                    && (c.ViewType != "ThreeD" || ((c.IsPerspective == true) == perspective && (c.IsLocked == true) == locked));

                var operations = Policies.Policies.Single(p => p.Name == policy.ToString()).Ops;
                var everyOperationAccepts = operations.All(op => matrix.Cells.Any(c => c.Op == op && SameVariant(c) && DecisionTableBuilder.Classify(c) == "ok"));
                if (everyOperationAccepts)
                    Assert.True(result == ViewRejection.None, $"{policy} {cell.ViewType} {cell.ViewName} was accepted by Revit but the table says {result}");
                else if (cell.Outcome is "throws" or "crash" && !matrix.Cells.Any(c => c.Op == cell.Op && SameVariant(c) && DecisionTableBuilder.Classify(c) == "ok"))
                    Assert.True(result != ViewRejection.None, $"{policy} {cell.ViewType} {cell.ViewName} threw {cell.ExceptionType} but the table accepts it");
            }

            [Fact]
            public void MultiOperationPolicy_AcceptsOnlyWhatEveryOperationAccepts()
            {
                var snapshot = Policies.Policies.Single(p => p.Name == "ElementSnapshot");
                var cells = Matrices.SelectMany(p => Matrix.Load(p).Cells).Where(c => snapshot.Ops.Contains(c.Op) && !c.IsTemplate && c.ViewType != "*").ToList();
                foreach (var group in cells.GroupBy(c => c.ViewType))
                {
                    var perOp = group.GroupBy(c => c.Op).ToDictionary(g => g.Key, g => g.Any(c => DecisionTableBuilder.Classify(c) == "ok") && !g.Any(c => c.Outcome == "crash"));
                    var expected = perOp.Values.All(ok => ok) ? ViewRejection.None : ViewRejection.Throws;
                    if (group.Key == "DrawingSheet") expected = ViewRejection.Product;
                    Assert.Equal(expected, ViewEligibility.Evaluate(ViewPolicy.ElementSnapshot, Facts(group.Key)));
                }
                Assert.Contains(ViewEligibility.PolicyRows(ViewPolicy.ElementSnapshot), r => r.Rejection == ViewRejection.Product && r.ViewTypes!.SequenceEqual(new[] { "DrawingSheet" }));
            }

            [Fact]
            public void ExportThatDidNotRenderTheTargetView_IsNeverTreatedAsSuccess()
            {
                foreach (var cell in Matrices.SelectMany(p => Matrix.Load(p).Cells).Where(c => c.Op == "ExportImage" && c.ViewWasActive == false))
                {
                    var policy = ViewPolicy.ExportImage;
                    var perspective = cell.ViewType == "ThreeD" && cell.IsPerspective == true;
                    var locked = cell.ViewType == "ThreeD" && cell.IsLocked == true;
                    Assert.NotEqual(ViewRejection.None, ViewEligibility.Evaluate(policy, Facts(cell.ViewType, cell.IsTemplate, perspective, locked: locked)));
                }
            }

            [Fact]
            public void SpotDimensionsOnThreeDTemplates_IsTheOnlyCrash_AndIsCoveredByTheTemplateRule()
            {
                var crashes = Matrices.SelectMany(p => Matrix.Load(p).Cells).Where(c => c.Outcome == "crash").ToList();
                Assert.Equal(4, crashes.Count);
                Assert.All(crashes, c =>
                {
                    Assert.Equal("ThreeD", c.ViewType);
                    Assert.True(c.IsTemplate);
                    Assert.Contains(c.Op, new[] { "NewSpotElevation", "NewSpotCoordinate" });
                    Assert.Equal("AccessViolationException", c.ExceptionType);
                });
            }

            [Fact]
            public void CanViewBeDuplicated_AgreesWithDuplicateInEveryCell()
            {
                foreach (var cell in Matrices.SelectMany(p => Matrix.Load(p).Cells).Where(c => c.Op == "View.Duplicate"))
                {
                    if (cell.ViewName is null or "*" || cell.Notes.Contains("skipped")) continue;
                    Assert.Equal(cell.Outcome == "ok", cell.PredicateCanDuplicate);
                }
            }
        }

        public class Strictness
        {
            public static IEnumerable<object[]> Relations() => Policies.Strictness.Select(r => new object[] { (ViewPolicy)Enum.Parse(typeof(ViewPolicy), r.Stricter), (ViewPolicy)Enum.Parse(typeof(ViewPolicy), r.Weaker) });

            [Theory]
            [MemberData(nameof(Relations))]
            public void AStricterPolicy_NeverAcceptsWhatTheWeakerRejects(ViewPolicy stricter, ViewPolicy weaker)
            {
                foreach (var type in Table.ViewTypes)
                    foreach (var template in new[] { false, true })
                        foreach (var perspective in new[] { false, true })
                            foreach (var locked in new[] { false, true })
                            {
                                var s = ViewEligibility.Evaluate(stricter, Facts(type, template, perspective, locked: locked));
                                var w = ViewEligibility.Evaluate(weaker, Facts(type, template, perspective, locked: locked));
                            if (s == ViewRejection.None)
                                Assert.Equal(ViewRejection.None, w);
                        }
            }

            [Fact]
            public void SpotElevationAcceptsElevation_ButSpotCoordinateDoesNot()
            {
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.SpotElevation, Facts("Elevation")));
                Assert.Equal(ViewRejection.Throws, ViewEligibility.Evaluate(ViewPolicy.SpotCoordinate, Facts("Elevation")));
            }

            [Fact]
            public void ModifierRows_AreDerivedFromTheMatrix_NotHandWritten()
            {
                Assert.Equal(ViewRejection.Throws, ViewEligibility.Evaluate(ViewPolicy.TextNote, Facts("ThreeD", perspective: true)));
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.TextNote, Facts("ThreeD")));
                Assert.Equal(ViewRejection.Throws, ViewEligibility.Evaluate(ViewPolicy.RoomTag, Facts("ThreeD")));
                Assert.Equal(ViewRejection.None, ViewEligibility.Evaluate(ViewPolicy.RoomTag, Facts("ThreeD", locked: true)));
                Assert.Equal(ViewRejection.UnsupportedViewType, ViewEligibility.Evaluate(ViewPolicy.RoomTag, Facts("ThreeD", perspective: true, locked: true)));
                foreach (var policy in Enum.GetValues(typeof(ViewPolicy)).Cast<ViewPolicy>().Where(p => p != ViewPolicy.TextNote && p != ViewPolicy.RoomTag))
                    Assert.Equal(ViewEligibility.Evaluate(policy, Facts("ThreeD")), ViewEligibility.Evaluate(policy, Facts("ThreeD", perspective: true)));
            }
        }

        public class FailClosed
        {
            [Fact]
            public void UnknownPolicy_Throws()
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => ViewEligibility.Evaluate((ViewPolicy)999, Facts("FloorPlan")));
            }

            [Fact]
            public void NullFacts_Throws()
            {
                Assert.Throws<ArgumentNullException>(() => ViewEligibility.Evaluate(ViewPolicy.TextNote, null!));
            }

            [Theory]
            [MemberData(nameof(AllPoliciesData), MemberType = typeof(ViewEligibilityTests))]
            public void EligibleViewTypes_AreExactlyTheAcceptedRows(ViewPolicy policy)
            {
                var eligible = ViewEligibility.EligibleViewTypes(policy);
                var expected = Table.ViewTypes.Where(t => ViewEligibility.Evaluate(policy, Facts(t)) == ViewRejection.None).ToList();
                Assert.Equal(expected, eligible);
                Assert.DoesNotContain("Legend", eligible);
            }

            [Theory]
            [MemberData(nameof(AllPoliciesData), MemberType = typeof(ViewEligibilityTests))]
            public void SchemaEntry_CarriesTheGeneratedEligibleViewTypes(ViewPolicy policy)
            {
                var entry = SchemaEntryFor(Table, policy.ToString());
                Assert.Equal(ViewEligibility.EligibleViewTypes(policy), entry.EligibleViewTypes);
                Assert.Contains("\"eligible_view_types\":[\"FloorPlan\"", JsonConvert.SerializeObject(entry));
            }
        }
    }
}
