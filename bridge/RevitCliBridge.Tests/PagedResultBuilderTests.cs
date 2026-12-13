using RevitCliBridge.Abstractions;
using System.Collections.Generic;
using System.Linq;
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
        public void PagingParameters_PublishesTheCallersDefaultAndMaximum()
        {
            var schema = PagedResultBuilder.PagingParameters(defaultLimit: 20, maxLimit: 100);

            Assert.Equal("limit", schema[0].Name);
            Assert.Equal("int", schema[0].Type);
            Assert.Equal(20, schema[0].Default);
            Assert.Equal("Maximum number of results in one page. Default 20, maximum 100.", schema[0].Description);
            Assert.Equal("offset", schema[1].Name);
            Assert.Equal(PagedResultBuilder.DefaultOffset, schema[1].Default);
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
        public void ApplyPaging_FewerThanLimit_ReturnsAll_NoHasMore()
        {
            var data = Enumerable.Range(1, 5).ToList();
            var (items, hasMore) = PagedResultBuilder.ApplyPaging(data, 10);
            Assert.Equal(5, items.Count);
            Assert.False(hasMore);
        }

        [Fact]
        public void ApplyPaging_ExactlyLimit_ReturnsAll_NoHasMore()
        {
            var data = Enumerable.Range(1, 10).ToList();
            var (items, hasMore) = PagedResultBuilder.ApplyPaging(data, 10);
            Assert.Equal(10, items.Count);
            Assert.False(hasMore);
        }

        [Fact]
        public void ApplyPaging_MoreThanLimit_Truncates_SetsHasMore()
        {
            var data = Enumerable.Range(1, 11).ToList();
            var (items, hasMore) = PagedResultBuilder.ApplyPaging(data, 10);
            Assert.Equal(10, items.Count);
            Assert.True(hasMore);
            Assert.Equal(1, items[0]);
            Assert.Equal(10, items[9]);
        }

        [Fact]
        public void ApplyPaging_EmptyList_ReturnsEmpty_NoHasMore()
        {
            var data = new List<int>();
            var (items, hasMore) = PagedResultBuilder.ApplyPaging(data, 10);
            Assert.Empty(items);
            Assert.False(hasMore);
        }

        [Fact]
        public void Build_FirstPage_FullData_ReturnsCorrectPage()
        {
            var source = Enumerable.Range(1, 100);
            var result = PagedResultBuilder.Build(source, 10, 0);
            Assert.Equal(10, result.Count);
            Assert.Equal(0, result.Offset);
            Assert.Equal(10, result.Limit);
            Assert.True(result.HasMore);
            Assert.Equal(1, result.Items[0]);
            Assert.Equal(10, result.Items[9]);
        }

        [Fact]
        public void Build_SecondPage_ReturnsCorrectOffset()
        {
            var source = Enumerable.Range(1, 100);
            var result = PagedResultBuilder.Build(source, 10, 10);
            Assert.Equal(10, result.Count);
            Assert.Equal(10, result.Offset);
            Assert.True(result.HasMore);
            Assert.Equal(11, result.Items[0]);
            Assert.Equal(20, result.Items[9]);
        }

        [Fact]
        public void Build_LastPage_PartialData_NoHasMore()
        {
            var source = Enumerable.Range(1, 25);
            var result = PagedResultBuilder.Build(source, 10, 20);
            Assert.Equal(5, result.Count);
            Assert.False(result.HasMore);
            Assert.Equal(21, result.Items[0]);
            Assert.Equal(25, result.Items[4]);
        }

        [Fact]
        public void Build_OffsetBeyondData_ReturnsEmpty_NoHasMore()
        {
            var source = Enumerable.Range(1, 10);
            var result = PagedResultBuilder.Build(source, 10, 100);
            Assert.Equal(0, result.Count);
            Assert.False(result.HasMore);
            Assert.Empty(result.Items);
        }

        [Fact]
        public void Build_ExactlyOnePage_NoHasMore()
        {
            var source = Enumerable.Range(1, 10);
            var result = PagedResultBuilder.Build(source, 10, 0);
            Assert.Equal(10, result.Count);
            Assert.False(result.HasMore);
        }

        [Fact]
        public void Build_OneMoreThanPage_HasMore()
        {
            var source = Enumerable.Range(1, 11);
            var result = PagedResultBuilder.Build(source, 10, 0);
            Assert.Equal(10, result.Count);
            Assert.True(result.HasMore);
        }

        [Fact]
        public void Build_EmptySource_ReturnsEmpty_NoHasMore()
        {
            var source = Enumerable.Empty<int>();
            var result = PagedResultBuilder.Build(source, 10, 0);
            Assert.Equal(0, result.Count);
            Assert.False(result.HasMore);
            Assert.Empty(result.Items);
        }

        [Fact]
        public void GetPagingParams_ObjectValue_ReportsIt()
        {
            var param = new Dictionary<string, object> { ["limit"] = new { x = 1 } };
            var (error, _, _) = PagedResultBuilder.GetPagingParams(param, PagedResultBuilder.DefaultLimit, PagedResultBuilder.MaxLimit);
            Assert.Equal("Parameter 'limit' must be an integer from 1 to 5000. Got '{ x = 1 }'.", error);
        }

        [Fact]
        public void ApplyPaging_CountExactlyOneMoreThanLimit_TruncatesAndSetsHasMore()
        {
            var data = Enumerable.Range(1, 11).ToList();
            var (items, hasMore) = PagedResultBuilder.ApplyPaging(data, 10);
            Assert.Equal(10, items.Count);
            Assert.True(hasMore);
        }

        [Fact]
        public void ApplyPaging_LimitLargerThanAvailable_ReturnsAll_NoHasMore()
        {
            var data = Enumerable.Range(1, 3).ToList();
            var (items, hasMore) = PagedResultBuilder.ApplyPaging(data, 100);
            Assert.Equal(3, items.Count);
            Assert.False(hasMore);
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
            Assert.True(result.HasMore);
        }
    }
}
