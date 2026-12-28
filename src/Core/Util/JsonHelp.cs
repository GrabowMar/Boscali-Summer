using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BoscaliSummer.Core.Util;

/// <summary>Parses untrusted or hand-edited JSON into an object without throwing: allows comments, limits depth and rejects trailing content.</summary>
internal static class JsonHelp
{
    private static readonly JsonLoadSettings LoadSettings = new JsonLoadSettings { CommentHandling = CommentHandling.Ignore };

    public static bool TryParseObject(string json, out JObject root)
    {
        root = null;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 };
            JToken token = JToken.ReadFrom(reader, LoadSettings);
            while (reader.Read())
                if (reader.TokenType != JsonToken.Comment) return false;
            root = token as JObject;
            return root != null;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
