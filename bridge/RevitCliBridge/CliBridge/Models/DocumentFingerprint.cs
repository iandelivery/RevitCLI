using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RevitCliBridge.Models
{
    /// <summary>
    /// The fingerprint of a document: the SHA-256 of its title and path.
    /// A destructive grant is bound to it, so a grant given for one
    /// document never covers another, and a Save As changes it, so the
    /// grants die with the old name.
    /// </summary>
    public static class DocumentFingerprint
    {
        /// <summary>Characters in a fingerprint: lowercase hex.</summary>
        public const int Length = 64;

        /// <summary>
        /// The lowercase hex SHA-256 of <c>title|path</c>, either of which
        /// may be null and then reads as empty.
        /// </summary>
        public static string Of(string? title, string? path)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes((title ?? string.Empty) + "|" + (path ?? string.Empty)));
            var text = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
                text.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        /// <summary>
        /// True when <paramref name="text"/> has the shape <see cref="Of"/>
        /// writes: 64 lowercase hex characters.
        /// </summary>
        public static bool IsValid(string? text)
        {
            if (text is null || text.Length != Length) return false;
            foreach (char c in text)
            {
                bool hex = c >= '0' && c <= '9' || c >= 'a' && c <= 'f';
                if (!hex) return false;
            }
            return true;
        }
    }
}
