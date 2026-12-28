using System;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Base for a component that shows one status line on the HUD, like the radio or city battle line: refreshes it a few times
/// a second and gives it back when not wanted.
/// </summary>
internal abstract class HudLineWidget : MonoBehaviour, ISceneService
{
    private HudLineHandle line;
    private Action unregisterSchedule;

    protected abstract string Owner { get; }
    protected abstract string ChannelKey { get; }
    protected virtual float RefreshSeconds => 0.25f;

    private void OnEnable()
    {
        if (unregisterSchedule == null && CoreLoop.Live != null)
            unregisterSchedule = CoreLoop.Live.RegisterEvery(
                "hud-line",
                RefreshSeconds,
                OnScheduledTick,
                unscaled: true,
                label: Owner);
    }

    private void OnScheduledTick()
    {
        if (isActiveAndEnabled && HudBus.Bound) Step();
    }

    private void OnDisable()
    {
        unregisterSchedule?.Invoke();
        unregisterSchedule = null;
        Release();
    }

    public void ResetForScene() => Release();

    private void OnDestroy()
    {
        unregisterSchedule?.Invoke();
        unregisterSchedule = null;
        Release();
    }

    private void Step()
    {
        if (!HudBus.Bound) return;
        if (!WantsLine())
        {
            Release();
            return;
        }

        if (line == null) line = HudBus.Acquire(Owner, ChannelKey, "widget");
        if (line == null) return;
        Write(line);
    }

    protected virtual bool WantsLine() => true;

    protected abstract void Write(HudLineHandle line);

    private void Release()
    {
        if (line == null) return;
        line.Release();
        line = null;
    }
}
