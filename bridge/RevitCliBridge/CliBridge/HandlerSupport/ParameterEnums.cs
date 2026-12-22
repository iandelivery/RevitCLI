namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The declared values of the string parameters a handler maps to a
    /// Revit enum. The schema's <c>enum_values</c> and the mapping's switch
    /// arms read the same list, so every value the schema declares has an
    /// arm and the last arm's error names the whole set.
    /// </summary>
    public static class ParameterEnums
    {
        public static readonly string[] Dpi = { "72", "150", "300", "600" };
        public static readonly string[] ImageFileType = { "png", "bmp", "jpeg", "tiff", "targa" };
        public static readonly string[] DuplicateMode = { "duplicate", "with_detailing", "as_dependent" };
        public static readonly string[] HorizontalAlignment = { "left", "center", "right" };
        public static readonly string[] VerticalAlignment = { "top", "middle", "bottom" };
        public static readonly string[] SearchOperator = { "eq", "neq", "contains", "gt", "lt", "empty", "notempty" };
    }
}
