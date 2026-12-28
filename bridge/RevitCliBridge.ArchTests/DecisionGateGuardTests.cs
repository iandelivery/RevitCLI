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
    /// The gate path of <c>DecisionHost.AuthorizeDestructive</c>, read from
    /// the compiled assembly because the gate needs Revit's task registry
    /// and a live UI thread: once <c>DecisionGate.Authorize</c> settles, the
    /// host closes that decision's window itself, before the caller runs
    /// the handler. The window's own timer used to be the only closer, and
    /// a remote answer that released the parked task left the window on
    /// screen behind the handler (issue #401).
    /// </summary>
    public class DecisionGateGuardTests
    {
        private const string Host = "RevitCliBridge.Hosting.DecisionHost";
        private const string Gate = "RevitCliBridge.Decisions.DecisionGate";
        private const string Window = "RevitCliBridge.Decisions.DecisionWindow";

        private static (int Authorize, int ForceClose) Indices()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(
                Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var method = assembly.MainModule.GetType(Host).Methods
                .Single(m => m.Name == "AuthorizeDestructive");
            var body = method.Body.Instructions;

            int authorize = Index(body, i => Calls(i, "Authorize", Gate));
            int forceClose = Index(body, i => Calls(i, "ForceClose", Window));
            return (authorize, forceClose);
        }

        [Fact]
        public void AuthorizeDestructive_ClosesTheDecisionsWindow_AfterTheGateSettled()
        {
            var (authorize, forceClose) = Indices();

            Assert.True(authorize >= 0, "DecisionHost.AuthorizeDestructive never calls DecisionGate.Authorize.");
            Assert.True(forceClose > authorize,
                "DecisionHost.AuthorizeDestructive does not call DecisionWindow.ForceClose after DecisionGate.Authorize, " +
                "so a remotely answered decision leaves its window on screen while the handler runs.");
        }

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

        private static bool Calls(Instruction instruction, string name, string declaringType)
        {
            return (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt)
                && instruction.Operand is MethodReference called
                && called.Name == name
                && called.DeclaringType.FullName == declaringType;
        }
    }
}
