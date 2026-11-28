using NuclearOption.Networking;

namespace BoscaliSummer.Core.Contracts
{
    internal static class PlayerIdentity
    {
        public const ulong None = 0UL;

        public const ulong Reserved = ulong.MaxValue;

        public static ulong Of(Player player) =>
            player == null ? None :
            player.SteamID != 0UL && player.SteamID != Reserved ? player.SteamID :
            0x8000000000000000UL | (uint)System.Math.Max(0, player.PlayerIndex);
    }
}
