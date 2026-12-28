using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The isolation rules of <c>ExportElementSnapshotHandler</c>, read from
    /// the compiled assembly because the hide needs a live Revit view. The
    /// handler hides the view's other elements in one transaction and falls
    /// back to one transaction per element when Revit refuses one of them,
    /// so a single unhideable element turned a snapshot into hundreds of
    /// transactions. The response data carries the isolation transaction
    /// count.
    /// </summary>
    public class ExportElementSnapshotIsolationTests
    {
        private const string Handler = "RevitCliBridge.Handlers.Views.ExportElementSnapshotHandler";

        [Fact]
        public void ResponseData_CarriesIsolationTransactionsAsAnInt()
        {
            using var assembly = Load();
            var response = ResponseType(Method(assembly));
            var field = response.Resolve().Properties.FirstOrDefault(p => p.Name == "isolation_transactions");

            Assert.True(field is not null,
                "The export_element_snapshot response has no isolation_transactions field, " +
                "so a caller cannot tell a one-transaction isolation from the per-element fallback.");
            Assert.Equal("System.Int32", PropertyType(response, field));
        }

        private static AssemblyDefinition Load() =>
            AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));

        private static MethodDefinition Method(AssemblyDefinition assembly) =>
            assembly.MainModule.GetType(Handler).Methods.Single(m => m.Name == "Execute");

        private static GenericInstanceType ResponseType(MethodDefinition execute) =>
            (GenericInstanceType)execute.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Newobj)
                .Select(i => ((MethodReference)i.Operand).DeclaringType)
                .Single(type => type.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal)
                                && type.Resolve().Properties.Any(p => p.Name == "isolated_count"));

        private static string PropertyType(GenericInstanceType response, PropertyDefinition property) =>
            property.PropertyType is GenericParameter parameter
                ? response.GenericArguments[parameter.Position].FullName
                : property.PropertyType.FullName;
    }
}
