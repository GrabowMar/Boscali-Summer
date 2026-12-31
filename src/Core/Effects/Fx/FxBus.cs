using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Fx;

internal enum FxQuality
{
    Low,
    Medium,
    High
}

internal readonly struct FxScales
{
    public float RenderTargets { get; }
    public float Particles { get; }
    public float Sway { get; }
    public float Voices { get; }

    public FxScales(float renderTargets, float particles, float sway, float voices)
    {
        RenderTargets = renderTargets;
        Particles = particles;
        Sway = sway;
        Voices = voices;
    }
}

internal static class FxQualityMapper
{
    public static FxQuality Map(int qualityLevel, int levelCount)
    {
        if (levelCount <= 1) return FxQuality.High;
        if (qualityLevel <= 0) return FxQuality.Low;
        if (qualityLevel >= levelCount - 1) return FxQuality.High;
        float t = (float)qualityLevel / (levelCount - 1);
        if (t < 0.34f) return FxQuality.Low;
        if (t < 0.67f) return FxQuality.Medium;
        return FxQuality.High;
    }

    public static FxScales ScalesFor(FxQuality quality)
    {
        switch (quality)
        {
            case FxQuality.Low: return new FxScales(0.5f, 0.5f, 0.5f, 0.5f);
            case FxQuality.Medium: return new FxScales(0.75f, 0.75f, 0.75f, 0.75f);
            default: return new FxScales(1f, 1f, 1f, 1f);
        }
    }
}

/// <summary>
/// Capped list of running visual effects with unique ids; collects their diagnostics and releases them in reverse order,
/// going on when one of them throws.
/// </summary>
internal sealed class FxRegistry
{
    private readonly int capacity;
    private readonly Dictionary<string, IClientEffect> byId;
    private readonly List<IClientEffect> order;

    internal FxRegistry(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity = capacity;
        byId = new Dictionary<string, IClientEffect>(capacity, StringComparer.Ordinal);
        order = new List<IClientEffect>(capacity);
    }

    internal int Count => order.Count;
    internal bool Contains(string id) => id != null && byId.ContainsKey(id);

    internal bool TryRegister(IClientEffect effect)
    {
        if (effect == null || !ModuleId.IsValid(effect.EffectId)) return false;
        if (byId.TryGetValue(effect.EffectId, out IClientEffect owner))
            return ReferenceEquals(owner, effect);
        if (order.Count >= capacity) return false;
        byId.Add(effect.EffectId, effect);
        order.Add(effect);
        return true;
    }

    internal bool Unregister(IClientEffect effect)
    {
        if (effect == null || !byId.TryGetValue(effect.EffectId, out IClientEffect owner) ||
            !ReferenceEquals(owner, effect)) return false;
        byId.Remove(effect.EffectId);
        order.Remove(effect);
        return true;
    }

    internal void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        for (int i = 0; i < order.Count; i++)
        {
            IClientEffect effect = order[i];
            try { effect.DescribeFx(state); }
            catch (Exception error) { state["fxFault." + effect.EffectId] = error.GetType().Name; }
        }
    }

    internal int ReleaseAll()
    {
        IClientEffect[] snapshot = order.ToArray();
        byId.Clear();
        order.Clear();
        int failures = 0;
        for (int i = snapshot.Length - 1; i >= 0; i--)
        {
            try { snapshot[i].ReleaseFx(); }
            catch (Exception) { failures++; }
        }
        return failures;
    }
}

/// <summary>
/// Runtime overrides set by SimHooks or power users touching legacy config entries directly; cleared whenever the
/// player moves the Visual Quality slider.
/// </summary>
internal struct VisualLegacyOverrides
{
    public bool? CinematicEnabled;
    public bool? PilotBodyEnabled;
    public bool? PilotReflectionEnabled;
    public byte? UrbanWarzoneTier;
    public float? CloudNearSteps;
    public float? CloudFarSteps;
    public bool? CloudHalfRes;
    public bool? CloudTemporal;
}

/// <summary>
/// Single runtime authority for visual quality and CPU optimization budgets: publishes the O(1) zero-GC
/// <see cref="Profile"/> derived from Slider 1 (<see cref="VisualTier"/>), Slider 2 (<see cref="OptimizationTier"/>),
/// photosensitivity safety, and smooth adaptive frame-budget relief; also times effects and frees shared assets on shutdown.
/// </summary>
internal static class FxBus
{
    private const int MaxEffects = 32;
    private const float TimingEmaAlpha = 0.1f;

    private struct TimingStats
    {
        public float LastMs;
        public float EmaMs;
        public float MaxMs;
    }

    private static readonly FxRegistry effects = new FxRegistry(MaxEffects);
    private static readonly Dictionary<string, TimingStats> timings =
        new Dictionary<string, TimingStats>(MaxEffects, StringComparer.Ordinal);
    private static int refusedRegistrations;
    private static FxQuality? userQuality;

    private static VisualTier selectedVisual = VisualProfile.DefaultVisual;
    private static OptimizationTier selectedOpt = VisualProfile.DefaultOptimization;
    private static bool reducedFlashes;
    private static int adaptiveStep;
    private static FxQuality? adaptiveCap;
    private static bool hasExplicitTiers;
    private static int qualityLevelCount;
    private static VisualLegacyOverrides legacyOverrides;
    private static VisualProfile currentProfile = VisualProfile.For(VisualProfile.DefaultVisual, VisualProfile.DefaultOptimization, false);

    public static event Action ProfileChanged;

    internal readonly struct EffectTime : IDisposable
    {
        private readonly string id;
        private readonly long start;

        internal EffectTime(string effectId)
        {
            id = effectId;
            start = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (id == null) return;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 /
                System.Diagnostics.Stopwatch.Frequency;
            Record(id, (float)ms);
        }
    }

    public static bool Register(IClientEffect effect)
    {
        if (effects.TryRegister(effect)) return true;
        if (refusedRegistrations < int.MaxValue) refusedRegistrations++;
        return false;
    }

    public static void Unregister(IClientEffect effect)
    {
        if (!effects.Unregister(effect)) return;
        timings.Remove(effect.EffectId);
    }

    public static EffectTime Time(string effectId) => new EffectTime(effectId);

    public static VisualTier SelectedVisualTier => selectedVisual;
    public static OptimizationTier SelectedOptTier => selectedOpt;
    public static bool ReducedFlashes => reducedFlashes;

    public static VisualTier EffectiveVisualTier
    {
        get
        {
            VisualTier tier = VisualProfile.StepDownVisual(selectedVisual, adaptiveStep);
            if (adaptiveCap == FxQuality.Low && tier > VisualTier.Low) tier = VisualTier.Low;
            else if (adaptiveCap == FxQuality.Medium && tier > VisualTier.Balanced) tier = VisualTier.Balanced;
            return tier;
        }
    }

    public static OptimizationTier EffectiveOptTier =>
        VisualProfile.StepUpOptimization(selectedOpt, adaptiveStep > 0 ? 1 : 0);

    /// <summary>Zero-GC O(1) current visual &amp; optimization profile for all effect systems.</summary>
    public static ref readonly VisualProfile Profile => ref currentProfile;

    /// <summary>Live SimHook / legacy-key override bag (null fields mean follow <see cref="Profile"/>).</summary>
    public static ref readonly VisualLegacyOverrides LegacyOverrides => ref legacyOverrides;

    public static void SetVisualTier(VisualTier tier, bool clearLegacyOverrides = true)
    {
        tier = VisualProfile.ClampVisual((int)tier);
        hasExplicitTiers = true;
        if (clearLegacyOverrides) legacyOverrides = default;
        if (selectedVisual == tier && !clearLegacyOverrides) return;
        selectedVisual = tier;
        RebuildProfile();
    }

    public static void SetOptimizationTier(OptimizationTier tier)
    {
        tier = VisualProfile.ClampOptimization((int)tier);
        hasExplicitTiers = true;
        if (selectedOpt == tier) return;
        selectedOpt = tier;
        RebuildProfile();
    }

    public static void SetReducedFlashes(bool value)
    {
        if (reducedFlashes == value) return;
        reducedFlashes = value;
        RebuildProfile();
    }

    /// <summary>Smooth adaptive relief step (0 = nominal, 1 = -1 visual / +1 opt, 2 = -2 visual / +1 opt).</summary>
    internal static void SetAdaptiveStep(int step)
    {
        int clamped = step <= 0 ? 0 : step >= 2 ? 2 : step;
        if (adaptiveStep == clamped) return;
        adaptiveStep = clamped;
        RebuildProfile();
    }

    internal static void SetAdaptiveCap(FxQuality? quality)
    {
        if (adaptiveCap == quality) return;
        adaptiveCap = quality;
        RebuildProfile();
    }

    internal static void SetLegacyCinematicOverride(bool? enabled)
    {
        if (legacyOverrides.CinematicEnabled == enabled) return;
        legacyOverrides.CinematicEnabled = enabled;
        ProfileChanged?.Invoke();
    }

    internal static void SetLegacyPilotBodyOverride(bool? enabled)
    {
        if (legacyOverrides.PilotBodyEnabled == enabled) return;
        legacyOverrides.PilotBodyEnabled = enabled;
        ProfileChanged?.Invoke();
    }

    internal static void SetLegacyPilotReflectionOverride(bool? enabled)
    {
        if (legacyOverrides.PilotReflectionEnabled == enabled) return;
        legacyOverrides.PilotReflectionEnabled = enabled;
        ProfileChanged?.Invoke();
    }

    internal static void SetLegacyWarzoneOverride(byte? tier)
    {
        if (legacyOverrides.UrbanWarzoneTier == tier) return;
        legacyOverrides.UrbanWarzoneTier = tier;
        ProfileChanged?.Invoke();
    }

    internal static void SetLegacyCloudOverride(float? nearSteps, float? farSteps, bool? halfRes, bool? temporal)
    {
        legacyOverrides.CloudNearSteps = nearSteps;
        legacyOverrides.CloudFarSteps = farSteps;
        legacyOverrides.CloudHalfRes = halfRes;
        legacyOverrides.CloudTemporal = temporal;
        ProfileChanged?.Invoke();
    }

    public static FxQuality Quality
    {
        get
        {
            if (hasExplicitTiers) return ToLegacyQuality(selectedVisual, selectedOpt);
            try
            {
                int count = qualityLevelCount;
                if (count < 2)
                {
                    string[] names = QualitySettings.names;
                    count = names != null ? names.Length : 0;
                    if (count > 1) qualityLevelCount = count;
                }
                return FxQualityMapper.Map(QualitySettings.GetQualityLevel(), count);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("FxBus.Quality", ex);
                return FxQuality.High;
            }
        }
    }

    public static FxQuality EffectiveQuality
    {
        get
        {
            FxQuality selected = userQuality ?? (hasExplicitTiers
                ? ToLegacyQuality(EffectiveVisualTier, EffectiveOptTier)
                : Quality);
            return adaptiveCap.HasValue && adaptiveCap.Value < selected ? adaptiveCap.Value : selected;
        }
    }

    public static FxScales Scales
    {
        get
        {
            if (hasExplicitTiers)
            {
                FxQuality legacy = EffectiveQuality;
                float sway = legacy == FxQuality.Low ? 0.5f : legacy == FxQuality.Medium ? 0.75f : 1f;
                return new FxScales(currentProfile.RenderTargetScale, currentProfile.ParticleScale, sway, currentProfile.VoiceScale);
            }
            return FxQualityMapper.ScalesFor(EffectiveQuality);
        }
    }

    internal static void SetUserQuality(FxQuality? quality) => userQuality = quality;


    public static void ResetForScene()
    {
        FxFrame.ResetForScene();
        ParticleFx.ResetForScene();
        FxRtPool.PruneDead();
        FeedCamera.PruneDead();
    }

    public static void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["fxQuality"] = Quality.ToString();
        state["fxUserQuality"] = userQuality.HasValue ? userQuality.Value.ToString() : "Game";
        state["fxEffectiveQuality"] = EffectiveQuality.ToString();
        state["fxVisualTier"] = selectedVisual.ToString();
        state["fxEffectiveVisualTier"] = EffectiveVisualTier.ToString();
        state["fxOptimizationTier"] = selectedOpt.ToString();
        state["fxEffectiveOptimizationTier"] = EffectiveOptTier.ToString();
        state["fxAdaptiveStep"] = adaptiveStep;
        state["fxEffects"] = effects.Count;
        state["fxRegistrationRefused"] = refusedRegistrations;
        FxRtPool.Describe(state);
        FxVoiceBus.Describe(state);
        SfxClips.Describe(state);
        effects.Describe(state);
        foreach (KeyValuePair<string, TimingStats> pair in timings)
        {
            state["fxMs." + pair.Key] = pair.Value.LastMs;
            state["fxEmaMs." + pair.Key] = pair.Value.EmaMs;
            state["fxMaxMs." + pair.Key] = pair.Value.MaxMs;
        }
    }

    public static int Shutdown()
    {
        int failures = effects.ReleaseAll();
        timings.Clear();
        refusedRegistrations = 0;
        userQuality = null;
        adaptiveCap = null;
        adaptiveStep = 0;
        hasExplicitTiers = false;
        legacyOverrides = default;
        selectedVisual = VisualProfile.DefaultVisual;
        selectedOpt = VisualProfile.DefaultOptimization;
        reducedFlashes = false;
        currentProfile = VisualProfile.For(selectedVisual, selectedOpt, false);
        qualityLevelCount = 0;
        FxFrame.ResetForScene();
        BackdropBlur.Set(false);
        FxRtPool.ReleaseAll();
        FeedCamera.ReleaseAll();
        FxVoiceBus.Clear();
        VisorSound.Shutdown();
        AvUiSound.Reset();
        PosterSound.ReleaseClips();
        SfxClips.Clear();
        ParticleFx.Release();
        ChaffVisuals.ReleaseShared();
        GlowFx.Release();
        SmokeFx.Release();
        MaterialPool.ReleaseAll();
        AssetStore.ReleaseAll();
        return failures;
    }

    private static FxQuality ToLegacyQuality(VisualTier visual, OptimizationTier opt)
    {
        if (visual <= VisualTier.Low || opt >= OptimizationTier.MaxFps) return FxQuality.Low;
        if (visual == VisualTier.Balanced || opt >= OptimizationTier.Aggressive) return FxQuality.Medium;
        return FxQuality.High;
    }

    private static void RebuildProfile()
    {
        currentProfile = VisualProfile.For(EffectiveVisualTier, EffectiveOptTier, reducedFlashes);
        ProfileChanged?.Invoke();
    }

    private static void Record(string id, float ms)
    {
        if (!effects.Contains(id)) return;
        if (timings.TryGetValue(id, out TimingStats stats))
        {
            stats.LastMs = ms;
            stats.EmaMs += (ms - stats.EmaMs) * TimingEmaAlpha;
            if (ms > stats.MaxMs) stats.MaxMs = ms;
            timings[id] = stats;
        }
        else
        {
            timings[id] = new TimingStats { LastMs = ms, EmaMs = ms, MaxMs = ms };
        }
    }
}
