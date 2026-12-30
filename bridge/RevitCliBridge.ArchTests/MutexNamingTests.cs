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
    /// The mutex names of the journals, read from the compiled assembly:
    /// the only literal that starts with the mutex prefix sits in
    /// <c>JournalFile</c>, so every journal names its mutex for its folder
    /// through <c>JournalFile.MutexNameFor</c> and no journal can drift
    /// back to a name of its own. <c>CliLogger</c> is allowlisted until its
    /// mutex follows the same rule.
    /// </summary>
    public class MutexNamingTests
    {
        private const string Prefix = "Global\\RevitCliBridge";
        private const string Owner = "RevitCliBridge.JournalFile";

        private static readonly string[] Allowlisted = { "RevitCliBridge.CliLogger" };

        [Fact]
        public void MutexNameLiterals_LiveOnlyInJournalFile()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            var offenders = new List<string>();
            foreach (var type in AllTypes(assembly.MainModule.Types))
            {
                foreach (var method in type.Methods.Where(m => m.HasBody))
                {
                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (instruction.OpCode != OpCodes.Ldstr || instruction.Operand is not string text) continue;
                        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                        if (type.FullName == Owner || Allowlisted.Contains(type.FullName)) continue;
                        offenders.Add($"{type.FullName}.{method.Name} loads \"{text}\"");
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "A mutex name is spelled outside JournalFile; name it through JournalFile.MutexNameFor: " +
                string.Join("; ", offenders));
        }

        private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                yield return type;
                foreach (var nested in AllTypes(type.NestedTypes))
                    yield return nested;
            }
        }
    }
}
