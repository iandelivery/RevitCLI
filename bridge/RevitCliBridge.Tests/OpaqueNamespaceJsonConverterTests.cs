using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using Xunit;

namespace RevitCliBridge.Tests.OpaqueFixtures
{
    public sealed class Application
    {
        public Document Document => new();
    }

    public sealed class Document
    {
        public Application Application => new();
        public string Title => "model";
    }

    public sealed class Transform
    {
        public Transform Inverse => new();
    }

    public enum Kind { Alpha, Beta }
}

namespace RevitCliBridge.Tests
{
    public class OpaqueNamespaceJsonConverterTests
    {
        private const string Opaque = "RevitCliBridge.Tests.OpaqueFixtures";

        private static JObject Data(object? value) =>
            (JObject)JObject.Parse(ExecuteRawResult.Response("t1", "csharp", value,
                new[] { new OpaqueNamespaceJsonConverter(new[] { Opaque }) }))["data"]!;

        [Fact]
        public void A_type_under_the_namespace_is_its_name_only()
        {
            var value = new { doc = new OpaqueFixtures.Document(), docs = new List<OpaqueFixtures.Document> { new() } };
            var result = Assert.IsType<JObject>(Data(value)["result"]);
            var doc = Assert.IsType<JObject>(result["doc"]);
            Assert.Equal(Opaque + ".Document", (string?)doc["type"]);
            Assert.Single(doc);
            Assert.Equal(Opaque + ".Document", (string?)result["docs"]![0]!["type"]);
        }

        [Theory]
        [InlineData(typeof(OpaqueFixtures.Document))]
        [InlineData(typeof(OpaqueFixtures.Transform))]
        [InlineData(typeof(OpaqueFixtures.Application))]
        public void A_fresh_wrapper_cycle_under_the_namespace_does_not_recurse(Type type)
        {
            var result = Assert.IsType<JObject>(Data(Activator.CreateInstance(type))["result"]);
            Assert.Equal(type.FullName, (string?)result["type"]);
        }

        [Fact]
        public void A_prefix_match_needs_a_namespace_boundary()
        {
            var value = new { nearly = new OpaqueFixturesExtra.Document() };
            var result = Assert.IsType<JObject>(Data(value)["result"]);
            Assert.Equal("nearly", (string?)result["nearly"]!["Title"]);
        }

        [Fact]
        public void An_enum_under_the_namespace_keeps_its_name()
        {
            Assert.Equal("Beta", (string?)Data(OpaqueFixtures.Kind.Beta)["result"]);
        }

        [Fact]
        public void A_null_of_an_opaque_type_stays_null()
        {
            var result = Assert.IsType<JObject>(Data(new { doc = (OpaqueFixtures.Document?)null })["result"]);
            Assert.True(result.ContainsKey("doc"));
            Assert.Equal(JTokenType.Null, result["doc"]!.Type);
        }

        [Fact]
        public void Types_outside_the_namespace_are_walked()
        {
            var value = new { count = 3, map = new Dictionary<string, object> { ["k"] = 1 } };
            var result = Assert.IsType<JObject>(Data(value)["result"]);
            Assert.Equal(3, (int?)result["count"]);
            Assert.Equal(1, (int?)result["map"]!["k"]);
        }
    }
}

namespace RevitCliBridge.Tests.OpaqueFixturesExtra
{
    public sealed class Document
    {
        public string Title => "nearly";
    }
}
