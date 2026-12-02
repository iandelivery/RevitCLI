using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ViewEligibilityGen
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            var matrixPaths = new List<string>();
            string? policiesPath = null;
            string? outPath = null;
            var check = false;
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--matrix": matrixPaths.Add(args[++i]); break;
                    case "--policies": policiesPath = args[++i]; break;
                    case "--out": outPath = args[++i]; break;
                    case "--check": check = true; break;
                    default:
                        Console.Error.WriteLine("usage: ViewEligibilityGen --matrix <view-capability-*.json> [--matrix ...] --policies <view-policies.json> [--out <ViewEligibility.cs> | --check --out <ViewEligibility.cs>]");
                        return 2;
                }
            }
            if (matrixPaths.Count == 0 || policiesPath is null)
            {
                Console.Error.WriteLine("--matrix and --policies are required");
                return 2;
            }

            var matrices = matrixPaths.Select(Matrix.Load).ToList();
            var policies = PolicySet.Load(policiesPath);
            var table = DecisionTableBuilder.Build(matrices, policies);
            var text = Emitter.Emit(table, policies);
            PrintReport(table);

            foreach (var violation in table.StrictnessViolations)
                Console.Error.WriteLine("STRICTNESS VIOLATION: " + violation);
            if (table.StrictnessViolations.Count > 0) return 3;

            if (check)
            {
                if (outPath is null)
                {
                    Console.Error.WriteLine("--check needs --out");
                    return 2;
                }
                var current = File.Exists(outPath) ? File.ReadAllText(outPath) : "";
                if (string.Equals(current, text, StringComparison.Ordinal))
                {
                    Console.WriteLine("generated output is up to date: " + outPath);
                    return 0;
                }
                Console.Error.WriteLine("generated output differs from " + outPath + "; re-run the generator without --check");
                return 1;
            }

            if (outPath is not null)
            {
                File.WriteAllText(outPath, text, new UTF8Encoding(false));
                Console.WriteLine("wrote " + outPath);
            }
            return 0;
        }

        private static void PrintReport(DecisionTable table)
        {
            Console.WriteLine("versions: " + string.Join(", ", table.Versions) + "; view types: " + table.ViewTypes.Length);
            foreach (var policy in table.Policies)
            {
                Console.WriteLine();
                Console.WriteLine(policy.Name + " (" + string.Join(", ", policy.Ops) + ") -> " + string.Join(", ", policy.Commands));
                foreach (var row in table.Rows[policy.Name])
                {
                    var scope = row.IsTemplate
                        ? "template"
                        : row.ViewTypes is null ? "catch-all" : string.Join(" ", row.ViewTypes.Select(v => v + (row.IsPerspective.HasValue ? (row.IsPerspective.Value ? "(p)" : "(o)") : "")));
                    Console.WriteLine("  " + row.Decision.ToString().PadRight(20) + scope);
                    foreach (var line in row.Evidence.Take(6))
                        Console.WriteLine("      " + line);
                    if (row.Evidence.Count > 6) Console.WriteLine("      ... " + (row.Evidence.Count - 6) + " more cells");
                }
            }
        }
    }
}
