using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// Paging rule, written against the compiled assembly so it holds in
    /// CI without Revit. A command with category Query must derive from
    /// PaginatedQueryHandler, unless it is one of the approved exceptions
    /// below. A new list handler that returns every row fails here.
    /// </summary>
    public class PagedHandlerTests
    {
        private const string HandlerBase = "RevitCliBridge.Handlers.BridgeCommandBase";
        private const string PaginatedBase = "RevitCliBridge.Handlers.PaginatedQueryHandler`1";
        private const string QueryCategory = "Query";

        private static readonly Dictionary<string, string> UnpagedQueryCommands = new()
        {
            ["get_element_by_id"] = "returns one object for the requested id",
            ["get_parameters"] = "returns the parameters of one requested element",
            ["get_element_boxes"] = "returns one row per requested id",
            ["get_element_locations"] = "returns one row per requested id",
            ["get_family_symbol"] = "returns one object for the requested id",
            ["get_units"] = "returns one object, the units of the document",
            ["document_info"] = "returns one object, the active document",
        };

        private static readonly string[] PagedOutsideQuery = { "select_elements" };

        [Fact]
        public void QueryCommands_PageUnlessTheyAreApprovedExceptions()
        {
            var handlers = ReadHandlers(LoadAssembly()).ToList();
            var violations = handlers
                .Where(h => h.Category is null)
                .Select(h => $"{h.Command} does not return a constant string from get_Category.")
                .ToList();
            violations.AddRange(UnpagedViolations(handlers));

            Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

            var pagedQuery = handlers.Where(h => h.Category == QueryCategory && h.Paged).Select(h => h.Command).ToList();
            Assert.Contains("get_elements", pagedQuery);
            Assert.Contains("check_sheet_bounds", pagedQuery);
        }

        [Fact]
        public void ApprovedExceptionsNameUnpagedQueryCommandsThatExist()
        {
            var handlers = ReadHandlers(LoadAssembly()).ToList();

            var stale = UnpagedQueryCommands.Keys
                .Where(command => !handlers.Any(h => h.Command == command && h.Category == QueryCategory && !h.Paged))
                .ToList();

            Assert.True(stale.Count == 0,
                "UnpagedQueryCommands names commands that are missing, paged, or no longer have category Query: " +
                string.Join(", ", stale));
        }

        [Fact]
        public void CommandsThatPageOutsideTheQueryCategoryStayOnThePagedBase()
        {
            var handlers = ReadHandlers(LoadAssembly()).ToList();

            var violations = PagedOutsideQuery
                .Where(command => !handlers.Any(h => h.Command == command && h.Paged))
                .ToList();

            Assert.True(violations.Count == 0,
                "These commands page a list outside category Query and must derive from PaginatedQueryHandler: " +
                string.Join(", ", violations));
        }

        [Fact]
        public void RuleFailsOnlyForAnUnpagedQueryCommandWithoutAnEntry()
        {
            (string Command, string? Category, bool Paged)[] handlers =
            {
                ("get_walls", QueryCategory, true),
                ("get_units", QueryCategory, false),
                ("create_wall", "Create", false),
                ("get_new_list", QueryCategory, false),
            };

            var violation = Assert.Single(UnpagedViolations(handlers));

            Assert.Contains("get_new_list", violation);
        }

        private static List<string> UnpagedViolations(
            IEnumerable<(string Command, string? Category, bool Paged)> handlers)
        {
            return handlers
                .Where(h => h.Category == QueryCategory && !h.Paged && !UnpagedQueryCommands.ContainsKey(h.Command))
                .Select(h => $"{h.Command} has category Query and does not derive from PaginatedQueryHandler. " +
                    "Page it, or add it to UnpagedQueryCommands with the reason.")
                .ToList();
        }

        private static AssemblyDefinition LoadAssembly() =>
            AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));

        private static IEnumerable<(string Command, string? Category, bool Paged)> ReadHandlers(
            AssemblyDefinition assembly)
        {
            return assembly.MainModule.Types
                .Where(t => !t.IsAbstract && DerivesFrom(t, HandlerBase))
                .Select(t => (
                    Command: InheritedConstantString(t, "get_CommandName") ?? t.FullName,
                    Category: InheritedConstantString(t, "get_Category"),
                    Paged: DerivesFrom(t, PaginatedBase)));
        }

        private static bool DerivesFrom(TypeDefinition type, string baseFullName)
        {
            for (var current = type.BaseType; current is not null; current = TryResolve(current)?.BaseType)
            {
                var name = current is GenericInstanceType generic ? generic.ElementType.FullName : current.FullName;
                if (name == baseFullName)
                    return true;
            }

            return false;
        }

        private static TypeDefinition? TryResolve(TypeReference reference)
        {
            try
            {
                return reference.Resolve();
            }
            catch (AssemblyResolutionException)
            {
                return null;
            }
        }

        private static string? InheritedConstantString(TypeDefinition type, string getter)
        {
            for (var current = type; current is not null; current = TryResolve(current.BaseType))
            {
                var value = ConstantString(current, getter);
                if (value is not null)
                    return value;
            }

            return null;
        }

        private static string? ConstantString(TypeDefinition type, string getter)
        {
            var method = type.Methods.FirstOrDefault(m => m.Name == getter);
            if (method?.HasBody != true)
                return null;

            var instructions = method.Body.Instructions.Where(i => i.OpCode != OpCodes.Nop).ToList();
            return instructions.Count == 2
                && instructions[0].OpCode == OpCodes.Ldstr
                && instructions[1].OpCode == OpCodes.Ret
                ? (string)instructions[0].Operand
                : null;
        }
    }
}
