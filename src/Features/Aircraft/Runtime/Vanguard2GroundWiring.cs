using System;
using BoscaliSummer.Core.Modules;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Sprint 2 wiring facade exclusively owned by @robodog-glider (CG-3 Hadrian stealth mini-glider + Q-UGV-4 Fenrir quadruped).
// Hooked once in Phase 0 so @robodog-glider never edits shared hub files during Sprint 2.
internal static class Vanguard2GroundWiring
{
    internal static Type[] PatchTypes => Array.Empty<Type>();

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        // Phase 0 stub: Sprint 2 unlists VG_Fenrir (vehicles) and VG_FenrirAT (missiles) before Encyclopedia.AfterLoad rebuild.
        _ = encyclopedia;
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        // Phase 0 stub: Sprint 2 clones UGV1_grenade -> VG_Fenrir (zero added NetworkBehaviours) + VG_FenrirAT in fixed IndexLookup order.
        _ = encyclopedia;
    }

    internal static void RegisterStores(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 registers Hadrian mounts (Single, custom wide-spaced Twin, Bay, Pallet) + Fenrir scout service.
        _ = ctx;
    }

    internal static void RegisterNet(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 registers any ground/glider notices if required (Fenrir gait stays 100% client-side).
        _ = ctx;
    }

    internal static void OnTeardown(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 clears Fenrir/Hadrian caches and teardown state here.
        _ = ctx;
    }

    internal static void EnsurePrefabs(bool byGame)
    {
        // Phase 0 stub: Sprint 2 ensures Mirage registration for VG_Fenrir, VG_FenrirAT, and VG_Hadrian prefabs.
        _ = byGame;
    }

    internal static void AttachMissile(Missile missile)
    {
        // Phase 0 stub: Sprint 2 attaches HadrianVisuals / articulation when missile.definition.jsonKey == VanguardKeys.Hadrian.
        _ = missile;
    }

    internal static bool InitLander(Missile missile, Unit target, GlobalPosition launchPos, UnityEngine.Vector3 bearing, GlobalPosition? landingZone)
    {
        // Phase 0 stub: Sprint 2 handles VG_Hadrian (returns true); VG_Hamilcar falls through (returns false).
        _ = missile; _ = target; _ = launchPos; _ = bearing; _ = landingZone;
        return false;
    }

    internal static bool TickLander(Missile missile)
    {
        // Phase 0 stub: Sprint 2 ticks VG_Hadrian (returns true); VG_Hamilcar falls through (returns false).
        _ = missile;
        return false;
    }

    internal static bool SlowCheckLander(Missile missile)
    {
        // Phase 0 stub: Sprint 2 handles VG_Hadrian SlowChecks (returns true); VG_Hamilcar falls through (returns false).
        _ = missile;
        return false;
    }

    internal static bool OwnsGroundContact(Missile missile)
    {
        // Phase 0 stub: Sprint 2 returns true during VG_Hadrian final/flare/slide/unload phases.
        _ = missile;
        return false;
    }

    internal static bool Blocks(HardpointSet set, Loadout loadout)
    {
        // Phase 0 stub: Sprint 2 enforces any Hadrian twin-rack hardpoint clearance rules here.
        _ = set;
        _ = loadout;
        return false;
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        // Phase 0 stub: Sprint 2 applies icons, descriptions, and prices for Hadrian, Fenrir, and FenrirAT.
        _ = encyclopedia;
        _ = allWeaponInfos;
    }
}
