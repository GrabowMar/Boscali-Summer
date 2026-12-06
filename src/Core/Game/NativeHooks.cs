using System;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.SceneLoading;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static class NativeRpc
{
    internal static MethodBase Find(Type type, string prefix) =>
        GameRefs.FindMethodByPrefix(type, prefix);

    internal static MethodBase KillMessage() => GameRefs.NativeCore.MessageManagerRpcKillMessage;
}

[HarmonyPatch]
internal static class MapLoadPatch
{
    internal static event Action<MapLoader> BeforeLoad;
    internal static Func<UniTask<MapLoader.LoadResult>, UniTask<MapLoader.LoadResult>> WrapResult;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapLoaderLoad;
    private static bool Prepare() =>
        TargetMethod() is MethodInfo method && method.ReturnType == typeof(UniTask<MapLoader.LoadResult>);

    private static void Prefix(MapLoader __instance) => BeforeLoad?.Invoke(__instance);

    private static void Postfix(ref UniTask<MapLoader.LoadResult> __result)
    {
        if (WrapResult != null) __result = WrapResult(__result);
    }
}

[HarmonyPatch]
internal static class UnitReportKilledPatch
{
    internal static event Action<Unit> AfterReport;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitReportKilled;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Unit __instance) => AfterReport?.Invoke(__instance);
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
