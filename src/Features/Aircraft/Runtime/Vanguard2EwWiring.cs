using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Sprint 2 wiring facade exclusively owned by @ew-drones (Bait+BaitChute, Blackout replacing MaldJ, Saker, Remora, Manta).
// Hooked once in Phase 0 by AircraftModule, AirframeCataloguePatches, StorePatches, VanguardPatches, and VanguardStores
// so @ew-drones never needs to edit shared hub files during Sprint 2.
internal static class Vanguard2EwWiring
{
    internal static Type[] PatchTypes => Array.Empty<Type>();

    internal static void AdaptContentPack(List<INetworkDefinition> entries)
    {
        // Phase 0 stub: Sprint 2 calls BlackoutStore.Replace(entries) here.
        _ = entries;
    }

    internal static void BindLegacyKeys()
    {
        // Phase 0 stub: Sprint 2 calls BlackoutStore.BindLegacyKeys() here.
    }

    internal static void RegisterStores(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 registers BaitChuteStore and EW services in fixed RuntimeStores order.
        _ = ctx;
    }

    internal static void RegisterNet(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 registers BlackoutNet v1 and ClientAuthenticated snapshots here.
        _ = ctx;
    }

    internal static void OnTeardown(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 unsubscribes ClientAuthenticated handlers and clears EW caches here.
        _ = ctx;
    }

    internal static void EnsurePrefabs(bool byGame)
    {
        // Phase 0 stub: Sprint 2 registers BaitChute / Blackout runtime NetworkIdentity prefabs here.
        _ = byGame;
    }

    internal static void AttachMissile(Missile missile)
    {
        // Phase 0 stub: Sprint 2 attaches BaitChute / Blackout / Saker / Remora / Manta runtime visuals here.
        _ = missile;
    }

    internal static void InitRole(Missile missile, VanguardRole role, Unit target, GlobalPosition aimpoint, GlobalPosition launchPos, UnityEngine.Vector3 bearing)
    {
        // Phase 0 stub: Sprint 2 initializes Blackout / BaitChute role flights here.
        _ = missile; _ = role; _ = target; _ = aimpoint; _ = launchPos; _ = bearing;
    }

    internal static void TickRole(Missile missile, VanguardRole role)
    {
        // Phase 0 stub: Sprint 2 ticks Blackout / BaitChute role flights here.
        _ = missile; _ = role;
    }

    internal static void SlowCheckRole(Missile missile, VanguardRole role)
    {
        // Phase 0 stub: Sprint 2 runs Blackout / BaitChute SlowChecks here.
        _ = missile; _ = role;
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        // Phase 0 stub: Sprint 2 overrides Bait / Blackout / Saker / Remora / Manta names, icons, and prices here.
        _ = encyclopedia;
        _ = allWeaponInfos;
    }
}
