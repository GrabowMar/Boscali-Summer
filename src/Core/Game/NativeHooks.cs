using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using BoscaliSummer.Core.Diagnostics;
using HarmonyLib;
using NuclearOption.SceneLoading;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static class NativeRpc
{

    internal static MethodBase KillMessage() => GameRefs.NativeCore.MessageManagerRpcKillMessage;
}

[HarmonyPatch]
internal static class MapLoadPatch
{
    internal static event Action<MapLoader> BeforeLoad;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapLoaderLoad;
    private static bool Prepare() =>
        TargetMethod() is MethodInfo method && method.ReturnType == typeof(UniTask<MapLoader.LoadResult>);

    private static void Prefix(MapLoader __instance) => BeforeLoad?.Invoke(__instance);
}

[HarmonyPatch]
internal static class UnitReportKilledPatch
{
    private static readonly List<Action<Unit>> afterReportList = new List<Action<Unit>>();
    private static Action<Unit>[] afterReportSnapshot = Array.Empty<Action<Unit>>();

    internal static event Action<Unit> AfterReport
    {
        add
        {
            if (value == null) return;
            lock (afterReportList)
            {
                afterReportList.Add(value);
                afterReportSnapshot = afterReportList.ToArray();
            }
        }
        remove
        {
            if (value == null) return;
            lock (afterReportList)
            {
                if (afterReportList.Remove(value))
                    afterReportSnapshot = afterReportList.Count == 0 ? Array.Empty<Action<Unit>>() : afterReportList.ToArray();
            }
        }
    }

    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitReportKilled;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Unit __instance)
    {
        Action<Unit>[] listeners = afterReportSnapshot;
        if (listeners.Length == 0) return;
        // One listener's fault must not cost the others the kill, or the game the rest of its own handling.
        for (int i = 0; i < listeners.Length; i++)
        {
            try { listeners[i](__instance); }
            catch (Exception e) { PatchGuard.Report("Core.UnitReportKilled", e); }
        }
    }
}

[HarmonyPatch(typeof(ThreatItem), nameof(ThreatItem.FoundIcon))]
internal static class ThreatItemNoAircraftPatch
{
    private static bool Prefix(ref bool __result)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && hud.aircraft != null) return true;
        __result = false;
        return false;
    }
}

/// <summary>
/// Stops errors when a missile motor burns out after its smoke, trail or sound objects were destroyed, by dropping the dead
/// ones before the game's Burnout runs.
/// </summary>
[HarmonyPatch]
internal static class MissileMotorGuardPatch
{
    private static bool Prepare() =>
        GameRefs.NativeCore.MissileMotorType != null
        && GameRefs.NativeCore.MissileMotorParticleSystems != null
        && GameRefs.NativeCore.MissileMotorTrailEmitters != null
        && GameRefs.NativeCore.MissileMotorAudioSources != null;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileMotorBurnout;

    private static void Prefix(object __instance)
    {
        Clean(ref GameRefs.NativeCore.MissileMotorParticleSystems(__instance));
        Clean(ref GameRefs.NativeCore.MissileMotorTrailEmitters(__instance));
        Clean(ref GameRefs.NativeCore.MissileMotorAudioSources(__instance));
    }

    private static Exception Finalizer(Exception __exception) =>
        __exception is NullReferenceException ? null : __exception;

    private static void Clean<T>(ref T[] items) where T : UnityEngine.Object
    {
        if (items == null) return;
        int valid = 0;
        for (int i = 0; i < items.Length; i++)
            if (items[i] != null) valid++;
        if (valid == items.Length) return;
        if (valid == 0) { items = Array.Empty<T>(); return; }
        var kept = new T[valid];
        for (int i = 0, w = 0; i < items.Length; i++)
            if (items[i] != null) kept[w++] = items[i];
        items = kept;
    }
}

[HarmonyPatch]
internal static class AutopilotAutoAimGuardPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AutopilotPlaneAutoAim;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AutopilotPlane __instance)
    {
        if (__instance == null) return false;
        Aircraft aircraft = __instance.aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.rb == null ||
            aircraft.cockpit == null || aircraft.cockpit.xform == null)
            return false;

        WeaponManager wm = aircraft.weaponManager;
        if (wm != null && wm.currentWeaponStation != null && wm.currentWeaponStation.WeaponInfo == null)
            wm.currentWeaponStation = null;
        return true;
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, AutopilotPlane __instance)
    {
        if (__exception == null) return null;
        string ac = __instance != null && __instance.aircraft != null && __instance.aircraft.definition != null
            ? __instance.aircraft.definition.jsonKey
            : "unknown";
        ModLog.WarnOnce("Core.AutopilotAutoAim." + ac, __exception);
        return null;
    }
}
