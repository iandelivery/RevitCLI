using System;
using System.Text;
using System.Text.RegularExpressions;

namespace RevitCliBridge.Transport
{
    /// <summary>
    /// The encoding a request body is read with. A Content-Type that names
    /// no charset means UTF-8, because JSON is UTF-8 by definition (RFC
    /// 8259) and <c>HttpListenerRequest.ContentEncoding</c> would otherwise
    /// be the ANSI codepage of the machine and corrupt every non-ASCII
    /// string. A charset the machine cannot name also falls back to UTF-8.
    /// </summary>
    public static class BodyEncoding
    {
        private static readonly Regex Charset =
            new Regex(@"charset\s*=\s*""?([^"";\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static Encoding Resolve(string? contentType)
        {
            if (contentType is null) return Encoding.UTF8;

            var match = Charset.Match(contentType);
            if (!match.Success) return Encoding.UTF8;

            try { return Encoding.GetEncoding(match.Groups[1].Value.Trim('"')); }
            catch (ArgumentException) { return Encoding.UTF8; }
        }
    }
}
