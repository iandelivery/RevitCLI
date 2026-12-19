using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The module boundaries of the CliBridge, written against the compiled
    /// assembly so they hold in CI without Revit. Each module may reference
    /// only the modules listed for it; the handlers never reference the HTTP
    /// adapter. The few dependencies that point the other way are pinned to
    /// the single type that carries them (nested compiler-generated types
    /// included), so a new back-edge fails. Models is the shared data layer:
    /// every type in it has to be used by a module other than the handlers,
    /// so handler-local data and unreferenced types cannot settle there.
    /// </summary>
    public class ModuleBoundaryTests
    {
        private static readonly Dictionary<Module, Module[]> Allowed = new()
        {
            [Module.Root] = new[] { Module.Abstractions, Module.Models, Module.Units, Module.Tasks, Module.Discovery, Module.Hosting, Module.Host, Module.Dialogs, Module.Decisions },
            [Module.HandlerSupport] = new[] { Module.Abstractions, Module.Models },
            [Module.Units] = new[] { Module.Abstractions, Module.Models },
            [Module.Tasks] = new[] { Module.Abstractions, Module.Models, Module.Root, Module.HandlerSupport, Module.Dialogs },
            [Module.Transport] = new[] { Module.Abstractions, Module.Models, Module.Root, Module.HandlerSupport, Module.Tasks, Module.Discovery, Module.Host, Module.Dialogs, Module.Decisions },
            [Module.Discovery] = new[] { Module.Abstractions, Module.Models, Module.Root, Module.Handlers },
            [Module.Hosting] = new[] { Module.Abstractions, Module.Models, Module.Root, Module.HandlerSupport, Module.Units, Module.Tasks, Module.Transport, Module.Discovery, Module.Host, Module.Dialogs, Module.Decisions },
            [Module.Host] = new[] { Module.Abstractions, Module.Models, Module.Root },
            [Module.Dialogs] = new[] { Module.Abstractions, Module.Models, Module.Root, Module.Host },
            [Module.Decisions] = new[] { Module.Abstractions, Module.Models, Module.Root },
            [Module.Handlers] = new[] { Module.Abstractions, Module.Models, Module.Root, Module.HandlerSupport, Module.Units, Module.Tasks },
        };

        private static readonly (string FromType, Module To)[] KnownBackEdges =
        {
            ("RevitCliBridge.Units.UnitsContext", Module.Handlers),
            ("RevitCliBridge.Tasks.CliCommandHandler", Module.Hosting),
            ("RevitCliBridge.Transport.CliHttpServer", Module.Hosting),
        };

        private static readonly Module[] Constrained =
        {
            Module.Root, Module.HandlerSupport, Module.Units, Module.Tasks, Module.Transport, Module.Discovery, Module.Hosting, Module.Host, Module.Dialogs, Module.Decisions, Module.Handlers,
        };

        [Fact]
        public void Handlers_DoNotReferenceTransport()
        {
            var edges = AssemblyReferences.Edges
                .Where(e => e.From == Module.Handlers && e.To == Module.Transport)
                .ToList();

            Assert.True(edges.Count == 0, Describe(edges));
        }

        [Fact]
        public void Modules_ReferenceOnlyAllowedDirections()
        {
            var violations = AssemblyReferences.Edges
                .Where(e => Constrained.Contains(e.From))
                .Where(e => !Allowed[e.From].Contains(e.To))
                .Where(e => !IsKnownBackEdge(e))
                .ToList();

            Assert.True(violations.Count == 0, Describe(violations));
        }

        [Fact]
        public void EveryConstrainedModule_IsPresentInTheAssembly()
        {
            var missing = Constrained
                .Where(m => !AssemblyReferences.TypeCounts.TryGetValue(m, out var count) || count == 0)
                .ToList();

            Assert.True(missing.Count == 0, "Modules with no type in the assembly: " + string.Join(", ", missing));
        }

        [Fact]
        public void EveryBridgeNamespace_BelongsToAModule()
        {
            var unknown = AssemblyReferences.Namespaces
                .Where(ns => AssemblyReferences.ModuleOf(ns) == Module.External)
                .ToList();

            Assert.True(unknown.Count == 0, "Namespaces outside every module: " + string.Join(", ", unknown));
        }

        [Fact]
        public void ModelsTypes_AreReferencedOutsideTheHandlers()
        {
            var orphaned = AssemblyReferences.TopLevelTypes
                .Where(t => t.Module == Module.Models)
                .Where(t => !ReferencingModules(t.Name).Any(m => m != Module.Handlers))
                .Select(t => $"{t.Name} <- {DescribeModules(t.Name)}")
                .ToList();

            Assert.True(orphaned.Count == 0,
                "Models types referenced by no module outside Models and Handlers (or by nothing):" +
                Environment.NewLine + string.Join(Environment.NewLine, orphaned));
        }

        private static IEnumerable<Module> ReferencingModules(string type)
        {
            return AssemblyReferences.Edges
                .Where(e => e.To == Module.Models && IsOrIsNestedIn(e.ToType, type))
                .Select(e => e.From)
                .Distinct();
        }

        private static string DescribeModules(string type)
        {
            var modules = ReferencingModules(type).ToList();
            return modules.Count == 0 ? "nothing" : string.Join(", ", modules);
        }

        private static bool IsKnownBackEdge(AssemblyReferences.Edge edge)
        {
            return KnownBackEdges.Any(pin => pin.To == edge.To && IsOrIsNestedIn(edge.FromType, pin.FromType));
        }

        private static bool IsOrIsNestedIn(string type, string outer)
        {
            return type == outer || type.StartsWith(outer + ".", StringComparison.Ordinal);
        }

        private static string Describe(IEnumerable<AssemblyReferences.Edge> edges)
        {
            return string.Join(Environment.NewLine, edges.Select(e => $"{e.FromType} -> {e.ToType} ({e.From} -> {e.To})"));
        }
    }
}
