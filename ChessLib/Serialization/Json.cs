using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace ChessLib.Serialization
{
    /// <summary>
    /// JSON serialization based on source generated type information (trimming and native AOT safe)
    /// </summary>
    public static class Json
    {
        private const string TypeProperty = "$type";
        private const string ValueProperty = "$value";

        public static string Serialize<T>(T value, JsonTypeInfo<T> typeInfo)
        {
            return JsonSerializer.Serialize(value, typeInfo);
        } // Serialize

        /// <summary>
        /// Deserializes a JSON string, also when written by Newtonsoft.Json with TypeNameHandling.Objects
        /// </summary>
        public static T Deserialize<T>(string json, JsonTypeInfo<T> typeInfo)
        {
            var node = JsonNode.Parse(json);
            RemoveLegacyMetadata(node);
            return node == null ? default : node.Deserialize(typeInfo);
        } // Deserialize

        /// <summary>
        /// Returns a deep copy of an object
        /// </summary>
        public static T Copy<T>(T value, JsonTypeInfo<T> typeInfo)
        {
            return JsonSerializer.Deserialize(JsonSerializer.Serialize(value, typeInfo), typeInfo);
        } // Copy

        /// <summary>
        /// Removes the Newtonsoft.Json metadata not used by System.Text.Json:
        /// "$type" of non polymorphic objects and the {"$type", "$value"} wrapper of arrays like byte[]
        /// </summary>
        private static void RemoveLegacyMetadata(JsonNode node)
        {
            if (node is JsonArray array) {
                foreach (var item in array)
                    RemoveLegacyMetadata(item);
            } else if (node is JsonObject obj) {
                foreach (var property in obj.ToList()) {
                    var value = property.Value;
                    if (value is JsonObject child && child.TryGetPropertyValue(ValueProperty, out var wrapped) && child.ContainsKey(TypeProperty)) {
                        // {"$type": "System.Byte[], ...", "$value": "base64"} -> "base64"
                        child.Remove(ValueProperty);
                        obj[property.Key] = wrapped;
                    } else {
                        RemoveLegacyMetadata(value);
                    }
                }

                if (obj.TryGetPropertyValue(TypeProperty, out var type) && !JsonTypeNames.All.Contains(type?.ToString()))
                    obj.Remove(TypeProperty);
            }
        } // RemoveLegacyMetadata
    }
}
