using System;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Sprint 2 wiring facade exclusively owned by @robodog-glider (Q-UGV-4 Fenrir quadruped + VG_Hadrian clip-on glide/chute drop).
// Hooked once in Phase 0 so @robodog-glider never edits shared hub files during Sprint 2.
internal static class Vanguard2GroundWiring
{
    // Zero Harmony patches needed: RobodogGaitRig lives directly on the cloned VG_Fenrir prefab,
    // FenrirScoutService runs as an ISceneService, and Hadrian hooks into Phase 0's Lander/Visual/Store facades.
    internal static Type[] PatchTypes => Array.Empty<Type>();

    internal static void Unlist(Encyclopedia encyclopedia) => FenrirVehicleStore.Unlist(encyclopedia);

    internal static void Register(Encyclopedia encyclopedia) => FenrirVehicleStore.Register(encyclopedia);

    internal static void RegisterStores(ModuleContext ctx)
    {
        HadrianStore.Register(ctx);
        ctx.AddSceneService<FenrirScoutService>(60);
    }

    internal static void RegisterNet(ModuleContext ctx)
    {
        // Zero custom network messages required: VG_Fenrir preserves vanilla GroundVehicle Mirage schema
        // with 0 added NetworkBehaviours; gait runs client-side; VG_Hadrian & VG_FenrirAT use vanilla Missile sync.
        _ = ctx;
    }

    internal static void OnTeardown(ModuleContext ctx)
    {
        FenrirVehicleStore.Reset();
        HadrianStore.Reset();
        HadrianController.Clear();
        _ = ctx;
    }

    internal static void EnsurePrefabs(bool byGame)
    {
        FenrirVehicleStore.EnsureRegistered(byGame);
        HadrianStore.EnsureRegistered(byGame);
    }

    internal static void AttachMissile(Missile missile) => HadrianVisuals.Attach(missile);

    internal static bool InitLander(Missile missile, Unit target, GlobalPosition launchPos, UnityEngine.Vector3 bearing, GlobalPosition? landingZone) =>
        HadrianController.Init(missile, target, launchPos, bearing, landingZone);

    internal static bool TickLander(Missile missile) => HadrianController.Tick(missile);

    internal static bool SlowCheckLander(Missile missile) => HadrianController.SlowCheck(missile);

    internal static bool OwnsGroundContact(Missile missile) => HadrianController.OwnsGroundContact(missile);

    internal static bool Blocks(HardpointSet set, Loadout loadout) => HadrianStore.Blocks(set, loadout);

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        FenrirVehicleStore.ApplyLabels(encyclopedia, allWeaponInfos);
        HadrianStore.ApplyLabels(encyclopedia, allWeaponInfos);
    }
}
