using System;
using System.Collections.Generic;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.HandlerSupport
{
    /// <summary>
    /// The readers of raw parameter values, Revit-free and linked into the
    /// test project. A reader returns null only for an absent or null value.
    /// A present value that the validator's grammar for the type rejects
    /// throws <see cref="ParameterTypeException"/> with the validator's
    /// sentence and the value, so a handler never applies its absent default
    /// to a value the caller did send.
    /// </summary>
    public static class ParameterReader
    {
        public static double? GetDoubleOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null || !parameters.TryGetValue(key, out var value) || value is null)
                return null;
            if (ParamValidator.TryParseDouble(value, out var number))
                return number;
            throw Unreadable(key, value, typeof(double), "a number");
        }

        public static int? GetIntOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null || !parameters.TryGetValue(key, out var value) || value is null)
                return null;
            if (ParamValidator.TryParseInt(value, out var number))
                return number;
            throw Unreadable(key, value, typeof(int), "an integer");
        }

        public static bool? GetBoolOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null || !parameters.TryGetValue(key, out var value) || value is null)
                return null;
            if (ParamValidator.TryParseBool(value, out var flag))
                return flag;
            throw Unreadable(key, value, typeof(bool), "a boolean");
        }

        private static ParameterTypeException Unreadable(string key, object value, Type type, string noun) =>
            new(key, type, $"Parameter '{key}' must be {noun}. Got '{value}'.");

        /// <summary>
        /// The named error for a string parameter outside its declared set,
        /// in the validator's own sentence, for the last arm of a handler's
        /// switch.
        /// </summary>
        public static ParameterTypeException NotOneOf(string key, IReadOnlyList<string> allowed) =>
            new(key, typeof(string), $"Parameter '{key}' must be one of: {string.Join(", ", allowed)}.");

        /// <summary>
        /// The sentence for an id parameter that names no element of the
        /// kind the handler needs, pointing at the command that lists them.
        /// </summary>
        public static string UnknownId(string key, long id, string noun, string source) =>
            $"Parameter '{key}' names no {noun} in this document: {id}. Read {source} for the ids.";
    }
}
