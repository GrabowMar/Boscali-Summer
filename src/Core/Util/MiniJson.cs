using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BoscaliSummer.Core.Util
{
    internal static class MiniJson
    {
        private static readonly JsonLoadSettings Load = new JsonLoadSettings { CommentHandling = CommentHandling.Ignore };

        public static bool TryParse(string json, out object root)
        {
            root = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 })
                {
                    JToken token = JToken.ReadFrom(reader, Load);
                    while (reader.Read())
                        if (reader.TokenType != JsonToken.Comment) return false;
                    root = Plain(token);
                    return true;
                }
            }
            catch (JsonException)
            {
                return false;
            }
        }

        // Callers read plain trees: case-insensitive keys, long/double numbers.
        private static object Plain(JToken token)
        {
            switch (token)
            {
                case JObject o:
                    var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    foreach (JProperty p in o.Properties())
                        if (p.Name.Length > 0) dict[p.Name] = Plain(p.Value);
                    return dict;
                case JArray a:
                    var list = new List<object>(a.Count);
                    foreach (JToken item in a) list.Add(Plain(item));
                    return list;
                case JValue v:
                    return v.Value is BigInteger big ? (double)big : v.Value;
                default:
                    return null;
            }
        }

        public static string Escape(string str)
        {
            if (string.IsNullOrEmpty(str)) return "";
            return str.Replace("\\", "\\\\")
                      .Replace("\"", "\\\"")
                      .Replace("\n", "\\n")
                      .Replace("\r", "\\r")
                      .Replace("\t", "\\t");
        }

        public static bool TryGetList(Dictionary<string, object> dict, string key, out List<object> list)
        {
            list = dict.TryGetValue(key, out object value) ? value as List<object> : null;
            return list != null;
        }

        public static string GetString(Dictionary<string, object> dict, string key) =>
            dict.TryGetValue(key, out object value) ? value?.ToString() : null;

        public static int GetInt(Dictionary<string, object> dict, string key, int defaultValue)
        {
            if (!dict.TryGetValue(key, out object value)) return defaultValue;
            switch (value)
            {
                case long l: return l >= int.MinValue && l <= int.MaxValue ? (int)l : defaultValue;
                case int i: return i;
                case double d: return d >= int.MinValue && d <= int.MaxValue ? (int)d : defaultValue;
                default:
                    return int.TryParse(value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int parsed) ? parsed : defaultValue;
            }
        }
    }
}
