using System;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.World.Domain;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.World.Patches;

/// <summary>
/// Zero-allocation fixed ring buffer of recent water-impact events (ordnance detonations and disintegrating parts hitting
/// ocean or inland lakes), consumed by SeaSpray plumes, CanopyWaterController splash impulses, and OceanFoamField blooms.
/// </summary>
internal static class WaterSplashRing
{
    internal const int Capacity = 16;
    private const float MaxAgeSeconds = 2.0f;

    internal struct SplashEvent
    {
        public GlobalPosition GlobalPos;
        public float YieldOrScale;
        public float TimeSeconds;
        public bool FoamConsumed;
        public bool SprayConsumed;
        public bool CanopyConsumed;
    }

    private static readonly SplashEvent[] events = new SplashEvent[Capacity];
    private static int head;
    private static int count;

    internal static void Record(Vector3 localWaterPos, float yieldOrScale)
    {
        if (Application.isBatchMode) return;
        float scale = Mathf.Clamp(yieldOrScale, 1f, 50000f);
        events[head] = new SplashEvent
        {
            GlobalPos = localWaterPos.ToGlobalPosition(),
            YieldOrScale = scale,
            TimeSeconds = Time.unscaledTime,
            FoamConsumed = false,
            SprayConsumed = false,
            CanopyConsumed = false,
        };
        head = (head + 1) % Capacity;
        if (count < Capacity) count++;
    }

    /// <summary>Drains unconsumed splashes into an action for spray emission or ocean foam blooms.</summary>
    internal static int ConsumeForSpray(Vector3[] localPositions, float[] scales, int maxOut)
    {
        if (count == 0 || localPositions == null || scales == null || maxOut <= 0) return 0;
        float now = Time.unscaledTime;
        int written = 0;
        for (int i = 0; i < count && written < maxOut; i++)
        {
            ref SplashEvent ev = ref events[i];
            if (ev.SprayConsumed || now - ev.TimeSeconds > MaxAgeSeconds) continue;
            ev.SprayConsumed = true;
            localPositions[written] = ev.GlobalPos.ToLocalPosition();
            scales[written] = ev.YieldOrScale;
            written++;
        }
        return written;
    }

    internal static int ConsumeForFoam(Vector3[] globalXZScale, int maxOut)
    {
        if (count == 0 || globalXZScale == null || maxOut <= 0) return 0;
        float now = Time.unscaledTime;
        int written = 0;
        for (int i = 0; i < count && written < maxOut; i++)
        {
            ref SplashEvent ev = ref events[i];
            if (ev.FoamConsumed || now - ev.TimeSeconds > MaxAgeSeconds) continue;
            ev.FoamConsumed = true;
            globalXZScale[written] = new Vector3(ev.GlobalPos.x, ev.GlobalPos.z, ev.YieldOrScale);
            written++;
        }
        return written;
    }

    /// <summary>Consumes any new water splashes near the cockpit and returns the peak canopy impulse in [0, 1].</summary>
    internal static float ConsumeCanopyImpulse(Vector3 cockpitLocalPos, float cockpitHeightAboveWaterM)
    {
        if (count == 0) return 0f;
        float now = Time.unscaledTime;
        float peak = 0f;
        for (int i = 0; i < count; i++)
        {
            ref SplashEvent ev = ref events[i];
            if (ev.CanopyConsumed || now - ev.TimeSeconds > MaxAgeSeconds) continue;
            Vector3 splashLocal = ev.GlobalPos.ToLocalPosition();
            float dx = cockpitLocalPos.x - splashLocal.x;
            float dz = cockpitLocalPos.z - splashLocal.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float impulse = WaterSplashMath.ImpactSplashImpulse(dist, ev.YieldOrScale, cockpitHeightAboveWaterM);
            ev.CanopyConsumed = true;
            if (impulse > peak) peak = impulse;
        }
        return peak;
    }

    internal static void Clear()
    {
        Array.Clear(events, 0, events.Length);
        head = 0;
        count = 0;
    }
}

/// <summary>Records ordnance water detonations into <see cref="WaterSplashRing"/> (cold path: fires only on detonation).</summary>
[HarmonyPatch(typeof(Missile.Warhead), nameof(Missile.Warhead.Detonate))]
internal static class MissileWaterSplashPatch
{
    private static void Prefix(bool ___detonated, bool armed, out bool __state) =>
        __state = !___detonated && armed;

    private static void Postfix(bool __state, Vector3 position, float blastYield, bool hitTerrain)
    {
        if (!__state || Application.isBatchMode) return;
        try
        {
            float reach = Mathf.Pow(Mathf.Max(blastYield, 1f), 0.3333f) * 2.2f;
            float height = WaterManager.GetHeightAboveWater(position, reach + 4f);
            if (height < reach && (!hitTerrain || height < 2.5f))
            {
                Vector3 onWater = WaterManager.GetPositionOnWater(position);
                WaterSplashRing.Record(onWater, Mathf.Max(blastYield, 12f));
            }
        }
        catch (Exception ex) { PatchGuard.Report("World.MissileWaterSplash", ex); }
    }
}

/// <summary>Records aircraft/unit parts disintegrating in water into <see cref="WaterSplashRing"/> (cold path).</summary>
[HarmonyPatch(typeof(UnitPart), nameof(UnitPart.SpawnFragments))]
internal static class UnitPartWaterSplashPatch
{
    private static void Prefix(bool ___fragmented, out bool __state) => __state = !___fragmented;

    private static void Postfix(UnitPart __instance, bool __state)
    {
        if (!__state || Application.isBatchMode || __instance == null || __instance.xform == null) return;
        try
        {
            Vector3 pos = __instance.xform.position;
            if (!WaterManager.IsUnderWater(pos)) return;
            Vector3 onWater = WaterManager.GetPositionOnWater(pos);
            float scale = Mathf.Clamp(__instance.mass * 0.12f, 8f, 350f);
            WaterSplashRing.Record(onWater, scale);
        }
        catch (Exception ex) { PatchGuard.Report("World.UnitPartWaterSplash", ex); }
    }
}
