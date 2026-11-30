using System;
using System.Text;

namespace BoscaliSummer.Core.Chatter
{
    // Turns a filled token value into words a voice's word bank (word-<word>.ogg) can say.
    internal static class ChatterSpeech
    {
        public const string WordPrefix = "w:";

        private static readonly string[] Speakables = { "bra", "clock", "n", "runway", "fuel", "angels" };

        private static readonly string[] Ones =
        {
            "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
            "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
        };

        private static readonly string[] Tens = { null, null, "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

        // Every word Words can produce from digits, plus the words the game's facts carry.
        public static readonly string[] Bank = Build();

        public static bool Speakable(string token) => Array.IndexOf(Speakables, token) >= 0;

        public static string WordFile(string word) => "word-" + word;

        // "bra" 270 -> "two seven zero" (bearing digit by digit), "n" 4500 -> "four thousand five hundred", runway 09L -> "zero nine left".
        public static string Words(string token, string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            var sb = new StringBuilder(value.Length * 4);
            bool runway = token == "runway";
            int numbers = 0;
            for (int i = 0; i < value.Length;)
            {
                char c = value[i];
                if (c >= '0' && c <= '9')
                {
                    int start = i;
                    while (i < value.Length && value[i] >= '0' && value[i] <= '9') i++;
                    if (runway || token == "bra" && numbers == 0 || i - start > 6)
                        for (int d = start; d < i; d++) Add(sb, Ones[value[d] - '0']);
                    else Cardinal(sb, int.Parse(value.Substring(start, i - start), System.Globalization.CultureInfo.InvariantCulture));
                    numbers++;
                }
                else if (char.IsLetter(c))
                {
                    int start = i;
                    while (i < value.Length && (char.IsLetter(value[i]) || value[i] == '\'')) i++;
                    string word = value.Substring(start, i - start).ToLowerInvariant();
                    if (runway && word.Length == 1) word = word == "l" ? "left" : word == "r" ? "right" : word == "c" ? "center" : word;
                    Add(sb, word);
                }
                else
                {
                    if (c == '%') Add(sb, "percent");
                    i++;
                }
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        private static void Cardinal(StringBuilder sb, int n)
        {
            if (n == 0) { Add(sb, Ones[0]); return; }
            if (n >= 1000)
            {
                Hundreds(sb, n / 1000);
                Add(sb, "thousand");
            }
            Hundreds(sb, n % 1000);
        }

        private static void Hundreds(StringBuilder sb, int n)
        {
            if (n >= 100)
            {
                Add(sb, Ones[n / 100]);
                Add(sb, "hundred");
            }
            n %= 100;
            if (n == 0) return;
            if (n < 20) { Add(sb, Ones[n]); return; }
            Add(sb, Tens[n / 10]);
            if (n % 10 != 0) Add(sb, Ones[n % 10]);
        }

        private static void Add(StringBuilder sb, string word)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(word);
        }

        private static string[] Build()
        {
            var bank = new System.Collections.Generic.List<string>(Ones);
            foreach (string t in Tens) if (t != null) bank.Add(t);
            bank.AddRange(new[]
            {
                "hundred", "thousand", "bra", "hot", "cold", "flanking", "beaming", "kilometres", "metres", "o'clock",
                "percent", "left", "right", "center", "angels",
            });
            return bank.ToArray();
        }
    }
}
