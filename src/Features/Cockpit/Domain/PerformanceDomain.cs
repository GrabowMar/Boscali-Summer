using System;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum UpscalerFilterCap { Auto = 0, Linear = 1, Fsr = 2, Stp = 3 }

internal enum ShadowCascadeCap { Game = 0, Two = 2, One = 1 }

internal enum FxQualityOverride { Game = 0, High = 1, Medium = 2, Low = 3 }

internal static class ClientTuningMath
{
    public const float LodBiasCap = 1.0f;
    public const float ShadowDistanceCapMeters = 1000f;
    public const int AdditionalLightShadowCap = 512;
    public const int AdditionalLightsCountCap = 4;
    public const int ParticleRaycastBudgetCap = 32;
    public const int BackgroundRenderFrameInterval = 6;
    public const ulong IncrementalGcSliceNs = 2_000_000UL;

    // Matches UnityEngine.Rendering.Universal.UpscalingFilterSelection integers in Unity 6.3.
    public const int UrpUpscalerAuto = 0;
    public const int UrpUpscalerLinear = 1;
    public const int UrpUpscalerFsr = 3;
    public const int UrpUpscalerStp = 4;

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

    public static float TracerKeep(float distanceSq, bool tracer, float thinStartMeters)
    {
        if (thinStartMeters <= 0f) return 1f;
        float farMeters = thinStartMeters * 2.5f;
        float cullMeters = thinStartMeters * 4.5f;
        if (distanceSq >= cullMeters * cullMeters) return 0f;
        if (distanceSq >= farMeters * farMeters) return tracer ? 0.45f : 0.10f;
        if (distanceSq >= thinStartMeters * thinStartMeters) return tracer ? 0.85f : 0.45f;
        return 1f;
    }

    public static bool ShouldSleep(float distanceSq, bool sleeping)
    {
        float edge = sleeping ? UnitWakeMeters : UnitSleepMeters;
        return distanceSq >= edge * edge;
    }

    public static bool ShouldSleep(float distanceSq, bool sleeping, float sleepMeters)
    {
        if (sleepMeters <= 0f) return false;
        float wakeMeters = Math.Max(1000f, sleepMeters * 0.91f);
        float edge = sleeping ? wakeMeters : sleepMeters;
        return distanceSq >= edge * edge;
    }

    public static float PlanLodBias(float current, bool enabled) => PlanLodBias(current, enabled, LodBiasCap);

    public static float PlanLodBias(float current, bool enabled, float cap)
    {
        if (!enabled || cap <= 0f) return current;
        return current <= 0f ? current : Math.Min(current, cap);
    }

    public static float PlanShadowDistance(float current, bool enabled, float cap = ShadowDistanceCapMeters)
    {
        if (!enabled || current <= 0f || current <= cap) return current;
        return cap;
    }

    public static int PlanShadowCascades(int current, int cap)
    {
        if (cap <= 0 || current <= 0 || current <= cap) return current;
        return cap;
    }

    public static int RestoreShadowCascades(int original, int current, int cap) =>
        current == PlanShadowCascades(original, cap) ? original : current;

    public static int PlanAdditionalLightShadowRes(int current, bool enabled)
    {
        if (!enabled || current <= 0 || current <= AdditionalLightShadowCap) return current;
        return AdditionalLightShadowCap;
    }

    public static int RestoreAdditionalLightShadowRes(int original, int current) =>
        current == PlanAdditionalLightShadowRes(original, true) ? original : current;

    public static int PlanAdditionalLightsCount(int current, bool enabled)
    {
        if (!enabled || current <= 0 || current <= AdditionalLightsCountCap) return current;
        return AdditionalLightsCountCap;
    }

    public static int RestoreAdditionalLightsCount(int original, int current) =>
        current == PlanAdditionalLightsCount(original, true) ? original : current;

    public static int PlanParticleRaycastBudget(int current, bool enabled)
    {
        if (!enabled || current <= 0 || current <= ParticleRaycastBudgetCap) return current;
        return ParticleRaycastBudgetCap;
    }

    public static int RestoreParticleRaycastBudget(int original, int current) =>
        current == PlanParticleRaycastBudget(original, true) ? original : current;

    public static int PlanUpscalerFilter(int current, UpscalerFilterCap wanted, bool stpSupported) =>
        wanted switch
        {
            UpscalerFilterCap.Linear => UrpUpscalerLinear,
            UpscalerFilterCap.Fsr => UrpUpscalerFsr,
            UpscalerFilterCap.Stp => stpSupported ? UrpUpscalerStp : UrpUpscalerFsr,
            _ => current,
        };

    public static int PlanBackgroundFrameInterval(bool enabled, bool focused) =>
        enabled && !focused ? BackgroundRenderFrameInterval : 1;

    public static bool ShouldTrimUnusedAssets(bool lowMemoryFlag, bool inMission) =>
        lowMemoryFlag && !inMission;

    public static float ClampRenderScale(float cap) =>
        float.IsNaN(cap) ? RenderScaleCap : Math.Max(RenderScaleMin, Math.Min(1f, cap));

    public static float PlanRenderScale(float current, bool enabled, float cap = RenderScaleCap)
    {
        cap = ClampRenderScale(cap);
        if (!enabled || current <= 0f || current <= cap) return current;
        return cap;
    }

    public static float RestoreLodBias(float original, float current) => RestoreLodBias(original, current, LodBiasCap);

    public static float RestoreLodBias(float original, float current, float cap) =>
        current == PlanLodBias(original, true, cap) ? original : current;

    public static float RestoreShadowDistance(float original, float current, float cap = ShadowDistanceCapMeters) =>
        current == PlanShadowDistance(original, true, cap) ? original : current;

    public static float RestoreRenderScale(float original, float current, float cap = RenderScaleCap) =>
        current == PlanRenderScale(original, true, cap) ? original : current;
}

/// <summary>
/// Watches average frame time in flight and decides when low FPS has lasted long enough to step the mod's visual
/// budget down smoothly (up to 2 steps) and when to step it back up once frames recover.
/// </summary>
internal sealed class FrameBudgetPolicy
{
    public const int MaxStep = 2;
    private const float WarmupSeconds = 4f;
    private const float WindowSeconds = 4f;
    private const float MaxSampleSeconds = 0.25f;
    private const float SlowMs = 33.3f;
    private const float FastMs = 20.0f;

    private float warmup;
    private float elapsed;
    private int frames;
    private int slowWindows;
    private int fastWindows;

    public int Step { get; private set; }
    public bool Reduced => Step > 0;
    public float LastAverageMs { get; private set; }

    public FrameBudgetPolicy() => Reset();

    public void Reset()
    {
        Step = 0;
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
            if (slowWindows >= 2)
            {
                if (Step < MaxStep) Step++;
                slowWindows = 0;
            }
        }
        else if (LastAverageMs < FastMs)
        {
            fastWindows++;
            slowWindows = 0;
            if (fastWindows >= 3)
            {
                if (Step > 0) Step--;
                fastWindows = 0;
            }
        }
        else
        {
            slowWindows = 0;
            fastWindows = 0;
        }
    }
}
