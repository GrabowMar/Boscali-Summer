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
        AccessTools.FirstMethod(type, method => method.Name.StartsWith(prefix, StringComparison.Ordinal));

    internal static MethodBase KillMessage() => Find(typeof(MessageManager), "UserCode_RpcKillMessage_");
}

[HarmonyPatch]
internal static class MapLoadPatch
{
    internal static event Action<MapLoader> BeforeLoad;
    internal static Func<UniTask<MapLoader.LoadResult>, UniTask<MapLoader.LoadResult>> WrapResult;

    private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(
        typeof(MapLoader), "Load", new[] { typeof(MapKey), typeof(IProgress<float>), typeof(LoadingFade?) });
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

    private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(Unit), "ReportKilled", Type.EmptyTypes);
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
    private static readonly Type Motor = AccessTools.Inner(typeof(Missile), "Motor");
    private static readonly AccessTools.FieldRef<object, ParticleSystem[]> Particles = Reflect.FieldRef<ParticleSystem[]>(Motor, "particleSystems");
    private static readonly AccessTools.FieldRef<object, TrailEmitter[]> Trails = Reflect.FieldRef<TrailEmitter[]>(Motor, "trailEmitters");
    private static readonly AccessTools.FieldRef<object, AudioSource[]> Audio = Reflect.FieldRef<AudioSource[]>(Motor, "audioSources");

    private static bool Prepare() => Motor != null && Particles != null && Trails != null && Audio != null;

    private static MethodBase TargetMethod() => AccessTools.Method(Motor, "Burnout");

    private static void Prefix(object __instance)
    {
        Clean(ref Particles(__instance));
        Clean(ref Trails(__instance));
        Clean(ref Audio(__instance));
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
