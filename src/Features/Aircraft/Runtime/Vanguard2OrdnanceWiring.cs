using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Sprint 2 wiring facade exclusively owned by @watchtower-new (Watchtower II, Hailstorm, Wasp, Hornet, Crockett, Tecton,
// Albatross, Veil, Tempest, Viper, Skyweb). Hooked once in Phase 0 so @watchtower-new never edits shared hub files.
internal static class Vanguard2OrdnanceWiring
{
    // Flip to true in Sprint 2 when Watchtower2Runtime replaces legacy passive WatchtowerPod + HiddenPodRegisterPatch.
    internal static bool ReplaceLegacyWatchtower => false;

    internal static Type[] PatchTypes => Array.Empty<Type>();

    internal static void RegisterStores(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 registers Watchtower II + all ordnance/utility/wildcard stores in deterministic order:
        // Watchtower2 -> Wasp -> Hornet -> Hailstorm -> Crockett -> Tecton -> DropTank -> Veil -> Tempest -> Viper -> Skyweb.
        _ = ctx;
    }

    internal static void RegisterNet(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 registers WatchtowerNet, VeilNet, TempestNet, TectonNet (v1) + ClientAuthenticated here.
        _ = ctx;
    }

    internal static void OnTeardown(ModuleContext ctx)
    {
        // Phase 0 stub: Sprint 2 clears Watchtower channels, VeilCloudRegistry, and net subscriptions here.
        _ = ctx;
    }

    internal static void EnsurePrefabs(bool byGame)
    {
        // Phase 0 stub: Sprint 2 ensures Mirage registration for Wasp, Hornet, Crockett, Tecton, DropTank, Veil, Tempest, Skyweb.
        _ = byGame;
    }

    internal static void AttachMissile(Missile missile)
    {
        // Phase 0 stub: Sprint 2 attaches Tecton / Veil / Tempest / Skyweb / Wasp / Crockett runtime components here.
        _ = missile;
    }

    internal static void InitRole(Missile missile, VanguardRole role, Unit target, GlobalPosition aimpoint, GlobalPosition launchPos, UnityEngine.Vector3 bearing)
    {
        // Phase 0 stub: Sprint 2 initializes Penetrator / Obscurant / Thermobaric / AirMine role flights here.
        _ = missile; _ = role; _ = target; _ = aimpoint; _ = launchPos; _ = bearing;
    }

    internal static void TickRole(Missile missile, VanguardRole role)
    {
        // Phase 0 stub: Sprint 2 ticks Penetrator / Obscurant / Thermobaric / AirMine role flights here.
        _ = missile; _ = role;
    }

    internal static void SlowCheckRole(Missile missile, VanguardRole role)
    {
        // Phase 0 stub: Sprint 2 runs Penetrator / Obscurant / Thermobaric / AirMine SlowChecks here.
        _ = missile; _ = role;
    }

    internal static bool OwnsCollision(Missile missile)
    {
        // Phase 0 stub: Sprint 2 returns true while GBU-88 Tecton owns its 14 m terrain+armor burrowing phase.
        _ = missile;
        return false;
    }

    internal static bool Blocks(HardpointSet set, Loadout loadout)
    {
        // Phase 0 stub: Sprint 2 enforces any pod/rack partner blocking rules here.
        _ = set;
        _ = loadout;
        return false;
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        // Phase 0 stub: Sprint 2 applies icons, descriptions, and prices for Watchtower II + all new ordnance/utilities/wildcards.
        _ = encyclopedia;
        _ = allWeaponInfos;
    }
}
