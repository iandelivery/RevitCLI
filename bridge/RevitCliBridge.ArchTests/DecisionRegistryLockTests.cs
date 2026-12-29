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
    /// The lock scope of the <c>DecisionRegistry</c> methods that write
    /// the journal, read from the compiled assembly: nothing they run
    /// under the registry lock writes the decision journal. The write
    /// waits on a named mutex and flushes the day file, and the Revit UI
    /// thread polls <c>DecisionRegistry.Get</c> on the same lock, so a
    /// write under the lock stalls Revit's UI for as long as a sibling
    /// bridge process holds the mutex.
    /// </summary>
    public class DecisionRegistryLockTests
    {
        private const string RegistryType = "RevitCliBridge.Decisions.DecisionRegistry";
        private const string JournalType = "RevitCliBridge.Decisions.DecisionJournal";

        [Theory]
        [InlineData("Raise")]
        [InlineData("Decide")]
        [InlineData("Expire")]
        [InlineData("CancelForTask")]
        public void JournalWrites_HappenOnlyAfterReleasingTheRegistryLock(string method)
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var registry = assembly.MainModule.GetType(RegistryType);
            var body = registry.Methods.Single(m => m.Name == method).Body;

            var guard = RegistryLock(body, method);
            Assert.True(Inside(guard.TryStart, guard.TryEnd, i => Calls(i, "Enter", "System.Threading.Monitor")),
                $"DecisionRegistry.{method} takes the registry lock outside the try block its finally guards.");

            var underLock = InstructionsBetween(guard.TryStart, guard.TryEnd).ToList();
            var reached = new HashSet<MethodDefinition>();
            foreach (var instruction in underLock)
                if (RegistryMethod(instruction, registry) is { } callee)
                    Collect(callee, registry, reached);

            var writers = reached
                .Where(callee => callee.Body.Instructions.Any(AppendsToTheJournal))
                .Select(callee => callee.Name)
                .Concat(underLock.Where(AppendsToTheJournal).Select(instruction => instruction.ToString()))
                .ToList();
            Assert.True(writers.Count == 0,
                $"DecisionRegistry.{method} writes the journal under the registry lock, so every UI-thread Get waits on the journal mutex: " +
                string.Join("; ", writers));
            Assert.True(Inside(guard.HandlerEnd, null, AppendsToTheJournal),
                $"DecisionRegistry.{method} no longer writes the journal.");
        }

        private static ExceptionHandler RegistryLock(MethodBody body, string method)
        {
            var guard = body.ExceptionHandlers.SingleOrDefault(h =>
                h.HandlerType == ExceptionHandlerType.Finally &&
                Inside(h.HandlerStart, h.HandlerEnd, i => Calls(i, "Exit", "System.Threading.Monitor")));
            Assert.True(guard is not null, $"DecisionRegistry.{method} does not release the registry lock in a finally.");
            return guard!;
        }

        private static bool AppendsToTheJournal(Instruction instruction)
        {
            if (!(instruction.Operand is MethodReference call) || call.Name != "Append") return false;
            var owner = call.DeclaringType.FullName;
            return owner == RegistryType || owner == JournalType;
        }

        private static MethodDefinition? RegistryMethod(Instruction instruction, TypeDefinition registry)
        {
            if (!(instruction.Operand is MethodReference call)) return null;
            var owner = call.DeclaringType.FullName;
            if (owner != RegistryType && !owner.StartsWith(RegistryType + "/", StringComparison.Ordinal)) return null;
            return WithNested(registry).SelectMany(type => type.Methods).FirstOrDefault(method => method.FullName == call.FullName);
        }

        private static void Collect(MethodDefinition method, TypeDefinition registry, HashSet<MethodDefinition> reached)
        {
            if (method.Body is null || !reached.Add(method)) return;
            foreach (var instruction in method.Body.Instructions)
                if (RegistryMethod(instruction, registry) is { } callee)
                    Collect(callee, registry, reached);
        }

        private static IEnumerable<TypeDefinition> WithNested(TypeDefinition type)
        {
            yield return type;
            foreach (var nested in type.NestedTypes.SelectMany(WithNested))
                yield return nested;
        }

        private static bool Inside(Instruction? start, Instruction? end, Func<Instruction, bool> predicate)
        {
            if (start is null) return false;
            return InstructionsBetween(start, end).Any(predicate);
        }

        private static IEnumerable<Instruction> InstructionsBetween(Instruction? start, Instruction? end)
        {
            for (var i = start; i is not null && i != end; i = i.Next)
                yield return i;
        }

        private static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return instruction.Operand is MethodReference call &&
                   call.Name == name &&
                   call.DeclaringType.FullName == declaringType;
        }
    }
}
