using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Scenario
{
    internal static class FactionPeace
    {
        private static string[] pairs = Array.Empty<string>();

        public static bool Any => pairs.Length > 0;

        public static void Set(IEnumerable<KeyValuePair<string, string>> peace)
        {
            var list = new List<string>();
            if (peace != null)
                foreach (KeyValuePair<string, string> pair in peace)
                    if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value) && pair.Key != pair.Value)
                    {
                        list.Add(pair.Key);
                        list.Add(pair.Value);
                    }
            pairs = list.ToArray();
        }

        public static bool Between(string a, string b)
        {
            string[] p = pairs;
            for (int i = 0; i < p.Length; i += 2)
                if (p[i] == a && p[i + 1] == b || p[i] == b && p[i + 1] == a) return true;
            return false;
        }

        public static IEnumerable<KeyValuePair<string, string>> Of(ScenarioDef def)
        {
            if (def == null) yield break;
            foreach (KeyValuePair<ScenarioSide, ScenarioSide> pair in def.Peace)
                yield return new KeyValuePair<string, string>(SideNames.Of(pair.Key), SideNames.Of(pair.Value));
        }
    }
}
