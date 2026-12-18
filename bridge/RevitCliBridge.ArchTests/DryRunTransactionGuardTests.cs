using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// Truthful-commit rules for <c>DryRunTransaction</c>, read from the
    /// compiled assembly because the class needs a live Revit transaction.
    /// A handler must not answer with success over a rolled-back model, and
    /// a rollback that throws must not replace the exception that unwound
    /// the handler.
    /// </summary>
    public class DryRunTransactionGuardTests
    {
        private const string TypeName = "RevitCliBridge.Handlers.DryRunTransaction";
        private const string TransactionType = "Autodesk.Revit.DB.Transaction";

        [Fact]
        public void Commit_ReadsTheStatusAfterCommitting_AndThrows()
        {
            var body = Method("Commit").Body;

            int commitCall = IndexOfCall(body, "Commit");
            int statusRead = IndexOfCall(body, "GetStatus");
            int thrown = IndexOfThrow(body);

            Assert.True(commitCall >= 0, "Commit() no longer calls Transaction.Commit().");
            Assert.True(statusRead > commitCall,
                "Commit() does not read Transaction.GetStatus() after Transaction.Commit() returns, " +
                "so a rolled-back or pending commit reads as success.");
            Assert.True(thrown > statusRead,
                "Commit() reads the status but throws nothing afterwards.");
        }

        [Fact]
        public void Dispose_RollsBackOnlyAfterReadingTheState_AndOnlyInsideACatch()
        {
            var body = Method("Dispose").Body;
            var rollBacks = body.Instructions.Where(i => Calls(i, "RollBack")).ToList();

            Assert.NotEmpty(rollBacks);
            foreach (var rollBack in rollBacks)
            {
                Assert.True(ReadsStateBefore(body, rollBack),
                    $"Dispose() calls Transaction.RollBack() at IL {rollBack.Offset:x4} without reading " +
                    "HasStarted(), HasEnded() or GetStatus() first, so it rolls back a transaction that never started.");
                Assert.True(IsInsideCatchAll(body, rollBack),
                    $"Dispose() calls Transaction.RollBack() at IL {rollBack.Offset:x4} outside a catch. " +
                    "A throwing RollBack() then replaces the exception that unwound the handler.");
            }
        }

        private static MethodDefinition Method(string name)
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var type = assembly.MainModule.GetType(TypeName);
            var method = type.Methods.Single(m => m.Name == name && !m.HasParameters);
            Assert.NotNull(method.Body);
            return method;
        }

        private static int IndexOfCall(MethodBody body, string name)
        {
            for (var i = 0; i < body.Instructions.Count; i++)
            {
                if (Calls(body.Instructions[i], name)) return i;
            }
            return -1;
        }

        private static int IndexOfThrow(MethodBody body)
        {
            for (var i = 0; i < body.Instructions.Count; i++)
            {
                if (body.Instructions[i].OpCode == OpCodes.Throw) return i;
            }
            return -1;
        }

        private static bool Calls(Instruction instruction, string name)
        {
            return instruction.Operand is MethodReference call &&
                   call.Name == name &&
                   call.DeclaringType.FullName == TransactionType;
        }

        private static bool ReadsStateBefore(MethodBody body, Instruction rollBack)
        {
            return body.Instructions.TakeWhile(i => i != rollBack)
                .Any(i => Calls(i, "HasStarted") || Calls(i, "HasEnded") || Calls(i, "GetStatus"));
        }

        private static bool IsInsideCatchAll(MethodBody body, Instruction instruction)
        {
            return body.ExceptionHandlers.Any(handler =>
                handler.HandlerType == ExceptionHandlerType.Catch &&
                handler.CatchType.FullName == "System.Exception" &&
                handler.TryStart.Offset <= instruction.Offset &&
                instruction.Offset < (handler.TryEnd?.Offset ?? int.MaxValue));
        }
    }
}
