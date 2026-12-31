using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// The part of the OPS page for a mission's two variants (8 or 4 rounds, HOLD or PULSE), its effect text, and the range and
/// blast circle previewed on the map while aiming.
/// </summary>
internal sealed partial class OpsSitesPanel
{
    private readonly byte[] modes = new byte[OpsDefinitions.AllActions.Count];

    private static string ModeName(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0 ? MfdStrings.OpsPanel.ModeDeep : MfdStrings.OpsPanel.ModeWide,
        WarOpsActionId.MoverTracking => d.Mode == 0 ? MfdStrings.OpsPanel.ModeArea : MfdStrings.OpsPanel.ModeLock,
        WarOpsActionId.TungstenRod => d.Mode == 0 ? MfdStrings.OpsPanel.ModeHeavy : MfdStrings.OpsPanel.ModeStarfall,
        WarOpsActionId.JamRadar => d.Mode == 0 ? MfdStrings.OpsPanel.ModeHold : MfdStrings.OpsPanel.ModePulse,
        WarOpsActionId.CommsBlackout => d.Mode == 0 ? MfdStrings.OpsPanel.ModeLocal : MfdStrings.OpsPanel.ModeRelay,
        WarOpsActionId.AdNetDown => d.Mode == 0 ? MfdStrings.OpsPanel.ModeAdNet : MfdStrings.OpsPanel.ModeBoth,
        WarOpsActionId.WatchPost => d.Mode == 0 ? MfdStrings.OpsPanel.ModeAll : MfdStrings.OpsPanel.ModeMovers,
        WarOpsActionId.Lase => d.Mode == 0 ? MfdStrings.OpsPanel.ModeRadar : MfdStrings.OpsPanel.ModeMobile,
        WarOpsActionId.Sabotage => d.Mode == 0 ? MfdStrings.OpsPanel.ModeSite : MfdStrings.OpsPanel.ModeRoutes,
        WarOpsActionId.Barrage => d.Mode == 0 ? MfdStrings.OpsPanel.Mode8Rds : MfdStrings.OpsPanel.Mode4Rds,
        WarOpsActionId.SmokeEmp => d.Mode == 0 ? MfdStrings.OpsPanel.ModeWide : MfdStrings.OpsPanel.ModeDense,
        WarOpsActionId.PrecisionStrike => d.Mode == 0 ? MfdStrings.OpsPanel.ModeAuto : MfdStrings.OpsPanel.ModePin,
        _ => MfdStrings.OpsPanel.ModeOrbit,
    };

    private static string EffectSummary(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0 ? MfdStrings.OpsPanel.EffectReconDeep : MfdStrings.OpsPanel.EffectReconWide,
        WarOpsActionId.MoverTracking => d.Mode == 0 ? MfdStrings.OpsPanel.EffectMoverArea : MfdStrings.OpsPanel.EffectMoverLock,
        WarOpsActionId.AsatLaunch => MfdStrings.OpsPanel.EffectAsat,
        WarOpsActionId.TungstenRod => d.Mode == 0 ? MfdStrings.OpsPanel.EffectRodHeavy : MfdStrings.OpsPanel.EffectRodCluster,
        WarOpsActionId.DropPod => MfdStrings.OpsPanel.EffectDropPod,
        WarOpsActionId.JamRadar => d.Mode == 0 ? MfdStrings.OpsPanel.EffectJamHold : MfdStrings.OpsPanel.EffectJamPulse,
        WarOpsActionId.CommsBlackout => d.Mode == 0 ? MfdStrings.OpsPanel.EffectBlackoutLocal : MfdStrings.OpsPanel.EffectBlackoutRelay,
        WarOpsActionId.AdNetDown => d.Mode == 0 ? MfdStrings.OpsPanel.EffectAdNet : MfdStrings.OpsPanel.EffectAdNetBoth,
        WarOpsActionId.WatchPost => d.Mode == 0 ? MfdStrings.OpsPanel.EffectWatchAll : MfdStrings.OpsPanel.EffectWatchMovers,
        WarOpsActionId.Lase => d.Mode == 0 ? MfdStrings.OpsPanel.EffectLaseRadar : MfdStrings.OpsPanel.EffectLaseMobile,
        WarOpsActionId.Sabotage => d.Mode == 0 ? MfdStrings.OpsPanel.EffectSabotageSite : MfdStrings.OpsPanel.EffectSabotageRoutes,
        WarOpsActionId.Barrage => d.Mode == 0 ? MfdStrings.OpsPanel.EffectBarrage8 : MfdStrings.OpsPanel.EffectBarrage4,
        WarOpsActionId.SmokeEmp => d.Mode == 0 ? MfdStrings.OpsPanel.EffectSmokeWide : MfdStrings.OpsPanel.EffectSmokeDense,
        WarOpsActionId.PrecisionStrike => d.Mode == 0 ? MfdStrings.OpsPanel.EffectPrecisionAuto : MfdStrings.OpsPanel.EffectPrecisionPin,
        _ => d.EffectNote,
    };

    private static float ActionAoeRadiusM(in OpsActionDef d) => d.ActionId switch
    {
        WarOpsActionId.ReconPass => d.Mode == 0 ? 9000f : 18000f,
        WarOpsActionId.MoverTracking => 12000f,
        WarOpsActionId.TungstenRod => d.Mode == 0 ? OpsOrbit.RodBlastM : OpsOrbit.StarfallSpreadM + OpsOrbit.StarfallBlastM,
        WarOpsActionId.DropPod => 800f, // it lands on the nearest open ground
        WarOpsActionId.PrecisionStrike when d.Mode == 1 => OpsGunnery.FoundSpreadM, // it goes for the marker itself
        _ => OpsOrders.EffectRadiusM(in d, 0f), // a large sector widens it once the order names one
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
            passEtaSeconds: 0f,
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
            title: MfdStrings.OpsPanel.MoveSatPreview(OpsEconomy.FormatOp(burnCost))));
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
