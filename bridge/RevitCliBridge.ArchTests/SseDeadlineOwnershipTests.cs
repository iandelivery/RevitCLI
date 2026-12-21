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
        /// The instructions of HandleAsync and of the state machine and
        /// closures the compiler moved its body into.
        /// </summary>
        private static System.Collections.Generic.List<Instruction> HandleAsyncFamily()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var type = assembly.MainModule.GetType(HandlerType);
            var entry = type.Methods.Single(m => m.Name == "HandleAsync");
            Assert.NotNull(entry.Body);
            var instructions = entry.Body.Instructions.ToList();
            foreach (var nested in type.NestedTypes.Where(n => n.Name.StartsWith("<HandleAsync>", StringComparison.Ordinal)))
            {
                foreach (var method in nested.Methods.Where(m => m.HasBody))
                    instructions.AddRange(method.Body.Instructions);
            }
            Assert.Contains(instructions, i => Calls(i, "WriteSseEventAsync", "RevitCliBridge.Transport.HttpIo"));
            return instructions;
        }

        private static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return instruction.Operand is MethodReference call &&
                   call.Name == name &&
                   call.DeclaringType.FullName == declaringType;
        }
    }
}
