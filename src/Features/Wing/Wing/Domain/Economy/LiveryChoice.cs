using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal enum LiveryKind : byte { Builtin, AppData, Workshop }

    internal static class LiveryChoice
    {
        public static string Token(LiveryKind kind, int index, string name)
        {
            switch (kind)
            {
                case LiveryKind.AppData: return "A" + name;
                case LiveryKind.Workshop: return "W" + name;
                default: return "B" + index.ToString(CultureInfo.InvariantCulture);
            }
        }

        public static int IndexOf(IReadOnlyList<string> offered, string saved)
        {
            if (string.IsNullOrEmpty(saved) || offered == null) return 0;
            for (int i = 1; i < offered.Count; i++)
                if (offered[i] == saved) return i;
            return 0;
        }

        public static int Step(int i, int n, int dir) => n <= 0 ? 0 : ((i + dir) % n + n) % n;

        public static string Encode(IReadOnlyDictionary<string, string> map)
        {
            var sb = new StringBuilder();
            if (map == null) return "";
            foreach (KeyValuePair<string, string> kv in map)
            {
                if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(LoadoutTemplateCodec.Escape(kv.Key)).Append('|').Append(LoadoutTemplateCodec.Escape(kv.Value));
            }
            return sb.ToString();
        }

        public static Dictionary<string, string> Decode(string encoded)
        {
            var map = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(encoded)) return map;
            foreach (string record in encoded.Split(';'))
            {
                int bar = record.IndexOf('|');
                if (bar <= 0 || bar == record.Length - 1) continue;
                map[LoadoutTemplateCodec.Unescape(record.Substring(0, bar))] = LoadoutTemplateCodec.Unescape(record.Substring(bar + 1));
            }
            return map;
        }
    }
}
