namespace BoscaliSummer.Features.Wing.Domain
{
    internal static class WingHudShow
    {
        public static bool ShouldShow(bool hudUp, int members, bool boardShowsWing, bool autopilot, bool chordHeld) =>
            hudUp && ((members > 0 && !boardShowsWing) || autopilot || chordHeld);
    }
}
