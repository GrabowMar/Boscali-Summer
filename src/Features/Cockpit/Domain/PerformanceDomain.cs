using System;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal static class ClientTuningMath
{
    public const float LodBiasCap = 1.0f;
    public const float ShadowDistanceCapMeters = 1000f;

    public const float RenderScaleCap = 0.8f;
    public const float RenderScaleMin = 0.5f;

    public const float ReducedMeters = 2500f;
    public const float FarMeters = 7500f;
    public const float SleepMeters = 15000f;

    public const float UnitSleepMeters = 8000f;
    public const float UnitWakeMeters = 7300f;

    public static float TracerKeep(float distanceSq, bool tracer)
    {
        if (distanceSq >= SleepMeters * SleepMeters) return 0f;
        if (distanceSq >= FarMeters * FarMeters) return tracer ? 0.5f : 0.1f;
        if (distanceSq >= ReducedMeters * ReducedMeters) return tracer ? 1f : 0.5f;
        return 1f;
    }

    public static bool ShouldSleep(float distanceSq, bool sleeping)
    {
        float edge = sleeping ? UnitWakeMeters : UnitSleepMeters;
        return distanceSq >= edge * edge;
    }

    public static float PlanLodBias(float current, bool enabled)
    {
        if (!enabled) return current;
        return current <= 0f ? current : Math.Min(current, LodBiasCap);
    }

    public static float PlanShadowDistance(float current, bool enabled, float cap = ShadowDistanceCapMeters)
    {
        if (!enabled || current <= 0f || current <= cap) return current;
        return cap;
    }

    public static float ClampRenderScale(float cap) =>
        float.IsNaN(cap) ? RenderScaleCap : Math.Max(RenderScaleMin, Math.Min(1f, cap));

    public static float PlanRenderScale(float current, bool enabled, float cap = RenderScaleCap)
    {
        cap = ClampRenderScale(cap);
        if (!enabled || current <= 0f || current <= cap) return current;
        return cap;
    }

    public static float RestoreLodBias(float original, float current) =>
        current == PlanLodBias(original, true) ? original : current;

    public static float RestoreShadowDistance(float original, float current, float cap = ShadowDistanceCapMeters) =>
        current == PlanShadowDistance(original, true, cap) ? original : current;

    public static float RestoreRenderScale(float original, float current, float cap = RenderScaleCap) =>
        current == PlanRenderScale(original, true, cap) ? original : current;
}

/// <summary>
/// Watches average frame time in flight and decides when low FPS has lasted long enough to turn the mod's own effects down,
/// and when to restore them.
/// </summary>
internal sealed class FrameBudgetPolicy
{
    private const float WarmupSeconds = 4f;
    private const float WindowSeconds = 4f;
    private const float MaxSampleSeconds = 0.25f;
    private const float SlowMs = 40f;
    private const float FastMs = 25f;

    private float warmup;
    private float elapsed;
    private int frames;
    private int slowWindows;
    private int fastWindows;

    public bool Reduced { get; private set; }
    public float LastAverageMs { get; private set; }

    public FrameBudgetPolicy() => Reset();

    public void Reset()
    {
        Reduced = false;
        LastAverageMs = 0f;
        warmup = WarmupSeconds;
        elapsed = 0f;
        frames = 0;
        slowWindows = 0;
        fastWindows = 0;
    }

    public void Observe(float frameSeconds, bool active)
    {
        if (!active)
        {
            warmup = WarmupSeconds;
            elapsed = 0f;
            frames = 0;
            slowWindows = fastWindows = 0;
            return;
        }
        if (!(frameSeconds > 0f && frameSeconds <= MaxSampleSeconds)) return;
        if (warmup > 0f)
        {
            warmup -= frameSeconds;
            return;
        }

        elapsed += frameSeconds;
        frames++;
        if (elapsed < WindowSeconds) return;

        LastAverageMs = elapsed * 1000f / frames;
        elapsed = 0f;
        frames = 0;
        if (LastAverageMs > SlowMs)
        {
            slowWindows++;
            fastWindows = 0;
            if (slowWindows >= 2) Reduced = true;
        }
        else if (LastAverageMs < FastMs)
        {
            fastWindows++;
            slowWindows = 0;
            if (fastWindows >= 3) Reduced = false;
        }
        else
        {
            slowWindows = 0;
            fastWindows = 0;
        }
    }
}
