using Autodesk.Revit.DB;
using Newtonsoft.Json;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers.Raw
{
    /// <summary>
    /// Writes the Revit types an execute_raw result may carry as data without
    /// walking them: an ElementId as its integer value, an Element as its id,
    /// name and category, and the geometry value types (XYZ, UV, Transform,
    /// BoundingBoxXYZ, Color) as their coordinates. Every other type under
    /// the Revit namespaces goes to the opaque converter, which writes its
    /// name and reads nothing on it.
    /// </summary>
    internal sealed class RevitValueJsonConverter : JsonConverter
    {
        private static readonly HashSet<Type> ValueTypes = new()
        {
            typeof(XYZ), typeof(UV), typeof(Transform), typeof(BoundingBoxXYZ), typeof(Color)
        };

        private readonly OpaqueNamespaceJsonConverter _opaque;

        public RevitValueJsonConverter(OpaqueNamespaceJsonConverter opaque)
        {
            _opaque = opaque;
        }

        public override bool CanConvert(Type objectType) =>
            typeof(ElementId).IsAssignableFrom(objectType)
            || typeof(Element).IsAssignableFrom(objectType)
            || ValueTypes.Contains(objectType)
            || _opaque.CanConvert(objectType);

        public override bool CanRead => false;

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            switch (value)
            {
                case ElementId id:
                    writer.WriteValue(ElementIdCompat.ValueOf(id));
                    break;
                case Element element:
                    WriteObject(writer, serializer,
                        ("id", ElementIdCompat.ValueOf(element.Id)), ("name", element.Name), ("category", element.Category?.Name));
                    break;
                case XYZ point:
                    WriteObject(writer, serializer, ("x", point.X), ("y", point.Y), ("z", point.Z));
                    break;
                case UV uv:
                    WriteObject(writer, serializer, ("u", uv.U), ("v", uv.V));
                    break;
                case Transform transform:
                    WriteObject(writer, serializer,
                        ("origin", transform.Origin), ("basis_x", transform.BasisX), ("basis_y", transform.BasisY),
                        ("basis_z", transform.BasisZ), ("scale", transform.Scale));
                    break;
                case BoundingBoxXYZ box:
                    WriteObject(writer, serializer,
                        ("min", box.Min), ("max", box.Max), ("transform", box.Transform), ("enabled", box.Enabled));
                    break;
                case Color color:
                    WriteObject(writer, serializer, ("red", color.Red), ("green", color.Green), ("blue", color.Blue));
                    break;
                default:
                    _opaque.WriteJson(writer, value, serializer);
                    break;
            }
        }

        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer) =>
            throw new NotSupportedException();

        private static void WriteObject(JsonWriter writer, JsonSerializer serializer, params (string Name, object? Value)[] members)
        {
            writer.WriteStartObject();
            foreach (var (name, member) in members)
            {
                writer.WritePropertyName(name);
                serializer.Serialize(writer, member);
            }
            writer.WriteEndObject();
        }
    }
}
