using System;
using System.Collections.Generic;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class ParameterReaderTests
    {
        [Fact]
        public void GetIntOrNull_ReturnsNullWhenAbsent_OrNull()
        {
            Assert.Null(ParameterReader.GetIntOrNull(null, "level_id"));
            Assert.Null(ParameterReader.GetIntOrNull(new Dictionary<string, object>(), "level_id"));
            Assert.Null(ParameterReader.GetIntOrNull(new Dictionary<string, object> { ["level_id"] = null! }, "level_id"));
        }

        [Theory]
        [InlineData(311, 311)]
        [InlineData(311L, 311)]
        [InlineData(311.0, 311)]
        [InlineData("311", 311)]
        public void GetIntOrNull_ReadsEveryShapeTheValidatorAccepts(object raw, int expected)
        {
            Assert.Equal(expected, ParameterReader.GetIntOrNull(new Dictionary<string, object> { ["level_id"] = raw }, "level_id"));
        }

        [Theory]
        [InlineData("abc")]
        [InlineData(3.5)]
        [InlineData(true)]
        public void GetIntOrNull_APresentValueThatIsNotAnInteger_ThrowsTheNamedError(object raw)
        {
            var error = Assert.Throws<ParameterTypeException>(
                () => ParameterReader.GetIntOrNull(new Dictionary<string, object> { ["wall_id"] = raw }, "wall_id"));

            Assert.Equal("wall_id", error.ParameterName);
            Assert.Equal(typeof(int), error.TargetType);
            Assert.Equal($"Parameter 'wall_id' must be an integer. Got '{raw}'.", error.Message);
        }

        [Fact]
        public void GetDoubleOrNull_ReturnsNullWhenAbsent_ThrowsTheNamedErrorWhenUnconvertible()
        {
            Assert.Null(ParameterReader.GetDoubleOrNull(null, "height"));
            Assert.Null(ParameterReader.GetDoubleOrNull(new Dictionary<string, object> { ["height"] = null! }, "height"));
            Assert.Equal(2.5, ParameterReader.GetDoubleOrNull(new Dictionary<string, object> { ["height"] = "2.5" }, "height"));
            Assert.Equal(2800.0, ParameterReader.GetDoubleOrNull(new Dictionary<string, object> { ["height"] = 2800 }, "height"));

            var error = Assert.Throws<ParameterTypeException>(
                () => ParameterReader.GetDoubleOrNull(new Dictionary<string, object> { ["height"] = "tall" }, "height"));

            Assert.Equal("height", error.ParameterName);
            Assert.Equal(typeof(double), error.TargetType);
            Assert.Equal("Parameter 'height' must be a number. Got 'tall'.", error.Message);
        }

        [Fact]
        public void GetBoolOrNull_ReturnsNullWhenAbsent_ThrowsTheNamedErrorWhenUnconvertible()
        {
            Assert.Null(ParameterReader.GetBoolOrNull(null, "save"));
            Assert.Null(ParameterReader.GetBoolOrNull(new Dictionary<string, object> { ["save"] = null! }, "save"));
            Assert.True(ParameterReader.GetBoolOrNull(new Dictionary<string, object> { ["save"] = "true" }, "save"));
            Assert.False(ParameterReader.GetBoolOrNull(new Dictionary<string, object> { ["save"] = 0 }, "save"));

            var error = Assert.Throws<ParameterTypeException>(
                () => ParameterReader.GetBoolOrNull(new Dictionary<string, object> { ["save"] = "yes" }, "save"));

            Assert.Equal("save", error.ParameterName);
            Assert.Equal(typeof(bool), error.TargetType);
            Assert.Equal("Parameter 'save' must be a boolean. Got 'yes'.", error.Message);
        }

        [Fact]
        public void UnknownId_NamesTheParameter_TheId_AndWhereToReadTheIds()
        {
            Assert.Equal("Parameter 'level_id' names no level in this document: 3. Read get_levels for the ids.",
                ParameterReader.UnknownId("level_id", 3, "level", "get_levels"));
        }

        public static IEnumerable<object[]> DeclaredLists()
        {
            yield return new object[] { ParameterEnums.Dpi, "72 150 300 600" };
            yield return new object[] { ParameterEnums.ImageFileType, "png bmp jpeg tiff targa" };
            yield return new object[] { ParameterEnums.DuplicateMode, "duplicate with_detailing as_dependent" };
            yield return new object[] { ParameterEnums.HorizontalAlignment, "left center right" };
            yield return new object[] { ParameterEnums.VerticalAlignment, "top middle bottom" };
            yield return new object[] { ParameterEnums.SearchOperator, "eq neq contains gt lt empty notempty" };
        }

        [Theory]
        [MemberData(nameof(DeclaredLists))]
        public void DeclaredLists_PinTheValuesOnTheWire(string[] list, string expected)
        {
            Assert.Equal(expected, string.Join(" ", list));
        }

        [Fact]
        public void NotOneOf_NamesTheParameter_AndAnswersTheValidatorsOwnSentence()
        {
            var schema = new[] { new CommandParamSchema { Name = "dpi", Type = "string", EnumValues = ParameterEnums.Dpi } };
            var validation = ParamValidator.Validate(schema, new Dictionary<string, object> { ["dpi"] = "900" });

            var error = ParameterReader.NotOneOf("dpi", ParameterEnums.Dpi);

            Assert.False(validation.Ok);
            Assert.Equal("dpi", error.ParameterName);
            Assert.Equal(typeof(string), error.TargetType);
            Assert.Equal("Parameter 'dpi' must be one of: 72, 150, 300, 600.", error.Message);
            Assert.Equal(validation.Error, error.Message);
        }
    }
}
