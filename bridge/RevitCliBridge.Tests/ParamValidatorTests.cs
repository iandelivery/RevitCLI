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
