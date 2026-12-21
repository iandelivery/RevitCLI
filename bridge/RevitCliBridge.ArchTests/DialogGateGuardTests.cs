using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The promise of the <c>DialogBoxShowing</c> path, read from the
    /// compiled assembly because the gate needs Revit's event arguments:
    /// nothing the bridge runs for a dialog may throw into Revit's own
    /// dialog path. A failure is logged and the dialog goes native.
    /// </summary>
    public class DialogGateGuardTests
    {
        private const string GateType = "RevitCliBridge.Dialogs.DialogGate";
        private const string StateManagerType = "RevitCliBridge.Hosting.CliBridgeStateManager";

        [Fact]
        public void Handle_KeepsItsWholeBodyInsideACatchAll_ThatLogsDialogGateFailed()
        {
            var body = Method(GateType, "Handle").Body;

            var guard = WholeBodyCatchAll(body);
            Assert.True(guard is not null, "DialogGate.Handle does not open its body with a catch-all, so the ladder lookup can throw into Revit.");
            Assert.True(Inside(guard.TryStart, guard.TryEnd, i => Calls(i, "Resolve", "RevitCliBridge.Dialogs.DialogLadder")),
                "DialogGate.Resolve runs outside the catch-all.");
            Assert.True(Inside(guard.HandlerStart, guard.HandlerEnd, i => LoadsString(i, "dialog_gate_failed")),
                "The catch-all does not log dialog_gate_failed.");
            AssertSwallows(body, guard, "DialogGate.Handle");
        }

        [Fact]
        public void Handle_ResetsTheNestingDepthInAFinally()
        {
            var body = Method(GateType, "Handle").Body;

            var resets = body.Instructions.Where(i => StoresField(i, "_depth")).ToList();
            Assert.NotEmpty(resets);
            Assert.Contains(resets, reset => InsideHandler(body, reset, ExceptionHandlerType.Finally));
        }

        [Fact]
        public void CurrentRules_KeepsItsWholeBodyInsideACatchAll_AndAnswersWithNoRules()
        {
            var body = Method(StateManagerType, "CurrentRules").Body;

            var guard = WholeBodyCatchAll(body);
            Assert.True(guard is not null, "CliBridgeStateManager.CurrentRules does not open its body with a catch-all, so a bad data directory throws into Revit.");
            Assert.True(Inside(guard.HandlerStart, guard.HandlerEnd, i => ReadsField(i, "Empty", "RevitCliBridge.Dialogs.DialogRules")),
                "The catch-all does not fall back to DialogRules.Empty.");
            Assert.True(Inside(guard.HandlerStart, guard.HandlerEnd, i => LoadsString(i, "dialog_rules_unreadable")),
                "The catch-all does not log dialog_rules_unreadable.");
            AssertSwallows(body, guard, "CliBridgeStateManager.CurrentRules");
        }

        /// <summary>
        /// No catch handler rethrows, and nothing but nops, leave targets and
        /// the closing ret runs outside the try and its handlers, so neither
        /// a <c>throw;</c> after the log nor a statement appended after the
        /// guarded region can pass the pin.
        /// </summary>
        private static void AssertSwallows(MethodBody body, ExceptionHandler guard, string label)
        {
            var rethrows = body.ExceptionHandlers
                .Where(h => h.HandlerType == ExceptionHandlerType.Catch)
                .SelectMany(h => InstructionsBetween(h.HandlerStart, h.HandlerEnd))
                .Where(i => i.OpCode == OpCodes.Throw || i.OpCode == OpCodes.Rethrow)
                .Select(i => i.ToString())
                .ToList();
            Assert.True(rethrows.Count == 0, $"{label} rethrows from a catch handler: {string.Join("; ", rethrows)}");

            var outside = body.Instructions
                .Where(i => !Within(i, guard.TryStart, guard.TryEnd) && !Within(i, guard.HandlerStart, guard.HandlerEnd))
                .Where(i => !(i.OpCode == OpCodes.Nop || i.OpCode == OpCodes.Ret || i.OpCode == OpCodes.Leave || i.OpCode == OpCodes.Leave_S ||
                              i.OpCode.Code.ToString().StartsWith("ldloc", StringComparison.OrdinalIgnoreCase)))
                .Select(i => i.ToString())
                .ToList();
            Assert.True(outside.Count == 0, $"{label} runs code outside the guarded region: {string.Join("; ", outside)}");
        }

        private static bool Within(Instruction instruction, Instruction? start, Instruction? end)
        {
            if (start is null) return false;
            return instruction.Offset >= start.Offset && instruction.Offset < (end?.Offset ?? int.MaxValue);
        }

        private static MethodDefinition Method(string typeName, string name)
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var type = assembly.MainModule.GetType(typeName);
            var method = type.Methods.Single(m => m.Name == name);
            Assert.NotNull(method.Body);
            return method;
        }

        private static ExceptionHandler? WholeBodyCatchAll(MethodBody body)
        {
            var first = body.Instructions.FirstOrDefault(i => i.OpCode != OpCodes.Nop);
            if (first is null) return null;
            return body.ExceptionHandlers.FirstOrDefault(h =>
                h.HandlerType == ExceptionHandlerType.Catch &&
                h.CatchType.FullName == "System.Exception" &&
                h.TryStart.Offset <= first.Offset);
        }

        private static bool Inside(Instruction? start, Instruction? end, Func<Instruction, bool> predicate)
        {
            if (start is null) return false;
            return InstructionsBetween(start, end).Any(predicate);
        }

        private static System.Collections.Generic.IEnumerable<Instruction> InstructionsBetween(Instruction start, Instruction? end)
        {
            for (var i = start; i is not null && i != end; i = i.Next)
                yield return i;
        }

        private static bool InsideHandler(MethodBody body, Instruction instruction, ExceptionHandlerType kind)
        {
            return body.ExceptionHandlers.Any(h =>
                h.HandlerType == kind &&
                h.HandlerStart.Offset <= instruction.Offset &&
                instruction.Offset < (h.HandlerEnd?.Offset ?? int.MaxValue));
        }

        private static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return instruction.Operand is MethodReference call &&
                   call.Name == name &&
                   call.DeclaringType.FullName == declaringType;
        }

        private static bool LoadsString(Instruction instruction, string text) =>
            instruction.OpCode == OpCodes.Ldstr && instruction.Operand is string s && s == text;

        private static bool ReadsField(Instruction instruction, string name, string declaringType) =>
            instruction.Operand is FieldReference field && field.Name == name && field.DeclaringType.FullName == declaringType &&
            (instruction.OpCode == OpCodes.Ldsfld || instruction.OpCode == OpCodes.Ldfld);

        private static bool StoresField(Instruction instruction, string name) =>
            instruction.Operand is FieldReference field && field.Name == name &&
            (instruction.OpCode == OpCodes.Stfld || instruction.OpCode == OpCodes.Stsfld);
    }
}
