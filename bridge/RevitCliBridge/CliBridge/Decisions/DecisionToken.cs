using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// The single-use token of a decision and the hash the registry keeps of
    /// it. The token is shown once to the person who raised the decision; the
    /// registry stores only its SHA-256, so a leaked record cannot answer the
    /// decision. The plaintext token is never logged.
    /// </summary>
    public static class DecisionToken
    {
        /// <summary>Random bytes behind a token.</summary>
        public const int ByteLength = 32;

        /// <summary>Characters in a token: URL-safe base64 without padding.</summary>
        public const int Length = 43;

        /// <summary>Token failures after which the registry burns the token.</summary>
        public const int FailureLimit = 5;

        /// <summary>
        /// A fresh token and its hash. The token is 32 random bytes as URL-safe
        /// base64 without padding, so it carries <see cref="Length"/> characters
        /// from <c>A-Za-z0-9_-</c> and needs no escaping in a URL or a file name.
        /// </summary>
        public static (string Token, string Hash) Issue()
        {
            var bytes = new byte[ByteLength];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            string token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return (token, HashOf(token));
        }

        /// <summary>
        /// The lowercase hex SHA-256 of the token's UTF-8 bytes.
        /// </summary>
        public static string HashOf(string token)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(token ?? string.Empty));
            var text = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
                text.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        /// <summary>
        /// True when <paramref name="token"/> hashes to <paramref name="hash"/>.
        /// The comparison walks both hex strings whole, so the time does not
        /// depend on where they differ.
        /// </summary>
        public static bool Matches(string token, string hash)
        {
            var given = Encoding.ASCII.GetBytes(HashOf(token));
            var expected = Encoding.ASCII.GetBytes(hash ?? string.Empty);
            if (given.Length != expected.Length) return false;

            int diff = 0;
            for (int i = 0; i < given.Length; i++)
                diff |= given[i] ^ expected[i];
            return diff == 0;
        }
    }
}
