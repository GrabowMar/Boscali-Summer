using HarmonyLib;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Runtime
{
    [HarmonyPatch(typeof(AIPilotLandingState), "TouchedDown")]
    internal static class BounceGuard
    {
        public static float BounceHeight = 6f;

        public static int Held { get; private set; }

        private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> AircraftOf =
            AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");

        private static bool Prefix(AIPilotLandingState __instance, bool checkMode)
        {
            if (checkMode || WingService.Instance == null) return true;
            Aircraft a = AircraftOf(__instance);
            if (a == null || a.radarAlt <= 1f || a.radarAlt > BounceHeight) return true;
            if (!WingService.Instance.Landing(a)) return true;
            if (Held++ % 50 == 0)
                WingLog.Logger.LogInfo($"[Recovery] bounce held on the runway: radar alt {a.radarAlt:0.0}, speed {a.speed:0}, " +
                                      $"takeoff speed {a.GetAircraftParameters().takeoffSpeed:0}");
            return false;
        }
    }
}
