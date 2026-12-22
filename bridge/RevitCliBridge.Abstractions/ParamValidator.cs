using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// The verdict for one request's parameters: the first rule that failed
    /// with its exact wire text, or the normalized copy of the parameters.
    /// </summary>
    public sealed class ParamValidation
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public object? Value { get; set; }
        public Dictionary<string, object?>? Parameters { get; set; }
    }

    /// <summary>
    /// Schema-driven parameter validation, run by the bridge router before
    /// any destructive authorization and by the bridge's xUnit suite against
    /// the shared case file (the Go client reads the same file from its
    /// pre-validation unit). One grammar per type, applied before any
    /// destructive authorization: required and null, the integer, boolean
    /// and double grammars of the command contract, enum matching with
    /// in-place normalization to the canonical spelling, element-by-element
    /// arrays, minimum and maximum, and unknown keys ignored. Accepts both
    /// request shapes: JSON tokens (a top-level request and the first batch
    /// sub-operation) and the Dictionary, List and scalar shape the batch's
    /// reference resolution hands over from the second sub-operation on.
    /// The normalized copy keeps scalars as primitives, arrays as token
    /// arrays and objects untouched, so every reader path of today keeps
    /// working.
    /// </summary>
    public static class ParamValidator
    {
        private static readonly Regex IntText = new("^[+-]?([0-9]+(\\.[0-9]+)?|\\.[0-9]+)\\z", RegexOptions.Compiled);
        private static readonly Regex DoubleText =
            new("^[+-]?([0-9]+(\\.[0-9]*)?|\\.[0-9]+)([eE][+-]?[0-9]+)?\\z", RegexOptions.Compiled);

        public static ParamValidation Validate(IEnumerable<CommandParamSchema> schemas, object? parameters)
        {
            var entries = ReadEntries(parameters);
            if (entries is null)
                return new ParamValidation { Ok = false, Error = "parameters must be a JSON object." };

            var normalized = new Dictionary<string, object?>(entries, StringComparer.Ordinal);
            foreach (var schema in schemas)
            {
                var present = entries.TryGetValue(schema.Name, out var raw) && raw is not null;
                if (!present)
                {
                    if (schema.Required)
                        return Fail($"Parameter '{schema.Name}' is required.");
                    continue;
                }

                var value = Unwrap(raw!);
                if (value is null)
                {
                    if (schema.Required)
                        return Fail($"Parameter '{schema.Name}' is required.");
                    normalized.Remove(schema.Name);
                    continue;
                }

                var outcome = ValidateValue(schema, value);
                if (!outcome.Ok)
                    return outcome;
                normalized[schema.Name] = outcome.Value;
            }

            return new ParamValidation { Ok = true, Parameters = normalized };
        }

        private static ParamValidation Fail(string error) =>
            new ParamValidation { Ok = false, Error = error };

        private static Dictionary<string, object?>? ReadEntries(object? parameters)
        {
            switch (parameters)
            {
                case null:
                    return new Dictionary<string, object?>();
                case JObject obj:
                {
                    var entries = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var prop in obj.Properties())
                        entries[prop.Name] = prop.Value;
                    return entries;
                }
                case Dictionary<string, object> dict:
                {
                    var entries = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var pair in dict)
                        entries[pair.Key] = pair.Value;
                    return entries;
                }
                default:
                    return null;
            }
        }

        private static object? Unwrap(object value)
        {
            if (value is JValue jv)
            {
                if (jv.Type == JTokenType.Null)
                    return null;
                return jv.Value;
            }
            if (value is JToken && ((JToken)value).Type == JTokenType.Null)
                return null;
            return value;
        }

        private static ParamValidation ValidateValue(CommandParamSchema schema, object value)
        {
            switch (schema.Type)
            {
                case "int":
                {
                    var parsed = ParseInt(value);
                    if (!parsed.Ok)
                        return Fail($"Parameter '{schema.Name}' must be an integer.");
                    var range = CheckRange(schema, schema.Name, parsed.Number);
                    if (range is not null)
                        return Fail(range);
                    return Pass((int)parsed.Number!.Value);
                }
                case "double":
                {
                    var parsed = ParseDouble(value);
                    if (!parsed.Ok)
                        return Fail($"Parameter '{schema.Name}' must be a number.");
                    var range = CheckRange(schema, schema.Name, parsed.Number);
                    if (range is not null)
                        return Fail(range);
                    return Pass(parsed.Number!.Value);
                }
                case "bool":
                {
                    var parsed = ParseBool(value);
                    if (!parsed.Ok)
                        return Fail($"Parameter '{schema.Name}' must be a boolean.");
                    return Pass(parsed.Bool!.Value);
                }
                case "string":
                {
                    if (!IsScalar(value))
                        return Fail($"Parameter '{schema.Name}' must be a string.");
                    var text = ScalarText(value);
                    var canonical = MatchEnum(schema, text);
                    if (canonical is null)
                        return Fail(EnumError(schema));
                    return Pass(canonical);
                }
                case "int[]":
                case "double[]":
                {
                    var items = Items(value);
                    if (items is null)
                        return Fail(ArrayError(schema, schema.Name, value));
                    var element = schema.Type == "int[]" ? "an integer" : "a number";
                    var output = new JArray();
                    for (var i = 0; i < items.Count; i++)
                    {
                        var item = Unwrap(items[i]);
                        if (item is null || IsSequence(item))
                            return Fail($"Parameter '{schema.Name}[{i}]' must be {element}.");
                        var parsed = schema.Type == "int[]" ? ParseInt(item) : ParseDouble(item);
                        if (!parsed.Ok)
                            return Fail($"Parameter '{schema.Name}[{i}]' must be {element}.");
                        var name = $"{schema.Name}[{i}]";
                        var range = CheckRange(schema, name, parsed.Number);
                        if (range is not null)
                            return Fail(range);
                        if (schema.Type == "int[]")
                            output.Add(new JValue((int)parsed.Number!.Value));
                        else
                            output.Add(new JValue(parsed.Number!.Value));
                    }
                    return Pass(output);
                }
                case "double[][][]":
                {
                    var output = new JArray();
                    var groups = Items(value);
                    if (groups is null)
                        return Fail($"Parameter '{schema.Name}[0]' must be a number.");
                    for (var g = 0; g < groups.Count; g++)
                    {
                        var groupValue = Unwrap(groups[g]);
                        if (groupValue is null)
                            return Fail($"Parameter '{schema.Name}[{g}]' must be a number.");
                        var points = Items(groupValue);
                        if (points is null)
                            return Fail($"Parameter '{schema.Name}[{g}]' must be a number.");
                        var group = new JArray();
                        for (var p = 0; p < points.Count; p++)
                        {
                            var pointValue = Unwrap(points[p]);
                            if (pointValue is null)
                                return Fail($"Parameter '{schema.Name}[{g}][{p}]' must be a number.");
                            var coords = Items(pointValue);
                            if (coords is null)
                                return Fail($"Parameter '{schema.Name}[{g}][{p}]' must be a number.");
                            var point = new JArray();
                            for (var c = 0; c < coords.Count; c++)
                            {
                                var coord = Unwrap(coords[c]);
                                if (coord is null || IsSequence(coord))
                                    return Fail($"Parameter '{schema.Name}[{g}][{p}][{c}]' must be a number.");
                                var parsed = ParseDouble(coord);
                                if (!parsed.Ok)
                                    return Fail($"Parameter '{schema.Name}[{g}][{p}][{c}]' must be a number.");
                                point.Add(new JValue(parsed.Number!.Value));
                            }
                            group.Add(point);
                        }
                        output.Add(group);
                    }
                    return Pass(output);
                }
                default:
                    return Pass(value);
            }
        }

        private static ParamValidation Pass(object? value) =>
            new ParamValidation { Ok = true, Value = value };

        /// <summary>
        /// The integer grammar of <see cref="Validate"/> for a value the
        /// validator did not judge, such as a key inside an object parameter.
        /// </summary>
        public static bool TryParseInt(object? value, out int result)
        {
            var parsed = ParseInt(value!);
            result = parsed.Number is { } number ? (int)number : 0;
            return parsed.Ok;
        }

        /// <summary>
        /// The double grammar of <see cref="Validate"/> for a value the
        /// validator did not judge.
        /// </summary>
        public static bool TryParseDouble(object? value, out double result)
        {
            var parsed = ParseDouble(value!);
            result = parsed.Number ?? 0;
            return parsed.Ok;
        }

        /// <summary>
        /// The boolean grammar of <see cref="Validate"/> for a value the
        /// validator did not judge.
        /// </summary>
        public static bool TryParseBool(object? value, out bool result)
        {
            var parsed = ParseBool(value!);
            result = parsed.Bool ?? false;
            return parsed.Ok;
        }

        private static (bool Ok, double? Number, bool? Bool) ParseInt(object value)
        {
            switch (value)
            {
                case bool:
                    return (false, null, null);
                case sbyte or byte or short or ushort or int or uint or long or ulong:
                    var whole = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    return (whole >= int.MinValue && whole <= int.MaxValue, whole, null);
                case double d:
                    return (IsIntegral(d) && d >= int.MinValue && d <= int.MaxValue, d, null);
                case float f:
                    return (IsIntegral(f) && f >= int.MinValue && f <= int.MaxValue, f, null);
                case decimal m:
                    return (IsIntegral((double)m) && m >= int.MinValue && m <= int.MaxValue, (double)m, null);
                case string s:
                    if (!IntText.IsMatch(s))
                        return (false, null, null);
                    if (!TryParseFinite(s, NumberStyles.Float, out var parsed)
                        || !IsIntegral(parsed)
                        || parsed < int.MinValue || parsed > int.MaxValue)
                        return (false, null, null);
                    return (true, parsed, null);
                default:
                    return (false, null, null);
            }
        }

        private static (bool Ok, double? Number, bool? Bool) ParseDouble(object value)
        {
            switch (value)
            {
                case bool:
                    return (false, null, null);
                case sbyte or byte or short or ushort or int or uint or long or ulong:
                    return (true, Convert.ToDouble(value, CultureInfo.InvariantCulture), null);
                case double d:
                    return (IsFinite(d), d, null);
                case float f:
                    return (IsFinite(f), f, null);
                case decimal m:
                    return (true, (double)m, null);
                case string s:
                    if (!DoubleText.IsMatch(s))
                        return (false, null, null);
                    if (!TryParseFinite(s, NumberStyles.Float, out var parsed))
                        return (false, null, null);
                    return (true, parsed, null);
                default:
                    return (false, null, null);
            }
        }

        private static (bool Ok, double? Number, bool? Bool) ParseBool(object value)
        {
            switch (value)
            {
                case bool b:
                    return (true, null, b);
                case string s:
                {
                    var text = s.Trim();
                    if (text.Equals("true", StringComparison.OrdinalIgnoreCase))
                        return (true, null, true);
                    if (text.Equals("false", StringComparison.OrdinalIgnoreCase))
                        return (true, null, false);
                    if (text == "0")
                        return (true, null, false);
                    if (text == "1")
                        return (true, null, true);
                    return (false, null, null);
                }
                case sbyte or byte or short or ushort or int or uint or long or ulong:
                {
                    var whole = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    if (whole == 0.0)
                        return (true, null, false);
                    if (whole == 1.0)
                        return (true, null, true);
                    return (false, null, null);
                }
                case double d:
                    if (d == 0.0)
                        return (true, null, false);
                    if (d == 1.0)
                        return (true, null, true);
                    return (false, null, null);
                case float f:
                    if (f == 0.0f)
                        return (true, null, false);
                    if (f == 1.0f)
                        return (true, null, true);
                    return (false, null, null);
                case decimal m:
                    if (m == 0.0m)
                        return (true, null, false);
                    if (m == 1.0m)
                        return (true, null, true);
                    return (false, null, null);
                default:
                    return (false, null, null);
            }
        }

        private static bool IsIntegral(double d) =>
            IsFinite(d) && Math.Abs(d - Math.Floor(d)) < double.Epsilon;

        private static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);

        private static bool TryParseFinite(string text, NumberStyles style, out double parsed)
        {
            parsed = 0;
            try
            {
                parsed = double.Parse(text, style, CultureInfo.InvariantCulture);
                return IsFinite(parsed);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                return false;
            }
        }

        private static bool IsScalar(object value) =>
            value is string or sbyte or byte or short or ushort or int or uint or long or ulong
                or float or double or decimal or bool;

        private static bool IsSequence(object value) =>
            value is JArray or IEnumerable<object> && value is not string;

        private static IList<object>? Items(object value)
        {
            switch (value)
            {
                case JArray array:
                {
                    var items = new List<object>();
                    foreach (var item in array)
                        items.Add(item);
                    return items;
                }
                case JObject:
                    return null;
                case System.Collections.IEnumerable seq when value is not string && value is not JToken:
                {
                    var items = new List<object>();
                    foreach (var item in seq)
                        items.Add(item);
                    return items;
                }
                default:
                    return null;
            }
        }

        private static string ScalarText(object value)
        {
            return value switch
            {
                string s => s,
                bool b => b.ToString(),
                double d => d.ToString(CultureInfo.InvariantCulture),
                float f => f.ToString(CultureInfo.InvariantCulture),
                decimal m => m.ToString(CultureInfo.InvariantCulture),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
            };
        }

        private static string? MatchEnum(CommandParamSchema schema, string text)
        {
            if (schema.EnumValues is null || schema.EnumValues.Length == 0)
                return text;
            foreach (var option in schema.EnumValues)
            {
                if (string.Equals(option, text, StringComparison.OrdinalIgnoreCase))
                    return option;
            }
            return null;
        }

        private static string EnumError(CommandParamSchema schema) =>
            $"Parameter '{schema.Name}' must be one of: {string.Join(", ", schema.EnumValues ?? Array.Empty<string>())}.";

        private static string ArrayError(CommandParamSchema schema, string name, object value) =>
            $"Parameter '{name}' must be {NounOf(schema.Type)}.";

        private static string NounOf(string type) => type switch
        {
            "int[]" => "an integer array",
            "double[]" => "a number array",
            "double[][][]" => "a number array",
            _ => "an array"
        };

        private static string? CheckRange(CommandParamSchema schema, string name, double? value)
        {
            if (value is null)
                return null;
            if (schema.Minimum is { } min && value < min)
                return $"Parameter '{name}' must be at least {BoundText(min)}.";
            if (schema.Maximum is { } max && value > max)
                return $"Parameter '{name}' must be at most {BoundText(max)}.";
            return null;
        }

        private static string BoundText(double bound)
        {
            if (bound == Math.Floor(bound) && Math.Abs(bound) < 1e15)
                return ((long)bound).ToString(CultureInfo.InvariantCulture);
            return bound.ToString(CultureInfo.InvariantCulture);
        }
    }
}
