using HarmonyLib;
using NuclearOption.Networking;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Squad.Runtime;

namespace BoscaliSummer.Features.Squad.Patches
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
    internal static class SquadDamagePatch
    {
        private static void Postfix(Unit __instance, PersistentID lastDamagedBy, float damageAmount)
        {
            if (GameAccess.IsServer() && SquadRuntime.Active != null) SquadRuntime.Active.RecordDamage(__instance, lastDamagedBy, damageAmount);
        }
    }

    internal static class SquadKillPatch
    {
        internal static void RecordKill(Unit unit)
        {
            if (GameAccess.IsServer() && SquadRuntime.Active != null) SquadRuntime.Active.RecordKill(unit);
        }
    }

    [HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
    internal static class SquadPilotDeathPatch
    {
        private static void Prefix(Pilot __instance, out Player __state) =>
            __state = __instance == null || __instance.dead || __instance.aircraft == null ? null : __instance.aircraft.Player;
        private static void Postfix(Pilot __instance, Player __state)
        {
            if (GameAccess.IsServer() && __state != null && __instance.dead && SquadRuntime.Active != null)
                SquadRuntime.Active.RecordPilotDeath(__state, __instance);
        }
    }
}
