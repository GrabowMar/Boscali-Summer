using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// HUD line for city assaults: fast-rope or rappel height cues in the Ibis helicopter, otherwise the strongpoints, capture
/// floor and breaches of the city being approached.
/// </summary>
internal sealed class UrbanSiegeHudLine : HudLineWidget
{
    private const string WidgetOwner = "urban-combat";

    private string text = string.Empty;
    private string detail = string.Empty;
    private HudTone tone;

    private Aircraft cachedAircraft;
    private MountedTroops cachedBench;
    private int activeCueKind;
    private string cachedZoneName;
    private int cachedTier = -1, cachedIntact = -1, cachedInitial = -1, cachedBreaches = -1, cachedFloorPct = -1;
    private int cachedRopeState = -1, cachedRopeAlt = -1, cachedRopeSec = -1;
    private bool cachedHasSquad;

    protected override string Owner => WidgetOwner;
    protected override string ChannelKey => "urban";
    protected override float RefreshSeconds => 0.2f;

    protected override bool WantsLine()
    {
        if (!MissionProfile.AllowsModule("urban-combat"))
        {
            cachedAircraft = null;
            cachedBench = null;
            activeCueKind = 0;
            return false;
        }
        if (TryRopeCue()) return true;
        if (TryApproachCue()) return true;
        activeCueKind = 0;
        return false;
    }

    private bool TryRopeCue()
    {
        AirAssaultController assault = AirAssaultController.Instance;
        if (assault == null || !GameAccess.TryGetLiveLocalAircraft(out Aircraft ac, allowEjected: true) ||
            !AirAssaultController.IsIbisAircraft(ac))
        {
            if (!GameAccess.TryGetLiveLocalAircraft(out _, allowEjected: true)) { cachedAircraft = null; cachedBench = null; }
            return false;
        }

        if (assault.IsLocalRopeActive(out float remaining, out bool isExfil))
        {
            int sec = Mathf.Max(1, Mathf.CeilToInt(remaining));
            int state = isExfil ? 5 : 4;
            if (activeCueKind != 1 || cachedRopeState != state || cachedRopeSec != sec)
            {
                activeCueKind = 1;
                cachedRopeState = state;
                cachedRopeSec = sec;
                text = (isExfil ? "EXFIL IN PROGRESS · " : "FAST-ROPE IN PROGRESS · ") + sec.ToString(CultureInfo.InvariantCulture) + "S";
                detail = "HOLD HOVER OVER ZONE";
                tone = HudTone.Info;
            }
            return true;
        }

        if (ac.radarAlt > 155f) return false;
        if (cachedAircraft != ac)
        {
            cachedAircraft = ac;
            cachedBench = AircraftParts.First<MountedTroops>(ac, false);
        }
        MountedTroops bench = cachedBench;
        if (bench == null) return false;

        Vector3 origin = ac.transform.position;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 175f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return false;

        int alt = Mathf.RoundToInt(origin.y - hit.point.y);
        if (hit.point.y <= Datum.LocalSeaY + 1f)
        {
            if (activeCueKind != 1 || cachedRopeState != 3 || cachedRopeAlt != alt)
            {
                activeCueKind = 1;
                cachedRopeState = 3;
                cachedRopeAlt = alt;
                text = "ROPE: OVER WATER";
                detail = "MOVE OVER DRY LAND OR ROOFTOP";
                tone = HudTone.Warning;
            }
            return true;
        }

        RopeMode? mode = FastRopePlan.ModeFor(origin.y - hit.point.y);
        if (mode == null)
        {
            if (activeCueKind != 1 || cachedRopeState != 2 || cachedRopeAlt != alt)
            {
                activeCueKind = 1;
                cachedRopeState = 2;
                cachedRopeAlt = alt;
                text = alt < FastRopePlan.MinHeight
                    ? "ROPE: TOO LOW (" + alt.ToString(CultureInfo.InvariantCulture) + "M)"
                    : "ROPE: TOO HIGH (" + alt.ToString(CultureInfo.InvariantCulture) + "M)";
                detail = "DESCEND TO 2-120M AGL";
                tone = HudTone.Warning;
            }
            return true;
        }

        if (mode == RopeMode.FastRope)
        {
            bool hasSquad = bench.ammo >= TroopDeploymentMath.DefaultSquadSize;
            if (activeCueKind != 1 || cachedRopeState != 0 || cachedRopeAlt != alt || cachedHasSquad != hasSquad)
            {
                activeCueKind = 1;
                cachedRopeState = 0;
                cachedRopeAlt = alt;
                cachedHasSquad = hasSquad;
                text = "FAST-ROPE READY · " + alt.ToString(CultureInfo.InvariantCulture) + "M";
                detail = hasSquad ? "8 INFANTRY READY" : "EXFIL BAND READY";
                tone = HudTone.Info;
            }
            return true;
        }

        int estSec = Mathf.RoundToInt(FastRopePlan.InsertionSeconds(RopeMode.Rappel, origin.y - hit.point.y, TroopDeploymentMath.DefaultSquadSize));
        if (activeCueKind != 1 || cachedRopeState != 1 || cachedRopeAlt != alt)
        {
            activeCueKind = 1;
            cachedRopeState = 1;
            cachedRopeAlt = alt;
            text = "RAPPEL BAND · " + alt.ToString(CultureInfo.InvariantCulture) + "M · ~" + estSec.ToString(CultureInfo.InvariantCulture) + "S";
            detail = "DESCEND <=45M FOR FAST-ROPE";
            tone = HudTone.Caution;
        }
        return true;
    }

    private bool TryApproachCue()
    {
        BaseDefenseAlarmService view = BaseDefenseAlarmService.Active;
        if (view == null || !view.TryGetApproachStatus(out UrbanZoneSummary s))
            return false;

        int floorPct = Mathf.RoundToInt(s.SiegeFloor * 100f);
        if (activeCueKind != 2 || cachedZoneName != s.AirbaseName || cachedTier != s.UrbanTier ||
            cachedIntact != s.IntactStrongpoints || cachedInitial != s.InitialStrongpoints ||
            cachedBreaches != s.ActiveBreaches || cachedFloorPct != floorPct)
        {
            activeCueKind = 2;
            cachedZoneName = s.AirbaseName;
            cachedTier = s.UrbanTier;
            cachedIntact = s.IntactStrongpoints;
            cachedInitial = s.InitialStrongpoints;
            cachedBreaches = s.ActiveBreaches;
            cachedFloorPct = floorPct;

            string tierWord = s.UrbanTier >= 3 ? "METRO" : s.UrbanTier == 2 ? "CITY" : s.UrbanTier == 1 ? "TOWN" : "ZONE";
            text = s.AirbaseName + " " + tierWord + " · " +
                   s.IntactStrongpoints.ToString(CultureInfo.InvariantCulture) + "/" +
                   Mathf.Max(s.InitialStrongpoints, s.IntactStrongpoints).ToString(CultureInfo.InvariantCulture) +
                   " STRONGPOINTS · FLOOR " + floorPct.ToString(CultureInfo.InvariantCulture) + "%";
            detail = s.ActiveBreaches > 0
                ? "ASSAULT BREACH ACTIVE (" + s.ActiveBreaches.ToString(CultureInfo.InvariantCulture) + ")"
                : "DEF x" + s.DefenseMultiplier.ToString("0.0", CultureInfo.InvariantCulture) +
                  " · ARMOR x" + s.ArmorMultiplier.ToString("0.0", CultureInfo.InvariantCulture);
            tone = s.ActiveBreaches > 0 ? HudTone.Info : HudTone.Caution;
        }
        return true;
    }

    protected override void Write(HudLineHandle line) => line.Set(tone, text, detail, 0f);
}
