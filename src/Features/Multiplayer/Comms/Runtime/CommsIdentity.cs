using System;
using NuclearOption.Networking;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Comms.Runtime
{
    internal static class CommsIdentity
    {
        public static int Faction(Player player)
        {
            string name = player != null && player.HQ != null && player.HQ.faction != null
                ? player.HQ.faction.factionName
                : null;
            if (string.IsNullOrEmpty(name)) return 0;
            if (!string.Equals(name, hashedFaction, StringComparison.Ordinal))
            {
                hashedFaction = name;
                factionHash = unchecked((int)Deterministic.HashString(name));
            }
            return factionHash;
        }

        private static string hashedFaction;
        private static int factionHash;

        public static string Name(Player player) =>
            player != null ? player.GetDisplayName(PlayerNameContext.Other) ?? "" : "";

        public static bool TryLocal(out Player player) =>
            GameManager.GetLocalPlayer<Player>(out player) && player != null;

        public static bool TryAircraft(ulong id, out Aircraft aircraft)
        {
            aircraft = null;
            if (id == PlayerIdentity.None || UnitRegistry.playerLookup == null) return false;
            foreach (Player player in UnitRegistry.playerLookup.Values)
            {
                if (player == null || PlayerIdentity.Of(player) != id) continue;
                aircraft = player.Aircraft;
                return aircraft != null && !aircraft.disabled;
            }
            return false;
        }
    }
}
