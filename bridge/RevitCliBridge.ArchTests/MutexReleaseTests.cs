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
    /// The release rule for the named file mutexes (#431 item 3): a method
    /// that calls Mutex.ReleaseMutex also calls WaitHandle.WaitOne, the
    /// wait sits inside the try whose finally calls the release, and the
    /// release runs only behind a conditional branch, which is how
    /// "if (held) mutex.ReleaseMutex()" compiles. An unconditional release
    /// throws when the wait gave up or the mutex was abandoned, so the
    /// branch is part of the rule. The two writers comply today; a new
    /// Mutex site fails this test until it holds the same shape.
    /// </summary>
    public class MutexReleaseTests
    {
        [Fact]
        public void EveryMutexRelease_RunsBehindAConditionalBranch_InTheFinallyOfItsTry()
        {
            using var assembly = CilHelpers.ReadBridge();
            var offenders = new List<string>();

            foreach (var type in CilHelpers.AllTypes(assembly.MainModule.Types))
            {
                foreach (var method in type.Methods.Where(m => m.HasBody))
                {
                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (!CallsRelease(instruction)) continue;
                        var problems = ReleaseShape(method.Body, instruction);
                        if (problems.Count > 0)
                            offenders.Add($"{type.FullName}::{method.Name}: {string.Join("; ", problems)}");
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "A Mutex.ReleaseMutex call misses its release shape (wait in the same try, release in the finally, behind a conditional branch): " +
                string.Join("; ", offenders));
        }

        [Fact]
        public void TheMutexWriters_AreTheTwoKnownSites()
        {
            using var assembly = CilHelpers.ReadBridge();
            var releasers = CilHelpers.AllTypes(assembly.MainModule.Types)
                .SelectMany(type => type.Methods.Where(m => m.HasBody))
                .Where(method => method.Body.Instructions.Any(CallsRelease))
                .Select(method => $"{method.DeclaringType.FullName}::{method.Name}")
                .ToList();

            string[] known = { "RevitCliBridge.JournalFile::Append", "RevitCliBridge.CliLogger::UnderFileMutex" };
            var unexpected = releasers.Except(known).ToList();
            Assert.True(unexpected.Count == 0,
                "A method outside the two writers releases a mutex; hold the release shape the first fact checks: " +
                string.Join("; ", unexpected));
            foreach (var name in known)
                Assert.True(releasers.Contains(name),
                    $"The inventory names {name}, which no longer releases a mutex. Remove the entry.");
        }

        private static List<string> ReleaseShape(MethodBody body, Instruction release)
        {
            var problems = new List<string>();
            var finallyGuard = body.ExceptionHandlers.FirstOrDefault(h =>
                h.HandlerType == ExceptionHandlerType.Finally &&
                CilHelpers.Inside(h.HandlerStart, h.HandlerEnd, i => i == release));
            if (finallyGuard is null)
            {
                problems.Add("the release does not run inside a finally");
                return problems;
            }

            var conditionalBefore = CilHelpers.InstructionsBetween(finallyGuard.HandlerStart, release)
                .Any(i => i.OpCode.FlowControl == FlowControl.Branch ||
                          i.OpCode.FlowControl == FlowControl.Cond_Branch);
            if (!conditionalBefore)
                problems.Add("the release is unconditional; a wait that gave up or adopted an abandoned mutex throws");

            var tryRegion = body.ExceptionHandlers.Where(h => h.HandlerType == ExceptionHandlerType.Finally)
                .Any(h => CilHelpers.Inside(h.TryStart, h.HandlerEnd, i =>
                    CilHelpers.Calls(i, "WaitOne", "System.Threading.WaitHandle")));
            if (!tryRegion)
                problems.Add("no WaitHandle.WaitOne call sits inside a try of this method");

            return problems;
        }

        private static bool CallsRelease(Instruction instruction) =>
            instruction.Operand is MethodReference call &&
            call.Name == "ReleaseMutex" &&
            call.DeclaringType.FullName == "System.Threading.Mutex";
    }
}
