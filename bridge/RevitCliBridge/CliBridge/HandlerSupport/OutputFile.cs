using System;
using System.IO;
using System.Linq;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The output artifact contract for the four handlers that report a
    /// written file: the extension-to-type mapping for a path whose type
    /// the caller did not declare, the refusal for a declared type that
    /// disagrees with the path, the path Revit writes for a type, and
    /// the written check a success answer must pass. A file the export
    /// did not write, or wrote empty, is an error — never success with a
    /// zero size.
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
        /// The refusal for a declared file type that disagrees with the
        /// path's extension, or null when they agree or the path has no
        /// extension. Revit writes the image under the declared type's
        /// extension, so a disagreement leaves the requested path empty
        /// and a sibling file behind.
        /// </summary>
        public static string? TypeMismatchError(string path, string fileType)
        {
            var derived = DeriveFileType(path);
            if (derived == fileType || string.IsNullOrEmpty(Path.GetExtension(path)))
                return null;
            var extensions = Map.Where(row => row.FileType == fileType).Select(row => row.Extension);
            return $"Parameter 'output_path' must end in {string.Join(" or ", extensions)} for file_type {fileType}. Got '{path}'.";
        }

        private static readonly (string FileType, string Extension)[] RevitExtensions =
        {
            ("png", ".png"),
            ("bmp", ".bmp"),
            ("jpeg", ".jpg"),
            ("tiff", ".tif"),
            ("targa", ".tga"),
        };

        /// <summary>
        /// The path Revit writes for the file type: the type's own
        /// extension replaces an alias such as .jpeg or .tiff and follows
        /// a path that has none. Other paths come back unchanged.
        /// </summary>
        public static string CanonicalPath(string path, string fileType)
        {
            var extension = RevitExtensions.First(row => row.FileType == fileType).Extension;
            return path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                ? path
                : Path.ChangeExtension(path, extension);
        }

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
