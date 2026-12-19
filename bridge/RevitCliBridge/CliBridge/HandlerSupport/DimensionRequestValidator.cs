using RevitCliBridge.Abstractions;
using System.Collections.Generic;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// Request checks for create_dimensions that read no document. Pure
    /// logic, so the test project links this file directly.
    /// </summary>
    public static class DimensionRequestValidator
    {
        /// <summary>
        /// The error response for an element_ids list that names one grid
        /// more than once, or null when every id differs. One grid twice
        /// gives the dimension line two identical endpoints, and Revit
        /// refuses that line with an exception.
        /// </summary>
        public static CommandResponse? RepeatedElementIdError(string taskId, int[] elementIds)
        {
            var seen = new HashSet<int>();
            foreach (var id in elementIds)
            {
                if (!seen.Add(id))
                    return CommandResponse.Error(taskId,
                        $"Element ID {id} appears more than once in element_ids. List each grid once.");
            }

            return null;
        }
    }
}
