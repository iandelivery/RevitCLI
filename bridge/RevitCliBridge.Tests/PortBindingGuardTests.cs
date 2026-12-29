using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Source guard for this test project: no test listens on a chosen TCP
    /// port, because a live bridge or a shared runner may hold that port and
    /// fail the test for a reason outside the code under test. A test that
    /// needs a real listener binds port 0 and reads the port the OS assigned.
    /// </summary>
    public class PortBindingGuardTests
    {
        private const string OwnFile = "PortBindingGuardTests.cs";

        [Fact]
        public void TestSources_NeverListenOnAChosenPort()
        {
            var listener = new Regex(@"(?:new\s+TcpListener|TcpListener\s*\.\s*Create)\s*\(([^)]*)\)");
            var bindCall = new Regex(@"\.Bind\s*\(");
            var offenders = new List<string>();

            foreach (string path in SourceFiles())
            {
                string source = File.ReadAllText(path);
                string name = Path.GetFileName(path);
                foreach (Match match in listener.Matches(source))
                {
                    string[] arguments = match.Groups[1].Value.Split(',');
                    if (arguments[arguments.Length - 1].Trim() != "0")
                    {
                        offenders.Add($"{name}: TcpListener({match.Groups[1].Value})");
                    }
                }
                if (bindCall.IsMatch(source))
                {
                    offenders.Add($"{name}: Bind(");
                }
            }

            Assert.True(offenders.Count == 0,
                "A test listens on a chosen port. Bind port 0 and read the assigned port instead: " +
                string.Join("; ", offenders));
        }

        private static IEnumerable<string> SourceFiles([CallerFilePath] string sourceFile = "")
        {
            string projectDirectory = Path.GetDirectoryName(sourceFile)!;
            string bin = Path.Combine(projectDirectory, "bin") + Path.DirectorySeparatorChar;
            string obj = Path.Combine(projectDirectory, "obj") + Path.DirectorySeparatorChar;
            foreach (string path in Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories))
            {
                bool buildOutput = path.StartsWith(bin, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(obj, StringComparison.OrdinalIgnoreCase);
                if (Path.GetFileName(path) == OwnFile || buildOutput)
                {
                    continue;
                }
                yield return path;
            }
        }
    }
}
