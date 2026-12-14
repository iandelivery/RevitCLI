using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class PagedResultBuilderTests
    {
        [Fact]
        public void GetPagingParams_Omitted_ReturnsTheCallersDefaults()
        {
            var (error, limit, offset) = PagedResultBuilder.GetPagingParams(null, defaultLimit: 20, maxLimit: 100);
            Assert.Null(error);
            Assert.Equal(20, limit);
            Assert.Equal(PagedResultBuilder.DefaultOffset, offset);
        }

        [Fact]
        public void GetPagingParams_EmptyDict_ReturnsTheCallersDefaults()
        {
            var (error, limit, _) = PagedResultBuilder.GetPagingParams(new Dictionary<string, object>(), defaultLimit: 20, maxLimit: 100);
            Assert.Null(error);
            Assert.Equal(20, limit);
        }

        [Fact]
        public void PagingParameters_PublishesTheCallersDefaultMaximumAndBudget()
        {
            var schema = PagedResultBuilder.PagingParameters(defaultLimit: 20, maxLimit: 100, maxPageBytes: 2L * 1024 * 1024);

            Assert.Equal("limit", schema[0].Name);
            Assert.Equal("int", schema[0].Type);
            Assert.Equal(20, schema[0].Default);
            Assert.Equal("Maximum number of results in one page. Default 20, maximum 100. A page larger than 2 MiB of JSON is cut and answers has_more true.", schema[0].Description);
            Assert.Equal("offset", schema[1].Name);
            Assert.Equal(PagedResultBuilder.DefaultOffset, schema[1].Default);
        }

        [Fact]
        public void TrimToByteBudget_PageUnderBudget_ChangesNothing()
        {
            var page = PagedResultBuilder.Build(Enumerable.Range(1, 3).Select(i => new { id = i }), 3, 0);

            Assert.False(PagedResultBuilder.TrimToByteBudget(page, 10_000));
            Assert.Equal(3, page.Count);
            Assert.False(page.HasMore);
        }

        [Fact]
        public void TrimToByteBudget_PageOverBudget_DropsTheLastRows_AndSetsHasMore()
        {
            var page = PagedResultBuilder.Build(Enumerable.Range(1, 3).Select(i => new { id = i }), 3, 0);

            Assert.True(PagedResultBuilder.TrimToByteBudget(page, 16));

            Assert.Equal(new[] { 1, 2 }, page.Items.Select(i => i.id));
            Assert.Equal(2, page.Count);
            Assert.True(page.HasMore);
            Assert.Equal(3, page.TotalCount);
            Assert.Equal(3, page.Limit);
        }

        [Fact]
        public void TrimToByteBudget_SingleRowOverBudget_KeepsTheRow()
        {
            var page = PagedResultBuilder.Build(new[] { new { id = 123456789 } }, 1, 0);

            Assert.False(PagedResultBuilder.TrimToByteBudget(page, 4));

            Assert.Single(page.Items);
            Assert.Equal(1, page.Count);
            Assert.False(page.HasMore);
        }

        [Fact]
        public void TrimToByteBudget_TwoRowsEachOverBudget_KeepsTheFirst()
        {
            var page = PagedResultBuilder.Build(Enumerable.Range(1, 2).Select(i => new { id = i }), 2, 0);

            Assert.True(PagedResultBuilder.TrimToByteBudget(page, 4));

            Assert.Single(page.Items);
            Assert.Equal(1, page.Items[0].id);
            Assert.True(page.HasMore);
        }

        [Fact]
        public void TrimToByteBudget_WeighsUtf8Bytes_NotCharacters()
        {
            var heavy = new string('é', 100);
            var page = PagedResultBuilder.Build(new[] { heavy, heavy, heavy }, 3, 0);

            Assert.True(PagedResultBuilder.TrimToByteBudget(page, 250));

            Assert.Single(page.Items);
        }

        [Theory]
        [InlineData("plain ascii")]
        [InlineData("汉字 mixed with ü and é")]
        [InlineData("emoji 🚀 and a lone surrogate \uD800")]
        public void TrimToByteBudget_WeighsExactlyTheSerializedRows_Utf8Bytes(string text)
        {
            object tiny = new { id = 1 };
            object heavy = new
            {
                id = 2,
                name = text,
                point = new { x = 1.5, y = -2.25 },
                tags = new[] { "a", text },
                area = 12.3456789012345
            };
            var exact = Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(tiny))
                + Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(heavy));

            var whole = PagedResultBuilder.Build(new[] { tiny, heavy }, 2, 0);
            Assert.False(PagedResultBuilder.TrimToByteBudget(whole, exact));
            Assert.Equal(2, whole.Count);

            var cut = PagedResultBuilder.Build(new[] { tiny, heavy }, 2, 0);
            Assert.True(PagedResultBuilder.TrimToByteBudget(cut, exact - 1));
            Assert.Single(cut.Items);
        }

        [Fact]
        public void GetPagingParams_ValidLimitOffset_ReturnsThem()
        {
            var param = new Dictionary<string, object> { ["limit"] = 100, ["offset"] = 200 };
            var (error, limit, offset) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(100, limit);
            Assert.Equal(200, offset);
        }

        [Theory]
        [InlineData(99999, "99999")]
        [InlineData(5001, "5001")]
        [InlineData(0, "0")]
        [InlineData(-5, "-5")]
        public void GetPagingParams_LimitOutsideOneToMax_ReportsTheRangeAndTheValue(int limitValue, string printed)
        {
            var param = new Dictionary<string, object> { ["limit"] = limitValue };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal($"Parameter 'limit' must be an integer from 1 to 5000. Got '{printed}'.", error);
        }

        [Fact]
        public void GetPagingParams_LimitAtMax_IsAccepted()
        {
            var param = new Dictionary<string, object> { ["limit"] = 5000 };
            var (error, limit, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(5000, limit);
        }

        [Fact]
        public void GetPagingParams_LimitOne_IsAccepted()
        {
            var param = new Dictionary<string, object> { ["limit"] = 1 };
            var (error, limit, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(1, limit);
        }

        [Fact]
        public void GetPagingParams_ValueAboveTheCallersMax_IsRejected()
        {
            var param = new Dictionary<string, object> { ["limit"] = 101 };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, 100);
            Assert.Equal("Parameter 'limit' must be an integer from 1 to 100. Got '101'.", error);
        }

        [Fact]
        public void GetPagingParams_NegativeOffset_ReportsTheRuleAndTheValue()
        {
            var param = new Dictionary<string, object> { ["offset"] = -10 };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal("Parameter 'offset' must be an integer of 0 or more. Got '-10'.", error);
        }

        [Fact]
        public void GetPagingParams_OffsetZero_IsAccepted()
        {
            var param = new Dictionary<string, object> { ["offset"] = 0 };
            var (error, _, offset) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(0, offset);
        }

        [Theory]
        [InlineData("abc")]
        [InlineData("5o0")]
        [InlineData("5.0")]
        public void GetPagingParams_StringThatIsNotAnInteger_ReportsTheValue(string limitValue)
        {
            var param = new Dictionary<string, object> { ["limit"] = limitValue };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal($"Parameter 'limit' must be an integer from 1 to 5000. Got '{limitValue}'.", error);
        }

        [Fact]
        public void GetPagingParams_NumericString_IsReadAsAnInteger()
        {
            var param = new Dictionary<string, object> { ["limit"] = "50" };
            var (error, limit, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(50, limit);
        }

        [Fact]
        public void GetPagingParams_WholeNumberDouble_IsReadAsAnInteger()
        {
            var param = new Dictionary<string, object> { ["limit"] = 50.0 };
            var (error, limit, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(50, limit);
        }

        [Fact]
        public void GetPagingParams_LongValue_IsReadAsAnInteger()
        {
            var param = new Dictionary<string, object> { ["limit"] = 50L };
            var (error, limit, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Null(error);
            Assert.Equal(50, limit);
        }

        [Theory]
        [InlineData(50.5, "50.5")]
        [InlineData(double.NaN, "NaN")]
        [InlineData(double.PositiveInfinity, "Infinity")]
        [InlineData(1e30, "1E+30")]
        public void GetPagingParams_NumberThatIsNotAnIntegerInRange_ReportsTheValue(double limitValue, string printed)
        {
            var param = new Dictionary<string, object> { ["limit"] = limitValue };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal($"Parameter 'limit' must be an integer from 1 to 5000. Got '{printed}'.", error);
        }

        [Theory]
        [InlineData(true, "True")]
        [InlineData(null, "")]
        public void GetPagingParams_ValueThatIsNotANumber_ReportsIt(object? limitValue, string printed)
        {
            var param = new Dictionary<string, object> { ["limit"] = limitValue! };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal($"Parameter 'limit' must be an integer from 1 to 5000. Got '{printed}'.", error);
        }

        [Fact]
        public void GetPagingParams_LongBeyondIntegerRange_ReportsTheValue()
        {
            var param = new Dictionary<string, object> { ["limit"] = 10_000_000_000L };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal("Parameter 'limit' must be an integer from 1 to 5000. Got '10000000000'.", error);
        }

        [Fact]
        public void Slice_CutsAListOfRows_AndKeepsTheRowObjects()
        {
            var all = Enumerable.Range(1, 5).Select(i => new { id = i }).ToList();

            var page = PagedResultBuilder.Slice(all, limit: 2, offset: 1);

            Assert.Equal(new[] { 2, 3 }, page.Items.Select(i => i.id));
            Assert.Equal(5, page.TotalCount);
            Assert.True(page.HasMore);
            Assert.Same(all[1], page.Items[0]);
        }

        [Fact]
        public void Build_CutPage_ReportsTheWholeListSize()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 100), 10, 0);

            Assert.Equal(Enumerable.Range(1, 10), result.Items);
            Assert.Equal(10, result.Count);
            Assert.Equal(100, result.TotalCount);
            Assert.Equal(0, result.Offset);
            Assert.Equal(10, result.Limit);
            Assert.True(result.HasMore);
        }

        [Fact]
        public void Build_MiddlePage_StartsAtTheOffset()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 100), 10, 10);

            Assert.Equal(Enumerable.Range(11, 10), result.Items);
            Assert.Equal(10, result.Count);
            Assert.Equal(100, result.TotalCount);
            Assert.Equal(10, result.Offset);
            Assert.True(result.HasMore);
        }

        [Fact]
        public void Build_LastPartialPage_ReportsTheWholeListSize_WithNoMore()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 25), 10, 20);

            Assert.Equal(Enumerable.Range(21, 5), result.Items);
            Assert.Equal(5, result.Count);
            Assert.Equal(25, result.TotalCount);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_OffsetPastTheEnd_ReturnsNoRow_AndStillReportsTheWholeListSize()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 10), 10, 100);

            Assert.Empty(result.Items);
            Assert.Equal(0, result.Count);
            Assert.Equal(10, result.TotalCount);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_OffsetEqualsTheListSize_ReturnsNoRow_WithNoMore()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 10), 10, 10);
            Assert.Equal(0, result.Count);
            Assert.Equal(10, result.TotalCount);
            Assert.False(result.HasMore);
            Assert.Empty(result.Items);
        }

        [Fact]
        public void Build_ExactlyOnePage_NoHasMore()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 10), 10, 0);
            Assert.Equal(10, result.Count);
            Assert.Equal(10, result.TotalCount);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_OneMoreThanPage_HasMore()
        {
            var result = PagedResultBuilder.Build(Enumerable.Range(1, 11), 10, 0);
            Assert.Equal(10, result.Count);
            Assert.Equal(11, result.TotalCount);
            Assert.True(result.HasMore);
        }

        [Fact]
        public void Build_EmptySource_ReturnsEmpty_NoHasMore_TotalZero()
        {
            var source = Enumerable.Empty<int>();
            var result = PagedResultBuilder.Build(source, 10, 0);
            Assert.Equal(0, result.Count);
            Assert.Equal(0, result.TotalCount);
            Assert.False(result.HasMore);
            Assert.Empty(result.Items);
        }

        [Fact]
        public void Build_EnumeratesTheSourceOnce()
        {
            var source = new CountOnceEnumerable(Enumerable.Range(1, 25));

            var result = PagedResultBuilder.Build(source, 10, 0);

            Assert.Equal(1, source.Enumerations);
            Assert.Equal(10, result.Count);
        }

        [Fact]
        public void GetPagingParams_ObjectValue_ReportsIt()
        {
            var param = new Dictionary<string, object> { ["limit"] = new { x = 1 } };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal("Parameter 'limit' must be an integer from 1 to 5000. Got '{ x = 1 }'.", error);
        }

        [Fact]
        public void Build_OffsetEqualsDataLength_ReturnsEmpty_NoHasMore()
        {
            var source = Enumerable.Range(1, 10);
            var result = PagedResultBuilder.Build(source, 10, 10);
            Assert.Equal(0, result.Count);
            Assert.False(result.HasMore);
            Assert.Empty(result.Items);
        }

        [Fact]
        public void Build_OffsetOneBeyondDataLength_ReturnsEmpty_NoHasMore()
        {
            var source = Enumerable.Range(1, 10);
            var result = PagedResultBuilder.Build(source, 10, 11);
            Assert.Equal(0, result.Count);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_PreservesOffsetAndLimitInResult()
        {
            var source = Enumerable.Range(1, 3);
            var result = PagedResultBuilder.Build(source, limit: 10, offset: 20);
            Assert.Equal(10, result.Limit);
            Assert.Equal(20, result.Offset);
            Assert.Equal(0, result.Count);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_LimitExactlyAtSourceSize_ReturnsAllNoHasMore()
        {
            var source = Enumerable.Range(1, 100);
            var result = PagedResultBuilder.Build(source, 100, 0);
            Assert.Equal(100, result.Count);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_SourceLargerByOne_HasMoreTrue()
        {
            var source = Enumerable.Range(1, 101);
            var result = PagedResultBuilder.Build(source, 100, 0);
            Assert.Equal(100, result.Count);
            Assert.True(result.HasMore);
        }

        [Fact]
        public void Build_WithCustomType_PreservesItems()
        {
            var source = new[] { "alpha", "beta", "gamma", "delta", "epsilon" };
            var result = PagedResultBuilder.Build(source, 2, 1);
            Assert.Equal(2, result.Count);
            Assert.Equal("beta", result.Items[0]);
            Assert.Equal("gamma", result.Items[1]);
            Assert.Equal(5, result.TotalCount);
            Assert.True(result.HasMore);
        }

        [Fact]
        public void WithPageNote_OnAPartialPage_AppendsThePageSentence()
        {
            Assert.Equal("All 5 viewports sit inside. Page shows 2 of 5 viewports.",
                PagedResultBuilder.WithPageNote("All 5 viewports sit inside.", 2, 5, "viewports"));
        }

        [Fact]
        public void WithPageNote_WhenThePageHoldsEveryRow_ReturnsTheMessageUnchanged()
        {
            Assert.Equal("Done.", PagedResultBuilder.WithPageNote("Done.", 5, 5, "viewports"));
            Assert.Equal("Nothing.", PagedResultBuilder.WithPageNote("Nothing.", 0, 0, "pairs"));
        }

        [Fact]
        public void ToEnvelope_WritesTheWireFieldsUnderTheItemsProperty()
        {
            var page = PagedResultBuilder.Build(Enumerable.Range(1, 25), 10, 20);

            var envelope = PagedResultBuilder.ToEnvelope(page, "viewports");

            Assert.Equal(new[] { "count", "total_count", "offset", "limit", "has_more", "viewports" }, envelope.Keys);
            Assert.Equal(5, envelope["count"]);
            Assert.Equal(25, envelope["total_count"]);
            Assert.Equal(20, envelope["offset"]);
            Assert.Equal(10, envelope["limit"]);
            Assert.False((bool)envelope["has_more"]);
            Assert.Same(page.Items, envelope["viewports"]);
        }

        [Fact]
        public void ToEnvelope_DefaultsTheItemsPropertyToItems()
        {
            var envelope = PagedResultBuilder.ToEnvelope(PagedResultBuilder.Build(new[] { 1, 2, 3 }, 2, 0));

            Assert.Equal(new[] { "count", "total_count", "offset", "limit", "has_more", "items" }, envelope.Keys);
            Assert.True((bool)envelope["has_more"]);
        }

        [Fact]
        public void ToEnvelope_IsADictionary_TheCallerCanAddFieldsTo()
        {
            var envelope = PagedResultBuilder.ToEnvelope(PagedResultBuilder.Build(new[] { 1 }, 1, 0), "rows");

            envelope["sheet_number"] = "A-101";

            var json = JObject.Parse(JsonConvert.SerializeObject(envelope));
            Assert.Equal("A-101", json["sheet_number"]!.Value<string>());
            Assert.Single(json["rows"]!);
        }

        [Fact]
        public void Recipe_ParseBuildTrimEnvelopeSuccess_AnswersTheSnakeCaseEnvelope()
        {
            var (error, limit, offset) = PagedResultBuilder.GetPagingParams(
                new Dictionary<string, object> { ["limit"] = 3 }, 20, 100);
            Assert.Null(error);

            var page = PagedResultBuilder.Build(Enumerable.Range(1, 3).Select(i => new { id = i }), limit, offset);
            PagedResultBuilder.TrimToByteBudget(page, 16);

            var json = JObject.Parse(CommandResponse.Success("task-recipe", PagedResultBuilder.ToEnvelope(page)).ToJson());

            Assert.Equal(new[] { "count", "total_count", "offset", "limit", "has_more", "items" },
                ((JObject)json["data"]!).Properties().Select(p => p.Name));
            Assert.Equal(2, json["data"]!["count"]!.Value<int>());
            Assert.Equal(3, json["data"]!["total_count"]!.Value<int>());
            Assert.True(json["data"]!["has_more"]!.Value<bool>());
            Assert.Equal(2, json["data"]!["items"]!.Count());
        }

        [Fact]
        public void PagedResult_SerializedDirectly_UsesTheSnakeCaseNames()
        {
            var json = JObject.Parse(JsonConvert.SerializeObject(PagedResultBuilder.Build(new[] { 1, 2 }, 1, 0)));

            Assert.Equal(new[] { "items", "count", "total_count", "offset", "limit", "has_more" },
                json.Properties().Select(p => p.Name));
            Assert.Equal(1, json["count"]!.Value<int>());
            Assert.Equal(2, json["total_count"]!.Value<int>());
            Assert.True(json["has_more"]!.Value<bool>());
        }

        private sealed class CountOnceEnumerable : IEnumerable<int>
        {
            private readonly IEnumerable<int> _inner;
            public int Enumerations { get; private set; }

            public CountOnceEnumerable(IEnumerable<int> inner) => _inner = inner;

            public IEnumerator<int> GetEnumerator()
            {
                Enumerations++;
                return _inner.GetEnumerator();
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
