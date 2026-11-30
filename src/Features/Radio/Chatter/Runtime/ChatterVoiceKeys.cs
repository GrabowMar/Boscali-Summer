using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Chatter.Runtime
{
    internal static class ChatterVoiceKeys
    {
        private static readonly Dictionary<string, string[]> Exact = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "firefox2", new[] { "wing.fox2" } }, { "firefox3", new[] { "wing.fox3" } },
            { "firearm", new[] { "wing.magnum" } }, { "fireagm", new[] { "wing.rifle" } },
            { "killgeneric", new[] { "wing.splash" } }, { "killaircraft", new[] { "wing.splash" } },
            { "rwron", new[] { "wing.panic" } }, { "rwroff", new[] { "wing.defensiveclear" } },
            { "fuellow", new[] { "wing.joker", "wing.bingo" } }, { "touchdown", new[] { "wing.down" } },
            { "spawn", new[] { "wing.airborne" } }, { "takedamage", new[] { "wing.damaged" } }, { "eject", new[] { "wing.ejected" } },

            { "airbornerejoining", new[] { "wing.airborne" } }, { "unableorder", new[] { "wing.unable" } },
        };

        private static readonly Dictionary<string, string[]> Fallback = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "firemissile", new[] { "wing.fox2", "wing.fox3", "wing.magnum", "wing.rifle" } },
        };

        public static string Line(string lineId) => "id:" + lineId;

        public static string Word(string word) => "word:" + word;

        public static void Of(string fileName, string net, Func<string, bool> known, List<string> exact, List<string> fallback)
        {
            if (string.IsNullOrEmpty(fileName)) return;
            // Word bank: word-<word>[-take-<n>] speaks one spoken token word ("word-o'clock", "word-four").
            if (fileName.StartsWith("word-", StringComparison.OrdinalIgnoreCase) && fileName.Length > 5)
            {
                int take = fileName.IndexOf("-take-", StringComparison.OrdinalIgnoreCase);
                string word = fileName.Substring(5, (take > 5 ? take : fileName.Length) - 5).ToLowerInvariant();
                if (word.Length > 0) Add(exact, Word(word));
                return;
            }
            int start = -1;
            for (int i = 0; i <= fileName.Length; i++)
            {
                bool word = i < fileName.Length && char.IsLetterOrDigit(fileName[i]);
                if (word && start < 0) start = i;
                if (word || start < 0) continue;
                Token(fileName.Substring(start, i - start).ToLowerInvariant(), net, known, exact, fallback);
                start = -1;
            }
        }

        private static void Token(string token, string net, Func<string, bool> known, List<string> exact, List<string> fallback)
        {
            bool digits = true, hex = token.Length == 8;
            foreach (char c in token)
            {
                if (c < '0' || c > '9') digits = false;
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) hex = false;
            }
            if (hex) { Add(exact, Line(token)); return; }
            if (digits) return;
            if (Exact.TryGetValue(token, out string[] events)) { foreach (string e in events) Add(exact, e); return; }
            if (Fallback.TryGetValue(token, out events)) { foreach (string e in events) Add(fallback, e); return; }
            string evt = net + "." + token;
            if (known == null || known(evt)) Add(exact, evt);
        }

        private static void Add(List<string> list, string key)
        {
            if (!list.Contains(key)) list.Add(key);
        }
    }
}
