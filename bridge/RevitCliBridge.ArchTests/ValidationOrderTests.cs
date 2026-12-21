using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The pre-flight order of <c>CommandRouter.PreflightAndRun</c>, read
    /// from the compiled assembly: parameter validation runs before the
    /// destructive gate may ask a person and before any handler runs, and
    /// the phases never finalize on their own, so every refusal reaches the
    /// single exit of <c>Execute</c> with its units echo and journal record.
    /// The first wiring returned refusals directly and satisfied the
    /// call-site pin while skipping both; this rule fails that shape.
    /// </summary>
    public class ValidationOrderTests
    {
        private const string Router = "RevitCliBridge.CommandRouter";
        private const string Validator = "RevitCliBridge.Abstractions.ParamValidator";
        private const string Destructive = "RevitCliBridge.Abstractions.IDestructiveCommand";
        private const string BridgeCommand = "RevitCliBridge.Abstractions.IBridgeCommand";
        private const string Finalizer = "RevitCliBridge.ResponseFinalizer";

        private static (int Validate, int IsDestructive, int Handle, int Run) Indices()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(
                Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var method = assembly.MainModule.GetType(Router).Methods
                .Single(m => m.Name == "PreflightAndRun");
            var body = method.Body.Instructions;

            int validate = Index(body, i => Calls(i, "Validate", Validator));
            int destructive = Index(body, i => Calls(i, "IsDestructive", Destructive));
            int handle = Index(body, i => Calls(i, "Handle", BridgeCommand));
            int run = Index(body, i => Calls(i, "Run", Finalizer));
            return (validate, destructive, handle, run);
        }

        [Fact]
        public void Validation_RunsBeforeTheGateAndTheHandler()
        {
            var (validate, destructive, handle, _) = Indices();

            Assert.True(validate >= 0, "PreflightAndRun never calls ParamValidator.Validate.");
            Assert.True(destructive > validate,
                "The destructive gate is consulted before parameter validation, so an invalid destructive request still reaches a person.");
            Assert.True(handle > validate,
                "A handler runs before parameter validation.");
        }

        [Fact]
        public void PreflightAndRun_NeverFinalizesItself()
        {
            var (_, _, _, run) = Indices();

            Assert.True(run < 0,
                "PreflightAndRun calls ResponseFinalizer.Run itself; refusals must reach the single exit of Execute instead.");
        }

        private static int Index(System.Collections.Generic.IEnumerable<Instruction> body,
            Func<Instruction, bool> predicate)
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

        private static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt)
                && instruction.Operand is MethodReference called
                && called.Name == name
                && called.DeclaringType.FullName == declaringType;
        }
    }
}
