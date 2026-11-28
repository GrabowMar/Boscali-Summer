using System.Globalization;
using System;

namespace BoscaliSummer.Features.Spooktober.Domain
{
    internal enum SpookBoss : byte { Kaiju, FallenAce, HellsArmy }

    internal sealed class SpookProgress
    {
        private const int AllBosses = 0b111;

        private int beaten;

        public int ChainLevel => Count(beaten);

        public bool Beaten(SpookBoss b) => (beaten & (1 << (int)b)) != 0;

        public bool RecordDefeat(SpookBoss b)
        {
            if (Beaten(b)) return false;
            beaten |= 1 << (int)b;
            return true;
        }

        public string Save() => "v3;b=" + beaten;

        public static SpookProgress Load(string text)
        {
            var fresh = new SpookProgress();
            if (string.IsNullOrEmpty(text)) return fresh;
            string[] part = text.Split(';');
            if (part.Length == 2 && part[0] == "v3")
                return Field(part[1], "b=", AllBosses, out int mask) ? new SpookProgress { beaten = mask } : fresh;
            if (part.Length != 4 || part[0] != "v1" && part[0] != "v2") return fresh;
            bool v1 = part[0] == "v1";
            if (!Field(part[2], v1 ? "d=" : "b=", v1 ? 3 : AllBosses, out int d)) return fresh;
            return new SpookProgress { beaten = v1 ? (1 << d) - 1 : d };
        }

        private static int Count(int mask)
        {
            int n = 0;
            for (int m = mask; m != 0; m &= m - 1) n++;
            return n;
        }

        private static bool Field(string part, string key, int max, out int value)
        {
            value = 0;
            return part.StartsWith(key, System.StringComparison.Ordinal)
                && int.TryParse(part.AsSpan(key.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value)
                && value <= max;
        }
    }

    internal static class SpookMenu
    {
        public const string HellTitle = "HELL'S ARMY";

        public static string KaijuCard(bool summonAvailable) => summonAvailable ? "KAIJU" : "KAIJU MODULE OFF";

        public static bool SpawnBlocked(bool isHost) => !isHost;
    }
}
