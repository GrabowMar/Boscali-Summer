using HarmonyLib;

namespace BoscaliSummer.Features.Wing.Runtime
{
    [HarmonyPatch(typeof(Pilot), nameof(Pilot.SwitchState))]
    internal static class SwitchStateGuard
    {
        public static int Redirected { get; private set; }

        private static bool faulted;

        private static void Prefix(Pilot __instance, ref PilotBaseState state)
        {
            WingService wing = WingService.Instance;
            if (wing == null || __instance == null || wing.Members.Count == 0) return;
            PilotBaseState asked = state;

            try
            {
                WingMember member = wing.MemberOf(__instance.aircraft);
                if (member == null || member.Released || !ReferenceEquals(member.Pilot, __instance) ||
                    ReferenceEquals(state, __instance.playerState) || !member.CanControl) return;
                PilotBaseState ours = wing.LeaveNativeLanding(__instance, state) ?? wing.LeaveNativeCombat(__instance, state);
                if (ours != null && !ReferenceEquals(ours, state))
                {
                    state = ours;
                    Redirected++;
                }
            }
            catch (System.Exception e)
            {
                state = asked;
                if (!faulted)
                {
                    faulted = true;
                    WingLog.Logger.LogError("[Native] state switch supervision failed (the game's switch goes ahead): " + e);
                }
                return;
            }

            try { wing.TraceSwitch(__instance, asked, state); }
            catch (System.Exception) { }
        }
    }
}
