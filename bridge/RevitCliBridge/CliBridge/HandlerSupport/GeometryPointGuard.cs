using RevitCliBridge.Abstractions;
using System.Globalization;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// Request checks for the geometry factories that read no document, in
    /// the shape of <see cref="DimensionRequestValidator"/>: pure logic, so
    /// the test project links this file directly. A coincident point pair
    /// makes Line.CreateBound throw, so the handlers answer with a plain
    /// error that names both points before the factory runs.
    /// </summary>
    public static class GeometryPointGuard
    {
        /// <summary>
        /// The error response for two coincident points, or null when they
        /// differ. The coordinates are the converted values the handler
        /// holds (internal feet), so the message names the points the
        /// factory actually refused.
        /// </summary>
        public static CommandResponse? CoincidentError(string taskId, double ax, double ay, double bx, double by)
        {
            if (ax != bx || ay != by)
                return null;

            return CommandResponse.Error(taskId, CoincidentText(ax, ay, bx, by));
        }

        public static string CoincidentText(double ax, double ay, double bx, double by) =>
            $"The two points coincide at ({PointText(ax, ay)}). Give two different points.";

        /// <summary>
        /// The sentence for two coincident points of a filled region's loop,
        /// in the string-error convention of the loop validator.
        /// </summary>
        public static string LoopCoincidentText(int loopIndex, int firstIndex, int secondIndex, double x, double y) =>
            $"Loop {loopIndex}: point {firstIndex} and point {secondIndex} coincide at " +
            $"({PointText(x, y)}). Each segment needs two different points.";

        public static string PointText(double x, double y) => $"({Format(x)}, {Format(y)})";

        private static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
