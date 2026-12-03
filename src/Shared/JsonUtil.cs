using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// Shared helpers for converting Newtonsoft JSON tokens into plain .NET values.
    /// Used by the MCP server and the agent engine to build tool-call argument
    /// dictionaries (previously duplicated in both places).
    /// </summary>
    internal static class JsonUtil
    {
        /// <summary>
        /// Converts a JSON object token into a plain Dictionary, preserving nested
        /// objects/arrays as Dictionary/List. Non-object tokens yield an empty dictionary.
        /// </summary>
        public static Dictionary<string, object> ToDictionary(JToken token)
        {
            var dict = new Dictionary<string, object>();
            if (token is JObject obj)
            {
                foreach (var prop in obj.Properties())
                    dict[prop.Name] = ConvertToken(prop.Value);
            }
            return dict;
        }

        public static object ConvertToken(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Object:
                    var dict = new Dictionary<string, object>();
                    foreach (var prop in ((JObject)token).Properties())
                        dict[prop.Name] = ConvertToken(prop.Value);
                    return dict;
                case JTokenType.Array:
                    var list = new List<object>();
                    foreach (var item in (JArray)token)
                        list.Add(ConvertToken(item));
                    return list;
                case JTokenType.Integer: return token.Value<long>();
                case JTokenType.Float: return token.Value<double>();
                case JTokenType.Boolean: return token.Value<bool>();
                case JTokenType.Null: return null;
                default: return token.ToString();
            }
        }
    }
}
