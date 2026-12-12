using System;
using System.Text.RegularExpressions;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Removes local paths from the text that an error response carries.
    /// Each matched path becomes its last segment, so a file name stays
    /// readable while the directory, the user name, and the share drop out.
    /// </summary>
    public static class ErrorSanitizer
    {
        private const string Seg = @"[^\s""'<>|*?:\\/]+";
        private const string Comp = Seg + @"(?: +" + Seg + @"(?=\\))*";
        private const string Sep = @"(?:\\+|/)";
        private const string Rest = @"(?:" + Sep + Comp + @")+";
        private static readonly Regex PathPattern = new Regex(
            @"file:///*[^\s""'<>|?*#]*"
            + @"|(?<![\w:/])/(?:home|Users)/" + Seg + @"(?:" + Sep + Seg + @")*"
            + @"|[A-Za-z]:" + Sep + Comp + Rest
            + @"|\\{2,}" + Comp + Rest,
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly char[] Separators = { '\\', '/' };

        /// <summary>
        /// Returns <paramref name="text"/> with every local path reduced to
        /// its last segment. Never throws.
        /// </summary>
        public static string Sanitize(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return PathPattern.Replace(text, match =>
            {
                var parts = match.Value.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
                return parts[parts.Length - 1];
            });
        }
    }
}
