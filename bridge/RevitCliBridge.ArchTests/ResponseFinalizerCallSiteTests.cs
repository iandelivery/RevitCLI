using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The response finalizer has one call site, <c>CommandRouter.Execute</c>,
    /// read from the compiled assembly. The unit field rewrites are
    /// conversions that must run once, so a second call site anywhere,
    /// including a nested compiler-generated method, fails this rule.
    /// </summary>
    public class ResponseFinalizerCallSiteTests
    {
        private const string Finalizer = "RevitCliBridge.ResponseFinalizer";

        [Fact]
        public void Run_IsCalledFromCommandRouterExecuteOnly()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(
                Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));

            var callers = assembly.MainModule.GetTypes()
                .SelectMany(t => t.Methods.Where(m => m.HasBody))
                .Where(m => m.Body.Instructions.Any(i =>
                    (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
                    && i.Operand is MethodReference called
                    && called.DeclaringType.FullName == Finalizer
                    && called.Name == "Run"))
                .ToList();

            Assert.Single(callers);
            Assert.Equal("RevitCliBridge.CommandRouter", callers[0].DeclaringType.FullName);
            Assert.Equal("Execute", callers[0].Name);
        }
    }
}
