using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Configuration;

namespace BoscaliSummer.Features.Wing.Runtime.Personnel
{
    internal static class WingKillCredit
    {
        public static void Credit(PersistentID killerID, PersistentID killedID)
        {
            if (!UnitRegistry.TryGetPersistentUnit(killerID, out PersistentUnit k) || !(k.unit is Aircraft shooter) || !shooter.IsServer) return;

            if (!UnitRegistry.TryGetPersistentUnit(killedID, out PersistentUnit victim) || victim.unit is Missile ||
                victim.GetHQ() == shooter.NetworkHQ) return;
            string type = victim.definition != null ? victim.definition.unitName : victim.unitName;
            WingPilotRoster.NoteKill(shooter, killedID.Id, type, WingSettings.Instance.PilotProgression.Value);
        }
    }

#pragma warning disable IDE0051

    [HarmonyPatch]
    internal static class WingKillMessagePatch
    {
        private static MethodBase TargetMethod() => NativeRpc.KillMessage();

        [HarmonyPrefix]
        private static void Prefix(PersistentID killerID, PersistentID killedID) => WingKillCredit.Credit(killerID, killedID);
    }
#pragma warning restore IDE0051
}
