namespace BoscaliSummer.Features.Progression.Domain
{
    internal static class PilotTitleCatalog
    {
        private static readonly string[] Titles =
        {
            "ROOKIE",
            "SEASONED",
            "VETERAN",
            "ACE",
            "LEGEND",
        };

        public static string TitleFor(int pilotScore, int scorePerPoint, int maximumPoints)
        {
            long span = (long)scorePerPoint * maximumPoints;
            if (span <= 0 || pilotScore <= 0) return Titles[0];

            float fraction = pilotScore / (float)span;
            if (fraction > 1f) fraction = 1f;

            int index = (int)(fraction * (Titles.Length - 1) + 0.5f);
            if (index < 0) index = 0;
            if (index >= Titles.Length) index = Titles.Length - 1;
            return Titles[index];
        }
    }
}
