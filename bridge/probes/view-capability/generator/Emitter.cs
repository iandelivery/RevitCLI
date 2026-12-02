using System;
using System.Linq;
using System.Text;

namespace ViewEligibilityGen
{
    public static class Emitter
    {
        public const string ToolName = "ViewEligibilityGen";
        public const string ToolVersion = "1";

        public static string Emit(DecisionTable table, PolicySet policies)
        {
            var sb = new StringBuilder();
            var depth = 0;
            void L(string text = "")
            {
                if (text.Length == 0) sb.Append('\n');
                else sb.Append(' ', depth * 4).Append(text).Append('\n');
            }

            L("using System;");
            L("using System.Collections.Generic;");
            L("using System.Linq;");
            L();
            L("namespace RevitCliBridge");
            L("{");
            depth++;
            L("[System.CodeDom.Compiler.GeneratedCodeAttribute(\"" + ToolName + "\", \"" + ToolVersion + "\")]");
            L("public enum ViewPolicy");
            L("{");
            depth++;
            foreach (var policy in table.Policies) L(policy.Name + ",");
            depth--;
            L("}");
            L();
            L("[System.CodeDom.Compiler.GeneratedCodeAttribute(\"" + ToolName + "\", \"" + ToolVersion + "\")]");
            L("public enum ViewRejection");
            L("{");
            depth++;
            L("None,");
            L("Template,");
            L("UnsupportedViewType,");
            L("Throws,");
            L("Crash,");
            L("Product");
            depth--;
            L("}");
            L();
            L("public sealed class ViewFacts");
            L("{");
            depth++;
            L("public string ViewType { get; }");
            L("public bool IsTemplate { get; }");
            L("public bool CanBePrinted { get; }");
            L("public bool IsSheet { get; }");
            L("public bool IsPerspective { get; }");
            L("public bool IsLocked { get; }");
            L();
            L("public ViewFacts(string viewType, bool isTemplate, bool canBePrinted, bool isSheet, bool isPerspective, bool isLocked)");
            L("{");
            depth++;
            L("ViewType = viewType;");
            L("IsTemplate = isTemplate;");
            L("CanBePrinted = canBePrinted;");
            L("IsSheet = isSheet;");
            L("IsPerspective = isPerspective;");
            L("IsLocked = isLocked;");
            depth--;
            L("}");
            depth--;
            L("}");
            L();
            L("public sealed class ViewPolicyRow");
            L("{");
            depth++;
            L("public ViewPolicy Policy { get; }");
            L("public IReadOnlyList<string>? ViewTypes { get; }");
            L("public bool IsTemplate { get; }");
            L("public bool? IsPerspective { get; }");
            L("public bool? IsLocked { get; }");
            L("public ViewRejection Rejection { get; }");
            L();
            L("public ViewPolicyRow(ViewPolicy policy, string[]? viewTypes, bool isTemplate, bool? isPerspective, bool? isLocked, ViewRejection rejection)");
            L("{");
            depth++;
            L("Policy = policy;");
            L("ViewTypes = viewTypes;");
            L("IsTemplate = isTemplate;");
            L("IsPerspective = isPerspective;");
            L("IsLocked = isLocked;");
            L("Rejection = rejection;");
            depth--;
            L("}");
            L();
            L("public bool Matches(ViewFacts facts)");
            L("{");
            depth++;
            L("if (IsTemplate != facts.IsTemplate) return false;");
            L("if (IsPerspective.HasValue && IsPerspective.Value != facts.IsPerspective) return false;");
            L("if (IsLocked.HasValue && IsLocked.Value != facts.IsLocked) return false;");
            L("if (ViewTypes is null) return true;");
            L("return ViewTypes.Contains(facts.ViewType);");
            depth--;
            L("}");
            depth--;
            L("}");
            L();
            L("[System.CodeDom.Compiler.GeneratedCodeAttribute(\"" + ToolName + "\", \"" + ToolVersion + "\")]");
            L("public static class ViewEligibility");
            L("{");
            depth++;
            L("public const string HitPolicy = " + Quote(policies.HitPolicy) + ";");
            L();
            L("public static readonly string[] MeasuredVersions = { " + string.Join(", ", table.Versions.Select(Quote)) + " };");
            L();
            L("public static readonly string[] KnownViewTypes =");
            L("{");
            depth++;
            for (var i = 0; i < table.ViewTypes.Length; i += 4)
            {
                L(string.Join(", ", table.ViewTypes.Skip(i).Take(4).Select(Quote)) + ",");
            }
            depth--;
            L("};");
            L();
            L("private static readonly ViewPolicyRow[] Rows =");
            L("{");
            depth++;
            foreach (var policy in table.Policies)
            {
                foreach (var row in table.Rows[policy.Name])
                {
                    var tail = ", " + (row.IsTemplate ? "true" : "false") + ", " + Nullable(row.IsPerspective) + ", " + Nullable(row.IsLocked) + ", ViewRejection." + row.Decision + "),";
                    var head = "new ViewPolicyRow(ViewPolicy." + policy.Name + ", ";
                    if (row.ViewTypes is null)
                    {
                        L(head + "null" + tail);
                        continue;
                    }
                    var items = row.ViewTypes.Select(Quote).ToArray();
                    var inline = head + "new[] { " + string.Join(", ", items) + " }" + tail;
                    if (inline.Length + depth * 4 <= 120)
                    {
                        L(inline);
                        continue;
                    }
                    L(head + "new[]");
                    depth++;
                    L("{");
                    depth++;
                    for (var i = 0; i < items.Length; i += 4)
                    {
                        L(string.Join(", ", items.Skip(i).Take(4)) + ",");
                    }
                    depth--;
                    L("}" + tail);
                    depth--;
                }
            }
            depth--;
            L("};");
            L();
            L("public static ViewRejection Evaluate(ViewPolicy policy, ViewFacts facts)");
            L("{");
            depth++;
            L("if (facts is null) throw new ArgumentNullException(nameof(facts));");
            L("if (Array.IndexOf(KnownViewTypes, facts.ViewType) < 0) return ViewRejection.UnsupportedViewType;");
            L("if (!Enum.IsDefined(typeof(ViewPolicy), policy)) throw new ArgumentOutOfRangeException(nameof(policy), policy, \"Unknown view policy.\");");
            L("foreach (var row in Rows)");
            L("{");
            depth++;
            L("if (row.Policy != policy || !row.Matches(facts)) continue;");
            L("return row.Rejection;");
            depth--;
            L("}");
            L("return ViewRejection.UnsupportedViewType;");
            depth--;
            L("}");
            L();
            L("public static IReadOnlyList<ViewPolicyRow> PolicyRows(ViewPolicy policy)");
            L("{");
            depth++;
            L("return Rows.Where(r => r.Policy == policy).ToArray();");
            depth--;
            L("}");
            L();
            L("public static IReadOnlyList<string> EligibleViewTypes(ViewPolicy policy)");
            L("{");
            depth++;
            L("return KnownViewTypes.Where(v => Evaluate(policy, new ViewFacts(v, false, true, false, false, false)) == ViewRejection.None).ToArray();");
            depth--;
            L("}");
            L();
            L("public static string RejectionKind(ViewRejection rejection)");
            L("{");
            depth++;
            L("return rejection switch");
            L("{");
            depth++;
            foreach (var decision in new[] { Decision.Template, Decision.UnsupportedViewType, Decision.Throws, Decision.Crash, Decision.Product })
            {
                L("ViewRejection." + decision + " => " + Quote(SnakeCase(decision.ToString())) + ",");
            }
            L("_ => \"none\"");
            depth--;
            L("};");
            depth--;
            L("}");
            depth--;
            L("}");
            depth--;
            L("}");
            return sb.ToString();
        }

        private static string SnakeCase(string value)
        {
            return string.Concat(value.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()).ToArray());
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string Nullable(bool? value)
        {
            return value.HasValue ? (value.Value ? "true" : "false") : "null";
        }
    }
}
