using Newtonsoft.Json;
using System;
using System.Linq;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Writes every type under the given namespaces as
    /// <c>{ "type": "&lt;full name&gt;" }</c> and reads nothing on it. An API
    /// that hands out a fresh wrapper object for the same native object on
    /// every access gives a graph walk no cycle to detect, so the walk
    /// recurses until the stack overflows.
    /// </summary>
    public sealed class OpaqueNamespaceJsonConverter : JsonConverter
    {
        private readonly string[] _namespaces;

        public OpaqueNamespaceJsonConverter(string[] namespaces)
        {
            _namespaces = namespaces;
        }

        public override bool CanConvert(Type objectType) =>
            objectType.Namespace is string ns
            && _namespaces.Any(prefix => ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal));

        public override bool CanRead => false;

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("type");
            writer.WriteValue(value!.GetType().FullName);
            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer) =>
            throw new NotSupportedException();
    }
}
