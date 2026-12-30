using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class ModuleInitializerAttribute : Attribute { }
}

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The log folder of the test host. The bridge's logger purges the day
    /// files older than 30 days the first time it opens a day file, and the
    /// code under test logs through paths the tests do not redirect, so
    /// the suite points the logger here before any test runs and after
    /// every test that pointed it somewhere else. The real log folder is
    /// never written to or purged by a test run.
    /// </summary>
    internal static class TestLogFolder
    {
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;

        public static readonly string Folder = Path.Combine(
            Path.GetTempPath(), "revit-cli-test-logs-" + Guid.NewGuid().ToString("N"));

#pragma warning disable CA2255
        [ModuleInitializer]
        internal static void Redirect()
        {
            Directory.CreateDirectory(Folder);
            Reset();
        }
#pragma warning restore CA2255

        public static void Reset() => LogDirectoryField.SetValue(null, Folder);
    }
}
