using UnityEngine;
using BoscaliSummer.Features.Cockpit.Patches;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal sealed class RenderTuning : MonoBehaviour, ISceneService
{
    private Camera reliefCamera;
    private PerformanceSettings settings;
    private bool active;

    private bool Usable => active && settings != null && !Application.isBatchMode && !GameManager.IsHeadless;

    internal bool IndependentSharpening => Usable && settings.IndependentSharpening.Value;
    internal float SharpenStrength
    {
        get
        {
            if (!Usable) return 0f;
            float value = settings.IndependentSharpenStrength.Value;
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
        }
    }

    public void Configure(PerformanceSettings config)
    {
        settings = config;
        active = isActiveAndEnabled && settings != null;
        ResetForScene();
    }

    public void ResetForScene() => reliefCamera = null;

    private void OnEnable() => active = isActiveAndEnabled && settings != null;

    private void OnDisable()
    {
        active = false;
        reliefCamera = null;
    }

    private void OnDestroy()
    {
        OnDisable();
        settings = null;
    }

    internal void RegisterReliefCamera(Camera camera) => reliefCamera = camera;

    internal void UnregisterReliefCamera(Camera camera)
    {
        if (ReferenceEquals(reliefCamera, camera)) reliefCamera = null;
    }

    internal bool SkipReliefAo(Camera camera, object feature)
    {
        if (!Usable || reliefCamera == null || !ReferenceEquals(camera, reliefCamera)) return false;
        return settings.SkipReliefAmbientOcclusion.Value && ReliefAmbientOcclusionPatch.IsLightingOnly(feature);
    }
}
