using System.Collections.Generic;
using System.Reflection;
using System;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using Mirage;
using NuclearOption.Effects;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons))]
internal static class Sa74SavedLoadoutPatch
{
    private static void Prefix(Aircraft ___aircraft)
    {
        try
        {
            if (MissionProfile.AllowsModule("vanguard")) Sa74Store.Sanitize(___aircraft);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74SavedLoadoutPatch), ex); }
    }
}
[HarmonyPatch(typeof(Missile), nameof(Missile.Detonate))]
internal static class Sa74DetonatePatch
{
    private static void Prefix(Missile __instance)
    {
        try
        {
            if (__instance != null && Sa74Store.Is(__instance) && __instance.TryGetComponent(out Sa74Flight flight)) flight.Impact(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74DetonatePatch), ex); }
    }
}
[HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnMissile), new[] { typeof(GameObject), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Unit), typeof(Unit) })]
internal static class Sa74ReleasedPatch
{
    private static void Postfix(Missile __result)
    {
        try
        {
            if (Sa74Store.Is(__result) && GameAccess.IsServer()) Sa74Net.Released();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74ReleasedPatch), ex); }
    }
}
[HarmonyPatch]
internal static class Sa74DetonationReplayPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Missile __instance)
    {
        try
        {
            if (__instance == null || !Sa74Store.Is(__instance)) return true;
            foreach (Renderer renderer in __instance.GetComponentsInChildren<Renderer>()) renderer.enabled = false;
            foreach (Collider collider in __instance.GetComponentsInChildren<Collider>()) collider.enabled = false;
            if (__instance.rb != null) __instance.rb.isKinematic = true;
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74DetonationReplayPatch), ex); return true; }
    }
}

/// <summary>
/// Makes the SA-74N shock wave cover the whole map: widens the search for things to hit when the blast starts, then
/// restores the real yield and the shock front's starting radius.
/// </summary>
[HarmonyPatch(typeof(Shockwave), "Start")]
internal static class Sa74BlastTargetsPatch
{
    private static Collider[] blastOverlapScratch = new Collider[2048];
    private sealed class StartState { internal Collider[] Buffer; internal float Yield, Power, Radius; }
    private static void Prefix(Shockwave __instance, ref Collider[] ___colliderBuffer, ref float ___yieldKilotons, ref StartState __state)
    {
        try
        {
            if (Sa74BlastTag.ActiveCount == 0 || __instance == null || __instance.GetComponentInParent<Sa74BlastTag>() == null) return;
            float radius = Sa74Fallout.ShockRadius;
            __state = new StartState { Buffer = ___colliderBuffer, Yield = ___yieldKilotons,
                Power = Mathf.Pow(___yieldKilotons * 1e6f, .3333f), Radius = radius };
            ___yieldKilotons = Sa74BlastShape.InitializationYield(radius);

            Vector3 origin = __instance.transform.position;
            int count = Physics.OverlapSphereNonAlloc(origin, radius * 2f, blastOverlapScratch);
            while (count == blastOverlapScratch.Length && blastOverlapScratch.Length < 65536)
            {
                blastOverlapScratch = new Collider[blastOverlapScratch.Length * 2];
                count = Physics.OverlapSphereNonAlloc(origin, radius * 2f, blastOverlapScratch);
            }
            if (count > __state.Buffer.Length)
            {
                var expanded = new Collider[count];
                Array.Copy(blastOverlapScratch, expanded, count);
                ___colliderBuffer = expanded;
            }
            Array.Clear(blastOverlapScratch, 0, count);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74BlastTargetsPatch), ex); }
    }
    private static void Postfix(StartState __state, ref float ___yieldKilotons, ref float ___blastPower,
        ref float ___blastRadius, ref float ___blastPropagation)
    {
        try
        {
            if (__state == null) return;

            ___yieldKilotons = __state.Yield; ___blastPower = __state.Power;
            ___blastRadius = __state.Radius; ___blastPropagation = Sa74BlastShape.InitialRadius;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74BlastTargetsPatch), ex); }
    }
    private static Exception Finalizer(Shockwave __instance, Exception __exception, StartState __state)
    {
        if (__state != null)
        {
            Shockwave.colliderBuffer = __state.Buffer;
            __instance.yieldKilotons = __state.Yield;
            if (__exception != null) __instance.enabled = false;
        }
        return __exception;
    }
}

[HarmonyPatch(typeof(Shockwave), "Update")]
internal static class Sa74PressureTimingPatch
{
    private static void Prefix(Shockwave __instance, float ___yieldKilotons, float ___blastTime, ref float ___blastPropagation)
    {
        try
        {
            if (Sa74BlastTag.ActiveCount == 0 || __instance == null || __instance.GetComponentInParent<Sa74BlastTag>() == null) return;

            float yieldKt = ___yieldKilotons > 0f ? ___yieldKilotons : Sa74BlastShape.DefaultYieldKt;
            ___blastPropagation = Sa74BlastShape.FrontRadius(___blastTime + Time.deltaTime, yieldKt, float.MaxValue) - 340f * Time.deltaTime;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74PressureTimingPatch), ex); }
    }
}

[HarmonyPatch(typeof(LevelInfo), "UpdateVisuals")]
internal static class Sa74WinterPatch
{
    private static void Prefix(LevelInfo __instance)
    {
        try
        {
            if (__instance != null && MissionProfile.AllowsModule("vanguard")) Sa74Fallout.Winter(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74WinterPatch), ex); }
    }
}

[HarmonyPatch(typeof(Lightning), "Update")]
internal static class Sa74LightningPatch
{
    private static bool Prefix(Light ___flashLight)
    {
        try
        {
            if (!NuclearAftermath.Active) return true;
            if (___flashLight != null && ___flashLight.enabled) ___flashLight.enabled = false;
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74LightningPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(ExplosionAudio), "Start")]
internal static class Sa74NativeBlastAudioPatch
{
    private static bool Prefix(ExplosionAudio __instance, ExplosionAudio.ExplosionSound[] ___explosionSounds)
    {
        try
        {
            if (Sa74BlastTag.ActiveCount == 0 || __instance == null || !Sa74BlastAudio.OwnsNativeAudio || __instance.GetComponentInParent<Sa74BlastTag>() == null) return true;
            Sa74BlastAudio.OfferNativeClips(___explosionSounds);
            foreach (AudioSource source in __instance.GetComponentsInChildren<AudioSource>(true)) { source.Stop(); source.enabled = false; }
            UnityEngine.Object.Destroy(__instance);
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74NativeBlastAudioPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(Building), "OnStartServer")]
internal static class Sa74BuildingRegistrationPatch
{
    private static void Postfix(Building __instance)
    {
        try
        {
            if (__instance != null && MissionProfile.AllowsModule("vanguard")) Sa74Destruction.Register(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74BuildingRegistrationPatch), ex); }
    }
}

[HarmonyPatch(typeof(MapBuilding), "AssignBuildingSet")]
internal static class Sa74MapBuildingRegistrationPatch
{
    private static void Postfix(MapBuilding __instance, MapBuildingSet buildingSet, int index)
    {
        try
        {
            if (__instance != null && MissionProfile.AllowsModule("vanguard")) Sa74Destruction.Register(__instance, buildingSet, index);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sa74MapBuildingRegistrationPatch), ex); }
    }
}
