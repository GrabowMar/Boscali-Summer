using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Tints the picture red with fog, ambient light and bloom inside the Hell caldera, tints it more weakly near bases Hell
/// holds, and restores the mission's own fog afterwards.
/// </summary>
internal static class HellAtmosphere
{
    private static readonly Color HellFogColor = new Color(0.24f, 0.055f, 0.03f, 1f);
    private static readonly Color HellAmbientColor = new Color(0.26f, 0.08f, 0.05f, 1f);

    private static GameObject holder;
    private static Volume volume;
    private static VolumeProfile profile;
    private static float weight, fogBlend;

    private static bool fogOverridden, savedFog;
    private static int fogScene;
    private static FogMode savedFogMode;
    private static Color savedFogColor, savedAmbientLight;
    private static float savedFogDensity, savedAmbientIntensity;

    internal static void Frame()
    {
        CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
        Camera camera = camMgr != null ? camMgr.mainCamera : null;
        bool inside = HellDimension.Inside;
        float target = inside ? 1f : 0f;
        if (camera != null && !inside)
        {
            Vector3 at = camera.transform.position;
            for (int i = 0; i < HellTerritory.Zones.Count; i++)
            {
                HellTerritory.Zone zone = HellTerritory.Zones[i];
                if (!zone.Controlled) continue;
                Vector3 delta = at - zone.Center.ToLocalPosition();
                target = Mathf.Max(target, HellRules.CorruptionWeight(new Vector2(delta.x, delta.z).magnitude, delta.y, zone.Radius) * .8f);
            }
        }
        weight = Mathf.MoveTowards(weight, target, Time.unscaledDeltaTime * 1.25f);
        UpdateRenderSettings(inside);

        // The scene can release the volume object independently of its runtime profile.
        if (holder == null || volume == null || profile == null)
        {
            ReleaseVolume();
            if (weight <= .001f) return;
            Volume native = LevelInfo.i != null ? LevelInfo.i.PostProcessing : null;
            if (native == null) return;
            holder = new GameObject("Hell Volcanic Atmosphere");
            if (Datum.origin != null) holder.transform.SetParent(Datum.origin, false);
            holder.layer = native.gameObject.layer;

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;

            SplitToning tone = profile.Add<SplitToning>();
            tone.shadows.Override(new Color(.48f, .46f, .52f));
            tone.highlights.Override(new Color(.61f, .49f, .4f));
            tone.balance.Override(-10f);

            ColorAdjustments color = profile.Add<ColorAdjustments>();
            color.colorFilter.Override(new Color(1.04f, .96f, .93f));
            color.contrast.Override(3f);
            color.saturation.Override(3f);

            Vignette vignette = profile.Add<Vignette>();
            vignette.color.Override(new Color(.14f, .012f, .008f, 1f));
            vignette.intensity.Override(.2f);
            vignette.smoothness.Override(.45f);

            Bloom bloom = profile.Add<Bloom>();
            bloom.intensity.Override(.48f);
            bloom.threshold.Override(.95f);
            bloom.scatter.Override(.58f);
            bloom.tint.Override(new Color(1f, .68f, .48f, 1f));

            volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = .9f;
            volume.sharedProfile = profile;
        }
        volume.weight = weight;
    }

    private static void UpdateRenderSettings(bool inside)
    {
        if (fogOverridden && fogScene != SceneManager.GetActiveScene().handle)
        {
            fogOverridden = false;
            fogBlend = 0f;
        }
        fogBlend = Mathf.MoveTowards(fogBlend, inside ? 1f : 0f, Time.unscaledDeltaTime * 1.5f);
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
        RenderSettings.fogColor = Color.Lerp(savedFogColor, HellFogColor, fogBlend);
        RenderSettings.fogDensity = Mathf.Lerp(savedFog ? savedFogDensity : 0.00005f, 0.00018f, fogBlend);
        RenderSettings.ambientLight = Color.Lerp(savedAmbientLight, HellAmbientColor, fogBlend);
        RenderSettings.ambientIntensity = Mathf.Lerp(savedAmbientIntensity, 1.15f, fogBlend);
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
    }
}
