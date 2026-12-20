using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

internal sealed partial class OpsSitesPanel
{
    private readonly byte[] modes = new byte[OpsDefinitions.AllActions.Count];

    private static string ModeName(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0 ? "DEEP" : "WIDE",
        WarOpsActionId.MoverTracking => d.Mode == 0 ? "AREA" : "LOCK",
        WarOpsActionId.TungstenRod => d.Mode == 0 ? "HEAVY" : "STARFALL",
        WarOpsActionId.JamRadar => d.Mode == 0 ? "HOLD" : "PULSE",
        WarOpsActionId.CommsBlackout => d.Mode == 0 ? "LOCAL" : "RELAY",
        WarOpsActionId.AdNetDown => d.Mode == 0 ? "AD NET" : "BOTH",
        WarOpsActionId.WatchPost => d.Mode == 0 ? "ALL" : "MOVERS",
        WarOpsActionId.Lase => d.Mode == 0 ? "RADAR" : "MOBILE",
        WarOpsActionId.Sabotage => d.Mode == 0 ? "SITE" : "ROUTES",
        WarOpsActionId.Barrage => d.Mode == 0 ? "8 RDS" : "4 RDS",
        WarOpsActionId.SmokeEmp => d.Mode == 0 ? "WIDE" : "DENSE",
        WarOpsActionId.PrecisionStrike => d.Mode == 0 ? "AUTO" : "PIN",
        _ => "ORBIT",
    };

    private static string EffectSummary(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0
            ? "9 km AoE · deep scan in 30 km sat footprint (60s)"
            : "18 km AoE · wide snapshot across sat footprint (20s)",
        WarOpsActionId.MoverTracking => d.Mode == 0
            ? "12 km AoE · GMTI tracks movers in sat footprint (60s)"
            : "12 km AoE · locks & tracks convoy in 3D optics (45s)",
        WarOpsActionId.AsatLaunch => "Destroys enemy stationary satellite · 45s space denial",
        WarOpsActionId.TungstenRod => d.Mode == 0
            ? "Exact aimpoint · 300 m kinetic blast & crater (6s drop)"
            : "3-rod kinetic cluster · severs supply links (6s drop)",
        WarOpsActionId.JamRadar => d.Mode == 0
            ? "6 km AoE · enemy radar -45%, +4s lock delay (45s)"
            : "12 km AoE · wide-area radar jam burst (18s)",
        WarOpsActionId.CommsBlackout => d.Mode == 0
            ? "5.5 km AoE · severs enemy C2 and datalink (35s)"
            : "5.5 km AoE · cuts target + linked enemy sector (20s)",
        WarOpsActionId.AdNetDown => d.Mode == 0
            ? "6 km AoE · blocks enemy SAM/AAA launches (35s)"
            : "6 km AoE · blocks SAMs + severs datalink (18s)",
        WarOpsActionId.WatchPost => d.Mode == 0
            ? "5.5 km AoE · SOF heli drops team, spots units (90s)"
            : "8.3 km AoE · tracks moving ground patrols (120s)",
        WarOpsActionId.Lase => d.Mode == 0
            ? "4.5 km AoE · SOF laser-designates SAM or radar (40s)"
            : "4.5 km AoE · SOF laser-designates moving armor (40s)",
        WarOpsActionId.Sabotage => d.Mode == 0
            ? "5 km AoE · damages enemy site & cuts supply (50s)"
            : "5 km AoE · covert supply route raid (75s)",
        WarOpsActionId.Barrage => d.Mode == 0
            ? "4 km AoE · 8-shell barrage suppresses zone (25s)"
            : "3 km AoE · 4-shell rapid fire mission (14s)",
        WarOpsActionId.SmokeEmp => d.Mode == 0
            ? "6 km AoE · smoke & EMP degrades sensors (30s)"
            : "3 km AoE · dense long-duration EMP screen (50s)",
        WarOpsActionId.PrecisionStrike => d.Mode == 0
            ? "2.5 km AoE · guided round hits top SAM/radar (10s)"
            : "1.2 km AoE · guided round strikes aimpoint (10s)",
        _ => d.EffectNote,
    };

    private static float ActionAoeRadiusM(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0 ? 9000f : 18000f,
        WarOpsActionId.MoverTracking => 12000f,
        WarOpsActionId.TungstenRod => 6000f,
        WarOpsActionId.JamRadar => d.Mode == 0 ? 6000f : 12000f,
        WarOpsActionId.CommsBlackout => 5500f,
        WarOpsActionId.AdNetDown => 6000f,
        WarOpsActionId.WatchPost => d.Mode == 0 ? 5500f : 8250f,
        WarOpsActionId.Lase => 4500f,
        WarOpsActionId.Sabotage => 5000f,
        WarOpsActionId.Barrage => d.Mode == 0 ? 4000f : 3000f,
        WarOpsActionId.SmokeEmp => d.Mode == 0 ? 6000f : 3000f,
        WarOpsActionId.PrecisionStrike => d.Mode == 0 ? 2500f : 1200f,
        _ => 5000f,
    };

    private void ChangeMode(int tab, int slot)
    {
        WarOpsActionId id = TabActions[tab, slot];
        if (id == WarOpsActionId.AsatLaunch)
        {
            OpsService svc = OpsService.Active;
            var sites = WarState.OpsSites;
            for (int i = 0; i < sites.Count; i++)
            {
                WarOpsSiteView sat = sites[i];
                if (!sat.Alive || sat.Kind != WarOpsSiteKind.Satellite || sat.Side == 0 || sat.Side == WarState.LocalSide) continue;
                float x = sat.X, z = sat.Z;
                if (svc != null && svc.TryGetSatelliteSnapshot(sat.Side, WarState.GameTime, out SupportSatSnapshot snap) && snap.Alive)
                { x = snap.X; z = snap.Z; }
                CommandOverlayState.MapProjection.Focus(x, z);
                break;
            }
            AvUiSound.Play(AvUiCue.Press);
            Refresh();
            return;
        }

        modes[(int)id] ^= 1;
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void PublishAimPreview(in Ctx c)
    {
        if (!armed || !OpsDefinitions.TryGetAction(armedId, out OpsActionDef stock))
        {
            SupportFrontState.ClearAimPreview();
            return;
        }
        OpsActionDef def = OpsOrders.Configure(stock, modes[(int)armedId]);
        OpsActionDef scaled = Authority.Apply(def);
        bool hasOrigin = false;
        float ox = 0f, oz = 0f;
        float maxRangeM = c.NoFob || def.Family == WarOpsFamily.Space ? 0f : scaled.RangeM;
        float passEta = 0f;

        if (def.Family == WarOpsFamily.Space)
        {
            OpsService svc = OpsService.Active;
            if (svc != null && svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out SupportSatSnapshot satSnap) && satSnap.Alive)
            {
                hasOrigin = true;
                ox = satSnap.X;
                oz = satSnap.Z;
            }
            else if (TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive)
            {
                hasOrigin = true;
                ox = pad.X;
                oz = pad.Z;
            }
        }
        else if (TryBestSite(def.RequiredSite, out WarOpsSiteView site) && site.Alive)
        {
            hasOrigin = true;
            ox = site.X;
            oz = site.Z;
        }
        else if (hasOwnBase)
        {
            hasOrigin = true;
            ox = ownBase.X;
            oz = ownBase.Z;
        }
        else if (c.NoFob)
        {
            hasOrigin = TryResolveClientOrigin(c.Side, out ox, out oz);
        }

        float cost = MissionCost(c.Side, in def, c.NoFob);
        SupportFrontState.SetAimPreview(new OpsAimPreview(
            active: true,
            family: (byte)def.Family,
            actionId: (byte)def.ActionId,
            hasOrigin: hasOrigin,
            originX: ox,
            originZ: oz,
            maxRangeM: maxRangeM,
            aoeRadiusM: ActionAoeRadiusM(in def),
            passEtaSeconds: passEta,
            title: MixedTitle(def.Label) + " · " + OpsEconomy.FormatOp(cost)));
    }

    private void PublishMoveSatPreview(in Ctx c)
    {
        bool hasOrigin = false;
        float ox = 0f, oz = 0f;
        OpsService svc = OpsService.Active;
        if (svc != null && svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out SupportSatSnapshot sat) && sat.Alive)
        {
            hasOrigin = true;
            ox = sat.X;
            oz = sat.Z;
        }
        float burnCost = SatRepositionCost(c.Side, c.NoFob);
        SupportFrontState.SetAimPreview(new OpsAimPreview(
            active: true,
            family: (byte)WarOpsFamily.Space,
            actionId: byte.MaxValue,
            hasOrigin: hasOrigin,
            originX: ox,
            originZ: oz,
            maxRangeM: 0f,
            aoeRadiusM: OpsOrbit.FootprintM,
            passEtaSeconds: 0f,
            title: "MOVE SAT · " + OpsEconomy.FormatOp(burnCost)));
    }

    private static bool TryResolveClientOrigin(byte side, out float ox, out float oz)
    {
        if (GameManager.GetLocalAircraft(out Aircraft ac) && ac != null && !ac.disabled)
        {
            GlobalPosition gp = ac.GlobalPosition();
            ox = gp.x;
            oz = gp.z;
            return true;
        }
        if (WarState.Available)
        {
            IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Owner == side && zones[i].Kind == WarZoneKind.Airbase)
                {
                    ox = zones[i].X;
                    oz = zones[i].Z;
                    return true;
                }
            }
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Owner == side)
                {
                    ox = zones[i].X;
                    oz = zones[i].Z;
                    return true;
                }
            }
        }
        ox = 0f;
        oz = 0f;
        return false;
    }
}
