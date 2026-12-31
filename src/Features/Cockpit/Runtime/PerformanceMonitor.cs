using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Watches frame times in flight and smoothly steps Boscali visual/optimization tiers via <see cref="FxBus.SetAdaptiveStep"/>
/// after sustained slow frames, then restores them once frame times recover.
/// </summary>
internal sealed class PerformanceMonitor : ITickRunner, ISceneService
{
    private readonly FrameBudgetPolicy policy = new FrameBudgetPolicy();
    private PerformanceSettings settings;
    private bool enabledSetting;
    private int appliedStep;
    private bool wasEnabled;

    public void Configure(PerformanceSettings config)
    {
        Unsubscribe();
        settings = config;
        if (settings != null) settings.Enabled.SettingChanged += OnEnabledChanged;
        enabledSetting = settings != null && settings.Enabled.Value;
        ResetForScene();
    }

    internal void Unsubscribe()
    {
        if (settings != null) settings.Enabled.SettingChanged -= OnEnabledChanged;
        settings = null;
        enabledSetting = false;
    }

    private void OnEnabledChanged(object sender, System.EventArgs e) =>
        enabledSetting = settings != null && settings.Enabled.Value;

    public void ResetForScene()
    {
        policy.Reset();
        appliedStep = 0;
        wasEnabled = false;
        FxBus.SetAdaptiveStep(0);
        FxBus.SetAdaptiveCap(null);
        AdaptiveBudgetReport.Enabled = AdaptiveBudgetReport.Reduced = false;
        AdaptiveBudgetReport.LastAverageMs = AdaptiveBudgetReport.LastFps = 0f;
    }

    public void Tick(float dt)
    {
        bool enabled = enabledSetting;
        AdaptiveBudgetReport.Enabled = enabled;
        if (!enabled)
        {
            if (wasEnabled) ResetForScene();
            return;
        }
        if (!wasEnabled)
        {
            wasEnabled = true;
            policy.Reset();
        }
        bool active = Time.timeScale > 0.5f && !GameplayUI.GameIsPaused &&
            !DynamicMap.mapMaximized &&
            GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null;
        policy.Observe(Time.unscaledDeltaTime, active);
        AdaptiveBudgetReport.LastAverageMs = policy.LastAverageMs;
        AdaptiveBudgetReport.LastFps =
            policy.LastAverageMs > 0.01f ? 1000f / policy.LastAverageMs : 0f;
        if (appliedStep == policy.Step) return;
        appliedStep = policy.Step;
        AdaptiveBudgetReport.Reduced = appliedStep > 0;
        FxBus.SetAdaptiveStep(appliedStep);
        Plugin.Logger?.LogInfo("Performance: adaptive FX relief step " + appliedStep +
            " (visual=" + FxBus.EffectiveVisualTier + ", opt=" + FxBus.EffectiveOptTier +
            ") after " + policy.LastAverageMs.ToString("F1") + " ms average frames.");
    }
}
