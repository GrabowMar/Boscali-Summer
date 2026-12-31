using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Cool misty steel-indigo atmospheric depth, fog, smooth boundary lensing squeeze, and WCAG-safe Anomaly Pulse
/// disturbance for The Fold and overworld Reality Bleed zones (Linear HDR + ACES calibrated).
/// </summary>
internal static class HellAtmosphere
{
    private static readonly Color FoldFogColor = new Color(0.31f, 0.35f, 0.44f, 1f);
    private static readonly Color OverworldBleedFogColor = new Color(0.16f, 0.21f, 0.30f, 1f);
    private static readonly Color FoldAmbientColor = new Color(0.32f, 0.38f, 0.48f, 1f);
    // The game grades everything towards blue; this gives the slate and violet of the shaders back.
    private static readonly Color FoldTintColor = new Color(1.14f, 1.00f, 0.88f, 1f);
    private const float FoldExposure = 0.55f;
    private static readonly Color BleedTintColor = new Color(0.95f, 0.97f, 1.02f, 1f);
    private static readonly Color ReducedFlashTint = new Color(0.68f, 0.76f, 0.88f, 1f);

    private static GameObject holder;
    private static Volume volume;
    private static VolumeProfile profile;
    private static ColorAdjustments colorAdj;
    private static Vignette vignette;
    private static Bloom bloom;
    private static ChromaticAberration chromatic;
    private static LensDistortion lens;

    private static float weight, fogBlend;
    private static float targetBoundaryLensing, boundaryLensing;
    private static float targetAnomalyDisturbance, anomalyDisturbance;
    private static float crossingFlash, unravelProgress;

    private static bool fogOverridden, savedFog;
    private static int fogScene;
    private static FogMode savedFogMode;
    private static Color savedFogColor, savedAmbientLight;
    private static float savedFogDensity, savedAmbientIntensity;

    internal static float Weight => weight;
    internal static float BoundaryLensing => boundaryLensing;
    internal static float AnomalyDisturbance => anomalyDisturbance;

    internal static void SetFoldEffects(float boundaryLensing01, float anomalyPulse01, float unravel01)
    {
        targetBoundaryLensing = Mathf.Clamp01(boundaryLensing01);
        targetAnomalyDisturbance = Mathf.Clamp01(anomalyPulse01);
        unravelProgress = Mathf.Clamp01(unravel01);
    }

    internal static void TriggerCrossingImpulse(float strength = 1f)
    {
        crossingFlash = Mathf.Clamp01(Mathf.Max(crossingFlash, strength));
    }

    /// <summary>Lets the flash and the fog run out after the rift has closed.</summary>
    internal static void Fade()
    {
        if (holder == null && !fogOverridden) return;
        Frame();
        if (weight <= 0.001f && crossingFlash <= 0.001f && fogBlend <= 0.001f) Clear();
    }

    internal static void Frame()
    {
        CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
        Camera camera = camMgr != null ? camMgr.mainCamera : null;
        bool inside = HellDimension.Inside;
        float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);

        float target = inside ? 1f : 0f;
        if (camera != null && !inside)
        {
            Vector3 at = camera.transform.position;
            for (int i = 0; i < HellTerritory.Zones.Count; i++)
            {
                HellTerritory.Zone zone = HellTerritory.Zones[i];
                if (!zone.Controlled) continue;
                Vector3 delta = at - zone.Center.ToLocalPosition();
                target = Mathf.Max(target, HellRules.CorruptionWeight(new Vector2(delta.x, delta.z).magnitude, delta.y, zone.Radius) * 0.72f);
            }
            targetBoundaryLensing = 0f;
            targetAnomalyDisturbance = 0f;
            unravelProgress = 0f;
        }

        weight = Mathf.MoveTowards(weight, target, dt * 1.35f);
        boundaryLensing = Mathf.MoveTowards(boundaryLensing, inside ? targetBoundaryLensing : 0f, dt * 2.2f);
        anomalyDisturbance = Mathf.MoveTowards(anomalyDisturbance, inside ? targetAnomalyDisturbance : 0f, dt * 1.8f);
        crossingFlash = Mathf.MoveTowards(crossingFlash, 0f, dt * 1.15f);

        UpdateRenderSettings(inside, weight, dt);

        float effectiveWeight = Mathf.Clamp01(Mathf.Max(weight, crossingFlash * 0.85f));
        // The scene can release the volume object independently of its runtime profile.
        if (holder == null || volume == null || profile == null)
        {
            ReleaseVolume();
            if (effectiveWeight <= 0.001f) return;
            Volume native = LevelInfo.i != null ? LevelInfo.i.PostProcessing : null;
            if (native == null) return;
            BuildVolume(native.gameObject.layer);
        }

        volume.weight = effectiveWeight;
        UpdateVolumeParameters();
    }

    private static void BuildVolume(int layer)
    {
        holder = new GameObject("Fold Voidspawn Atmosphere");
        if (Datum.origin != null) holder.transform.SetParent(Datum.origin, false);
        holder.layer = layer;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;

        SplitToning tone = profile.Add<SplitToning>();
        tone.shadows.Override(new Color(0.27f, 0.25f, 0.35f));
        tone.highlights.Override(new Color(0.93f, 0.92f, 0.94f));
        tone.balance.Override(-8f);

        colorAdj = profile.Add<ColorAdjustments>();
        colorAdj.colorFilter.Override(BleedTintColor);
        colorAdj.postExposure.Override(0f);
        colorAdj.contrast.Override(6f);
        colorAdj.saturation.Override(-8f);

        vignette = profile.Add<Vignette>();
        vignette.color.Override(new Color(0.015f, 0.020f, 0.038f, 1f));
        vignette.intensity.Override(0.16f);
        vignette.smoothness.Override(0.52f);

        bloom = profile.Add<Bloom>();
        bloom.intensity.Override(0.45f);
        bloom.threshold.Override(1.05f);
        bloom.scatter.Override(0.52f);
        bloom.tint.Override(new Color(0.88f, 0.94f, 1.00f, 1f));

        chromatic = profile.Add<ChromaticAberration>();
        chromatic.intensity.Override(0.04f);

        lens = profile.Add<LensDistortion>();
        lens.intensity.Override(0f);
        lens.scale.Override(1f);

        volume = holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 0.9f;
        volume.sharedProfile = profile;
    }

    private static void UpdateVolumeParameters()
    {
        if (colorAdj == null || vignette == null || chromatic == null || lens == null || bloom == null) return;
        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();

        // Single smooth eased swell on crossing/unravel; zero rapid strobing (WCAG 2.3.1).
        bool inside = HellDimension.Inside;
        Color tint = inside ? FoldTintColor : BleedTintColor;
        float exposure = inside ? FoldExposure : 0f;
        float flashFactor = Mathf.Max(crossingFlash * crossingFlash, unravelProgress * unravelProgress * 0.85f);
        if (reducedFlashes)
        {
            colorAdj.postExposure.Override(Mathf.Lerp(exposure, -0.35f, flashFactor));
            colorAdj.colorFilter.Override(Color.Lerp(tint, ReducedFlashTint, Mathf.Max(flashFactor, anomalyDisturbance * 0.45f)));
            bloom.intensity.Override(0.44f + unravelProgress * 0.25f);
        }
        else
        {
            colorAdj.postExposure.Override(Mathf.Lerp(exposure, 1.35f, flashFactor));
            colorAdj.colorFilter.Override(Color.Lerp(tint, new Color(0.88f, 0.80f, 1.08f, 1f), anomalyDisturbance * 0.55f));
            bloom.intensity.Override(0.58f + unravelProgress * 0.55f + crossingFlash * 0.35f);
        }

        float edgeWarp = Mathf.Max(boundaryLensing, anomalyDisturbance * 0.72f);
        vignette.intensity.Override(Mathf.Lerp(0.18f, 0.56f, edgeWarp));
        chromatic.intensity.Override(Mathf.Clamp01(0.04f + boundaryLensing * 0.54f + anomalyDisturbance * 0.68f + crossingFlash * 0.25f));

        float distortion = -(boundaryLensing * 0.22f + anomalyDisturbance * 0.14f + crossingFlash * 0.16f);
        lens.intensity.Override(reducedFlashes ? distortion * 0.4f : distortion);
    }

    private static void UpdateRenderSettings(bool inside, float overworldWeight, float dt)
    {
        if (fogOverridden && fogScene != SceneManager.GetActiveScene().handle)
        {
            fogOverridden = false;
            fogBlend = 0f;
        }
        // Inside The Fold: full atmospheric override (1.0). Overworld near Reality Bleed: localized eerie creeping fog (up to 0.42).
        float targetBlend = inside ? 1f : Mathf.Clamp(overworldWeight * 0.58f, 0f, 0.42f);
        fogBlend = Mathf.MoveTowards(fogBlend, targetBlend, dt * 1.35f);
        if (fogBlend <= 0.001f)
        {
            RestoreRenderSettings();
            return;
        }
        if (!fogOverridden)
        {
            fogScene = SceneManager.GetActiveScene().handle;
            savedFog = RenderSettings.fog;
            savedFogMode = RenderSettings.fogMode;
            savedFogColor = RenderSettings.fogColor;
            savedFogDensity = RenderSettings.fogDensity;
            savedAmbientLight = RenderSettings.ambientLight;
            savedAmbientIntensity = RenderSettings.ambientIntensity;
            fogOverridden = true;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        if (inside)
        {
            RenderSettings.fogColor = Color.Lerp(savedFogColor, FoldFogColor, fogBlend);
            RenderSettings.fogDensity = Mathf.Lerp(savedFog ? savedFogDensity : 0.00004f, 0.00011f, fogBlend);
            RenderSettings.ambientLight = Color.Lerp(savedAmbientLight, FoldAmbientColor, fogBlend);
            RenderSettings.ambientIntensity = Mathf.Lerp(savedAmbientIntensity, 1.25f, fogBlend);
        }
        else
        {
            RenderSettings.fogColor = Color.Lerp(savedFogColor, OverworldBleedFogColor, fogBlend);
            float baseDensity = savedFog ? savedFogDensity : 0.00003f;
            RenderSettings.fogDensity = Mathf.Lerp(baseDensity, Mathf.Max(baseDensity, 0.00034f), fogBlend);
            RenderSettings.ambientLight = Color.Lerp(savedAmbientLight, OverworldBleedFogColor * 1.15f, fogBlend * 0.45f);
            RenderSettings.ambientIntensity = Mathf.Lerp(savedAmbientIntensity, savedAmbientIntensity * 0.92f, fogBlend * 0.5f);
        }
    }

    private static void RestoreRenderSettings()
    {
        if (!fogOverridden) return;
        fogOverridden = false;
        if (fogScene != SceneManager.GetActiveScene().handle) return;
        RenderSettings.fog = savedFog;
        RenderSettings.fogMode = savedFogMode;
        RenderSettings.fogColor = savedFogColor;
        RenderSettings.fogDensity = savedFogDensity;
        RenderSettings.ambientLight = savedAmbientLight;
        RenderSettings.ambientIntensity = savedAmbientIntensity;
    }

    internal static void Clear()
    {
        RestoreRenderSettings();
        ReleaseVolume();
        weight = fogBlend = 0f;
        targetBoundaryLensing = boundaryLensing = 0f;
        targetAnomalyDisturbance = anomalyDisturbance = 0f;
        crossingFlash = unravelProgress = 0f;
    }

    private static void ReleaseVolume()
    {
        if (volume != null) volume.weight = 0f;
        if (holder != null) Object.Destroy(holder);
        if (profile != null)
        {
            foreach (VolumeComponent component in profile.components) if (component != null) Object.Destroy(component);
            Object.Destroy(profile);
        }
        holder = null;
        volume = null;
        profile = null;
        colorAdj = null;
        vignette = null;
        bloom = null;
        chromatic = null;
        lens = null;
    }
}
