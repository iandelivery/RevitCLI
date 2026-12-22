using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The inverse of the parameter-read rule, on the same sweep: a handler
    /// declares no key it never reads. A declared-but-unread key is a flag
    /// the schema promises every agent and the bridge then ignores (#246).
    /// The exceptions below name a reason for each key that stays, the way
    /// <c>HandlerBoundaryTests</c> lists its safe writes, and a reason whose
    /// key is read again fails the rule until it is removed.
    /// </summary>
    public class DeclaredParameterImpliesReadTests
    {
        private static readonly Dictionary<string, string> UnreadByDesign = new(StringComparer.Ordinal)
        {
        };

        [Fact]
        public void EveryDeclaredKey_IsReadByItsHandler()
        {
            var sweep = DeclaredParameterReadsTests.Sweep(DeclaredParameterReadsTests.Load());
            var unread = sweep.Handlers.SelectMany(h => Unread(h, UnreadByDesign)).ToList();

            Assert.True(unread.Count == 0,
                "A handler declares a key its code never reads, so the flag changes nothing. Delete the declaration " +
                "or list it in UnreadByDesign with a reason:" +
                Environment.NewLine + string.Join(Environment.NewLine, unread));
        }

        [Fact]
        public void Sweep_SeesTheDeclarationsTheRuleJudges()
        {
            var sweep = DeclaredParameterReadsTests.Sweep(DeclaredParameterReadsTests.Load());
            var counted = $"The sweep saw {sweep.Handlers.Count} handlers, {sweep.Handlers.Sum(h => h.Declared.Count)} declared keys " +
                $"and {sweep.Handlers.Count(h => h.SchemaUnreadable)} unreadable schemas. It saw 112, 446 and 0 when this rule was written, " +
                "so a much smaller key count means the rule judges nothing.";

            Assert.True(sweep.Handlers.Count(h => h.Declared.Count > 0) >= 100, counted);
            Assert.True(sweep.Handlers.Sum(h => h.Declared.Count) >= 400, counted);
            Assert.True(sweep.Handlers.All(h => !h.SchemaUnreadable), counted);
        }

        [Fact]
        public void UnreadByDesign_ListsOnlyKeysThatAreStillUnread()
        {
            var sweep = DeclaredParameterReadsTests.Sweep(DeclaredParameterReadsTests.Load());
            var live = sweep.Handlers.SelectMany(h => h.Declared.Where(k => !h.Read.Contains(k)).Select(k => Key(h, k)))
                .ToHashSet(StringComparer.Ordinal);
            var stale = UnreadByDesign.Keys.Where(key => !live.Contains(key)).OrderBy(k => k, StringComparer.Ordinal).ToList();

            Assert.True(stale.Count == 0, "Exceptions whose key is read again, so the reason no longer holds:" +
                Environment.NewLine + string.Join(Environment.NewLine, stale));
        }

        [Fact]
        public void Unread_NamesEachUnreadDeclaration_AndTheReasonOfAListedOne()
        {
            var handler = new DeclaredParameterReadsTests.HandlerReads
            {
                Type = "RevitCliBridge.Handlers.T",
                Declared = new HashSet<string>(StringComparer.Ordinal) { "a", "b", "c" },
                Read = new HashSet<string>(StringComparer.Ordinal) { "c" }
            };
            var exceptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Key(handler, "b")] = "kept for agents"
            };

            Assert.Equal(
                new[] { "T declares 'a' but never reads it", "T declares 'b' but never reads it (listed: kept for agents)" },
                Unread(handler, exceptions).ToList());
        }

        private static string Key(DeclaredParameterReadsTests.HandlerReads handler, string key) => handler.Type + "::" + key;

        private static IEnumerable<string> Unread(DeclaredParameterReadsTests.HandlerReads handler,
            IReadOnlyDictionary<string, string> exceptions)
        {
            foreach (var key in handler.Declared.OrderBy(k => k, StringComparer.Ordinal).Where(k => !handler.Read.Contains(k)))
            {
                var name = handler.Type.Substring(handler.Type.LastIndexOf('.') + 1);
                yield return exceptions.TryGetValue(Key(handler, key), out var reason)
                    ? $"{name} declares '{key}' but never reads it (listed: {reason})"
                    : $"{name} declares '{key}' but never reads it";
            }
        }
    }
}
