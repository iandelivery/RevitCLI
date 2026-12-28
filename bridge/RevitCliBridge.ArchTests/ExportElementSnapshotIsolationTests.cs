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
    /// The isolation rules of <c>ExportElementSnapshotHandler</c>, read from
    /// the compiled assembly because the hide needs a live Revit view. The
    /// handler hides the view's other elements in one transaction and falls
    /// back to one transaction per element when Revit refuses one of them,
    /// so the hide set passes through <c>Element.CanBeHidden</c> before the
    /// first <c>View.HideElements</c>. The response data carries the
    /// isolation transaction count.
    /// </summary>
    public class ExportElementSnapshotIsolationTests
    {
        private const string Handler = "RevitCliBridge.Handlers.Views.ExportElementSnapshotHandler";
        private const string Element = "Autodesk.Revit.DB.Element";
        private const string View = "Autodesk.Revit.DB.View";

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

        [Fact]
        public void BulkHide_ReceivesASetFilteredByCanBeHidden()
        {
            using var assembly = Load();
            var body = Method(assembly).Body.Instructions;
            int filter = Index(body, FiltersByCanBeHidden);
            int hide = Index(body, i => Calls(i, "HideElements", View));

            Assert.True(filter >= 0,
                "Execute never consults Element.CanBeHidden, so one element Revit refuses to hide fails the bulk hide " +
                "and every element gets its own transaction.");
            Assert.True(hide >= 0, "Execute no longer calls View.HideElements. Move this rule to whatever isolates the view now.");
            Assert.True(hide > filter, "Execute hides elements before it filters them through Element.CanBeHidden.");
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

        private static int Index(IEnumerable<Instruction> body, Func<Instruction, bool> predicate)
        {
            var index = 0;
            foreach (var instruction in body)
            {
                if (predicate(instruction))
                    return index;
                index++;
            }
            return -1;
        }

        private static bool FiltersByCanBeHidden(Instruction instruction) =>
            Calls(instruction, "CanBeHidden", Element)
            || instruction.OpCode == OpCodes.Ldftn
               && instruction.Operand is MethodReference predicate
               && Resolve(predicate) is { HasBody: true } method
               && method.Body.Instructions.Any(i => Calls(i, "CanBeHidden", Element));

        private static bool Calls(Instruction instruction, string name, string declaringType) =>
            (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt)
            && instruction.Operand is MethodReference called
            && called.Name == name
            && called.DeclaringType.FullName == declaringType;

        private static MethodDefinition? Resolve(MethodReference reference)
        {
            try { return reference.Resolve(); }
            catch { return null; }
        }
    }
}
