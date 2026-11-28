using System.Collections.Generic;
using HarmonyLib;

namespace BoscaliSummer.Features.Wing.Runtime
{
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    internal static class EjectGuard
    {
        private static readonly HashSet<Aircraft> logged = new HashSet<Aircraft>();

        public static int Blocked { get; private set; }

        private static bool Prefix(Aircraft __instance)
        {
            if (logged.Count >= 64) logged.RemoveWhere(a => a == null);
            if (SpawnService.Instance != null && SpawnService.Instance.IsPending(__instance) && !__instance.disabled)
            {
                Blocked++;
                if (logged.Add(__instance))
                    WingLog.Logger.LogWarning($"[Ground] blocked a native ejection of {__instance.definition.unitName} still spawning in");
                return false;
            }
            if (WingService.Instance == null || !WingService.Instance.ProtectsFromEjection(__instance)) return true;
            WingService.Instance.EjectionBlocked(__instance);
            Blocked++;
            if (logged.Add(__instance))
                WingLog.Logger.LogWarning($"[Ground] blocked a native ejection of {__instance.definition.unitName} under ground supervision");
            return false;
        }
    }
}
