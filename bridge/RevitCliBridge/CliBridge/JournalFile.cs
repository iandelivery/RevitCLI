using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RevitCliBridge
{
    /// <summary>
    /// The append rule behind the decision journal, the failure journal
    /// and the operation ledger. Each journal's mutex is named for the
    /// folder the OS opens, so two spellings of one folder contend and two
    /// folders never do.
    /// </summary>
    public static class JournalFile
    {
        private const string MutexNamePrefix = "Global\\RevitCliBridge.";

        /// <summary>
        /// The lowercase hex SHA-256 of the UTF-8 bytes of <paramref name="text"/>.
        /// </summary>
        public static string Sha256Hex(string text)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
            var hex = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
                hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }

        /// <summary>
        /// The folder as one key: trailing separators trimmed, the full
        /// path, upper case. A folder <see cref="Path.GetFullPath"/> refuses
        /// comes back as given, so a bad data directory fails when a write
        /// opens it and never when a journal is built.
        /// </summary>
        public static string Key(string folder)
        {
            try
            {
                return Path.GetFullPath(folder.TrimEnd('\\', '/')).ToUpperInvariant();
            }
            catch (Exception)
            {
                return folder;
            }
        }

        /// <summary>
        /// The mutex of the <paramref name="kind"/> journal that writes
        /// under <paramref name="folder"/>.
        /// </summary>
        public static string MutexNameFor(string kind, string folder) =>
            MutexNamePrefix + kind + "." + Sha256Hex(Key(folder));
    }
}
