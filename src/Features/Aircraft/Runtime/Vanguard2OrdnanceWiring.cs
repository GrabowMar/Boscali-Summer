using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Sprint 2 wiring facade exclusively owned by @watchtower-new (Watchtower II, Hailstorm, Wasp, Hornet, Crockett, Tecton,
// Albatross, Veil, Tempest, Viper, Skyweb). Hooked once in Phase 0 so @watchtower-new never edits shared hub files.
internal static class Vanguard2OrdnanceWiring
{
    // Watchtower II replaces legacy passive WatchtowerPod + HiddenPodRegisterPatch.
    internal static bool ReplaceLegacyWatchtower => true;

    internal static Type[] PatchTypes => new[]
    {
        typeof(WatchtowerSalvoPatch),
        typeof(WatchtowerTargetCamZoomPatch),
        typeof(HailstormAttachPatch),
        typeof(HailstormSpawnBulletPatch),
        typeof(HailstormRearmPatch),
        typeof(HailstormSetAmmoLevelPatch),
        typeof(VeilLineOfSightPatch),
        typeof(VeilLaserTrackPatch),
        typeof(VeilOpticalCheckPatch),
        typeof(VeilIrLockCheckPatch),
        typeof(VeilHangarInfoPatch),
        typeof(CathodeGlassSightPatch),
    };

    internal static void RegisterStores(ModuleContext ctx)
    {
        // Deterministic registration order (identical on host and clients):
        // Watchtower2 -> Wasp -> Hornet -> Hailstorm -> Crockett -> Tecton -> DropTank -> Veil -> Tempest -> Viper -> Skyweb
        // -> Kraken -> Cathode.
        Watchtower2Store.Register(ctx);
        WaspHornetStore.Register();
        HailstormStore.Register();
        CrockettTectonStore.Register(ctx);
        UtilitiesWildcardsStore.Register(ctx);
        KrakenStore.Register();
        CathodeStore.Register();
    }

    internal static void RegisterNet(ModuleContext ctx)
    {
        ctx.AddNetMessage<WatchtowerFacIntent>(WatchtowerNet.WriteIntent, WatchtowerNet.ReadIntent, onServer: WatchtowerNet.ReceiveIntent);
        ctx.AddNetMessage<WatchtowerFacState>(WatchtowerNet.WriteState, WatchtowerNet.ReadState, onClient: WatchtowerNet.ReceiveState);
        ctx.AddNetMessage<VeilCloudSync>(VeilNet.Write, VeilNet.Read, onClient: VeilNet.Receive);
        ctx.AddNetMessage<TempestStageEvent>(TempestNet.Write, TempestNet.Read, onClient: TempestNet.Receive);
        ctx.AddNetMessage<TectonImpactEvent>(TectonNet.Write, TectonNet.Read, onClient: TectonNet.Receive);
        ctx.AddNetMessage<SensorLaseState>(SensorLases.Write, SensorLases.Read, onClient: SensorLases.Receive);

        ctx.BindPeerAuth(WatchtowerNet.OnClientAuthenticated);
        ctx.BindPeerAuth(VeilNet.OnClientAuthenticated);
        ctx.BindPeerAuth(SensorLases.Replay);
        ctx.BindPeerDisconnect(WatchtowerNet.OnPeerDisconnected);
    }

    internal static void OnTeardown()
    {
        WatchtowerNet.Reset();
        Watchtower2Service.ClearAllStatic();
        Watchtower2Store.Reset();
        WatchtowerTargetCamZoomPatch.Reset();
        CrockettTectonStore.Reset();
        HailstormStore.Reset();
        WaspHornetStore.Reset();
        UtilitiesWildcardsStore.Reset();
        KrakenStore.Reset();
        TectonAttenuationService.RestoreAll();
        TectonRuntime.Clear();
        VeilPodService.Clear();
        VeilCloudRegistry.Clear();
        TempestRuntime.Clear();
        SkywebRuntime.Clear();
        CathodeView.ReleaseShared();
    }

    internal static void EnsurePrefabs(bool byGame)
    {
        WaspHornetStore.EnsureRegistered(byGame);
        CrockettTectonStore.EnsureRegistered(byGame);
        UtilitiesWildcardsStore.EnsureRegistered(byGame);
        KrakenStore.EnsureRegistered(byGame);
    }

    internal static void AttachMissile(Missile missile)
    {
        if (missile == null || missile.definition == null) return;
        string key = missile.definition.jsonKey;
        if (key == VanguardKeys.Crockett)
            CrockettAirburst.Attach(missile);
        else if (key == VanguardKeys.Skyweb)
            SkywebStrobeFx.Attach(missile);
    }

    internal static void InitRole(Missile missile, VanguardRole role, Unit target, GlobalPosition aimpoint, GlobalPosition launchPos, Vector3 bearing)
    {
        _ = launchPos;
        _ = bearing;
        switch (role)
        {
            case VanguardRole.Penetrator:
                TectonRuntime.Init(missile, target, aimpoint);
                break;
            case VanguardRole.Thermobaric:
                TempestRuntime.Init(missile, target, aimpoint);
                break;
            case VanguardRole.AirMine:
                SkywebRuntime.Init(missile);
                break;
        }
    }

    internal static void TickRole(Missile missile, VanguardRole role)
    {
        switch (role)
        {
            case VanguardRole.Penetrator:
                TectonRuntime.Tick(missile);
                break;
            case VanguardRole.Thermobaric:
                TempestRuntime.Tick(missile);
                break;
            case VanguardRole.AirMine:
                SkywebRuntime.Tick(missile);
                break;
        }
    }

    internal static void SlowCheckRole(Missile missile, VanguardRole role)
    {
        switch (role)
        {
            case VanguardRole.Penetrator:
                TectonRuntime.SlowCheck(missile);
                break;
            case VanguardRole.Thermobaric:
                TempestRuntime.SlowCheck(missile);
                break;
            case VanguardRole.AirMine:
                SkywebRuntime.SlowCheck(missile);
                break;
        }
    }

    internal static bool OwnsCollision(Missile missile) => TectonRuntime.OwnsCollision(missile);

    internal static bool Blocks(HardpointSet set, Loadout loadout) => ViperCarrierService.Blocks(set, loadout);

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        if (allWeaponInfos != null)
        {
            for (int i = 0; i < allWeaponInfos.Length; i++)
            {
                WeaponInfo info = allWeaponInfos[i];
                if (info == null) continue;
                Watchtower2Store.ApplyLabel(info);
                HailstormStore.ApplyLabel(info);
            }
        }
        WaspHornetStore.ApplyLabels(encyclopedia, allWeaponInfos);
        CrockettTectonStore.ApplyLabels(encyclopedia, allWeaponInfos);
        UtilitiesWildcardsStore.ApplyLabels(encyclopedia, allWeaponInfos);
        KrakenStore.ApplyLabels();
    }
}
