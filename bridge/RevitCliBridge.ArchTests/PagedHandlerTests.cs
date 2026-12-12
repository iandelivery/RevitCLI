using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// List commands that used to return every row must derive from
    /// PaginatedQueryHandler, so they expose limit/offset and has_more
    /// instead of an uncapped array. Written against the compiled assembly
    /// so it holds in CI without Revit.
    /// </summary>
    public class PagedHandlerTests
    {
        private const string PaginatedBase = "RevitCliBridge.Handlers.PaginatedQueryHandler`1";

        private static readonly string[] PagedHandlers =
        {
            "RevitCliBridge.Handlers.Query.GetAllLevelsHandler",
            "RevitCliBridge.Handlers.Query.GetSheetsHandler",
            "RevitCliBridge.Handlers.Query.GetViewsHandler",
            "RevitCliBridge.Handlers.Query.GetRoomsHandler",
            "RevitCliBridge.Handlers.Query.GetSelectedElementsHandler",
            "RevitCliBridge.Handlers.Query.GetSymbolInstancesHandler",
            "RevitCliBridge.Handlers.Views.GetSheetViewportsHandler",
            "RevitCliBridge.Handlers.Views.CheckSheetBoundsHandler",
            "RevitCliBridge.Handlers.Views.CheckViewportOverlapsHandler",
            "RevitCliBridge.Handlers.Modification.SelectElementsHandler",
        };

        [Fact]
        public void ListHandlers_DeriveFromPaginatedQueryHandler()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var types = assembly.MainModule.Types.ToDictionary(t => t.FullName);

            var violations = new List<string>();
            foreach (var name in PagedHandlers)
            {
                if (!types.TryGetValue(name, out var type))
                {
                    violations.Add($"{name} not found in RevitCliBridge.dll");
                    continue;
                }

                var baseName = type.BaseType?.FullName ?? "";
                if (!baseName.StartsWith(PaginatedBase, StringComparison.Ordinal))
                    violations.Add($"{name} derives from '{baseName}', expected PaginatedQueryHandler<object>");
            }

            Assert.True(violations.Count == 0,
                "List commands must page through PaginatedQueryHandler (limit/offset/has_more):" +
                Environment.NewLine + string.Join(Environment.NewLine, violations));
        }
    }
}
