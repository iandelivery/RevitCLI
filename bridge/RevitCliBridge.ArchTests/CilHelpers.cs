using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The CIL walk the lock lints share: one read of the compiled bridge
    /// assembly, the monitor regions a finally guards, and the callees a
    /// set of instructions reaches inside the assembly.
    /// </summary>
    internal static class CilHelpers
    {
        internal static AssemblyDefinition ReadBridge()
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll");
            return AssemblyDefinition.ReadAssembly(path);
        }

        internal static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                yield return type;
                foreach (var nested in AllTypes(type.NestedTypes))
                    yield return nested;
            }
        }

        /// <summary>
        /// Every try block whose finally calls Monitor.Exit, which is how
        /// every lock statement in the bridge compiles. A body with two
        /// lock statements yields two regions.
        /// </summary>
        internal static IEnumerable<ExceptionHandler> MonitorRegions(MethodBody body)
        {
            return body.ExceptionHandlers.Where(h =>
                h.HandlerType == ExceptionHandlerType.Finally &&
                Inside(h.HandlerStart, h.HandlerEnd, i => Calls(i, "Exit", "System.Threading.Monitor")));
        }

        internal static bool CallsMonitorEnter(Instruction instruction) =>
            Calls(instruction, "Enter", "System.Threading.Monitor");

        /// <summary>
        /// Every method of the assembly the instructions call, directly or
        /// through other assembly methods. Constructors count, so a
        /// FileStream opened through new is seen.
        /// </summary>
        internal static HashSet<MethodDefinition> ReachableCallees(IEnumerable<Instruction> instructions, ModuleDefinition module)
        {
            var reached = new HashSet<MethodDefinition>();
            foreach (var instruction in instructions)
                if (Callee(instruction, module) is { } callee)
                    Collect(callee, module, reached);
            return reached;
        }

        private static void Collect(MethodDefinition method, ModuleDefinition module, HashSet<MethodDefinition> reached)
        {
            if (method.Body is null || !reached.Add(method)) return;
            foreach (var instruction in method.Body.Instructions)
                if (Callee(instruction, module) is { } callee)
                    Collect(callee, module, reached);
        }

        private static MethodDefinition? Callee(Instruction instruction, ModuleDefinition module)
        {
            if (instruction.Operand is not MethodReference call) return null;
            MethodDefinition resolved;
            try
            {
                resolved = call.Resolve();
            }
            catch (AssemblyResolutionException)
            {
                return null;
            }
            if (resolved is null || resolved.Body is null) return null;
            if (resolved.Module != module) return null;
            return resolved;
        }

        internal static bool Inside(Instruction? start, Instruction? end, Func<Instruction, bool> predicate)
        {
            if (start is null) return false;
            return InstructionsBetween(start, end).Any(predicate);
        }

        internal static IEnumerable<Instruction> InstructionsBetween(Instruction? start, Instruction? end)
        {
            for (var i = start; i is not null && i != end; i = i.Next)
                yield return i;
        }

        internal static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return instruction.Operand is MethodReference call &&
                   call.Name == name &&
                   call.DeclaringType.FullName == declaringType;
        }
    }
}
