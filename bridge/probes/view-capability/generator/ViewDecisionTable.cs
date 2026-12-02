using System;
using System.Collections.Generic;
using System.Linq;

namespace ViewEligibilityGen
{
    public enum Decision
    {
        None,
        Template,
        UnsupportedViewType,
        Throws,
        Crash,
        Product
    }

    public sealed class DecisionRow
    {
        public string Policy = "";
        public string[]? ViewTypes;
        public bool IsTemplate;
        public bool? IsPerspective;
        public bool? IsLocked;
        public Decision Decision;
        public List<string> Evidence = new List<string>();
    }

    public sealed class DecisionTable
    {
        public string[] Versions = Array.Empty<string>();
        public string[] ViewTypes = Array.Empty<string>();
        public List<PolicyDefinition> Policies = new List<PolicyDefinition>();
        public Dictionary<string, List<DecisionRow>> Rows = new Dictionary<string, List<DecisionRow>>();
        public List<string> StrictnessViolations = new List<string>();

        public Decision Decide(string policy, string viewType, bool isTemplate, bool isPerspective, bool isLocked = false)
        {
            if (!ViewTypes.Contains(viewType)) return Decision.UnsupportedViewType;
            foreach (var row in Rows[policy])
            {
                if (row.IsTemplate != isTemplate) continue;
                if (row.IsPerspective.HasValue && row.IsPerspective.Value != isPerspective) continue;
                if (row.IsLocked.HasValue && row.IsLocked.Value != isLocked) continue;
                if (row.ViewTypes != null && !row.ViewTypes.Contains(viewType)) continue;
                return row.Decision;
            }
            return Decision.UnsupportedViewType;
        }
    }

    public static class DecisionTableBuilder
    {
        private const string ExportOp = "ExportImage";

        public static DecisionTable Build(IList<Matrix> matrices, PolicySet policies)
        {
            var table = new DecisionTable
            {
                Versions = matrices.Select(m => m.Version).OrderBy(v => v, StringComparer.Ordinal).ToArray(),
                ViewTypes = matrices.SelectMany(m => m.ViewTypes).Distinct().ToArray(),
                Policies = policies.Policies
            };
            foreach (var policy in policies.Policies)
            {
                var rows = new List<DecisionRow>();
                var templateEvidence = new List<string>();
                var byKey = new Dictionary<string, Dictionary<string, List<MatrixCell>>>();
                foreach (var matrix in matrices)
                {
                    foreach (var cell in matrix.Cells)
                    {
                        if (!policy.Ops.Contains(cell.Op) || cell.ViewType == "*") continue;
                        if (cell.IsTemplate)
                        {
                            templateEvidence.Add(Describe(matrix.Version, cell));
                            continue;
                        }
                        var key = cell.Op + "|" + VariantKey(cell.ViewType, cell.IsPerspective == true, cell.IsLocked == true);
                        if (!byKey.TryGetValue(key, out var perVersion))
                        {
                            perVersion = new Dictionary<string, List<MatrixCell>>();
                            byKey[key] = perVersion;
                        }
                        if (!perVersion.TryGetValue(matrix.Version, out var list))
                        {
                            list = new List<MatrixCell>();
                            perVersion[matrix.Version] = list;
                        }
                        list.Add(cell);
                    }
                }

                rows.Add(new DecisionRow
                {
                    Policy = policy.Name,
                    ViewTypes = null,
                    IsTemplate = true,
                    Decision = Decision.Template,
                    Evidence = templateEvidence
                });

                var perVariant = new Dictionary<string, Dictionary<string, Dictionary<string, KeyValuePair<Decision, List<string>>>>>();
                foreach (var entry in byKey.OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    var parts = entry.Key.Split('|');
                    var decision = DecideAcrossVersions(entry.Value, out var evidence);
                    var typeVariants = perVariant.TryGetValue(parts[1], out var v) ? v : (perVariant[parts[1]] = new Dictionary<string, Dictionary<string, KeyValuePair<Decision, List<string>>>>());
                    var operations = typeVariants.TryGetValue(parts[2] + "|" + parts[3], out var o) ? o : (typeVariants[parts[2] + "|" + parts[3]] = new Dictionary<string, KeyValuePair<Decision, List<string>>>());
                    operations[parts[0]] = new KeyValuePair<Decision, List<string>>(decision, evidence);
                }

                var merged = new List<DecisionRow>();
                foreach (var viewType in table.ViewTypes)
                {
                    if (!perVariant.TryGetValue(viewType, out var variants)) continue;
                    var decided = variants.ToDictionary(
                        v => v.Key,
                        v => new KeyValuePair<Decision, List<string>>(Combine(v.Value.Values.Select(x => x.Key).ToList(), policy.Ops.Length), v.Value.Values.SelectMany(x => x.Value).ToList()));
                    var perspectiveMatters = ModifierMatters(decided, 0);
                    var lockedMatters = ModifierMatters(decided, 2);
                    foreach (var group in decided.GroupBy(v => new
                             {
                                 Decision = v.Value.Key,
                                 Perspective = perspectiveMatters ? v.Key.StartsWith("p|") : (bool?)null,
                                 Locked = lockedMatters ? v.Key.EndsWith("|l") : (bool?)null
                             }))
                    {
                        var row = new DecisionRow
                        {
                            Policy = policy.Name,
                            ViewTypes = new[] { viewType },
                            IsPerspective = group.Key.Perspective,
                            IsLocked = group.Key.Locked,
                            Decision = group.Key.Decision,
                            Evidence = group.SelectMany(v => v.Value.Value).ToList()
                        };
                        ApplyProductRejection(policies, row);
                        merged.Add(row);
                    }
                }

                var rank = new Dictionary<Decision, int>
                {
                    [Decision.None] = 0,
                    [Decision.Product] = 1,
                    [Decision.Throws] = 2,
                    [Decision.Crash] = 3,
                    [Decision.UnsupportedViewType] = 4,
                    [Decision.Template] = 5
                };
                foreach (var group in merged
                             .GroupBy(r => new { r.Decision, r.IsPerspective, r.IsLocked })
                             .OrderBy(g => rank[g.Key.Decision])
                             .ThenBy(g => g.Key.IsPerspective.HasValue ? 1 : 0)
                             .ThenBy(g => g.Key.IsPerspective ?? false)
                             .ThenBy(g => g.Key.IsLocked.HasValue ? 1 : 0)
                             .ThenBy(g => g.Key.IsLocked ?? false))
                {
                    var row = new DecisionRow
                    {
                        Policy = policy.Name,
                        ViewTypes = group.Select(r => r.ViewTypes![0]).ToArray(),
                        IsPerspective = group.Key.IsPerspective,
                        IsLocked = group.Key.IsLocked,
                        Decision = group.Key.Decision,
                        Evidence = group.SelectMany(r => r.Evidence).ToList()
                    };
                    rows.Add(row);
                }

                rows.Add(new DecisionRow
                {
                    Policy = policy.Name,
                    ViewTypes = null,
                    IsTemplate = false,
                    Decision = Decision.UnsupportedViewType
                });
                table.Rows[policy.Name] = rows;
            }

            table.StrictnessViolations = CheckStrictness(table, policies);
            return table;
        }

        private static string VariantKey(string viewType, bool perspective, bool locked)
        {
            return viewType + "|" + (perspective ? "p" : "o") + "|" + (locked ? "l" : "u");
        }

        /// <summary>
        /// A modifier stays on the rows unless every measured variant has a
        /// measured counterpart with that modifier flipped and the same
        /// decision; an unmeasured combination then falls through to the
        /// catch-all instead of inheriting a measured row.
        /// </summary>
        private static bool ModifierMatters(Dictionary<string, KeyValuePair<Decision, List<string>>> decided, int position)
        {
            return decided.Any(v =>
            {
                var chars = v.Key.ToCharArray();
                chars[position] = chars[position] == 'p' ? 'o' : chars[position] == 'o' ? 'p' : chars[position] == 'l' ? 'u' : 'l';
                var flipped = new string(chars);
                return !decided.TryGetValue(flipped, out var other) || other.Key != v.Value.Key;
            });
        }

        private static Decision Combine(List<Decision> decisions, int operationCount)
        {
            if (decisions.Contains(Decision.Crash)) return Decision.Crash;
            if (decisions.Contains(Decision.Throws)) return Decision.Throws;
            if (decisions.Count == operationCount && decisions.All(d => d == Decision.None)) return Decision.None;
            return Decision.UnsupportedViewType;
        }

        private static Decision DecideAcrossVersions(Dictionary<string, List<MatrixCell>> perVersion, out List<string> evidence)
        {
            evidence = new List<string>();
            var perVersionDecision = new List<Decision>();
            foreach (var version in perVersion.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var cells = perVersion[version];
                var classes = cells.Select(Classify).ToList();
                Decision d;
                if (classes.Contains("crash")) d = Decision.Crash;
                else if (classes.Contains("ok")) d = Decision.None;
                else if (classes.Contains("throws")) d = Decision.Throws;
                else d = Decision.UnsupportedViewType;
                perVersionDecision.Add(d);
                evidence.AddRange(cells.Select(c => Describe(version, c)));
            }
            if (perVersionDecision.Contains(Decision.Crash)) return Decision.Crash;
            if (perVersionDecision.Contains(Decision.Throws)) return Decision.Throws;
            if (perVersionDecision.Count > 0 && perVersionDecision.All(d => d == Decision.None)) return Decision.None;
            return Decision.UnsupportedViewType;
        }

        public static string Classify(MatrixCell cell)
        {
            if (cell.Outcome == "crash") return "crash";
            if (cell.Outcome == "throws") return "throws";
            if (cell.Outcome == "ok")
            {
                if (cell.Op == ExportOp)
                {
                    if (cell.ViewWasActive != true) return "silent_no_op";
                    if (cell.ArtifactBytes is null || cell.ArtifactBytes <= 0) return "unmeasured";
                }
                return "ok";
            }
            return "unmeasured";
        }

        private static void ApplyProductRejection(PolicySet policies, DecisionRow row)
        {
            foreach (var rejection in policies.ProductRejections)
            {
                if (rejection.Policy != row.Policy) continue;
                if (rejection.ViewTypes.Length > 0 && !rejection.ViewTypes.Contains("*") && !rejection.ViewTypes.Contains(row.ViewTypes![0])) continue;
                if (rejection.IsPerspective.HasValue && rejection.IsPerspective != row.IsPerspective) continue;
                if (rejection.IsLocked.HasValue && rejection.IsLocked != row.IsLocked) continue;
                row.Decision = Decision.Product;
                row.Evidence.Add("product: " + rejection.Reason);
            }
        }

        private static string Describe(string version, MatrixCell cell)
        {
            var text = version + ": " + cell.ViewName + " " + cell.Outcome;
            if (!string.IsNullOrEmpty(cell.ExceptionType)) text += " " + cell.ExceptionType;
            if (cell.Message != null && cell.Message.Length > 0) text += " (" + cell.Message.Replace("\n", " ") + ")";
            return text;
        }

        private static List<string> CheckStrictness(DecisionTable table, PolicySet policies)
        {
            var violations = new List<string>();
            foreach (var relation in policies.Strictness)
            {
                if (!table.Rows.ContainsKey(relation.Stricter) || !table.Rows.ContainsKey(relation.Weaker))
                {
                    violations.Add(relation.Stricter + " < " + relation.Weaker + ": unknown policy");
                    continue;
                }
                foreach (var viewType in table.ViewTypes)
                {
                    foreach (var template in new[] { false, true })
                        foreach (var perspective in new[] { false, true })
                            foreach (var locked in new[] { false, true })
                            {
                                var s = table.Decide(relation.Stricter, viewType, template, perspective, locked);
                                var w = table.Decide(relation.Weaker, viewType, template, perspective, locked);
                                if (s == Decision.None && w != Decision.None)
                                    violations.Add(relation.Stricter + " < " + relation.Weaker + " violated for " + viewType + " (template=" + template + ", perspective=" + perspective + ", locked=" + locked + "): " + s + " vs " + w);
                            }
                }
            }
            return violations;
        }
    }
}
