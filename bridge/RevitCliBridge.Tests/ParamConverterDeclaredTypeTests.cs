using System.Collections.Generic;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class ParamConverterDeclaredTypeTests
    {
        private static readonly CommandParamSchema[] CreateView =
        {
            new CommandParamSchema { Name = "type", Type = "string", Required = true },
            new CommandParamSchema { Name = "level_id", Type = "int" },
            new CommandParamSchema { Name = "name", Type = "string" },
            new CommandParamSchema { Name = "template_id", Type = "int" },
        };

        private static Dictionary<string, object> Params(params (string Key, object? Value)[] entries)
        {
            var parameters = new Dictionary<string, object>();
            foreach (var (key, value) in entries)
                parameters[key] = value!;
            return parameters;
        }

        [Fact]
        public void NonNumericInt_NamesTheParameter()
        {
            var error = ParamConverter.FirstUnconvertible(CreateView, Params(("type", "3d"), ("template_id", "abc")));

            Assert.Equal("Parameter 'template_id' must be an integer.", error);
        }

        [Fact]
        public void NonNumericDouble_NamesTheParameter()
        {
            var schemas = new[] { new CommandParamSchema { Name = "offset", Type = "double" } };

            var error = ParamConverter.FirstUnconvertible(schemas, Params(("offset", "wide")));

            Assert.Equal("Parameter 'offset' must be a number.", error);
        }

        [Fact]
        public void NonBooleanBool_NamesTheParameter()
        {
            var schemas = new[] { new CommandParamSchema { Name = "activate", Type = "bool" } };

            var error = ParamConverter.FirstUnconvertible(schemas, Params(("activate", "maybe")));

            Assert.Equal("Parameter 'activate' must be a boolean.", error);
        }

        [Theory]
        [InlineData("int", "42")]
        [InlineData("int", 42L)]
        [InlineData("int", 42.0)]
        [InlineData("double", "1.5")]
        [InlineData("double", 3L)]
        [InlineData("bool", "true")]
        [InlineData("bool", "False")]
        [InlineData("bool", true)]
        [InlineData("string", 42L)]
        public void ValueThatConvertsToday_Passes(string type, object value)
        {
            var schemas = new[] { new CommandParamSchema { Name = "value", Type = type } };

            var error = ParamConverter.FirstUnconvertible(schemas, Params(("value", value)));

            Assert.Null(error);
        }

        [Fact]
        public void PresentNull_Passes()
        {
            var error = ParamConverter.FirstUnconvertible(CreateView, Params(("template_id", null)));

            Assert.Null(error);
        }

        [Fact]
        public void AbsentKey_Passes()
        {
            var error = ParamConverter.FirstUnconvertible(CreateView, Params(("type", "3d")));

            Assert.Null(error);
        }

        [Fact]
        public void FirstInDeclaredOrderWins()
        {
            var error = ParamConverter.FirstUnconvertible(CreateView, Params(("template_id", "abc"), ("level_id", "xyz")));

            Assert.Equal("Parameter 'level_id' must be an integer.", error);
        }

        [Theory]
        [InlineData("string")]
        [InlineData("int[]")]
        [InlineData("object")]
        public void OtherDeclaredTypes_AreNotChecked(string type)
        {
            var schemas = new[] { new CommandParamSchema { Name = "value", Type = type } };

            var error = ParamConverter.FirstUnconvertible(schemas, Params(("value", "abc")));

            Assert.Null(error);
        }

        [Fact]
        public void NullDictionary_Passes()
        {
            Assert.Null(ParamConverter.FirstUnconvertible(CreateView, null));
        }
    }
}
