using Newtonsoft.Json.Linq;
using RevitCliBridge.HandlerSupport;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for the create_dimensions request check that refuses an
    /// element_ids list naming one grid twice. The grid walk and the line
    /// construction in CreateDimensionsHandler take Revit types and are
    /// covered by live verification.
    /// </summary>
    public class DimensionRequestValidatorTests
    {
        [Theory]
        [InlineData(new[] { 195169, 195169 }, 195169)]
        [InlineData(new[] { 1, 2, 1 }, 1)]
        [InlineData(new[] { 1, 2, 2 }, 2)]
        public void RepeatedElementId_IsAnErrorThatNamesTheGridAndCarriesNoStack(int[] elementIds, int repeated)
        {
            var response = DimensionRequestValidator.RepeatedElementIdError("task-249", elementIds);

            Assert.NotNull(response);
            var json = JObject.Parse(response!.ToJson());
            Assert.Equal("task-249", (string?)json["task_id"]);
            Assert.Equal("error", (string?)json["status"]);
            Assert.Equal($"Element ID {repeated} appears more than once in element_ids. List each grid once.",
                (string?)json["message"]);
            Assert.Null(json["error_details"]);
        }

        [Theory]
        [InlineData(new[] { 195169, 195170 })]
        [InlineData(new[] { 1, 2, 3 })]
        public void DistinctElementIds_AreNotRejected(int[] elementIds)
        {
            Assert.Null(DimensionRequestValidator.RepeatedElementIdError("task-249", elementIds));
        }
    }
}
