using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Effects.PostFx;

internal readonly struct CinematicAtmosphere
{
    internal readonly bool Valid;
    internal readonly float SunHeight, CloudShade, Precipitation, Altitude;

    internal CinematicAtmosphere(float sunHeight, float cloudShade, float precipitation, float altitude)
    {
        Valid = true;
        SunHeight = Finite(sunHeight, 1f, -1f, 1f);
        CloudShade = Finite(cloudShade, 0f, 0f, 1f);
        Precipitation = Finite(precipitation, 0f, 0f, 1f);
        Altitude = Finite(altitude, 0f, 0f, 200000f);
    }

    private static float Finite(float value, float fallback, float min, float max) =>
        float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);
}

/// <summary>
/// Applies the cinematic colour grade: split toning, bloom, vignette and film grain that follow sun height, cloud, rain and
/// altitude; removed while night vision is on.
/// </summary>
internal sealed class CinematicPost
{
    private static readonly Vector4 NeutralWheel = new Vector4(1f, 1f, 1f, 0f);
    private static readonly float[] LumSatTimes = { 0f, 0.25f, 0.60f, 0.85f, 1f };
    private static readonly float[] SatSatTimes = { 0f, 0.45f, 0.78f, 1f };

    private readonly float[] lumSatValues = new float[5];
    private readonly float[] satSatValues = new float[4];
    private GameObject holder;
    private Volume nativeVolume, volume;
    private VolumeProfile profile;
    private SplitToning tone;
    private ShadowsMidtonesHighlights ranges;
    private LiftGammaGain lgg;
    private ColorCurves curves;
    private TextureCurve lumVsSat, satVsSat;
    private Bloom bloom;
    private Vignette vignette;
    private FilmGrain grain;
    private float curveAmount = -1f, curveOvercast = -1f;

    internal void Apply(CinematicSettings settings, LevelInfo level, Transform parent,
        CinematicAtmosphere atmosphere = default)
    {
        float strength = settings != null && settings.Enabled.Value ? Unit(settings.Strength.Value) : 0f;
        Volume native = level != null ? level.PostProcessing : null;
        bool goggles = GameAccess.TryGetNightVisionState(out bool selected, out bool active) && (selected || active);
        if (strength <= 0f || native == null || !native.isActiveAndEnabled || native.weight <= 0f || goggles)
        {
            Release();
            return;
        }
        if (nativeVolume != native || holder == null || profile == null || volume == null)
        {
            Release();
            Ensure(native, parent);
        }

        float overcast = 0f, night = 0f, goldenAir = 0f;
        if (atmosphere.Valid)
        {
            overcast = Mathf.Clamp01(Mathf.Max(atmosphere.CloudShade, atmosphere.Precipitation * 0.85f));
            night = 1f - SmoothStep(-0.12f, 0f, atmosphere.SunHeight);
            float golden = SmoothStep(-0.05f, 0.08f, atmosphere.SunHeight) *
                (1f - SmoothStep(0.14f, 0.34f, atmosphere.SunHeight)) * (1f - overcast * 0.65f);
            float lowAir = 1f - SmoothStep(1500f, 6000f, Mathf.Max(0f, atmosphere.Altitude));
            goldenAir = golden * lowAir;
        }

        Color shadowClear = new Color(0.455f, 0.482f, 0.518f);
        Color shadowMoody = new Color(0.435f, 0.468f, 0.512f);
        tone.shadows.Override(Color.Lerp(Color.grey, Color.Lerp(shadowClear, shadowMoody, Mathf.Max(overcast, night)), strength));

        Color hiDay = new Color(0.515f, 0.506f, 0.492f);
        Color hiGold = new Color(0.56f, 0.505f, 0.435f);
        Color hiCool = new Color(0.49f, 0.504f, 0.522f);
        Color hiTarget = Color.Lerp(hiDay, hiCool, Mathf.Clamp01(Mathf.Max(night, overcast * 0.65f)));
        hiTarget = Color.Lerp(hiTarget, hiGold, goldenAir);
        tone.highlights.Override(Color.Lerp(Color.grey, hiTarget, strength));
        tone.balance.Override((-8f + 18f * goldenAir - 6f * overcast) * strength);

        float shadowLift = Mathf.Lerp(-0.11f, -0.05f, night);
        float midShift = -0.015f;
        float hiShift = 0.03f + 0.02f * goldenAir;
        Vector4 shadowTarget = new Vector4(0.985f, 0.992f, 1.004f, shadowLift);
        ranges.shadows.Override(Vector4.Lerp(NeutralWheel, shadowTarget, strength));
        ranges.midtones.Override(Vector4.Lerp(NeutralWheel, new Vector4(1f, 1f, 1f, midShift), strength));
        ranges.highlights.Override(Vector4.Lerp(NeutralWheel, new Vector4(1f, 1f, 1f, hiShift), strength));
        ranges.shadowsStart.Override(0f);
        ranges.shadowsEnd.Override(0.32f);
        ranges.highlightsStart.Override(0.55f);
        ranges.highlightsEnd.Override(1f);

        lgg.active = true;
        lgg.lift.overrideState = false;
        Vector4 gammaTarget = new Vector4(1f, 1f, 1f, -0.012f * (1f - night * 0.6f));
        Vector4 gainTarget = new Vector4(
            1f + 0.035f * goldenAir,
            1f + 0.01f * goldenAir,
            1f - 0.025f * goldenAir,
            0.01f * goldenAir);
        lgg.gamma.Override(Vector4.Lerp(NeutralWheel, gammaTarget, strength));
        lgg.gain.Override(Vector4.Lerp(NeutralWheel, gainTarget, strength));

        curves.active = true;
        UpdateCurves(strength, overcast);

        const float bloomGain = 0.85f;
        float targetScatter = 0.78f + 0.04f * goldenAir;
        Color bloomTint = Color.Lerp(Color.white, new Color(1f, 0.93f, 0.82f), goldenAir * 0.75f * strength);

        VolumeProfile source = native.HasInstantiatedProfile() ? native.profile : native.sharedProfile;
        Bloom nativeBloom = null;
        Vignette nativeVignette = null;
        FilmGrain nativeGrain = null;
        if (source != null)
        {
            source.TryGet(out nativeBloom);
            source.TryGet(out nativeVignette);
            source.TryGet(out nativeGrain);
        }

        float glow = Unit(settings.Bloom.Value) * strength;
        bloom.active = glow > 0f;
        float exposure = bloom.active ? Exposure() : 0f;
        if (bloom.active)
        {
            float original = nativeBloom != null && nativeBloom.active ? nativeBloom.intensity.value : 0f;
            float nightDamp = Mathf.Lerp(1f, 0.25f, Mathf.InverseLerp(1.2f, 2.5f, original));
            bloom.intensity.Override(original + bloomGain * glow * nightDamp);

            float threshold = Mathf.LinearToGammaSpace(1.2f * Mathf.Pow(2f, -exposure));
            bloom.threshold.Override(Mathf.Max(threshold, nativeBloom != null ? nativeBloom.threshold.value : 0f));
            bloom.scatter.Override(Mathf.Lerp(nativeBloom != null ? nativeBloom.scatter.value : 0.7f, targetScatter, strength));
            bloom.tint.Override(bloomTint);
            bloom.highQualityFiltering.Override(true);
        }

        float vig = (settings.Vignette != null ? Unit(settings.Vignette.Value) : 0.45f) * strength;
        vignette.active = vig > 0f;
        if (vignette.active)
        {
            float edge = nativeVignette != null && nativeVignette.active ? nativeVignette.intensity.value : 0f;
            vignette.intensity.Override(Mathf.Clamp01(edge + 0.24f * vig));
            vignette.smoothness.Override(Mathf.Lerp(nativeVignette != null ? nativeVignette.smoothness.value : 0.2f, 0.52f, vig));
            vignette.rounded.Override(false);
        }

        float grn = (settings.Grain != null ? Unit(settings.Grain.Value) : 0.35f) * strength;
        grain.active = grn > 0f;
        if (grain.active)
        {
            float noise = nativeGrain != null && nativeGrain.active ? nativeGrain.intensity.value : 0f;
            grain.intensity.Override(Mathf.Clamp01(noise + 0.10f * grn));
            grain.response.Override(0.75f);
        }
    }

    private void Ensure(Volume native, Transform parent)
    {
        nativeVolume = native;
        holder = new GameObject("BoscaliSummer.Cinematic") { hideFlags = HideFlags.DontSave };
        holder.transform.SetParent(parent, false);
        holder.layer = native.gameObject.layer;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;
        tone = profile.Add<SplitToning>();
        ranges = profile.Add<ShadowsMidtonesHighlights>();
        lgg = profile.Add<LiftGammaGain>();
        curves = profile.Add<ColorCurves>();
        lumVsSat = CreateCurve(LumSatTimes);
        satVsSat = CreateCurve(SatSatTimes);
        curves.lumVsSat.Override(lumVsSat);
        curves.satVsSat.Override(satVsSat);
        curveAmount = curveOvercast = -1f;
        bloom = profile.Add<Bloom>();
        vignette = profile.Add<Vignette>();
        grain = profile.Add<FilmGrain>();

        grain.type.Override(FilmGrainLookup.Custom);
        grain.texture.Override(FeedCamera.Noise());
        volume = holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 0.8f;
        volume.sharedProfile = profile;
    }

    private void UpdateCurves(float amount, float overcast)
    {
        if (lumVsSat == null || satVsSat == null) return;
        if (Mathf.Abs(amount - curveAmount) < 0.004f && Mathf.Abs(overcast - curveOvercast) < 0.004f) return;

        if (amount != curveAmount)
        {
            lumSatValues[0] = Mathf.Lerp(0.5f, 0.34f, amount);
            lumSatValues[1] = Mathf.Lerp(0.5f, 0.48f, amount);
            lumSatValues[2] = Mathf.Lerp(0.5f, 0.49f, amount);
            lumSatValues[3] = Mathf.Lerp(0.5f, 0.44f, amount);
            lumSatValues[4] = Mathf.Lerp(0.5f, 0.32f, amount);
            SetKeys(lumVsSat, LumSatTimes, lumSatValues);
        }
        satSatValues[0] = 0.5f;
        satSatValues[1] = Mathf.Lerp(0.5f, 0.485f - 0.025f * overcast, amount);
        satSatValues[2] = Mathf.Lerp(0.5f, 0.43f - 0.04f * overcast, amount);
        satSatValues[3] = Mathf.Lerp(0.5f, 0.38f - 0.04f * overcast, amount);
        SetKeys(satVsSat, SatSatTimes, satSatValues);
        curveAmount = amount;
        curveOvercast = overcast;
    }

    private static TextureCurve CreateCurve(float[] times)
    {
        var keys = new Keyframe[times.Length];
        for (int i = 0; i < times.Length; i++) keys[i] = new Keyframe(times[i], 0.5f);
        return new TextureCurve(keys, 0.5f, false, new Vector2(0f, 1f));
    }

    private static void SetKeys(TextureCurve curve, float[] times, float[] values)
    {
        for (int i = 0; i < times.Length; i++) curve.MoveKey(i, new Keyframe(times[i], values[i]));
        for (int i = 0; i < times.Length; i++) curve.SmoothTangents(i, 0f);
        curve.SetDirty();
    }

    private static float SmoothStep(float edge0, float edge1, float x) =>
        BoscaliSummer.Core.Math.Scalar.SmoothStep(edge0, edge1, x);

    internal static float Exposure()
    {
        try
        {
            ColorAdjustments native = ExposureController.colorAdjustments;
            float ev = native != null ? native.postExposure.value : 0f;
            return float.IsNaN(ev) || float.IsInfinity(ev) ? 0f : Mathf.Clamp(ev, -12f, 12f);
        }
        catch (Exception ex) { ModLog.WarnOnce("CinematicPost.Exposure", ex); return 0f; }
    }

    internal void Describe(IDictionary<string, object> state)
    {
        state["cinematic"] = volume != null && volume.isActiveAndEnabled;
        state["cinematicBloom"] = bloom != null && bloom.active ? bloom.intensity.value : 0f;
    }

    internal void Release()
    {
        if (holder != null)
        {
            holder.SetActive(false);
            Object.Destroy(holder);
        }
        if (profile != null)
        {
            foreach (VolumeComponent component in profile.components)
                if (component != null) Object.Destroy(component);
            profile.components.Clear();
            Object.Destroy(profile);
        }
        lumVsSat?.Release();
        satVsSat?.Release();
        lumVsSat = satVsSat = null;
        holder = null;
        nativeVolume = volume = null;
        profile = null;
        tone = null;
        ranges = null;
        lgg = null;
        curves = null;
        bloom = null;
        vignette = null;
        grain = null;
        curveAmount = curveOvercast = -1f;
    }

    private static float Unit(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
}
