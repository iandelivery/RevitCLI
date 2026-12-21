using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// Who owns a task's deadline on the SSE path, read from the compiled
    /// assembly because the handler needs an HttpListener: the task's own
    /// watcher (<c>TaskInfo.ArmDeadline</c>) and nobody else. The handler
    /// used to run a second budget tied to the client's token and call
    /// <c>SetTimeout</c> when a disconnect cancelled it, writing a running
    /// task as timed out while Revit still ran it.
    /// </summary>
    public class SseDeadlineOwnershipTests
    {
        private const string HandlerType = "RevitCliBridge.Transport.SseExecuteHandler";

        [Fact]
        public void HandleAsync_ArmsTheTaskDeadline_AndNeverTimesOutTheTaskItself()
        {
            var instructions = HandleAsyncFamily();

            Assert.Contains(instructions, i => Calls(i, "ArmDeadline", "RevitCliBridge.Tasks.TaskInfo"));
            Assert.Contains(instructions, i => Calls(i, "get_Tcs", "RevitCliBridge.Tasks.TaskInfo"));
            Assert.DoesNotContain(instructions, i =>
                Calls(i, "SetTimeout", "RevitCliBridge.Tasks.TaskRegistry") ||
                Calls(i, "SetTimeout", "RevitCliBridge.Tasks.TaskStateMachine"));
        }

        /// <summary>
        /// The instructions of every method of the handler and of the
        /// types the compiler nested under it, recursively: the HandleAsync
        /// state machine, the display class, and the heartbeat and frame
        /// sender state machines under that class. The sanity assertions
        /// prove the heartbeat body is in the set before any DoesNotContain
        /// over it is trusted.
        /// </summary>
        private static System.Collections.Generic.List<Instruction> HandleAsyncFamily()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var instructions = WithNested(assembly.MainModule.GetType(HandlerType))
                .SelectMany(type => type.Methods.Where(m => m.HasBody))
                .SelectMany(method => method.Body.Instructions)
                .ToList();

            Assert.Contains(instructions, i => Calls(i, "WriteSseEventAsync", "RevitCliBridge.Transport.HttpIo"));
            Assert.Contains(instructions, i => i.OpCode == OpCodes.Ldstr && (string?)i.Operand == "heartbeat");
            Assert.Contains(instructions, i => Calls(i, "Cancel", "System.Threading.CancellationTokenSource"));
            Assert.Contains(instructions, i => i.OpCode == OpCodes.Ldstr && (string?)i.Operand == "sse_client_gone_before_enqueue");
            return instructions;
        }

        private static System.Collections.Generic.IEnumerable<TypeDefinition> WithNested(TypeDefinition type)
        {
            yield return type;
            foreach (var nested in type.NestedTypes.SelectMany(WithNested))
                yield return nested;
        }

        private static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return instruction.Operand is MethodReference call &&
                   call.Name == name &&
                   call.DeclaringType.FullName == declaringType;
        }
    }
}
