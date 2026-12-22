using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using System.Globalization;
using Xunit;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// The #356 coincidence guards: a plain handler error that names the two
    /// points, answered before the geometry factory runs, so coincident
    /// points never leak a stack through the router's error_details.
    /// </summary>
    public class GeometryPointGuardTests
    {
        [Fact]
        public void CoincidentPoints_ProduceAnError_NamingBothCoordinates()
        {
            var response = GeometryPointGuard.CoincidentError("t1", 0, 0, 0, 0);

            Assert.NotNull(response);
            var body = JObject.Parse(response!.ToJson());
            Assert.Equal("error", body["status"]?.Value<string>());
            Assert.Contains("(0, 0)", body["message"]?.Value<string>());
            Assert.Null(body["error_details"]);
        }

        [Fact]
        public void CoincidentPoints_ErrorCarriesNoErrorDetails_AfterSanitization()
        {
            var response = GeometryPointGuard.CoincidentError("t1", -12.5, 3.25, -12.5, 3.25);

            Assert.NotNull(response);
            var body = JObject.Parse(response!.ToJson());
            Assert.False(((JObject)body).ContainsKey("error_details"));
            Assert.Contains("(-12.5, 3.25)", body["message"]?.Value<string>());
        }

        [Fact]
        public void DistinctPoints_GuardStaysSilent()
        {
            Assert.Null(GeometryPointGuard.CoincidentError("t1", 0, 0, 5000, 0));
            Assert.Null(GeometryPointGuard.CoincidentError("t1", 0, 0, 0, 4000));
            Assert.Null(GeometryPointGuard.CoincidentError("t1", 1, 2, 1, 2.0001));
        }

        [Fact]
        public void LoopText_NamesTheLoop_AndTheTwoIndices()
        {
            var text = GeometryPointGuard.LoopCoincidentText(1, 2, 3, 10, 20);

            Assert.Contains("Loop 1", text);
            Assert.Contains("point 2", text);
            Assert.Contains("point 3", text);
            Assert.Contains("(10, 20)", text);
        }

        [Fact]
        public void PointText_FormatsInvariantly()
        {
            var text = GeometryPointGuard.PointText(1.5, 2.25);
            Assert.Equal("(1.5, 2.25)", text);

            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal("(1.5, 2.25)", GeometryPointGuard.PointText(1.5, 2.25));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }
    }
}
