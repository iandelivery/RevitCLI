using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The default-arm rule, read from the compiled assembly: a method that
    /// maps a declared string parameter to a Revit enum has an arm for every
    /// declared value, and its last arm throws the named error instead of
    /// returning a default. A silent last arm turns a value the validator
    /// never saw into a setting the caller never asked for.
    /// </summary>
    public class EnumDefaultArmTests
    {
        private const string Named = "RevitCliBridge.Abstractions.ParameterTypeException";

        public static IEnumerable<object[]> Sites()
        {
            yield return new object[] { "RevitCliBridge.Handlers.Views.ImageExportFormats", "ParseDpi", ParameterEnums.Dpi };
            yield return new object[] { "RevitCliBridge.Handlers.Views.ImageExportFormats", "ParseFileType", ParameterEnums.ImageFileType };
            yield return new object[] { "RevitCliBridge.Handlers.Views.DuplicateViewHandler", "ParseMode", ParameterEnums.DuplicateMode };
            yield return new object[] { "RevitCliBridge.Handlers.Annotation.CreateTextNoteHandler", "MapHorizontalAlignment", ParameterEnums.HorizontalAlignment };
            yield return new object[] { "RevitCliBridge.Handlers.Annotation.CreateTextNoteHandler", "MapVerticalAlignment", ParameterEnums.VerticalAlignment };
            yield return new object[] { "RevitCliBridge.Handlers.Query.SearchElementsHandler", "MatchesParameter", ParameterEnums.SearchOperator };
        }

        [Theory]
        [MemberData(nameof(Sites))]
        public void EveryDeclaredValueHasAnArm_AndTheLastArmThrowsTheNamedError(string typeName, string methodName, string[] declared)
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var type = assembly.MainModule.GetType(typeName);
            Assert.True(type is not null, $"{typeName} is not in the assembly");
            var method = type!.Methods.Single(m => m.Name == methodName);

            var arms = method.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr)
                .Select(i => i.Operand as string)
                .ToList();
            var missing = declared.Where(d => !arms.Contains(d)).ToList();
            Assert.True(missing.Count == 0, $"{typeName}.{methodName} has no arm for: {string.Join(", ", missing)}");

            var throws = method.Body.Instructions.Any(i => i.OpCode == OpCodes.Newobj
                && i.Operand is MethodReference ctor
                && ctor.DeclaringType.FullName == Named
                && ctor.Parameters.Count == 3);
            Assert.True(throws, $"{typeName}.{methodName} returns a default where it should throw the named error");
        }
    }
}
