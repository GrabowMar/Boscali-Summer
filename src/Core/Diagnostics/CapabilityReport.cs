using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Diagnostics
{
    internal static class CapabilityReport
    {
        public static void Log()
        {
            Plugin.Logger.LogInfo(
                "Capabilities: " +
                $"MapBuildingHP={GameAccess.MapBuildingHitPointsAvailable}, " +
                $"SetIndex={GameAccess.MapBuildingSetBuildingsAvailable}, " +
                $"RadioMFD={GameAccess.MfdAvailable}, " +
                $"MusicOwnership={GameAccess.MusicSourcesAvailable}, " +
                $"SquadWingCommandApi={WingLink.SquadAvailable}.");
            Plugin.Logger.LogInfo(
                "Wing Command API: squad " +
                (WingLink.SquadAvailable ? "OK" : WingLink.SquadUnavailableReason) + ".");
        }
    }
}
