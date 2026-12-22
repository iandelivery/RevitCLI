using Autodesk.Revit.DB;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers.Views
{
    /// <summary>
    /// The two string settings every image export declares, mapped to the
    /// Revit enums. Every declared value has an arm; anything else is the
    /// named error, never a default.
    /// </summary>
    public static class ImageExportFormats
    {
        public static ImageResolution ParseDpi(string dpi) => dpi switch
        {
            "72" => ImageResolution.DPI_72,
            "150" => ImageResolution.DPI_150,
            "300" => ImageResolution.DPI_300,
            "600" => ImageResolution.DPI_600,
            _ => throw ParameterReader.NotOneOf("dpi", ParameterEnums.Dpi)
        };

        public static ImageFileType ParseFileType(string value, string key) => value.ToLowerInvariant() switch
        {
            "png" => ImageFileType.PNG,
            "bmp" => ImageFileType.BMP,
            "jpeg" => ImageFileType.JPEGLossless,
            "tiff" => ImageFileType.TIFF,
            "targa" => ImageFileType.TARGA,
            _ => throw ParameterReader.NotOneOf(key, ParameterEnums.ImageFileType)
        };
    }
}
