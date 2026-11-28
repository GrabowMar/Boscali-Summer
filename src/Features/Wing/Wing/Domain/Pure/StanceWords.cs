using System.Collections.Generic;
using System.Text;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class StanceWords
    {
        public const int Guard = 0, Response = 1, Interval = 2, Targets = 4, Reach = 5, Weapons = 6, Radar = 7;

        private static readonly string[] Names = { "MSL GUARD", "RESPONSE", "INTERVAL", "SPREAD", "TARGETS", "RANGE", "WEAPONS", "RADAR" };
        private static readonly string[][] Short =
        {
            new[] { "OFF", "ON", "ON", "ON" }, new[] { "BREAK", "PRESS" }, new[] { "CLOSE", "STD", "OPEN" }, new[] { "OFF", "ON" },
            new[] { "HOLD", "AIR", "GND", "BOTH", "COVER" }, new[] { "6 KM", "12 KM" }, new[] { "AUTO", "MSL", "GUN", "NO A-G" },
            new[] { "ON", "SILENT", "OFF" },
        };
        private static readonly string[] FallBackWords = { "never", "1.5 : 1", "2 : 1", "3 : 1" };

        public static string AxisWord(int axis, int value) =>
            axis >= 0 && axis < Short.Length && value >= 0 && value < Short[axis].Length ? Short[axis][value] : "?";

        public static string Brief(byte[] axes)
        {
            if (axes == null || axes.Length < 8) return "";
            return AxisWord(Targets, axes[Targets]) + " · " + AxisWord(Reach, axes[Reach]) + " · " + AxisWord(Radar, axes[Radar]);
        }

        public static string Says(byte[] axes, int fallBack, int winchester, int bingo)
        {
            if (axes == null || axes.Length < 8) return "";
            string reach = axes[Reach] == 1 ? "12 km" : "6 km";
            var sb = new StringBuilder();
            switch (axes[Targets])
            {
                case 0: sb.Append("Hold fire unless ordered"); break;
                case 1: sb.Append("Hunt enemy aircraft out to ").Append(reach); break;
                case 2: sb.Append("Hunt ground targets out to ").Append(reach); break;
                case 3: sb.Append("Hunt air and ground targets out to ").Append(reach); break;
                case 4: sb.Append("Cover the protected aircraft against the nearest air threat"); break;
                default: sb.Append("Fly the standing orders"); break;
            }
            if (axes[Targets] != 0)
                switch (axes[Weapons])
                {
                    case 1: sb.Append(", missiles only"); break;
                    case 2: sb.Append(", guns only"); break;
                    case 3: sb.Append(", air targets only (no bombs)"); break;
                }
            switch (axes[Radar])
            {
                case 0: sb.Append(", radar on"); break;
                case 1: sb.Append(", radar silent until we engage"); break;
                default: sb.Append(", radar off"); break;
            }
            sb.Append('.');
            if (axes[Guard] == 0) sb.Append(" Hold the slot against missiles, countermeasures only.");
            else sb.Append(axes[Response] == 1 ? " Press on against radar missiles while ours fly." : " Break from missiles.");
            sb.Append(axes[Interval] == 0 ? " Fly close." : axes[Interval] == 2 ? " Fly open." : " Fly standard spacing.");
            if (fallBack >= 0 && fallBack < FallBackWords.Length)
                sb.Append(fallBack == 0 ? " Never fall back." : " Fall back at " + FallBackWords[fallBack] + ".");
            if (winchester == 0) sb.Append(" Rejoin at winchester.");
            else if (winchester == 1) sb.Append(" RTB at winchester.");
            else if (winchester == 2) sb.Append(" Refit at winchester.");
            if (bingo == 0) sb.Append(" RTB at bingo.");
            else if (bingo == 1) sb.Append(" Refit at bingo.");
            return sb.ToString();
        }

        public static Stance Closest(IReadOnlyList<Stance> all, byte[] live, out int mask)
        {
            mask = 0;
            Stance best = null;
            int bestCount = int.MaxValue;
            if (all == null) return null;
            foreach (Stance s in all)
            {
                int m = StanceDiff.Mask(live, s.Axes);
                int n = StanceDiff.Count(m);
                if (n >= bestCount) continue;
                best = s;
                bestCount = n;
                mask = m;
            }
            return best;
        }

        public static string ChangedWords(int mask, byte[] live)
        {
            if (live == null || live.Length < 8) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                if (!StanceDiff.Changed(mask, i)) continue;
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(Names[i]).Append(' ').Append(AxisWord(i, live[i]));
            }
            return sb.ToString();
        }
    }
}
