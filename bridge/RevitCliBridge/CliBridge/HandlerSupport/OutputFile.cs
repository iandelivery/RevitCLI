using System.IO;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The output artifact contract for the four handlers that report a
    /// written file: the extension-to-type mapping for a path whose type
    /// the caller did not declare, and the written check a success answer
    /// must pass.
    /// </summary>
    public static class OutputFile
    {
        public static string? DeriveFileType(string path) => null;

        public static string NoMappingError(string path) => string.Empty;

        public static bool IsWritten(string path) => File.Exists(path);

        public static string MissingError(string path) => string.Empty;
    }
}
