using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class SheetPlacementParserTests
    {
        private static List<PlacementItem> Parse(out string? error, object? raw, string arrayName = "moves",
            string coordXName = "x", string coordYName = "y")
        {
            SheetPlacementParser.TryParse(raw, arrayName, "viewport_id", true, out var items, out error,
                coordXName, coordYName);
            return items;
        }

        [Fact]
        public void ArrayEntries_ParseWithDefaultCoordinateNames()
        {
            var raw = JArray.Parse(@"[{""viewport_id"": 7, ""x"": 100.0, ""y"": 200.0}]");

            var items = Parse(out var error, raw);

            Assert.Null(error);
            Assert.Single(items);
            Assert.Equal(7, items[0].Id);
            Assert.Equal(100.0, items[0].X);
            Assert.Equal(200.0, items[0].Y);
        }

        [Fact]
        public void ArrayEntries_ParseWithDeltaCoordinateNames()
        {
            var raw = JArray.Parse(@"[{""viewport_id"": 7, ""dx"": 50.0, ""dy"": -25.0}]");

            var items = Parse(out var error, raw, "offsets", "dx", "dy");

            Assert.Null(error);
            Assert.Single(items);
            Assert.Equal(50.0, items[0].X);
            Assert.Equal(-25.0, items[0].Y);
        }

        [Fact]
        public void SingleObject_IsRejectedWithTheArrayError()
        {
            var raw = JToken.Parse(@"{""viewport_id"": 7, ""x"": 1.0, ""y"": 2.0}");

            Parse(out var error, raw);

            Assert.Equal("'moves' must be an array of objects.", error);
        }

        [Fact]
        public void WrongCoordinateNames_NameTheExpectedFields()
        {
            var raw = JArray.Parse(@"[{""viewport_id"": 7, ""dx"": 50.0, ""dy"": -25.0}]");

            Parse(out var error, raw);

            Assert.Equal("'moves' item 0 is missing 'x' or 'y'.", error);
        }

        [Fact]
        public void NonNumericCoordinate_NameTheExpectedFields()
        {
            var raw = JArray.Parse(@"[{""viewport_id"": 7, ""x"": ""abc"", ""y"": 2.0}]");

            Parse(out var error, raw);

            Assert.Equal("'moves' item 0 needs numeric 'x' and 'y'.", error);
        }

        [Fact]
        public void HalfSetCoordinates_AreRejected()
        {
            var raw = JArray.Parse(@"[{""viewport_id"": 7, ""dx"": 50.0}]");

            Parse(out var error, raw, "offsets", "dx", "dy");

            Assert.Equal("'offsets' item 0 must set both 'dx' and 'dy'.", error);
        }

        [Fact]
        public void EmptyArray_IsRejected()
        {
            Parse(out var error, new JArray());

            Assert.Equal("'moves' must contain at least one item.", error);
        }
    }
}
