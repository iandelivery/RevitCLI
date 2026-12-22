using System.IO;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The output artifact contract for the four handlers that report a
    /// written file: the extension-to-type mapping for a path whose type
    /// the caller did not declare, and the written check a success answer
    /// must pass. A file the export did not write, or wrote empty, is an
    /// error — never success with a zero size.
    /// </summary>
    public static class OutputFile
    {
        private static readonly (string Extension, string FileType)[] Map =
        {
            (".png", "png"),
            (".bmp", "bmp"),
            (".jpg", "jpeg"),
            (".jpeg", "jpeg"),
            (".tif", "tiff"),
            (".tiff", "tiff"),
            (".tga", "targa"),
        };

        /// <summary>
        /// The declared file type for the path's extension, or null when
        /// the extension maps to nothing the export commands declare.
        /// </summary>
        public static string? DeriveFileType(string path)
        {
            var extension = Path.GetExtension(path)?.ToLowerInvariant();
            if (string.IsNullOrEmpty(extension))
                return null;
            foreach (var row in Map)
            {
                if (row.Extension == extension)
                    return row.FileType;
            }
            return null;
        }

        public static string NoMappingError(string path) =>
            $"Parameter 'output_path' ('{path}') names an extension the bridge cannot map to a file type. Use png, bmp, jpeg, tiff or targa.";

        /// <summary>
        /// True only when the file exists and carries at least one byte —
        /// the check a success answer about this path must pass.
        /// </summary>
        public static bool IsWritten(string path) =>
            File.Exists(path) && new FileInfo(path).Length > 0;

        public static string MissingError(string path) =>
            $"Revit reported success but no file was written at '{path}'.";
    }
}
