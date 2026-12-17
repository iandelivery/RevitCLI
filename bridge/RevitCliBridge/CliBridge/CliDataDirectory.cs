using System;
using System.IO;

namespace RevitCliBridge
{
    /// <summary>
    /// Resolves the revit-cli data root shared by the bridge and the Go client,
    /// so both sides agree on where instance files, the failure journal and
    /// the schema cache live.
    /// </summary>
    public static class CliDataDirectory
    {
        /// <summary>
        /// Resolves the revit-cli folder using a cascading strategy that
        /// mirrors the Go client's DataDir() logic:
        ///   1. REVIT_CLI_DATA_DIR environment variable (explicit override)
        ///   2. %LOCALAPPDATA%\revit-cli (best Windows practice)
        ///   3. %USERPROFILE%\.revit-cli (CLI dot-folder fallback)
        ///   4. %APPDATA%\revit-cli (legacy fallback)
        /// The folders of steps 2 and 3 are created when chosen, because
        /// a folder that cannot be created is no candidate at all.
        /// </summary>
        public static string Resolve()
        {
            var envOverride = Environment.GetEnvironmentVariable("REVIT_CLI_DATA_DIR");
            if (!string.IsNullOrEmpty(envOverride))
                return envOverride;

            try
            {
                var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (!string.IsNullOrEmpty(localAppData))
                {
                    var dir = Path.Combine(localAppData, "revit-cli");
                    Directory.CreateDirectory(dir);
                    return dir;
                }
            }
            catch { }

            try
            {
                var userProfile = Environment.GetEnvironmentVariable("USERPROFILE");
                if (!string.IsNullOrEmpty(userProfile))
                {
                    var dir = Path.Combine(userProfile, ".revit-cli");
                    Directory.CreateDirectory(dir);
                    return dir;
                }
            }
            catch { }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "revit-cli");
        }
    }
}
