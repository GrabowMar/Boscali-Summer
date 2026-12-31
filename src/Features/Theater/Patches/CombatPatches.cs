using System;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace BoscaliSummer.Features.Theater.Patches;

internal static class CombatScope
{
    [ThreadStatic] internal static TargetDetector Detecting;

    [ThreadStatic] internal static bool FogBypass;
}

[HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
internal static class CombatDetectScopePatch
{
    internal readonly struct ScopeState
    {
        public readonly bool Active;
        public readonly TargetDetector Previous;

        public ScopeState(bool active, TargetDetector previous)
        {
            Active = active;
            Previous = previous;
        }
    }

    private static void Prefix(TargetDetector __instance, out ScopeState __state)
    {
        CombatAdjustService s = CombatAdjustService.Active;
        if (s == null || !s.LinkOn || !UnitLobotomyRuntime.IsServerCached)
        {
            __state = default;
            return;
        }
        __state = new ScopeState(true, CombatScope.Detecting);
        CombatScope.Detecting = __instance;
    }

    private static Exception Finalizer(Exception __exception, ScopeState __state)
    {
        if (__state.Active)
            CombatScope.Detecting = __state.Previous;
        return __exception;
    }
}

[HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.RpcUpdateTrackingInfo))]
internal static class CombatShareGatePatch
{
    private static bool Prefix(FactionHQ __instance, PersistentID id)
    {
        // FactionHqTrackingDedupPatch runs once at Priority.High before this Prefix (eliminates double dedup/IsServer).
        TargetDetector detector = CombatScope.Detecting;
        if (detector == null) return true;
        CombatAdjustService s = CombatAdjustService.Active;
        if (s == null || !s.LinkOn) return true;
        try { return s.LinkShares(detector, id); }
        catch (Exception e) { PatchGuard.Report("CombatAdjust.ShareGate", e); return true; }
    }
}

[HarmonyPatch(typeof(TrackingInfo), nameof(TrackingInfo.GetPosition))]
internal static class CombatFogPatch
{
    private static void Postfix(TrackingInfo __instance, ref GlobalPosition __result)
    {
        if (!CombatAdjustService.AnyFog || CombatScope.FogBypass) return;
        CombatAdjustService s = CombatAdjustService.Active;
        if (s == null) return;
        try { __result += s.FogOffset(__instance); }
        catch (Exception e) { PatchGuard.Report("CombatAdjust.Fog", e); }
    }
}

[HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.IsTargetPositionAccurate))]
internal static class CombatAccuracyScopePatch
{
    private static void Prefix(out (bool active, bool prev) __state)
    {
        if (!CombatAdjustService.AnyFog) { __state = default; return; }
        __state = (true, CombatScope.FogBypass);
        CombatScope.FogBypass = true;
    }

    private static Exception Finalizer(Exception __exception, (bool active, bool prev) __state)
    {
        if (__state.active) CombatScope.FogBypass = __state.prev;
        return __exception;
    }
}

[HarmonyPatch(typeof(Missile), "StartMissile")]
internal static class CombatMissileStartPatch
{
    private static bool Prepare() => GameRefs.NativeCore.MissileStartMissile != null;

    private static void Postfix(Missile __instance)
    {
        try { if (CombatAdjustService.Active != null) CombatAdjustService.Active.OnMissileStart(__instance); }
        catch (Exception e) { PatchGuard.Report("CombatAdjust.MissileStart", e); }
    }
}

[HarmonyPatch]
internal static class CombatMissileLocalStartPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileLocalStart;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Missile __instance)
    {
        try { if (CombatAdjustService.Active != null) CombatAdjustService.Active.OnLocalStart(__instance); }
        catch (Exception e) { PatchGuard.Report("CombatAdjust.LocalStart", e); }
    }
}

[HarmonyPatch(typeof(Missile), nameof(Missile.SetProxyFuse))]
internal static class CombatProxyFusePatch
{
    private static bool Prefix(Missile __instance, Transform targetTransform)
    {
        if (targetTransform == null) return true;
        CombatAdjustService s = CombatAdjustService.Active;
        return s == null || !s.IsDud(__instance);
    }
}

[HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
internal static class CombatAimPatch
{
    private static void Prefix(Missile __instance, ref GlobalPosition aimPoint)
    {
        CombatAdjustService s = CombatAdjustService.Active;
        if (s != null && s.TryAimOffset(__instance, out Vector3 offset)) aimPoint += offset;
    }
}

// VisualCheck queues its requests itself (DetectorManager.RequestLoSCheck has no callers): drop the smoked ones after it.
[HarmonyPatch]
internal static class CombatSmokeLosPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.TargetDetectorVisualCheck;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(out int __state)
    {
        __state = int.MaxValue;
        CombatAdjustService s = CombatAdjustService.Active;
        if (s == null || !s.SmokeOn || !s.AnySmoke) return;
        try { __state = DetectorManager.GetLoSRequests().Count; }
        catch (Exception e) { PatchGuard.Report("CombatAdjust.SmokeLoS", e); }
    }

    private static void Postfix(int __state)
    {
        if (__state == int.MaxValue) return;
        CombatAdjustService s = CombatAdjustService.Active;
        if (s == null) return;
        try
        {
            List<DetectionRequest> requests = DetectorManager.GetLoSRequests();
            for (int i = requests.Count - 1; i >= __state; i--)
                if (s.SmokeBlocksSight(requests[i].Detector, requests[i].target)) requests.RemoveAt(i);
        }
        catch (Exception e) { PatchGuard.Report("CombatAdjust.SmokeLoS", e); }
    }
}

/// <summary>Changes the game's missile collision code so that a missile hitting water has its velocity zeroed only when its body is not kinematic.</summary>
[HarmonyPatch(typeof(Missile), "DetectCollisions")]
internal static class MissileWaterImpactPatch
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        MethodInfo detonate = GameRefs.NativeCore.MissileDetonate;
        MethodInfo up = GameRefs.TheaterAndAiRefs.Vector3UpGetter;
        MethodInfo body = GameRefs.TheaterAndAiRefs.UnitRbGetter;
        MethodInfo zero = GameRefs.TheaterAndAiRefs.Vector3ZeroGetter;
        MethodInfo velocity = GameRefs.TheaterAndAiRefs.RigidbodyVelocitySetter;
        int matches = 0, at = -1;
        if (detonate != null && up != null && body != null && zero != null && velocity != null)
            for (int i = 8; i < codes.Count; i++)
                if (codes[i - 8].opcode == OpCodes.Ldarg_0 && codes[i - 7].Calls(up) &&
                    codes[i - 6].opcode == OpCodes.Ldc_I4_0 && codes[i - 5].opcode == OpCodes.Ldc_I4_0 &&
                    codes[i - 4].Calls(detonate) && codes[i - 3].opcode == OpCodes.Ldarg_0 &&
                    codes[i - 2].Calls(body) && codes[i - 1].Calls(zero) && codes[i].Calls(velocity))
                { matches++; at = i; }
        if (matches != 1)
        {
            Plugin.Logger?.LogWarning("[CombatAdjust] Missile water velocity guard not installed: expected one native call pattern, found " + matches + ".");
            return codes;
        }

        codes[at].opcode = OpCodes.Call;
        codes[at].operand = ((Action<Rigidbody, Vector3>)SetWaterVelocity).Method;
        return codes;
    }

    private static void SetWaterVelocity(Rigidbody body, Vector3 velocity)
    {
        if (body != null && !body.isKinematic) body.linearVelocity = velocity;
    }
}
