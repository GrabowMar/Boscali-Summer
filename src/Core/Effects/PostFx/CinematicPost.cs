using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.State;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Effects.PostFx;

/// <summary>
/// Single unified URP Global Volume owning both the filmic ACES cinematic colour grade (split toning, SMH, LGG,
/// curves, bloom budgeting, GLOC-safe vignette, optional fine grain, dynamic flight cues) and optional user display
/// offsets. Persists across night-vision toggles via <c>volume.enabled = false</c> (zero GC/GPU TextureCurve churn).
/// </summary>
internal sealed class CinematicPost
{
    private const float VolumePriority = 0.80f;
    private static readonly float[] LumSatTimes = { 0f, 0.25f, 0.60f, 0.85f, 1f };
    private static readonly float[] SatSatTimes = { 0f, 0.45f, 0.78f, 1f };
    private const float LumaR = 0.2126f, LumaG = 0.7152f, LumaB = 0.0722f;

    private readonly float[] lumSatValues = new float[5];
    private readonly float[] satSatValues = new float[4];

    private GameObject holder;
    private Volume nativeVolume, volume;
    private VolumeProfile profile;

    private Tonemapping tonemapping;
    private SplitToning tone;
    private ShadowsMidtonesHighlights ranges;
    private LiftGammaGain lgg;
    private ColorAdjustments adjustments;
    private WhiteBalance balance;
    private ChannelMixer mixer;
    private ColorCurves curves;
    private TextureCurve lumVsSat, satVsSat;
    private Bloom bloom;
    private Vignette vignette;
    private FilmGrain grain;

    private Volume cachedCameraVolume;
    private Vignette cachedGlocVignette;
    private VolumeProfile cachedNativeProfile;
    private Bloom cachedNativeBloom;
    private Vignette cachedNativeVignette;
    private FilmGrain cachedNativeGrain;

    private float curveAmount = -1f, curveOvercast = -1f;
    private bool displayActive;

    internal bool IsActive => volume != null && volume.isActiveAndEnabled;
    internal bool DisplayActive => displayActive && IsActive;

    /// <summary>Temporarily hides the unified Volume (e.g. while night vision is active) without destroying GPU curves.</summary>
    internal void SetSuspended(bool suspended)
    {
        if (volume != null && volume.enabled == suspended)
            volume.enabled = !suspended;
    }

    internal void Apply(
        in VisualProfile visualProfile,
        bool? legacyCinematicOverride,
        LevelInfo level,
        Transform parent,
        in CinematicAtmosphere atmosphere,
        in CinematicFlightCues cues,
        in CinematicDisplayOffsets display,
        bool nightVision)
    {
        Volume native = level != null ? level.PostProcessing : null;
        if (nightVision || native == null || !native.isActiveAndEnabled || native.weight <= 0f)
        {
            SetSuspended(true);
            displayActive = false;
            return;
        }

        RefreshNativeCache(native);
        float nativeBloomInt = cachedNativeBloom != null && cachedNativeBloom.active ? cachedNativeBloom.intensity.value : 0f;
        float nativeBloomThr = cachedNativeBloom != null ? cachedNativeBloom.threshold.value : 0.9f;
        float nativeBloomScat = cachedNativeBloom != null ? cachedNativeBloom.scatter.value : 0.65f;
        bool nativeBloomOn = cachedNativeBloom != null && cachedNativeBloom.active;
        float nativeEv = Exposure();
        float nativeLevelVig = cachedNativeVignette != null && cachedNativeVignette.active ? cachedNativeVignette.intensity.value : 0f;
        float nativeLevelVigSmooth = cachedNativeVignette != null ? cachedNativeVignette.smoothness.value : 0.35f;
        float nativeGlocVig = ReadGlocVignette();
        float nativeGrain = cachedNativeGrain != null && cachedNativeGrain.active ? cachedNativeGrain.intensity.value : 0f;

        // Yield smoothly to the SA-74N nuclear aftermath volume so the grade never double-stacks with the flash, firestorm or
        // winter look.
        NuclearAtmosphereSnapshot nuke = NuclearAtmosphereState.Current;
        float nukeYield = nuke.Active
            ? Mathf.Clamp01(Mathf.Max(nuke.AshDark01, Mathf.Max(nuke.Firestorm01, nuke.Flash01)))
            : 0f;

        CinematicGradeFrame frame = CinematicGradeMath.Evaluate(
            in visualProfile,
            legacyCinematicOverride,
            in atmosphere,
            in cues,
            in display,
            nativeBloomInt, nativeBloomThr, nativeBloomScat, nativeBloomOn,
            nativeEv,
            nativeLevelVig, nativeLevelVigSmooth, nativeGlocVig,
            nativeGrain,
            nukeYield);

        displayActive = display.Enabled;
        if (!frame.VolumeEnabled)
        {
            SetSuspended(true);
            return;
        }

        if (nativeVolume != native || holder == null || profile == null || volume == null)
        {
            Release();
            Ensure(native, parent);
        }
        if (!volume.enabled) volume.enabled = true;

        ApplyFrame(in frame, nativeEv);
    }

    private void ApplyFrame(in CinematicGradeFrame f, float nativeEv)
    {
        // 1. Filmic ACES Tonemapping
        tonemapping.active = f.ApplyAcesTonemapping;
        if (f.ApplyAcesTonemapping)
            tonemapping.mode.Override(TonemappingMode.ACES);

        // 2. Split Toning + SMH + Lift/Gamma/Gain
        tone.active = f.ApplyGrade;
        ranges.active = f.ApplyGrade;
        lgg.active = f.ApplyGrade;
        if (f.ApplyGrade)
        {
            tone.shadows.Override(new Color(f.ShadowR, f.ShadowG, f.ShadowB));
            tone.highlights.Override(new Color(f.HighlightR, f.HighlightG, f.HighlightB));
            tone.balance.Override(f.SplitBalance);

            ranges.shadows.Override(new Vector4(f.SmhShadowR, f.SmhShadowG, f.SmhShadowB, f.SmhShadowW));
            ranges.midtones.Override(new Vector4(1f, 1f, 1f, f.SmhMidW));
            ranges.highlights.Override(new Vector4(1f, 1f, 1f, f.SmhHighW));
            ranges.shadowsStart.Override(0f);
            ranges.shadowsEnd.Override(0.32f);
            ranges.highlightsStart.Override(0.54f);
            ranges.highlightsEnd.Override(1f);

            lgg.lift.overrideState = false;
            lgg.gamma.Override(new Vector4(1f, 1f, 1f, f.GammaW));
            lgg.gain.Override(new Vector4(f.GainR, f.GainG, f.GainB, f.GainW));
        }

        // 3. ColorAdjustments (contrast + impulse-only postExposure; NEVER overrides saturation so GLOC works!)
        bool needAdj = f.OverrideContrast || f.OverridePostExposure;
        adjustments.active = needAdj;
        if (needAdj)
        {
            if (f.OverrideContrast) adjustments.contrast.Override(f.Contrast);
            else adjustments.contrast.overrideState = false;

            if (f.OverridePostExposure) adjustments.postExposure.Override(Mathf.Clamp(nativeEv + f.PostExposureDelta, -12f, 12f));
            else adjustments.postExposure.overrideState = false;

            adjustments.saturation.overrideState = false;
            adjustments.colorFilter.overrideState = false;
            adjustments.hueShift.overrideState = false;
        }

        // 4. WhiteBalance (atmosphere + optional display warmth)
        balance.active = f.OverrideWhiteBalance;
        if (f.OverrideWhiteBalance)
        {
            balance.temperature.Override(f.Temperature);
            balance.tint.Override(f.Tint);
        }

        // 5. ChannelMixer (saturation without clobbering GLOC ColorAdjustments.saturation)
        mixer.active = f.OverrideSaturationMixer;
        if (f.OverrideSaturationMixer)
        {
            float s = f.SaturationScale;
            float grey = (1f - s) * 100f;
            float own = s * 100f;
            mixer.redOutRedIn.Override(LumaR * grey + own);
            mixer.redOutGreenIn.Override(LumaG * grey);
            mixer.redOutBlueIn.Override(LumaB * grey);
            mixer.greenOutRedIn.Override(LumaR * grey);
            mixer.greenOutGreenIn.Override(LumaG * grey + own);
            mixer.greenOutBlueIn.Override(LumaB * grey);
            mixer.blueOutRedIn.Override(LumaR * grey);
            mixer.blueOutGreenIn.Override(LumaG * grey);
            mixer.blueOutBlueIn.Override(LumaB * grey + own);
        }

        // 6. ColorCurves (dirty-checked; High/Ultra/Cinematic tiers only)
        curves.active = f.UseColorCurves;
        if (f.UseColorCurves)
            UpdateCurves(f.CurveAmount, f.CurveOvercast);

        // 7. Bloom (GPU iteration/downscale/HQ clamp at ALL tiers, plus filmic look when grade enabled)
        bloom.active = f.OverrideBloom;
        if (f.OverrideBloom)
        {
            bloom.maxIterations.Override(f.BloomMaxIterations);
            bloom.highQualityFiltering.Override(f.BloomHighQuality);
            bloom.downscale.Override(f.BloomDownscaleQuarter ? BloomDownscaleMode.Quarter : BloomDownscaleMode.Half);
            if (f.OverrideBloomLook)
            {
                bloom.intensity.Override(f.BloomIntensity);
                bloom.threshold.Override(f.BloomThreshold);
                bloom.scatter.Override(f.BloomScatter);
                bloom.tint.Override(new Color(f.BloomTintR, f.BloomTintG, f.BloomTintB, 1f));
            }
            else
            {
                bloom.intensity.overrideState = false;
                bloom.threshold.overrideState = false;
                bloom.scatter.overrideState = false;
                bloom.tint.overrideState = false;
            }
        }

        // 8. Vignette (GLOC-safe & non-crushing)
        vignette.active = f.OverrideVignette;
        if (f.OverrideVignette)
        {
            vignette.intensity.Override(f.VignetteIntensity);
            vignette.smoothness.Override(f.VignetteSmoothness);
            vignette.color.Override(new Color(f.VignetteColorR, f.VignetteColorG, f.VignetteColorB, 1f));
            vignette.rounded.Override(false);
        }

        // 9. Film Grain (Cinematic tier only, ultra-fine)
        grain.active = f.OverrideGrain;
        if (f.OverrideGrain)
        {
            grain.intensity.Override(f.GrainIntensity);
            grain.response.Override(f.GrainResponse);
        }
    }

    private void RefreshNativeCache(Volume native)
    {
        VolumeProfile source = native.HasInstantiatedProfile() ? native.profile : native.sharedProfile;
        if (ReferenceEquals(source, cachedNativeProfile)) return;
        cachedNativeProfile = source;
        cachedNativeBloom = null;
        cachedNativeVignette = null;
        cachedNativeGrain = null;
        if (source != null)
        {
            source.TryGet(out cachedNativeBloom);
            source.TryGet(out cachedNativeVignette);
            source.TryGet(out cachedNativeGrain);
        }
    }

    private float ReadGlocVignette()
    {
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        if (cams == null) return 0f;
        Volume camVol = cams.GetPostProcessVolume();
        if (camVol == null || !camVol.isActiveAndEnabled) return 0f;
        if (camVol != cachedCameraVolume)
        {
            cachedCameraVolume = camVol;
            cachedGlocVignette = null;
            VolumeProfile p = camVol.HasInstantiatedProfile() ? camVol.profile : camVol.sharedProfile;
            if (p != null) p.TryGet(out cachedGlocVignette);
        }
        return cachedGlocVignette != null && cachedGlocVignette.active ? cachedGlocVignette.intensity.value : 0f;
    }

    private void Ensure(Volume native, Transform parent)
    {
        nativeVolume = native;
        holder = new GameObject("BoscaliSummer.Cinematic") { hideFlags = HideFlags.DontSave };
        if (parent != null) holder.transform.SetParent(parent, false);
        holder.layer = native.gameObject.layer;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;

        tonemapping = profile.Add<Tonemapping>();
        tone = profile.Add<SplitToning>();
        ranges = profile.Add<ShadowsMidtonesHighlights>();
        lgg = profile.Add<LiftGammaGain>();
        adjustments = profile.Add<ColorAdjustments>();
        balance = profile.Add<WhiteBalance>();
        mixer = profile.Add<ChannelMixer>();
        curves = profile.Add<ColorCurves>();
        curves.active = false;
        curveAmount = curveOvercast = -1f;

        bloom = profile.Add<Bloom>();
        vignette = profile.Add<Vignette>();
        grain = profile.Add<FilmGrain>();
        grain.type.Override(FilmGrainLookup.Custom);
        grain.texture.Override(FeedCamera.Noise());

        volume = holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = VolumePriority;
        volume.sharedProfile = profile;
    }

    private void UpdateCurves(float amount, float overcast)
    {
        // Lazily allocate GPU TextureCurves only when a High/Ultra/Cinematic tier actually requests ColorCurves.
        if (lumVsSat == null || satVsSat == null)
        {
            lumVsSat = CreateCurve(LumSatTimes);
            satVsSat = CreateCurve(SatSatTimes);
            curves.lumVsSat.Override(lumVsSat);
            curves.satVsSat.Override(satVsSat);
            curveAmount = curveOvercast = -1f;
        }
        if (Mathf.Abs(amount - curveAmount) < 0.004f && Mathf.Abs(overcast - curveOvercast) < 0.004f) return;

        bool amountChanged = Mathf.Abs(amount - curveAmount) >= 0.004f;
        CinematicGradeMath.EvaluateCurveKnots(amount, overcast, amountChanged ? lumSatValues : null, satSatValues);
        if (amountChanged) SetKeys(lumVsSat, LumSatTimes, lumSatValues);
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
        state["cinematic"] = IsActive && tone != null && tone.active;
        state["cinematicBloom"] = IsActive && bloom != null && bloom.active && bloom.intensity.overrideState
            ? bloom.intensity.value : 0f;
        state["cinematicAces"] = IsActive && tonemapping != null && tonemapping.active;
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
        tonemapping = null;
        tone = null;
        ranges = null;
        lgg = null;
        adjustments = null;
        balance = null;
        mixer = null;
        curves = null;
        bloom = null;
        vignette = null;
        grain = null;
        cachedCameraVolume = null;
        cachedGlocVignette = null;
        cachedNativeProfile = null;
        cachedNativeBloom = null;
        cachedNativeVignette = null;
        cachedNativeGrain = null;
        curveAmount = curveOvercast = -1f;
        displayActive = false;
    }
}
