namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class PersonnelFile
    {
        public const int Bars = 28;

        public static string Number(string callsign, string name)
        {
            uint h = Hash(callsign, name);
            return "PF-" + (h % 10000u).ToString("0000");
        }

        public static int Pattern(string callsign, string name, int[] into)
        {
            if (into == null) return 0;
            uint h = Hash(callsign, name);
            int n = into.Length < Bars ? into.Length : Bars;
            for (int i = 0; i < n; i++)
            {
                h = h * 1664525u + 1013904223u;
                into[i] = 1 + (int)((h >> 24) % 3u);
            }
            return n;
        }

        public static string Excerpt(string bio, int max)
        {
            if (string.IsNullOrWhiteSpace(bio) || max <= 0) return "";
            string s = bio.Trim().Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length <= max) return s;
            int cut = s.LastIndexOf(' ', max);
            return (cut > max / 2 ? s.Substring(0, cut) : s.Substring(0, max)).TrimEnd(' ', ',', ';', '-');
        }

        private static uint Hash(string a, string b)
        {
            uint h = 2166136261u;
            h = Mix(h, a);
            h = (h ^ 0x1Fu) * 16777619u;
            return Mix(h, b);
        }

        private static uint Mix(uint h, string s)
        {
            if (s == null) return h;
            for (int i = 0; i < s.Length; i++) h = (h ^ char.ToUpperInvariant(s[i])) * 16777619u;
            return h;
        }
    }
}
