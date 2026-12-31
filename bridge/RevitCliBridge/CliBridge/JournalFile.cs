using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Hosting;

namespace RevitCliBridge
{
    /// <summary>
    /// The append rule behind the decision journal, the failure journal
    /// and the operation ledger. Each journal's mutex is named for the
    /// folder the OS opens, so two spellings of one folder contend and two
    /// folders never do. A line goes to today's day file under that mutex
    /// after a wait the caller chooses, a torn last line is closed first,
    /// and the file is never rewritten. The caller serializes the line and
    /// logs a failure; this class counts it per journal.
    /// </summary>
    public static class JournalFile
    {
        /// <summary>The wait for a line written under the task or the registry lock.</summary>
        public static readonly TimeSpan MutexWait = TimeSpan.FromMilliseconds(200);

        /// <summary>The wait for the ledger's arrival line, written on an HTTP thread.</summary>
        public static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(5);

        private const string MutexNamePrefix = "Global\\RevitCliBridge.";
        private const string DayFormat = "yyyy-MM-dd";
        private const int TailBytes = 64 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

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

        /// <summary>
        /// The day file of <paramref name="localTime"/> under <paramref name="folder"/>.
        /// </summary>
        public static string DayPath(string folder, DateTime localTime) =>
            Path.Combine(folder, localTime.ToString(DayFormat, CultureInfo.InvariantCulture) + ".jsonl");

        /// <summary>
        /// Every day file under <paramref name="folder"/> with its date, in
        /// no order. A file whose name is not a day is left out, and a
        /// folder that does not exist has none.
        /// </summary>
        public static IEnumerable<(DateTime Date, string Path)> DayFiles(string folder)
        {
            if (!Directory.Exists(folder))
                return Enumerable.Empty<(DateTime Date, string Path)>();

            return Directory.GetFiles(folder, "*.jsonl")
                .Select(path => (Date: ParseDay(Path.GetFileNameWithoutExtension(path)), Path: path))
                .Where(day => day.Date.HasValue)
                .Select(day => (Date: day.Date!.Value, Path: day.Path));
        }

        /// <summary>
        /// Deletes the day files under <paramref name="folder"/> more than
        /// <paramref name="retentionDays"/> days older than <paramref name="today"/>
        /// and returns how many it deleted. A day file another process
        /// still holds is logged as <c>journal_purge_skipped</c> and left
        /// for the next purge. Nothing else in the folder is touched.
        /// </summary>
        public static int PurgeOldDays(string folder, DateTime today, int retentionDays)
        {
            var oldestDay = today.Date.AddDays(-retentionDays);
            int deleted = 0;
            foreach (var day in DayFiles(folder).Where(day => day.Date < oldestDay).ToList())
            {
                try
                {
                    File.Delete(day.Path);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CliLogger.Warn("journal_purge_skipped",
                        ("file", Path.GetFileName(day.Path)), ("error", ex.Message));
                }
            }
            return deleted;
        }

        /// <summary>
        /// Every complete line of the day files under
        /// <paramref name="folder"/>, oldest file and oldest line first.
        /// </summary>
        public static IEnumerable<string> CompleteLinesOldestFirst(string folder) =>
            DayFiles(folder).OrderBy(day => day.Date)
                .Select(day => day.Path)
                .SelectMany(ForwardLines);

        /// <summary>
        /// Every complete line of the day files under
        /// <paramref name="folder"/>, newest file and newest line first.
        /// </summary>
        public static IEnumerable<string> CompleteLinesNewestFirst(string folder) =>
            CompleteLinesNewestFirst(DayFiles(folder)
                .OrderByDescending(day => day.Date)
                .Select(day => day.Path));

        /// <summary>
        /// Every complete line of <paramref name="files"/>, newest first,
        /// as the caller orders them. Lazy: the caller that stops early
        /// never reads past what it consumed.
        /// </summary>
        public static IEnumerable<string> CompleteLinesNewestFirst(IEnumerable<string> files)
        {
            foreach (var file in files)
                foreach (var line in BackwardLines(file))
                    yield return line;
        }

        /// <summary>
        /// The complete lines of one day file, first line first. A line
        /// counts as complete only when a line break follows it, so a torn
        /// last line is left out. Lines are read one at a time, so a file
        /// of any size costs one line of memory.
        /// </summary>
        private static IEnumerable<string> ForwardLines(string file)
        {
            using var stream = OpenRead(file);
            bool torn = EndsMidLine(stream);
            stream.Seek(0, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Utf8);

            string? current = reader.ReadLine();
            while (current is not null)
            {
                var next = reader.ReadLine();
                if (next is null)
                {
                    if (!torn && current.Length > 0) yield return current;
                    yield break;
                }
                if (current.Length > 0) yield return current;
                current = next;
            }
        }

        /// <summary>
        /// The complete lines of one day file, last line first, read
        /// backwards in chunks, so a reader that stops after a few lines
        /// reads a few chunks. The bytes of a line split by a chunk
        /// boundary are assembled before they are decoded.
        /// </summary>
        private static IEnumerable<string> BackwardLines(string file)
        {
            using var stream = OpenRead(file);
            long end = stream.Length;
            if (end == 0) yield break;
            bool tornTail = EndsMidLine(stream);

            var pending = new List<byte>();
            var chunk = new byte[TailBytes];
            bool firstChunk = true;
            while (end > 0)
            {
                int take = (int)Math.Min(end, TailBytes);
                stream.Seek(end - take, SeekOrigin.Begin);
                int read = 0;
                while (read < take)
                {
                    int readNow = stream.Read(chunk, read, take - read);
                    if (readNow <= 0) break;
                    read += readNow;
                }
                end -= read;

                int lineEnd = Array.LastIndexOf(chunk, (byte)'\n', read - 1, read);
                if (lineEnd < 0)
                {
                    PrependRange(pending, chunk, read);
                    continue;
                }

                var head = new byte[read - lineEnd - 1];
                Array.Copy(chunk, lineEnd + 1, head, 0, head.Length);
                if (!(firstChunk && tornTail) && head.Length + pending.Count > 0)
                {
                    var line = new byte[head.Length + pending.Count];
                    Array.Copy(head, line, head.Length);
                    pending.CopyTo(line, head.Length);
                    yield return Utf8.GetString(line);
                }
                pending.Clear();

                while (lineEnd > 0)
                {
                    int lineStart = lineEnd > 1
                        ? Array.LastIndexOf(chunk, (byte)'\n', lineEnd - 2, lineEnd - 1) + 1
                        : 0;
                    if (lineEnd > lineStart)
                        yield return Utf8.GetString(chunk, lineStart, lineEnd - lineStart);
                    lineEnd = lineStart;
                }

                int firstBreak = Array.IndexOf(chunk, (byte)'\n', 0, read);
                if (end > 0 && firstBreak > 0)
                    PrependRange(pending, chunk, firstBreak);
                firstChunk = false;
            }
        }

        /// <summary>Puts <paramref name="count"/> bytes of
        /// <paramref name="source"/> in front of
        /// <paramref name="pending"/>, the start of a line whose end a
        /// chunk further right already holds.</summary>
        private static void PrependRange(List<byte> pending, byte[] source, int count)
        {
            var combined = new byte[count + pending.Count];
            Array.Copy(source, 0, combined, 0, count);
            pending.CopyTo(combined, count);
            pending.Clear();
            pending.AddRange(combined);
        }

        /// <summary>Whether the file's last byte is not a line break.</summary>
        private static bool EndsMidLine(FileStream stream)
        {
            if (stream.Length == 0) return false;
            stream.Seek(-1, SeekOrigin.End);
            return stream.ReadByte() != '\n';
        }

        private static FileStream OpenRead(string file) =>
            new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        /// <summary>
        /// Appends one line to today's day file under <paramref name="folder"/>.
        /// </summary>
        public static bool Append(string folder, string kind, TimeSpan wait, bool durable, Func<long, string> line) =>
            Append(folder, kind, DateTime.Now, wait, durable, line);

        /// <summary>
        /// Appends one line to the day file of <paramref name="localTime"/>
        /// under <paramref name="folder"/>, as UTF-8 without a BOM and after
        /// a line break when the file does not end in one. <paramref name="line"/>
        /// runs under the mutex with the sequence number of the last complete
        /// line, 0 when there is none, and returns the text to write. The file
        /// is flushed to disk when <paramref name="durable"/> is true and to
        /// the OS otherwise. Throws <see cref="TimeoutException"/> when the
        /// mutex of the <paramref name="kind"/> journal is not taken within
        /// <paramref name="wait"/>. Every failure is counted for the kind
        /// before it is rethrown.
        /// </summary>
        public static bool Append(string folder, string kind, DateTime localTime, TimeSpan wait, bool durable, Func<long, string> line)
        {
            try
            {
                Directory.CreateDirectory(folder);
                using var mutex = new Mutex(false, MutexNameFor(kind, folder));
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(wait); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held)
                        throw new TimeoutException("The " + kind + " journal mutex stayed held for " + wait.TotalMilliseconds + " ms.");

                    using var stream = new FileStream(DayPath(folder, localTime), FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                    string? tail = ReadTail(stream);
                    string torn = tail is not null && tail[tail.Length - 1] != '\n' ? "\n" : string.Empty;
                    byte[] bytes = Utf8.GetBytes(torn + line(LastSeq(tail)) + "\n");
                    stream.Seek(0, SeekOrigin.End);
                    stream.Write(bytes, 0, bytes.Length);
                    if (durable) stream.Flush(true);
                    else stream.Flush();
                    return true;
                }
                finally
                {
                    if (held) mutex.ReleaseMutex();
                }
            }
            catch
            {
                MetricsCollector.RecordJournalWriteFailure(kind);
                throw;
            }
        }

        private static DateTime? ParseDay(string name) =>
            DateTime.TryParseExact(name, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

        private static string? ReadTail(FileStream stream)
        {
            long length = stream.Length;
            if (length == 0) return null;

            int tailLength = (int)Math.Min(length, TailBytes);
            var tail = new byte[tailLength];
            stream.Seek(length - tailLength, SeekOrigin.Begin);
            int read = 0;
            while (read < tailLength)
            {
                int chunk = stream.Read(tail, read, tailLength - read);
                if (chunk <= 0) break;
                read += chunk;
            }
            return Utf8.GetString(tail, 0, read);
        }

        private static long LastSeq(string? tail)
        {
            if (tail is null) return 0;
            int lineEnd = tail.LastIndexOf('\n');
            if (lineEnd <= 0) return 0;
            int lineStart = tail.LastIndexOf('\n', lineEnd - 1) + 1;
            try { return (long?)JObject.Parse(tail.Substring(lineStart, lineEnd - lineStart))["seq"] ?? 0; }
            catch (Exception) { return 0; }
        }
    }
}
