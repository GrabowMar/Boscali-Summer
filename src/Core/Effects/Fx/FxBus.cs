using System;
using System.Collections.Generic;
using UnityEngine;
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
        if (effect == null || !ValidId(effect.EffectId)) return false;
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

    private static bool ValidId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 48 || id[0] == '-' || id[id.Length - 1] == '-')
            return false;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            if (c == '-' && i > 0 && id[i - 1] != '-') continue;
            if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') continue;
            return false;
        }
        return true;
    }
}

internal static class FxBus
{
    private const int MaxEffects = 24;
    private static readonly FxRegistry effects = new FxRegistry(MaxEffects);
    private static readonly Dictionary<string, float> lastMs =
        new Dictionary<string, float>(MaxEffects, StringComparer.Ordinal);
    private static int refusedRegistrations;
    private static FxQuality? adaptiveCap;
    private static int qualityLevelCount;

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
        lastMs.Remove(effect.EffectId);
    }

    public static EffectTime Time(string effectId) => new EffectTime(effectId);

    public static FxQuality Quality
    {
        get
        {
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
            FxQuality selected = Quality;
            return adaptiveCap.HasValue && adaptiveCap.Value < selected ? adaptiveCap.Value : selected;
        }
    }

    public static FxScales Scales => FxQualityMapper.ScalesFor(EffectiveQuality);

    internal static void SetAdaptiveCap(FxQuality? quality) => adaptiveCap = quality;

    public static void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["fxQuality"] = Quality.ToString();
        state["fxEffectiveQuality"] = EffectiveQuality.ToString();
        state["fxEffects"] = effects.Count;
        state["fxRegistrationRefused"] = refusedRegistrations;
        FxRtPool.Describe(state);
        FxVoiceBus.Describe(state);
        SfxClips.Describe(state);
        effects.Describe(state);
        foreach (KeyValuePair<string, float> pair in lastMs)
            state["fxMs." + pair.Key] = pair.Value;
    }

    public static int Shutdown()
    {
        int failures = effects.ReleaseAll();
        lastMs.Clear();
        refusedRegistrations = 0;
        adaptiveCap = null;
        qualityLevelCount = 0;
        FxRtPool.ReleaseAll();
        FeedCamera.ReleaseAll();
        FxVoiceBus.Clear();
        VisorSound.Shutdown();
        AvUiSound.Reset();
        AvFxDriver.Teardown();
        SfxClips.Clear();
        GlowFx.Release();
        SmokeFx.Release();
        MaterialPool.ReleaseAll();
        AssetStore.ReleaseAll();
        return failures;
    }

    private static void Record(string id, float ms)
    {
        if (!effects.Contains(id)) return;
        lastMs[id] = ms;
    }
}
