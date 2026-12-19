using System;
using System.Collections.Generic;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// Pure parameter conversion shared by handlers that read the raw
    /// parameter dictionary instead of using the typed binder. Linked into
    /// the test project per the repo's Revit-free test convention.
    /// </summary>
    public static class ParamConverter
    {
        private static readonly Dictionary<string, string> Nouns = new()
        {
            ["int"] = "an integer",
            ["double"] = "a number",
            ["bool"] = "a boolean",
        };

        /// <summary>
        /// Returns the message <c>Parameter 'name' must be an integer.</c> (or
        /// <c>a number</c>, <c>a boolean</c>) for the first declared
        /// <c>int</c>, <c>double</c> or <c>bool</c> parameter that is present in
        /// <paramref name="parameters"/> but cannot convert to its declared
        /// type, or null when every present parameter converts. The conversion
        /// is the one the <c>HandlerUtilities</c> readers apply, so a value a
        /// handler reads today keeps passing. An absent parameter and a null
        /// value pass. Parameters of any other declared type are not checked.
        /// </summary>
        public static string? FirstUnconvertible(
            IEnumerable<CommandParamSchema> schemas, Dictionary<string, object>? parameters)
        {
            if (parameters is null)
                return null;

            foreach (var schema in schemas)
            {
                if (!Nouns.TryGetValue(schema.Type, out var noun)
                    || !parameters.TryGetValue(schema.Name, out var value)
                    || value is null)
                    continue;

                if (!Converts(value, schema.Type))
                    return $"Parameter '{schema.Name}' must be {noun}.";
            }

            return null;
        }

        private static bool Converts(object value, string type)
        {
            try
            {
                switch (type)
                {
                    case "int": Convert.ToInt32(value); break;
                    case "double": Convert.ToDouble(value); break;
                    case "bool": Convert.ToBoolean(value); break;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Converts a raw parameter value to bool. Accepts bool and the
        /// strings "true"/"false" (case-insensitive). Returns false for any
        /// other shape so the caller can answer with a named error.
        /// </summary>
        public static bool TryConvertBool(object? value, out bool result)
        {
            switch (value)
            {
                case null:
                    result = false;
                    return false;
                case bool b:
                    result = b;
                    return true;
                case string s:
                    if (bool.TryParse(s, out var parsed))
                    {
                        result = parsed;
                        return true;
                    }
                    result = false;
                    return false;
                default:
                    try
                    {
                        result = Convert.ToBoolean(value);
                        return true;
                    }
                    catch
                    {
                        result = false;
                        return false;
                    }
            }
        }
    }
}
