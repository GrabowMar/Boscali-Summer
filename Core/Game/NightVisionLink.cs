namespace BoscaliSummer.Core.Game
{
    internal static class NightVisionLink
    {
        private static readonly string[] Legends = { "NVG A", "NVG 1", "NVG 2", "NVG 3" };

        public static bool OwnsGain;

        public static bool Gating;

        public static int GainStep;

        public static string Legend => !OwnsGain ? "NVG" : Gating ? "NVG GATE" : Legends[GainStep & 3];

        public static void CycleGain() => GainStep = (GainStep + 1) & 3;
    }
}
