using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using System;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Builds the success response for an execute_raw run. The handler
    /// invokes the compiled script (Revit-coupled) and hands the returned
    /// value here, so the result shape stays Revit-free and unit-testable.
    /// </summary>
    public static class ExecuteRawResult
    {
        /// <summary>
        /// Builds the success response carrying <paramref name="value"/> as
        /// one JSON value under both <c>result</c> and <c>output</c>. A null
        /// answers JSON null, a string stays a string, an enum is its name,
        /// and a collection is an array. A reference loop is skipped. A
        /// getter that throws propagates the serializer's exception, which
        /// the handler reports as the command's error.
        /// <paramref name="converters"/> are the caller's type converters,
        /// consulted for every nested value before the default serializer.
        /// </summary>
        public static string Response(string taskId, string language, object? value, JsonConverter[] converters)
        {
            var json = value is null ? JValue.CreateNull() : JToken.FromObject(value, Serializer(converters));
            return CommandResponse.Success(taskId, new { language, result = json, output = json }).ToJson();
        }

        private static JsonSerializer Serializer(JsonConverter[] converters)
        {
            var settings = new JsonSerializerSettings
            {
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                Converters = { new StringEnumConverter() }
            };
            foreach (var converter in converters)
                settings.Converters.Add(converter);
            return JsonSerializer.Create(settings);
        }
    }
}
