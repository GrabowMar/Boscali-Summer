using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal static class AegisHud
    {
        private const string Channel = "vg.aegis";

        public static void Cue(Unit launcher, AegisCue cue, float rangeM = 0f)
        {
            if (launcher == null || !GameManager.GetLocalAircraft(out Aircraft me) || me != launcher || me.disabled) return;

            var (tone, title, detail) = cue switch
            {
                AegisCue.Intercept => (HudTone.Info, "AEGIS AWAY", LaunchDetail(me, rangeM)),
                AegisCue.Destroyed => (HudTone.Info, "AEGIS INTERCEPT", "MISSILE DESTROYED"),
                AegisCue.NoThreat => (HudTone.Caution, "AEGIS NO THREAT", "HOLD FOR INBOUND"),
                AegisCue.Empty => (HudTone.Caution, "AEGIS EMPTY", "SWITCH COUNTERMEASURES"),
                AegisCue.SnapHit => (HudTone.Info, "AEGIS HIT", null),
                _ => (HudTone.Info, null, null),
            };
            if (title == null) return;
            if (ModuleServices.TryGet(out IHudBoard board) && board.TryGetScreenBox(out _, out _, out _, out _))
                board.Notice(Channel, tone, title, detail);
            else if (SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText(detail == null ? title : title + " · " + detail, 3f);
        }

        private static string LaunchDetail(Aircraft aircraft, float rangeM)
        {
            string left = AegisTrigger.TotalAmmo(aircraft) + " CELLS LEFT";
            return rangeM > 0f ? AegisSnap.Km(rangeM) + " km · " + left : left;
        }
    }
}
