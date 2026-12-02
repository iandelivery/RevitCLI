using System;
using System.Security.Cryptography;
using System.Text;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Content hash for schema ETags: SHA-256 over the UTF-8 bytes, as a
    /// URL-safe Base64 string without padding.
    /// </summary>
    public static class SchemaHash
    {
        public static string Compute(string content)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(content));
                return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            }
        }
    }
}
