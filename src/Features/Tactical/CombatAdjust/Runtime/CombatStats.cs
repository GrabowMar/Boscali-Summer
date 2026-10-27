namespace BoscaliSummer.Features.CombatAdjust.Runtime
{
    internal static class CombatStats
    {
        public static int MissilesSeen, LinkShared, LinkDropped, Duds, Wanders, SmokePops, SmokeBlinds, DecoySalvos, Seduced, RadarsDark, Expired;

        public const bool ForceReactions = false;

        public static void Reset() =>
            MissilesSeen = LinkShared = LinkDropped = Duds = Wanders = SmokePops = SmokeBlinds = DecoySalvos = Seduced = RadarsDark = Expired = 0;
    }
}
