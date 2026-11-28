namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class BadgeGlyphs
    {
        public const string Fuel = "<color=#FFC252>F</color>", Damage = "<color=#FF6166>D</color>", Rescue = "<color=#80C2D9>S</color>";

        public static string Label(string badge, char stance, bool lowFuel, bool damaged, bool sar)
        {
            string letters = (stance != '\0' && stance != ' ' ? stance.ToString() : "") + (lowFuel ? Fuel : "") + (damaged ? Damage : "") + (sar ? Rescue : "");
            return letters.Length == 0 ? badge : (badge ?? "") + " " + letters;
        }

        public static int Mask(char stance, bool lowFuel, bool damaged, bool sar) =>
            stance | (lowFuel ? 1 << 16 : 0) | (damaged ? 1 << 17 : 0) | (sar ? 1 << 18 : 0);
    }
}
