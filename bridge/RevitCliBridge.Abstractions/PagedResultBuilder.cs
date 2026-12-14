using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Paged query result. The <see cref="Items"/> list is the page slice;
    /// <see cref="TotalCount"/> is the number of rows the filter matches
    /// across all pages; <see cref="HasMore"/> tells the caller whether
    /// another page exists.
    /// </summary>
    public class PagedResult<T>
    {
        [JsonProperty("items")]
        public List<T> Items { get; set; } = new();

        [JsonProperty("count")]
        public int Count { get; set; }

        [JsonProperty("total_count")]
        public int TotalCount { get; set; }

        [JsonProperty("offset")]
        public int Offset { get; set; }

        [JsonProperty("limit")]
        public int Limit { get; set; }

        [JsonProperty("has_more")]
        public bool HasMore { get; set; }
    }

    /// <summary>
    /// Pure paging logic — no Revit dependencies. Lives in Abstractions so it
    /// can be unit-tested without the Revit API.
    ///
    /// Usage: caller provides an <em>already-ordered</em> source (stable key
    /// required for correct pagination), then <see cref="Build{T}"/> slices
    /// the page and counts the source internally,
    /// <see cref="TrimToByteBudget{T}"/> cuts a page that weighs too much,
    /// and <see cref="ToEnvelope{T}"/> shapes the page as the snake_case
    /// dictionary the response carries.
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
        /// The description of <c>limit</c> states the default, the maximum,
        /// and the byte budget that cuts a page, so a caller that reads the
        /// schema sees all three numbers.
        /// </summary>
        public static CommandParamSchema[] PagingParameters(int defaultLimit, int maxLimit, long maxPageBytes) => new[]
        {
            new CommandParamSchema
            {
                Name = "limit",
                Type = "int",
                Required = false,
                Description = $"Maximum number of results in one page. Default {defaultLimit}, maximum {maxLimit}. A page larger than {DescribeBytes(maxPageBytes)} of JSON is cut and answers has_more true.",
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
        /// Builds a <see cref="PagedResult{T}"/> from an already-ordered source.
        /// Enumerates the source once, slices the page at <paramref name="offset"/>,
        /// and sets <see cref="PagedResult{T}.TotalCount"/> to the number of rows
        /// the source holds. <paramref name="limit"/> and <paramref name="offset"/>
        /// must already be in range, as <see cref="GetPagingParams"/> guarantees.
        /// </summary>
        public static PagedResult<T> Build<T>(IEnumerable<T> orderedSource, int limit, int offset)
        {
            return Slice(orderedSource.ToList(), limit, offset);
        }

        /// <summary>
        /// Cuts a page out of a list that is already materialized.
        /// <see cref="PagedResult{T}.TotalCount"/> is the length of the list,
        /// so the caller keeps the list and also learns its size.
        /// <paramref name="limit"/> and <paramref name="offset"/> must
        /// already be in range, as <see cref="GetPagingParams"/> guarantees.
        /// </summary>
        public static PagedResult<T> Slice<T>(List<T> all, int limit, int offset)
        {
            var items = all.Skip(offset).Take(limit).ToList();
            return new PagedResult<T>
            {
                Items = items,
                Count = items.Count,
                TotalCount = all.Count,
                Offset = offset,
                Limit = limit,
                HasMore = offset + items.Count < all.Count
            };
        }

        /// <summary>
        /// Drops rows from the end of <paramref name="page"/> while its rows
        /// weigh more than <paramref name="budgetBytes"/> as UTF-8 JSON. Each
        /// row is weighed by counting the bytes Json.NET writes for it,
        /// without building the string. The first row always stays, so a row
        /// larger than the budget is still returned. A dropped row lowers
        /// <see cref="PagedResult{T}.Count"/> and sets
        /// <see cref="PagedResult{T}.HasMore"/>.
        /// Returns true when a row was dropped.
        /// </summary>
        public static bool TrimToByteBudget<T>(PagedResult<T> page, long budgetBytes)
        {
            var serializer = new JsonSerializer();
            var counter = new Utf8ByteCounter();
            long bytes = 0;
            var kept = 0;
            while (kept < page.Items.Count)
            {
                serializer.Serialize(counter, page.Items[kept]);
                bytes += counter.Drain();
                if (bytes > budgetBytes && kept > 0)
                    break;
                kept++;
            }

            if (kept == page.Items.Count)
                return false;

            page.Items.RemoveRange(kept, page.Items.Count - kept);
            page.Count = kept;
            page.HasMore = true;
            return true;
        }

        /// <summary>
        /// Shapes <paramref name="page"/> as the dictionary a paged command
        /// answers in the response <c>data</c>: <c>count</c>,
        /// <c>total_count</c>, <c>offset</c>, <c>limit</c>, <c>has_more</c>,
        /// and the rows under <paramref name="itemsProperty"/>. The result
        /// is a dictionary, so the caller can add its own fields before
        /// handing it to <c>CommandResponse.Success</c>.
        /// </summary>
        public static Dictionary<string, object> ToEnvelope<T>(PagedResult<T> page, string itemsProperty = "items") => new()
        {
            ["count"] = page.Count,
            ["total_count"] = page.TotalCount,
            ["offset"] = page.Offset,
            ["limit"] = page.Limit,
            ["has_more"] = page.HasMore,
            [itemsProperty] = page.Items
        };

        /// <summary>
        /// Appends the sentence that tells a caller reading one page how much
        /// of the list the page holds, such as "Page shows 2 of 5 viewports."
        /// Returns <paramref name="message"/> unchanged when the page holds
        /// every row.
        /// </summary>
        public static string WithPageNote(string message, int count, int totalCount, string noun) =>
            count >= totalCount ? message : $"{message} Page shows {count} of {totalCount} {noun}.";

        private static string DescribeBytes(long bytes) =>
            bytes >= 1024 * 1024
                ? (bytes / (1024m * 1024m)).ToString("0.##", CultureInfo.InvariantCulture) + " MiB"
                : bytes + " bytes";

        /// <summary>
        /// Counts the UTF-8 bytes Json.NET writes to it and keeps nothing,
        /// so a row is weighed without its JSON string being built.
        /// </summary>
        private sealed class Utf8ByteCounter : TextWriter
        {
            private long _bytes;

            public long Drain()
            {
                var bytes = _bytes;
                _bytes = 0;
                return bytes;
            }

            public override Encoding Encoding => Encoding.UTF8;

            public override void Write(char value) =>
                _bytes += value < 0x80 ? 1 : value < 0x800 ? 2 : 3;

            public override void Write(string? value)
            {
                if (value is not null)
                    _bytes += Encoding.UTF8.GetByteCount(value);
            }

            public override void Write(char[]? buffer)
            {
                if (buffer is not null)
                    _bytes += Encoding.UTF8.GetByteCount(buffer);
            }

            public override void Write(char[] buffer, int index, int count) =>
                _bytes += Encoding.UTF8.GetByteCount(buffer, index, count);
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
