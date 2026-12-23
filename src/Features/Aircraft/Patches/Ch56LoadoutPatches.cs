using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class Ch56AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Ch56Template.Is(ac)) return;
            Ch56Template.PrepareAeroPart(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56AeroInitializePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56SetComplexPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetComplexPhysics;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !Ch56Template.Is(__instance)) return;
            if (__instance.TryGetComponent(out Ch56CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56SetComplexPhysicsPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56SpawnWeaponsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSpawnWeapons;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !Ch56Template.Is(___aircraft)) return;
            if (___aircraft.TryGetComponent(out Ch56CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
            if (___aircraft.TryGetComponent(out Ch56PodController pods) && pods != null)
                pods.RefreshFromWeapons();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56SpawnWeaponsPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Ch56Domain.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Ch56Template.Is(ac))
                return true;
            if (ac.TryGetComponent(out Ch56LiverySwapper swapper) && swapper != null)
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Ch56LiveryPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Ch56StatusReportPatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayOnReportDamage;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance)
    {
        try
        {
            if (__instance != null && __instance.statusDisplays.Count == 0 && Ch56Template.Is(__instance.aircraft))
                __instance.DisplayDamage();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56StatusReportPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56RotorPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.RotorShaftRotorPhysics;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(RotorShaft __instance, out Ch56RotorMixToken __state)
    {
        __state = default;
        try
        {
            if (__instance == null || !Ch56Template.Is(__instance.aircraft)) return;
            if (__instance.aircraft.TryGetComponent(out TandemRotorMixer mixer) && mixer != null)
                __state = mixer.BeginRotorPhysicsStep(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56RotorPhysicsPatch) + ".Prefix", ex); }
    }

    [HarmonyPostfix]
    private static void Postfix(RotorShaft __instance, Ch56RotorMixToken __state)
    {
        try
        {
            // The game lets a stopped rotor creep just below zero; the far engine sound takes its pitch from rotor speed
            // and Unity then warns every physics step.
            if (__instance != null && __instance.angularSpeed < 0f && Ch56Template.Is(__instance.aircraft))
                __instance.angularSpeed = 0f;
            if (__state.Active && __state.Mixer != null)
                __state.Mixer.EndRotorPhysicsStep(__instance, in __state);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56RotorPhysicsPatch) + ".Postfix", ex); }
    }
}

[HarmonyPatch]
internal static class Ch56HardpointBlockedPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.HardpointSetBlockedByOtherHardpoint;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(HardpointSet __instance, Loadout loadout, ref bool __result)
    {
        if (__result || __instance == null || loadout == null || loadout.mounts == null || !MissionProfile.AllowsModule(Ch56Domain.Subsystem))
            return;
        try
        {
            int slotIndex = Ch56PodRules.SlotIndexFromSetName(__instance.name);
            if (slotIndex < Ch56Domain.StubInboardSlot) return;

            string s0 = loadout.mounts.Count > Ch56Domain.CargoBaySlot && loadout.mounts[Ch56Domain.CargoBaySlot].WeaponMount != null
                ? loadout.mounts[Ch56Domain.CargoBaySlot].WeaponMount.jsonKey
                : null;
            string s1 = loadout.mounts.Count > Ch56Domain.MissionPodSlot && loadout.mounts[Ch56Domain.MissionPodSlot].WeaponMount != null
                ? loadout.mounts[Ch56Domain.MissionPodSlot].WeaponMount.jsonKey
                : null;

            if (Ch56PodRules.BlocksHardpointSet(slotIndex, s0, s1))
                __result = true;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56HardpointBlockedPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56AiLoadoutPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSelectAiAircraftWeapons;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(WeaponManager __instance, Loadout __result)
    {
        if (__instance == null || __result == null || __result.mounts == null || !MissionProfile.AllowsModule(Ch56Domain.Subsystem))
            return;
        try
        {
            if (__instance.hardpointSets == null || __instance.hardpointSets.Length != Ch56Domain.HardpointSetCount)
                return;
            if (!Ch56PodRules.IsCh56HardpointSetName(__instance.hardpointSets[0].name))
                return;

            var keys = new string[Ch56Domain.HardpointSetCount];
            for (int i = 0; i < Ch56Domain.HardpointSetCount && i < __result.mounts.Count; i++)
            {
                WeaponMount m = __result.mounts[i].WeaponMount;
                keys[i] = m != null ? m.jsonKey : null;
            }
            List<int> invalid = Ch56PodRules.FindInvalidSlots(keys);
            for (int i = 0; i < invalid.Count; i++)
            {
                int slot = invalid[i];
                if (slot >= 0 && slot < __result.mounts.Count)
                    __result.mounts[slot] = Loadout.Mount.Empty;
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56AiLoadoutPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56PresetMenuPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LoadoutSelectorAssignAircraft;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(
        LoadoutSelector __instance,
        Aircraft ___aircraft,
        Transform ___backgroundTransform,
        List<WeaponSelector> ___weaponSelectors)
    {
        try
        {
            Ch56HangarPodStrip.AttachToLoadoutSelector(__instance, ___aircraft, ___backgroundTransform, ___weaponSelectors);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56PresetMenuPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56PresetDropdownPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponSelectorDropdownChanged;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(WeaponSelector __instance, Aircraft ___aircraft)
    {
        try
        {
            Ch56HangarPodStrip.OnWeaponDropdownChanged(__instance, ___aircraft);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56PresetDropdownPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56PhysicalRpmGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.PhysicalRpmGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(PhysicalRPMGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Ch56Template.Is(aircraft)) return;
            if (__instance.engineSources == null) __instance.engineSources = new List<IEngine>();
            if (__instance.rotorSources == null) __instance.rotorSources = new List<RotorShaft>();
            if (__instance.engineSources.Count > 0 && __instance.rotorSources.Count > 0) return;

            __instance.engineSources.Clear();
            __instance.rotorSources.Clear();
            // From aircraft.engines: a player's plane has its jointed parts, rotors included, outside the aircraft's own transform.
            foreach (IEngine engine in aircraft.engines)
            {
                if (engine is not RotorShaft shaft || shaft == null) continue;
                __instance.engineSources.Add(shaft);
                __instance.rotorSources.Add(shaft);
            }
            __instance.maxRpm = Ch56Domain.NominalRpm * 1.06f;
            __instance.rpmWarningThreshold = Ch56Domain.NominalRpm * 0.85f;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56PhysicalRpmGaugePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Ch56LegacyRpmGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.RpmGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(RPMGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Ch56Template.Is(aircraft)) return;
            if (__instance.sources == null) __instance.sources = new List<IEngine>();
            if (__instance.sources.Count > 0) return;

            foreach (IEngine engine in aircraft.engines)
            {
                if (engine is RotorShaft shaft && shaft != null) __instance.sources.Add(shaft);
            }
            __instance.maxRPM = Ch56Domain.NominalRpm * 1.06f;
            __instance.warningThreshold = Ch56Domain.NominalRpm * 0.85f;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56LegacyRpmGaugePatch), ex); }
    }
}

/// The donor's tactical screen looks its six engine gauges up among damageable parts, where the CH-56 has none of them.
/// The two turbines and two rotor shafts exist under the donor's names; the two tail fans do not.
[HarmonyPatch]
internal static class Ch56EngineTelemetryPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.EngineTelemetryStart;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(EngineTelemetry __instance)
    {
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (__instance == null || hud == null || !Ch56Template.Is(hud.aircraft)) return true;
            IEngine engine = Find(hud.aircraft.engineStates, __instance.engineName) ?? Find(hud.aircraft.engines, __instance.engineName);
            if (engine == null)
            {
                __instance.gameObject.SetActive(false);
                return false;
            }
            // The game's Start keeps an interface it finds already set, and subscribes only to one it looks up itself.
            __instance.engineInterface = engine;
            engine.OnEngineDisable += __instance.EngineTelemetry_OnEngineFailure;
            engine.OnEngineDamage += __instance.EngineTelemetry_OnEngineDamage;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Ch56EngineTelemetryPatch), ex); }
        return true;
    }

    private static IEngine Find(IEnumerable<IEngine> engines, string name)
    {
        foreach (IEngine engine in engines)
            if (engine is Component part && part != null && part.name == name) return engine;
        return null;
    }
}

[HarmonyPatch]
internal static class Ch56SwashRotorCheckCollisionsPatch
{
    private static readonly RaycastHit[] BladeHits = new RaycastHit[16];
    private static readonly int BladeLayerMask =
        ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.IgnoreCollisionsMask | (int)PhysicsLayers.MusicAreaMask);

    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.SwashRotorCheckCollisions;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(SwashRotor __instance, ref bool __result)
    {
        try
        {
            if (__instance == null || !Ch56Template.Is(__instance.aircraft)) return true;
            Transform span = __instance.span;
            if (span == null) { __result = false; return false; }

            Aircraft ac = __instance.aircraft;
            float len = __instance.length;
            if (len <= 0.05f) { __result = false; return false; }

            // Check water contact first (real water blade strike still triggers stock handling).
            if (Datum.WaterPlane().Raycast(new Ray(span.position, span.forward), out float enter) && enter > 0f && enter < len)
                return true;

            // Tandem Rotor_Fwd (+1.67 m, +6.20 m) sweeps over dorsal hull colliders; Physics.IgnoreCollision does not
            // filter Physics.Linecast, so ignore own-aircraft colliders here while preserving real terrain/obstacle strikes.
            int count = Physics.RaycastNonAlloc(span.position, span.forward, BladeHits, len, BladeLayerMask);
            for (int i = 0; i < count; i++)
            {
                Collider col = BladeHits[i].collider;
                if (col == null) continue;
                if (col.transform.IsChildOf(ac.transform)) continue;
                UnitPart up = col.GetComponentInParent<UnitPart>();
                if (up != null && up.parentUnit == ac) continue;
                return true;
            }

            __result = false;
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Ch56SwashRotorCheckCollisionsPatch), ex);
            return true;
        }
    }
}
