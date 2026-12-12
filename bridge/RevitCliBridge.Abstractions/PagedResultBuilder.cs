using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Paged query result. The <see cref="Items"/> list is the page slice;
    /// <see cref="HasMore"/> tells the caller whether another page exists.
    /// </summary>
    public class PagedResult<T>
    {
        public List<T> Items { get; set; } = new();
        public int Count { get; set; }
        public int Offset { get; set; }
        public int Limit { get; set; }
        public bool HasMore { get; set; }
    }

    /// <summary>
    /// Pure paging logic — no Revit dependencies. Lives in Abstractions so it
    /// can be unit-tested without the Revit API.
    ///
    /// Usage: caller provides an <em>already-ordered</em> source (stable key
    /// required for correct pagination), then <see cref="Build{T}"/> applies
    /// Skip/Take and the has_more trick internally.
    /// </summary>
    public static class PagedResultBuilder
    {
        /// <summary>Default page size when caller omits <c>limit</c>.</summary>
        public const int DefaultLimit = 500;

        /// <summary>Hard upper bound on page size to protect memory.</summary>
        public const int MaxLimit = 5000;

        /// <summary>Default offset when caller omits <c>offset</c>.</summary>
        public const int DefaultOffset = 0;

        /// <summary>
        /// Reads <c>limit</c> and <c>offset</c> from a parameter dictionary.
        /// An absent parameter takes its default. A present parameter must be
        /// an integer in range, else the returned message names the parameter,
        /// the accepted range, and the value received: limit in [1,
        /// <paramref name="maxLimit"/>] and offset of 0 or more.
        /// </summary>
        public static (string? error, int limit, int offset) GetPagingParams(
            Dictionary<string, object>? parameters, int defaultLimit, int maxLimit)
        {
            var error = ReadInt(parameters, "limit", $"an integer from 1 to {maxLimit}",
                1, maxLimit, defaultLimit, out var limit);
            if (error is not null)
                return (error, 0, 0);

            error = ReadInt(parameters, "offset", "an integer of 0 or more",
                0, int.MaxValue, DefaultOffset, out var offset);
            if (error is not null)
                return (error, 0, 0);

            return (null, limit, offset);
        }

        /// <summary>
        /// The <c>limit</c> and <c>offset</c> schema entries of a paged command.
        /// The description of <c>limit</c> states the default and the maximum,
        /// so a caller that reads the schema sees both numbers.
        /// </summary>
        public static CommandParamSchema[] PagingParameters(int defaultLimit, int maxLimit) => new[]
        {
            new CommandParamSchema
            {
                Name = "limit",
                Type = "int",
                Required = false,
                Description = $"Maximum number of results in one page. Default {defaultLimit}, maximum {maxLimit}.",
                Default = defaultLimit
            },
            new CommandParamSchema
            {
                Name = "offset",
                Type = "int",
                Required = false,
                Description = "Number of results to skip for pagination",
                Default = DefaultOffset
            }
        };

        /// <summary>
        /// Has_more trick: caller fetched <c>limit + 1</c> items. If the list
        /// contains more than <c>limit</c>, the extra tail is dropped and
        /// <c>hasMore = true</c>; otherwise <c>hasMore = false</c>. Avoids a
        /// full <c>Count()</c> over the source.
        /// </summary>
        public static (List<T> items, bool hasMore) ApplyPaging<T>(List<T> overFetched, int limit)
        {
            if (overFetched.Count > limit)
                return (overFetched.GetRange(0, limit), true);
            return (overFetched, false);
        }

        /// <summary>
        /// Builds a <see cref="PagedResult{T}"/> from an already-ordered source.
        /// Applies Skip(offset).Take(limit+1) internally, then the has_more trick.
        /// <paramref name="limit"/> and <paramref name="offset"/> must already
        /// be in range, as <see cref="GetPagingParams"/> guarantees.
        /// </summary>
        public static PagedResult<T> Build<T>(IEnumerable<T> orderedSource, int limit, int offset)
        {
            var overFetched = orderedSource.Skip(offset).Take(limit + 1).ToList();
            var (items, hasMore) = ApplyPaging(overFetched, limit);
            return new PagedResult<T>
            {
                Items = items,
                Count = items.Count,
                Offset = offset,
                Limit = limit,
                HasMore = hasMore
            };
        }

        private static string? ReadInt(
            Dictionary<string, object>? parameters, string key, string expectation,
            long min, long max, int fallback, out int value)
        {
            value = fallback;
            if (parameters is null || !parameters.TryGetValue(key, out var raw))
                return null;

            long? parsed = raw switch
            {
                int i => i,
                long l => l,
                double d when d >= int.MinValue && d <= int.MaxValue && Math.Truncate(d) == d => (long)d,
                string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromText) => fromText,
                _ => null
            };

            if (parsed is null || parsed < min || parsed > max)
                return $"Parameter '{key}' must be {expectation}. Got '{Convert.ToString(raw, CultureInfo.InvariantCulture)}'.";

            value = (int)parsed.Value;
            return null;
        }
    }
}
