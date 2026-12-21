using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Runs every case of the shared contract file against the bridge
    /// validator, the way the Go client runs the same file against its own
    /// pre-validation. The values are raw JSON tokens parsed from text, so
    /// both sides see identical inputs.
    /// </summary>
    public class ParamValidatorTests
    {
        private readonly Xunit.Abstractions.ITestOutputHelper? _output;

        public ParamValidatorTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;
        public static IEnumerable<object[]> Cases()
        {
            var path = Path.Combine(System.AppContext.BaseDirectory, "contracts", "param-validation.json");
            var file = JObject.Parse(File.ReadAllText(path));
            foreach (var caseToken in file["cases"]!)
                yield return new object[] { caseToken! };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void ContractCases_AreValidatedAsTheFileSays(JObject testCase)
        {
            var schema = testCase["parameter"]!.ToObject<CommandParamSchema>()!;
            var present = testCase["present"]!.Value<bool>();
            var request = new JObject();
            if (present)
                request[schema.Name] = JToken.Parse(testCase["value"]!.Value<string>()!);
            foreach (var extra in testCase["extra_keys"] ?? new JArray())
                request[(string)extra!] = 1;

            var result = ParamValidator.Validate(new[] { schema }, request);

            var valid = testCase["valid"]!.Value<bool>();
            Assert.Equal(valid, result.Ok);
            if (!valid)
                Assert.Equal(testCase["error"]!.Value<string>(), result.Error);
            if (valid && testCase["normalized"] is not null)
                Assert.Equal(
                    JToken.Parse(testCase["normalized"]!.Value<string>()!).ToString(Newtonsoft.Json.Formatting.None),
                    new JValue(result.Parameters![schema.Name]).ToString(Newtonsoft.Json.Formatting.None));
        }

        [Fact]
        public void ContractFile_CarriesEveryCaseWithAVerdict()
        {
            var path = Path.Combine(System.AppContext.BaseDirectory, "contracts", "param-validation.json");
            var file = JObject.Parse(File.ReadAllText(path));
            var cases = ((JArray)file["cases"]!).ToList();
            Assert.True(cases.Count >= 50, $"expected the full case set, found {cases.Count}");
            foreach (var c in cases)
            {
                Assert.NotNull(c["name"]);
                Assert.NotNull(c["parameter"]?["name"]);
                Assert.NotNull(c["parameter"]?["type"]);
                Assert.NotNull(c["present"]);
                Assert.NotNull(c["valid"]);
                if (c["valid"]!.Value<bool>() == false)
                    Assert.False(string.IsNullOrEmpty(c["error"]?.Value<string>()), $"case '{c["name"]}' names no error text");
            }
        }

        [Trait("Category", "Perf")]
        [Theory]
        [InlineData("empty")]
        [InlineData("scalars")]
        [InlineData("points")]
        public void Perf_Validate_WallTime(string shape)
        {
            var output = _output ?? throw new System.InvalidOperationException("ITestOutputHelper missing");
            var schemas = new List<CommandParamSchema>();
            var request = new JObject();
            if (shape == "scalars")
            {
                for (var i = 0; i < 20; i++)
                {
                    schemas.Add(new CommandParamSchema { Name = $"n{i}", Type = "double", Required = true });
                    request[$"n{i}"] = i + 0.5;
                }
            }
            else if (shape == "points")
            {
                schemas.Add(new CommandParamSchema { Name = "pts", Type = "double[][][]", Required = true });
                var groups = new JArray();
                for (var g = 0; g < 100; g++)
                {
                    var group = new JArray();
                    for (var p = 0; p < 10; p++)
                        group.Add(new JArray(g * 100 + p, 1, 2));
                    groups.Add(group);
                }
                request["pts"] = groups;
            }

            var samples = new List<double>();
            for (var i = 0; i < 15; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var result = ParamValidator.Validate(schemas, request.DeepClone());
                sw.Stop();
                if (!result.Ok)
                    throw new System.InvalidOperationException(result.Error);
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            output.WriteLine($"Perf Validate {shape}: median {samples[7]:F3} ms; min {samples[0]:F3}; max {samples[14]:F3}");
        }

        [Fact]
        public void DictionaryShape_IsAcceptedLikeTokens()
        {
            var schema = new CommandParamSchema { Name = "limit", Type = "int", Required = true };
            var parameters = new Dictionary<string, object> { ["limit"] = "7" };

            var result = ParamValidator.Validate(new[] { schema }, parameters);

            Assert.True(result.Ok);
            Assert.Equal(7, result.Parameters!["limit"]);
        }

        [Fact]
        public void DictionaryShape_RejectsLikeTokens()
        {
            var schema = new CommandParamSchema { Name = "limit", Type = "int", Required = true };
            var parameters = new Dictionary<string, object> { ["limit"] = "3.7" };

            var result = ParamValidator.Validate(new[] { schema }, parameters);

            Assert.False(result.Ok);
            Assert.Equal("Parameter 'limit' must be an integer.", result.Error);
        }

        [Fact]
        public void ListShape_IsAcceptedForArrays()
        {
            var schema = new CommandParamSchema { Name = "ids", Type = "int[]", Required = true };
            var parameters = new Dictionary<string, object> { ["ids"] = new List<object> { 1L, 2L, 3L } };

            var result = ParamValidator.Validate(new[] { schema }, parameters);

            Assert.True(result.Ok, result.Error);
            var array = (JArray)result.Parameters!["ids"]!;
            Assert.Equal(3, array.Count);
        }

        [Fact]
        public void NestedDictionaryValue_IsPassedThroughForObjectType()
        {
            var schema = new CommandParamSchema { Name = "spec", Type = "object", Required = true };
            var nested = new Dictionary<string, object> { ["a"] = 1L };
            var parameters = new Dictionary<string, object> { ["spec"] = nested };

            var result = ParamValidator.Validate(new[] { schema }, parameters);

            Assert.True(result.Ok, result.Error);
            Assert.Same(nested, result.Parameters!["spec"]);
        }

        [Fact]
        public void NonObjectParameters_AreRefused()
        {
            var result = ParamValidator.Validate(System.Array.Empty<CommandParamSchema>(), new JArray(1, 2));

            Assert.False(result.Ok);
            Assert.Equal("parameters must be a JSON object.", result.Error);
        }

        [Fact]
        public void NullParameters_PassWhenNothingIsRequired()
        {
            var schema = new CommandParamSchema { Name = "p", Type = "int", Required = false };

            var result = ParamValidator.Validate(new[] { schema }, null);

            Assert.True(result.Ok);
        }

        [Fact]
        public void EnumNormalization_ProducesTheCanonicalSpelling()
        {
            var schema = new CommandParamSchema
            {
                Name = "file_type",
                Type = "string",
                Required = true,
                EnumValues = new[] { "png", "jpg" }
            };
            var request = new JObject { ["file_type"] = "JPG" };

            var result = ParamValidator.Validate(new[] { schema }, request);

            Assert.True(result.Ok, result.Error);
            Assert.Equal("jpg", result.Parameters!["file_type"]);
        }

        [Fact]
        public void IntegerNormalization_IsAnInt32NotAText()
        {
            var schema = new CommandParamSchema { Name = "limit", Type = "int", Required = true };
            var request = new JObject { ["limit"] = "3.0" };

            var result = ParamValidator.Validate(new[] { schema }, request);

            Assert.True(result.Ok, result.Error);
            Assert.IsType<int>(result.Parameters!["limit"]);
            Assert.Equal(3, result.Parameters!["limit"]);
        }

        [Fact]
        public void ExplicitNull_OnAnOptionalParameter_IsDropped()
        {
            var schema = new CommandParamSchema { Name = "height", Type = "double", Required = false };
            var request = new JObject { ["height"] = JValue.CreateNull() };

            var result = ParamValidator.Validate(new[] { schema }, request);

            Assert.True(result.Ok, result.Error);
            Assert.False(result.Parameters!.ContainsKey("height"));
        }

        [Fact]
        public void UnknownKeys_SurviveInTheNormalizedCopy()
        {
            var schema = new CommandParamSchema { Name = "p", Type = "int", Required = true };
            var request = new JObject { ["p"] = 3, ["zzz"] = "kept" };

            var result = ParamValidator.Validate(new[] { schema }, request);

            Assert.True(result.Ok, result.Error);
            Assert.Equal("kept", result.Parameters!["zzz"]?.ToString());
        }
    }
}
