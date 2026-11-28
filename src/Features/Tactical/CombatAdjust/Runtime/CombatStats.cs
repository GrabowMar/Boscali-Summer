namespace BoscaliSummer.Features.CombatAdjust.Runtime
{
    internal static class CombatStats
    {
        public static int MissilesSeen, LinkShared, LinkDropped, Duds, Wanders, SmokePops, SmokeBlinds, DecoySalvos, Seduced, RadarsDark, Expired;

#if PUBLIC_RELEASE
        public const bool ForceReactions = false;
#else

        public static bool ForceReactions;
#endif

        public static void Reset() =>
            MissilesSeen = LinkShared = LinkDropped = Duds = Wanders = SmokePops = SmokeBlinds = DecoySalvos = Seduced = RadarsDark = Expired = 0;
    }
}
