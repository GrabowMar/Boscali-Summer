using System;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static class ScopeStr
    {
        public const int IntCache = 10000;

        private static readonly string[] Ints = new string[IntCache];
        private static readonly string[] Pcts = new string[101];
        private static readonly char[] Scratch = new char[128];

        private static readonly string[] SpeedUnits = { "KM/H", "KT" }, SpeedUnitsSp = { " KM/H", " KT" };

        public static string SpeedUnit(BoscaliSummer.Ui.Pure.AvUnits units) => SpeedUnits[units == BoscaliSummer.Ui.Pure.AvUnits.Imperial ? 1 : 0];

        public static string SpeedUnitSp(BoscaliSummer.Ui.Pure.AvUnits units) => SpeedUnitsSp[units == BoscaliSummer.Ui.Pure.AvUnits.Imperial ? 1 : 0];

        public static string Int(int n)
        {
            if ((uint)n >= Ints.Length) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Ints[n] ?? (Ints[n] = n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        public static string Pct(int n)
        {
            n = n < 0 ? 0 : n > 100 ? 100 : n;
            return Pcts[n] ?? (Pcts[n] = n + "%");
        }

        public static ReadOnlySpan<char> Cat(string a, string b) => Cat(a, b, null);

        public static ReadOnlySpan<char> Cat(string a, string b, string c)
        {
            int n = Put(0, a);
            n = Put(n, b);
            n = Put(n, c);
            return new ReadOnlySpan<char>(Scratch, 0, n);
        }

        public static ReadOnlySpan<char> Cat(string a, string b, int value, string c)
        {
            int n = Put(0, a);
            n = Put(n, b);
            n = PutInt(n, value);
            n = Put(n, c);
            return new ReadOnlySpan<char>(Scratch, 0, n);
        }

        public static ReadOnlySpan<char> Cat(string a, int value) => Cat(a, value, null);

        public static ReadOnlySpan<char> Cat(string a, int value, string b)
        {
            int n = Put(0, a);
            n = PutInt(n, value);
            n = Put(n, b);
            return new ReadOnlySpan<char>(Scratch, 0, n);
        }

        public static ReadOnlySpan<char> Cat(string a, double value, int decimals, string b, bool plus = false)
        {
            int n = Put(0, a);
            n = BoscaliSummer.Ui.Pure.AvNumFormat.Write(Scratch, n, value, decimals, plus);
            n = Put(n, b);
            return new ReadOnlySpan<char>(Scratch, 0, n);
        }

        public static ReadOnlySpan<char> Cat(string a, int v1, string sep, int v2, string b)
        {
            int n = Put(0, a);
            n = PutInt(n, v1);
            n = Put(n, sep);
            n = PutInt(n, v2);
            n = Put(n, b);
            return new ReadOnlySpan<char>(Scratch, 0, n);
        }

        public static ReadOnlySpan<char> Distance(string name, float metres, BoscaliSummer.Ui.Pure.AvUnits units, int maxChars, bool wholeWords = false)
        {
            int dist = BoscaliSummer.Ui.Pure.AvUnitTable.DistanceReading(Scratch, 100, metres, units) - 100;
            int room = maxChars - dist - 1, n = 0;
            if (!string.IsNullOrEmpty(name) && room >= 3 && wholeWords)
            {
                n = ThreatMath.TagName(name, new Span<char>(Scratch, 0, room), room);
                for (int i = 0; i < n; i++) Scratch[i] = char.ToUpperInvariant(Scratch[i]);
            }
            else if (!string.IsNullOrEmpty(name) && room >= 3)
            {
                int a = 0, b = name.Length;
                while (a < b && char.IsWhiteSpace(name[a])) a++;
                while (b > a && char.IsWhiteSpace(name[b - 1])) b--;
                bool cut = b - a > room;
                n = cut ? room - 1 : b - a;
                for (int i = 0; i < n; i++) Scratch[i] = char.ToUpperInvariant(name[a + i]);
                if (cut) Scratch[n++] = '…';
            }
            if (n > 0) Scratch[n++] = ' ';
            Array.Copy(Scratch, 100, Scratch, n, dist);
            for (int i = n; i < n + dist; i++) Scratch[i] = char.ToUpperInvariant(Scratch[i]);
            return new ReadOnlySpan<char>(Scratch, 0, n + dist);
        }

        private static readonly string[] AbbrFrom = { "GENERAL AVIATION", "INTERNATIONAL", "HIGHWAY", "AIRPORT", "AIRFIELD", "AIR BASE", "AIRBASE", "NORTH", "SOUTH", "EAST", "WEST", "STRIP" };
        private static readonly string[] AbbrTo = { "GA", "INTL", "HWY", "AP", "AF", "AB", "AB", "N", "S", "E", "W", "STR" };
        private static string abbrIn, abbrOut;
        private static int abbrMax;

        public static string Abbreviate(string name, int maxChars)
        {
            if (string.IsNullOrEmpty(name) || name.Trim().Length <= maxChars) return name;
            if (ReferenceEquals(name, abbrIn) && maxChars == abbrMax) return abbrOut;
            string s = name.Trim().ToUpperInvariant();
            for (int i = 0; i < AbbrFrom.Length && s.Length > maxChars; i++) s = System.Text.RegularExpressions.Regex.Replace(s, @"\b" + AbbrFrom[i] + @"\b", AbbrTo[i]);
            abbrIn = name; abbrMax = maxChars; abbrOut = s;
            return s;
        }

        public static ReadOnlySpan<char> Name(string name, int maxChars)
        {
            if (string.IsNullOrEmpty(name) || maxChars < 1) return default;
            name = Abbreviate(name, maxChars);
            int a = 0, b = name.Length;
            while (a < b && char.IsWhiteSpace(name[a])) a++;
            while (b > a && char.IsWhiteSpace(name[b - 1])) b--;
            int len = Math.Min(Math.Min(b - a, maxChars), Scratch.Length), keep = b - a > len ? len - 1 : len;
            for (int i = 0; i < keep; i++) Scratch[i] = char.ToUpperInvariant(name[a + i]);
            if (keep < len) Scratch[keep] = '…';
            return new ReadOnlySpan<char>(Scratch, 0, len);
        }

        public const int MarginGap = 1;

        public static int FitMargin(string name, float metres, BoscaliSummer.Ui.Pure.AvUnits units, int totalChars, int fullChars, int shortChars, out int room)
        {
            int dist = BoscaliSummer.Ui.Pure.AvUnitTable.DistanceReading(Scratch, 100, metres, units) - 100;
            int whole = (string.IsNullOrEmpty(name) ? 0 : name.Trim().Length + 1) + dist;
            int form = whole + MarginGap + fullChars <= totalChars ? 0 : shortChars > 0 && whole + MarginGap + shortChars <= totalChars ? 1 : 2;
            room = form == 2 ? totalChars : totalChars - MarginGap - (form == 0 ? fullChars : shortChars);
            return form;
        }

        private static int Put(int at, string s)
        {
            if (string.IsNullOrEmpty(s)) return at;
            int len = Math.Min(s.Length, Scratch.Length - at);
            s.CopyTo(0, Scratch, at, len);
            return at + len;
        }

        private static int PutInt(int at, int value)
        {
            if (at >= Scratch.Length - 11) return at;
            if (value < 0) { Scratch[at++] = '-'; value = -value; }
            int start = at;
            do { Scratch[at++] = (char)('0' + value % 10); value /= 10; } while (value > 0);
            Array.Reverse(Scratch, start, at - start);
            return at;
        }
    }
}
