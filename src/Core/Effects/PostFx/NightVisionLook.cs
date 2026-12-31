using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.PostFx;

internal struct NvgGain
{
    public const float Attack = 14f, Release = 1.6f, BaselineRate = 0.4f;
    public const float GateMargin = 0.75f;
    public const float ColdStart = 2f;

    public float Ev, Baseline;
    public bool Gating => Baseline - Ev > GateMargin;

    public static float Metered(float mean, float peak) => mean + 0.15f * System.Math.Max(0f, peak - mean);

    public static float Wanted(int step, float metered, float target, float min, float max)
    {
        switch (step)
        {
            case 1: return min + (max - min) * 0.4f;
            case 2: return min + (max - min) * 0.7f;
            case 3: return max;
            default:
                float ev = (float)System.Math.Log(target / System.Math.Max(metered, 1e-6f), 2.0);
                return System.Math.Max(min, System.Math.Min(max, ev));
        }
    }

    public void Start(float min) { Ev = min - ColdStart; Baseline = Ev; }

    public void Step(float wanted, float dt)
    {
        Ev = wanted < Ev ? System.Math.Max(wanted, Ev - Attack * dt) : System.Math.Min(wanted, Ev + Release * dt);
        Baseline = Ev > Baseline ? Ev : System.Math.Max(Ev, Baseline - BaselineRate * dt);
    }

    public static float Heat01(float infrared, bool runningSurfaceUnit)
    {
        if (infrared <= 0.05f) return runningSurfaceUnit ? 0.45f : 0f;
        return System.Math.Min(1f, 0.35f + infrared / 6f);
    }
}

[HarmonyPatch(typeof(global::NightVision), "UpdateGain")]
internal static class NightVisionGainPatch
{
    private static bool Prefix() => !NightVisionLink.OwnsGain;
}

/// <summary>
/// Replaces the green night vision by white phosphor with automatic gain, picks the hot vehicles and aircraft that FUSED
/// marks in amber, and restores the game's values afterwards.
/// </summary>
internal sealed class NightVisionLook : ITickRunner, ISceneService, System.IDisposable
{
    private const string NvgResource = "BoscaliSummer.QoL.nightvision.bundle";
    private const string PhosphorMatKey = "Boscali.NvgPhosphor";
    private const string HeatMatKey = "Boscali.NvgHeat";

    internal static float TargetLuminance = 0.12f;
    internal static float MaxBoost = 1.5f;
    internal static float HeatBrightness = 1.15f, SignalGrain = 0.16f, NoiseFloor = 0.002f, Saturation = 0f;

    private const float ScanInterval = 0.25f, HeatRange = 12000f;
    private const int MaxHotUnits = 40, MaxCachedUnits = 200;
    private const float MinAngularSize = 0.0025f;
    private static readonly Color Phosphor = new Color(0.78f, 0.86f, 0.93f), HeatColor = new Color(1f, 0.40f, 0.055f);

    private struct CachedUnit
    {
        public NvgPass.HotRenderer[] Parts;
        public int LastFrame;
    }

    private readonly Dictionary<Unit, CachedUnit> renderers = new Dictionary<Unit, CachedUnit>(MaxCachedUnits);
    private readonly List<(float Distance, Unit Unit, float Heat)> candidates = new List<(float, Unit, float)>(64);
    private readonly List<NvgPass.HotRenderer> foundScratch = new List<NvgPass.HotRenderer>(16);
    private readonly List<Renderer> rendererScratch = new List<Renderer>(16);
    private readonly List<Unit> pruneScratch = new List<Unit>(32);
    private readonly List<Material> materialScratch = new List<Material>(4);
    private readonly HashSet<Renderer> seen = new HashSet<Renderer>();
    private EffectsSettings settings;
    private NvgLook lookCached = NvgLook.Vanilla;
    private bool overlayTouched;
    private Transform hostParent;
    private NvgPass pass;
    private readonly NvgOverlay overlay = new NvgOverlay();
    private Material phosphorMaterial, heatMaterial;
    private NvgGain gain;
    private Volume volume;
    private ColorAdjustments color;
    private Bloom bloom;
    private FilmGrain grain;
    private Vignette vignette;
    private Color savedFilter;
    private float savedSaturation, savedExposure, savedThreshold, savedBloom, savedScatter, savedGrain, savedVignette, nextScan;
    private int appliedFrame, lastStep;
    private float settleUntil;
    private bool shadersAttempted;

    internal static NightVisionLook Live { get; private set; }

    public NightVisionLook() => Live = this;

    public void Configure(EffectsSettings config, Transform parent = null)
    {
        Live = this;
        if (settings != null) settings.NightVisionLook.SettingChanged -= OnLookChanged;
        settings = config;
        if (settings != null)
        {
            settings.NightVisionLook.SettingChanged += OnLookChanged;
            lookCached = settings.NightVisionLook.Value;
        }
        else lookCached = NvgLook.Vanilla;
        hostParent = parent;
    }

    private void OnLookChanged(object sender, EventArgs e) =>
        lookCached = settings != null ? settings.NightVisionLook.Value : NvgLook.Vanilla;

    public void ResetForScene()
    {
        Release();
        if (overlayTouched) { overlay.Release(); overlayTouched = false; }
        renderers.Clear();
        candidates.Clear();
        foundScratch.Clear();
        rendererScratch.Clear();
        pruneScratch.Clear();
        materialScratch.Clear();
        seen.Clear();
    }

    public void Dispose()
    {
        if (settings != null) settings.NightVisionLook.SettingChanged -= OnLookChanged;
        settings = null;
        lookCached = NvgLook.Vanilla;
        Release();
        overlay.Release();
        overlayTouched = false;
        renderers.Clear();
        candidates.Clear();
        foundScratch.Clear();
        rendererScratch.Clear();
        pruneScratch.Clear();
        materialScratch.Clear();
        seen.Clear();
        pass?.Dispose();
        pass = null;
        MaterialPool.Release(PhosphorMatKey);
        MaterialPool.Release(HeatMatKey);
        phosphorMaterial = heatMaterial = null;
        AssetStore.ReleaseBundle(NvgResource, true);
        shadersAttempted = false;
        if (ReferenceEquals(Live, this)) Live = null;
    }

    public void Tick(float dt)
    {
        NvgLook look = lookCached;
        if (look == NvgLook.Vanilla && volume == null && !overlayTouched) return;
        bool goggles = GameAccess.TryGetNightVisionState(out _, out bool on) && on;

        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera world = cameras != null ? cameras.mainCamera : null;
        float radiation = goggles && world != null && Datum.origin != null
            ? WeatherState.NuclearRadiation01(world.transform.GlobalPosition().AsVector3(), Time.time) : 0f;
        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();

        if (look != NvgLook.Vanilla)
        {
            overlayTouched = true;
            overlay.Tick(goggles, hostParent, radiation, reducedFlashes);
        }
        else if (overlayTouched)
        {
            overlay.Release();
            overlayTouched = false;
        }
        if (look == NvgLook.Vanilla || !goggles ||
            !GameAccess.TryGetNightVisionRig(out Volume rig, out float min, out float max))
        {
            Release();
            return;
        }
        if (rig != volume)
        {
            Release();
            if (!Take(rig)) return;
            gain.Start(min);
        }

        bool live = world != null && EnsurePass(world) &&
            (Time.frameCount - appliedFrame < 30 || pass.Metered && pass.ExecutedFrame >= Time.frameCount - 30);
        if (pass != null) pass.Active = world != null && phosphorMaterial != null;
        bool wasOwningGain = NightVisionLink.OwnsGain;
        NightVisionLink.OwnsGain = live;
        if (!live)
        {
            pass?.Rest();
            NightVisionLink.Gating = false;
            if (wasOwningGain)
            {
                color.postExposure.value = savedExposure;
                bloom.threshold.value = savedThreshold;
            }
            bloom.intensity.value = savedBloom;
            bloom.scatter.value = savedScatter;
            if (grain != null) grain.intensity.value = savedGrain;
            if (vignette != null) vignette.intensity.value = savedVignette;
            color.colorFilter.value = Phosphor;
            color.saturation.value = -90f;
            return;
        }

        float top = max + MaxBoost;
        int step = NightVisionLink.GainStep;
        float wanted = step == 0 && !pass.Metered ? min
            : NvgGain.Wanted(step, NvgGain.Metered(pass.Mean, pass.Peak), TargetLuminance, min, top);
        gain.Step(wanted, Time.unscaledDeltaTime);

        if (step != lastStep) { lastStep = step; settleUntil = Time.unscaledTime + 1.5f; }
        if (step != 0 || Time.unscaledTime < settleUntil) gain.Baseline = gain.Ev;
        NightVisionLink.Gating = step == 0 && gain.Gating;
        float level = Mathf.InverseLerp(min, top, gain.Ev);

        color.postExposure.value = gain.Ev;
        color.colorFilter.value = Color.white;
        color.saturation.value = Saturation;
        bloom.threshold.value = Mathf.Lerp(1.3f, 1.0f, level);
        bloom.intensity.value = 0.14f;
        bloom.scatter.value = 0.4f;

        if (grain != null) grain.intensity.value = 0f;
        if (vignette != null) vignette.intensity.value = 0.24f;

        pass.Tint = Phosphor;
        float grainLevel = Mathf.Lerp(SignalGrain * 0.4f, SignalGrain, level) + radiation * (reducedFlashes ? 0.1f : 0.22f);
        pass.Noise = new Vector2(grainLevel, NoiseFloor + radiation * 0.004f);
        pass.Exposure = Mathf.Pow(2f, gain.Ev);
        pass.DrawHeat = look == NvgLook.Fused && heatMaterial != null;

        pass.HeatColor = HeatColor * (HeatBrightness / pass.Exposure);
        if (!pass.DrawHeat) pass.Hot.Clear();
        else if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanInterval;
            Scan(world.transform.position);
        }
    }

    private bool EnsurePass(Camera world)
    {
        if (phosphorMaterial == null && !shadersAttempted)
        {
            shadersAttempted = true;
            Shader shader = AssetStore.Shader(NvgResource, "Boscali/NvgPhosphor", 512 * 1024);
            if (shader != null)
            {
                phosphorMaterial = MaterialPool.GetOrCreate(PhosphorMatKey, shader);
                Shader heatShader = AssetStore.Shader(NvgResource, "Boscali/NvgHeat", 512 * 1024);
                if (heatShader != null) heatMaterial = MaterialPool.GetOrCreate(HeatMatKey, heatShader);
            }
        }
        if (phosphorMaterial == null) return false;
        pass ??= new NvgPass();
        pass.Bind(world, phosphorMaterial, heatMaterial);
        return true;
    }

    private bool Take(Volume rig)
    {
        VolumeProfile profile = rig.profile;
        if (profile == null || !profile.TryGet(out color) || !profile.TryGet(out bloom)) return false;
        profile.TryGet(out grain);
        profile.TryGet(out vignette);
        volume = rig;
        savedFilter = color.colorFilter.value;
        savedSaturation = color.saturation.value;
        savedExposure = color.postExposure.value;
        savedThreshold = bloom.threshold.value;
        savedBloom = bloom.intensity.value;
        savedScatter = bloom.scatter.value;
        if (grain != null) savedGrain = grain.intensity.value;
        if (vignette != null) savedVignette = vignette.intensity.value;
        appliedFrame = Time.frameCount;
        return true;
    }

    private void Release()
    {
        NightVisionLink.OwnsGain = NightVisionLink.Gating = false;
        pass?.Rest();
        if (volume != null)
        {
            if (color != null)
            {
                color.colorFilter.value = savedFilter;
                color.saturation.value = savedSaturation;
                color.postExposure.value = savedExposure;
            }
            if (bloom != null)
            {
                bloom.threshold.value = savedThreshold;
                bloom.intensity.value = savedBloom;
                bloom.scatter.value = savedScatter;
            }
            if (grain != null) grain.intensity.value = savedGrain;
            if (vignette != null) vignette.intensity.value = savedVignette;
        }
        volume = null;
        color = null; bloom = null; grain = null; vignette = null;
    }

    private void Scan(Vector3 eye)
    {
        pass.Hot.Clear();
        candidates.Clear();
        GameManager.GetLocalAircraft(out Aircraft own);
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) return;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit == null || unit.disabled || unit == own || unit is Building) continue;
            float distance = (unit.transform.position - eye).sqrMagnitude;
            if (distance > HeatRange * HeatRange) continue;
            float infrared = 0f;
            List<IRSource> sources = GameAccess.GetIrSources(unit);
            if (sources != null)
                for (int s = 0; s < sources.Count; s++)
                    if (sources[s] != null && !sources[s].flare) infrared += sources[s].intensity;
            float heat = NvgGain.Heat01(infrared, unit is GroundVehicle || unit is Ship);
            if (heat > 0f) candidates.Add((distance, unit, heat));
        }
        if (candidates.Count > MaxHotUnits)
        {
            candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            candidates.RemoveRange(MaxHotUnits, candidates.Count - MaxHotUnits);
        }
        foreach ((float squared, Unit unit, float heat) in candidates)
        {
            NvgPass.HotRenderer[] parts = RenderersOf(unit);

            float smallest = Mathf.Sqrt(squared) * MinAngularSize;
            for (int p = 0; p < parts.Length; p++)
            {
                if (parts[p].Size < smallest) continue;
                parts[p].Heat = heat;
                pass.Hot.Add(parts[p]);
            }
        }
    }

    private void Collect(Component root, List<NvgPass.HotRenderer> found)
    {
        rendererScratch.Clear();
        root.GetComponentsInChildren(true, rendererScratch);
        for (int i = 0; i < rendererScratch.Count; i++)
        {
            Renderer renderer = rendererScratch[i];
            if ((renderer is MeshRenderer || renderer is SkinnedMeshRenderer) && seen.Add(renderer))
            {
                materialScratch.Clear();
                renderer.GetSharedMaterials(materialScratch);
                found.Add(new NvgPass.HotRenderer
                {
                    Renderer = renderer,
                    Submeshes = materialScratch.Count,
                    Size = renderer.bounds.extents.magnitude
                });
            }
        }
        rendererScratch.Clear();
        materialScratch.Clear();
    }

    private NvgPass.HotRenderer[] RenderersOf(Unit unit)
    {
        if (renderers.TryGetValue(unit, out CachedUnit cached))
        {
            cached.LastFrame = Time.frameCount;
            renderers[unit] = cached;
            return cached.Parts;
        }
        if (renderers.Count >= MaxCachedUnits) PruneRenderers();

        foundScratch.Clear();
        seen.Clear();
        Collect(unit, foundScratch);
        if (unit.partLookup != null)
            foreach (UnitPart part in unit.partLookup) if (part != null) Collect(part, foundScratch);
        NvgPass.HotRenderer[] parts = foundScratch.ToArray();
        foundScratch.Clear();
        seen.Clear();
        renderers[unit] = new CachedUnit { Parts = parts, LastFrame = Time.frameCount };
        return parts;
    }

    private void PruneRenderers()
    {
        pruneScratch.Clear();
        Unit oldest = null;
        int oldestFrame = int.MaxValue;
        foreach (KeyValuePair<Unit, CachedUnit> pair in renderers)
        {
            Unit key = pair.Key;
            if (key == null || key.disabled)
            {
                pruneScratch.Add(key);
            }
            else if (pair.Value.LastFrame < oldestFrame)
            {
                oldestFrame = pair.Value.LastFrame;
                oldest = key;
            }
        }
        for (int i = 0; i < pruneScratch.Count; i++) renderers.Remove(pruneScratch[i]);
        pruneScratch.Clear();
        if (renderers.Count >= MaxCachedUnits && oldest != null) renderers.Remove(oldest);
    }
}
