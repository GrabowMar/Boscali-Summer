using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Watches frame times in flight and turns the mod's own visual effects down to low after sustained low FPS, then back up
/// once frames recover.
/// </summary>
internal sealed class PerformanceMonitor : ITickRunner, ISceneService
{
    private readonly FrameBudgetPolicy policy = new FrameBudgetPolicy();
    private PerformanceSettings settings;
    private bool appliedReduction;
    private bool wasEnabled;

    public void Configure(PerformanceSettings config)
    {
        settings = config;
        ResetForScene();
    }

    public void ResetForScene()
    {
        policy.Reset();
        appliedReduction = false;
        wasEnabled = false;
        FxBus.SetAdaptiveCap(null);
        AdaptiveBudgetReport.Enabled = AdaptiveBudgetReport.Reduced = false;
        AdaptiveBudgetReport.LastAverageMs = AdaptiveBudgetReport.LastFps = 0f;
    }

    public void Tick(float dt)
    {
        bool enabled = settings != null && settings.Enabled.Value;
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
        if (appliedReduction == policy.Reduced) return;
        appliedReduction = policy.Reduced;
        AdaptiveBudgetReport.Reduced = appliedReduction;
        FxBus.SetAdaptiveCap(appliedReduction ? FxQuality.Low : (FxQuality?)null);
        Plugin.Logger?.LogInfo("Performance: Boscali cosmetic budget " +
            (appliedReduction ? "reduced" : "restored") +
            " after " + policy.LastAverageMs.ToString("F1") + " ms average frames.");
    }
}
