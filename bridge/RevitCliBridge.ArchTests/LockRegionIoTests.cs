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
    /// The lock regions of the bridge, read from the compiled assembly:
    /// nothing a lock region runs writes a file, opens a file, flushes a
    /// stream or waits on another process. A lock statement compiles to a
    /// try whose finally calls Monitor.Exit, so that finally marks each
    /// region. The walk collects the instructions inside the region and
    /// every method of the assembly they reach, and fails when any of them
    /// calls System.IO on a file, a journal append or WaitForExit. The
    /// allowlist names the deliberate exceptions and their reasons; an
    /// entry whose method is gone fails the test, so the list cannot rot.
    /// </summary>
    public class LockRegionIoTests
    {
        /// <summary>
        /// Every WaitHandle.WaitOne site in the assembly. The CIL names
        /// WaitHandle for a mutex wait and an event wait alike, so the
        /// inventory is the closed list of all blocking waits: the two
        /// file-mutex writers and the three event waiters that own no
        /// resource. A new blocking wait shows up here and states its role
        /// or reroutes through the writers.
        /// </summary>
        private static readonly (string Method, string Role)[] WaitSites =
        {
            ("RevitCliBridge.JournalFile::Append", "file mutex, wait per call site"),
            ("RevitCliBridge.CliLogger::UnderFileMutex", "file mutex, unbounded, writer thread"),
            ("RevitCliBridge.Host.HostMonitor::Loop", "stop event, the probe's own shutdown"),
            ("RevitCliBridge.Hosting.ConfigReloadCoordinator::Run", "reload signal, the coordinator's own thread"),
            ("RevitCliBridge.Hosting.ConfigReloadCoordinator::WaitForQuietWindow", "reload signal with a budget, shutdown drain"),
        };
        private static readonly (string Method, string Reason)[] Allowlist =
        {
            ("RevitCliBridge.Tasks.TaskInfo::TrySetStatus",
                "the transition line lands before the SSE frame reports the transition, under the lock that keeps the frame order; the write waits at most JournalFile.MutexWait"),
            ("RevitCliBridge.Tasks.TaskInfo::TrySetTimeout",
                "folds TrySetStatus under the task lock, so the deadline answers with one legal outcome and its line; the write is TrySetStatus's"),
            ("RevitCliBridge.Tasks.TaskInfo::SetLateOutcome",
                "the late-outcome line lands under the lock that releases the request id, so a retry cannot reuse the id before the line; the write waits at most JournalFile.MutexWait"),
            ("RevitCliBridge.Hosting.CliBridgeStateManager::Initialize",
                "startup: the failure purge, the lost-operation scan and the decision recovery run once, before the server accepts a request"),
            ("RevitCliBridge.Hosting.CliBridgeStateManager::Toggle",
                "the toggle runs the startup purge, the lost-operation scan and the decision recovery on a user action, before the server accepts again; the lost-operation marks wait JournalFile.ArrivalWait and the purges delete what they can without a mutex"),
            ("RevitCliBridge.Tasks.TaskRegistry::Submit",
                "the arrival line answers HTTP 503 on a failed write, so the task registry holds SubmitLock across it; the arrival write waits JournalFile.ArrivalWait (5 s) on the HTTP thread"),
            ("RevitCliBridge.Models.CliBridgeConfigLoader::Bootstrap",
                "the first config load reads the file once under the bootstrap lock, before any thread can read a snapshot; the file is small and local"),
        };

        private static readonly string[] ForbiddenNames =
        {
            "System.IO.FileStream",
            "System.IO.StreamWriter",
            "System.IO.Stream",
            "System.IO.File",
            "System.IO.Directory",
            "System.Diagnostics.Process",
            "RevitCliBridge.JournalFile",
            "RevitCliBridge.Operations.OperationLedger",
            "RevitCliBridge.Decisions.DecisionJournal",
            "RevitCliBridge.FailureJournal",
        };

        private static readonly string[] ForbiddenMembers =
        {
            ".ctor",
            "Append",
            "RecordTransition",
            "Flush",
            "WaitForExit",
            "Exists",
            "Delete",
            "Move",
            "Copy",
            "ReadAllText",
            "WriteAllText",
            "AppendAllText",
            "ReadAllLines",
            "WriteAllLines",
            "GetFiles",
            "CreateDirectory",
            "Open",
            "OpenRead",
            "OpenWrite",
            "Start",
        };

        [Fact]
        public void LockRegions_ReachNoFileIoJournalAppendOrWaitForExit()
        {
            using var assembly = CilHelpers.ReadBridge();
            var types = CilHelpers.AllTypes(assembly.MainModule.Types).ToList();
            var offenders = new List<string>();

            foreach (var type in types)
            {
                foreach (var method in type.Methods.Where(m => m.HasBody))
                {
                    foreach (var region in CilHelpers.MonitorRegions(method.Body))
                    {
                        var inside = CilHelpers.InstructionsBetween(region.TryStart, region.HandlerEnd)
                            .Where(i => !CilHelpers.CallsMonitorEnter(i) && !CilHelpers.Calls(i, "Exit", "System.Threading.Monitor"))
                            .ToList();
                        if (inside.Count == 0) continue;

                        foreach (var callee in CilHelpers.ReachableCallees(inside, assembly.MainModule))
                        {
                            var hit = NameForbiddenCall(callee);
                            if (hit is not null)
                                offenders.Add($"{type.FullName}::{method.Name} reaches {callee.FullName} -> {hit}");
                        }
                        foreach (var instruction in inside)
                        {
                            if (instruction.Operand is not MethodReference call) continue;
                            MethodDefinition? resolved;
                            try { resolved = call.Resolve(); }
                            catch (Mono.Cecil.AssemblyResolutionException) { continue; }
                            var hit = NameForbiddenCall(resolved);
                            if (hit is not null)
                                offenders.Add($"{type.FullName}::{method.Name} calls {call.FullName} -> {hit}");
                        }
                    }
                }
            }

            offenders = offenders
                .Distinct()
                .Where(o => !Allowlist.Any(a => o.StartsWith(a.Method + " ", StringComparison.Ordinal)))
                .ToList();

            foreach (var (name, _) in Allowlist)
            {
                var parts = name.Split(new[] { "::" }, StringSplitOptions.None);
                var owningType = parts[0];
                var methodName = parts[1];
                Assert.True(types.Any(t => t.FullName == owningType && t.Methods.Any(m => m.Name == methodName)),
                    $"The allowlist names {name}, which no longer exists. Remove the entry or move the reason onto the code.");
            }

            Assert.True(offenders.Count == 0,
                "A lock region reaches file I/O, a journal append or WaitForExit: " +
                string.Join("; ", offenders));
        }

        [Fact]
        public void BlockingWaits_AreOnlyTheNamedSites()
        {
            using var assembly = CilHelpers.ReadBridge();
            var waiters = CilHelpers.AllTypes(assembly.MainModule.Types)
                .SelectMany(type => type.Methods.Where(m => m.HasBody))
                .Where(method => method.Body.Instructions.Any(
                    i => CilHelpers.Calls(i, "WaitOne", "System.Threading.WaitHandle")))
                .Select(method => $"{method.DeclaringType.FullName}::{method.Name}")
                .ToList();
            var named = WaitSites.Select(site => site.Method).ToList();

            var unexpected = waiters.Except(named).ToList();
            Assert.True(unexpected.Count == 0,
                "A blocking wait outside the named sites; state its role in the inventory or reroute the work through JournalFile.Append or CliLogger: " +
                string.Join("; ", unexpected));

            foreach (var name in named)
                Assert.True(waiters.Contains(name),
                    $"The inventory names {name}, which no longer waits. Remove the entry.");
        }

        private static string? NameForbiddenCall(MethodDefinition? callee)
        {
            if (callee is null) return null;
            var owner = callee.DeclaringType.FullName;
            if (!ForbiddenNames.Contains(owner)) return null;
            if (!ForbiddenMembers.Contains(callee.Name)) return null;
            return callee.Name;
        }
    }
}
