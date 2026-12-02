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

        public Decision Decide(string policy, string viewType, bool isTemplate, bool isPerspective)
        {
            if (!ViewTypes.Contains(viewType)) return Decision.UnsupportedViewType;
            foreach (var row in Rows[policy])
            {
                if (row.IsTemplate != isTemplate) continue;
                if (row.IsPerspective.HasValue && row.IsPerspective.Value != isPerspective) continue;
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
                        var key = cell.Op + "|" + cell.ViewType + "|" + (cell.IsPerspective == true ? "p" : "o");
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

                var byType = new Dictionary<string, List<DecisionRow>>();
                var perOperation = new Dictionary<string, Dictionary<string, KeyValuePair<Decision, List<string>>>>();
                foreach (var entry in byKey.OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    var parts = entry.Key.Split('|');
                    var typeKey = parts[1] + "|" + parts[2];
                    var decision = DecideAcrossVersions(entry.Value, out var evidence);
                    if (!perOperation.TryGetValue(typeKey, out var operations))
                    {
                        operations = new Dictionary<string, KeyValuePair<Decision, List<string>>>();
                        perOperation[typeKey] = operations;
                    }
                    operations[parts[0]] = new KeyValuePair<Decision, List<string>>(decision, evidence);
                }

                foreach (var entry in perOperation.OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    var parts = entry.Key.Split('|');
                    var viewType = parts[0];
                    var perspective = parts[1] == "p";
                    var decisions = entry.Value.Values.Select(v => v.Key).ToList();
                    Decision combined;
                    if (decisions.Contains(Decision.Crash)) combined = Decision.Crash;
                    else if (decisions.Contains(Decision.Throws)) combined = Decision.Throws;
                    else if (decisions.Count == policy.Ops.Length && decisions.All(d => d == Decision.None)) combined = Decision.None;
                    else combined = Decision.UnsupportedViewType;
                    var row = new DecisionRow
                    {
                        Policy = policy.Name,
                        ViewTypes = new[] { viewType },
                        IsPerspective = perspective,
                        Decision = combined,
                        Evidence = entry.Value.Values.SelectMany(v => v.Value).ToList()
                    };
                    ApplyProductRejection(policies, row);
                    if (!byType.TryGetValue(viewType, out var list)) { list = new List<DecisionRow>(); byType[viewType] = list; }
                    list.Add(row);
                }

                var merged = new List<DecisionRow>();
                foreach (var viewType in table.ViewTypes)
                {
                    if (!byType.TryGetValue(viewType, out var variants)) continue;
                    var distinct = variants.Select(v => v.Decision).Distinct().ToArray();
                    if (distinct.Length == 1)
                    {
                        var first = variants[0];
                        merged.Add(new DecisionRow
                        {
                            Policy = policy.Name,
                            ViewTypes = new[] { viewType },
                            IsPerspective = null,
                            Decision = first.Decision,
                            Evidence = variants.SelectMany(v => v.Evidence).ToList()
                        });
                    }
                    else
                    {
                        merged.AddRange(variants.Select(v => new DecisionRow
                        {
                            Policy = policy.Name,
                            ViewTypes = new[] { viewType },
                            IsPerspective = v.IsPerspective,
                            Decision = v.Decision,
                            Evidence = v.Evidence
                        }));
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
                             .GroupBy(r => new { r.Decision, r.IsPerspective })
                             .OrderBy(g => rank[g.Key.Decision])
                             .ThenBy(g => g.Key.IsPerspective.HasValue ? 1 : 0)
                             .ThenBy(g => g.Key.IsPerspective ?? false))
                {
                    rows.Add(new DecisionRow
                    {
                        Policy = policy.Name,
                        ViewTypes = group.Select(r => r.ViewTypes![0]).ToArray(),
                        IsPerspective = group.Key.IsPerspective,
                        Decision = group.Key.Decision,
                        Evidence = group.SelectMany(r => r.Evidence).ToList()
                    });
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
            if (perVersionDecision.All(d => d == Decision.None)) return Decision.None;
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
                        {
                            var s = table.Decide(relation.Stricter, viewType, template, perspective);
                            var w = table.Decide(relation.Weaker, viewType, template, perspective);
                            if (s == Decision.None && w != Decision.None)
                                violations.Add(relation.Stricter + " < " + relation.Weaker + " violated for " + viewType + " (template=" + template + ", perspective=" + perspective + "): " + s + " vs " + w);
                        }
                }
            }
            return violations;
        }
    }
}
