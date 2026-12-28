using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class ExecuteRawResultTests
    {
        private enum Kind { Alpha, Beta }

        private sealed class FakeId
        {
            public long Value { get; set; }
        }

        private sealed class FakeIdConverter : JsonConverter
        {
            public override bool CanConvert(Type type) => typeof(FakeId).IsAssignableFrom(type);

            public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) =>
                writer.WriteValue(((FakeId)value!).Value);

            public override object ReadJson(JsonReader reader, Type type, object? existing, JsonSerializer serializer) =>
                throw new NotSupportedException();
        }

        private sealed class ThrowingGetter
        {
            public int Ok => 1;
            public int Bad => throw new InvalidOperationException("boom");
        }

        private sealed class Node
        {
            public int Value { get; set; }
            public Node? Next { get; set; }
        }

        private static JObject Data(object? value, params JsonConverter[] converters) =>
            (JObject)JObject.Parse(ExecuteRawResult.Response("t1", "csharp", value, converters))["data"]!;

        [Fact]
        public void Response_carries_the_language_and_the_value_under_result_and_output()
        {
            var data = Data(42);
            Assert.Equal("csharp", (string?)data["language"]);
            Assert.True(JToken.DeepEquals(data["result"], data["output"]));
        }

        [Fact]
        public void Anonymous_object_is_a_json_object()
        {
            var result = Assert.IsType<JObject>(Data(new { id = 123, name = "demo" })["result"]);
            Assert.Equal(123, (int?)result["id"]);
            Assert.Equal("demo", (string?)result["name"]);
        }

        [Fact]
        public void Collection_is_an_array()
        {
            var result = Assert.IsType<JArray>(Data(new List<object> { new { id = 1 }, new { id = 2 } })["result"]);
            Assert.Equal(2, result.Count);
            Assert.Equal(1, (int?)result[0]!["id"]);
            Assert.Equal(2, (int?)result[1]!["id"]);
        }

        [Fact]
        public void Dictionary_is_an_object()
        {
            var result = Assert.IsType<JObject>(Data(new Dictionary<string, object> { ["count"] = 3 })["result"]);
            Assert.Equal(3, (int?)result["count"]);
        }

        [Fact]
        public void String_stays_a_string()
        {
            var result = Assert.IsType<JValue>(Data("demo")["result"]);
            Assert.Equal(JTokenType.String, result.Type);
            Assert.Equal("demo", (string?)result);
        }

        [Fact]
        public void Null_stays_null()
        {
            var result = Assert.IsType<JValue>(Data(null)["result"]);
            Assert.Equal(JTokenType.Null, result.Type);
        }

        [Theory]
        [InlineData(42L, JTokenType.Integer)]
        [InlineData(2.5, JTokenType.Float)]
        [InlineData(true, JTokenType.Boolean)]
        public void Primitives_stay_primitives(object value, JTokenType type)
        {
            var result = Assert.IsType<JValue>(Data(value)["result"]);
            Assert.Equal(type, result.Type);
        }

        [Fact]
        public void Enum_is_its_name()
        {
            Assert.Equal("Beta", (string?)Data(Kind.Beta)["result"]);
        }

        [Fact]
        public void A_converter_reaches_nested_values()
        {
            var value = new { ids = new List<object> { new FakeId { Value = 7 } }, one = new FakeId { Value = 9 } };
            var result = Assert.IsType<JObject>(Data(value, new FakeIdConverter())["result"]);
            Assert.Equal(7, (int?)result["ids"]![0]);
            Assert.Equal(9, (int?)result["one"]);
        }

        [Fact]
        public void A_getter_that_throws_fails_the_value_and_names_the_member()
        {
            var ex = Assert.Throws<JsonSerializationException>(() => Data(new ThrowingGetter()));
            Assert.Contains("Bad", ex.Message);
        }

        [Fact]
        public void A_reference_loop_is_skipped()
        {
            var node = new Node { Value = 1 };
            node.Next = node;
            var result = Assert.IsType<JObject>(Data(node)["result"]);
            Assert.Equal(1, (int?)result["Value"]);
            Assert.Null(result["Next"]);
        }
    }
}
