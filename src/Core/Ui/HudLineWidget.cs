using UnityEngine;

namespace BoscaliSummer.Core.Ui;

internal abstract class HudLineWidget : MonoBehaviour, ISceneService
{
    private HudLineHandle line;
    private int scheduleId;

    protected abstract string Owner { get; }
    protected abstract string ChannelKey { get; }
    protected virtual float RefreshSeconds => 0.25f;

    private void OnEnable()
    {
        if (scheduleId == 0)
            scheduleId = UiScheduler.Ensure().Register(
                UiScheduleTier.Custom,
                Step,
                () => isActiveAndEnabled && HudBus.Bound,
                RefreshSeconds,
                persistent: true);
    }

    private void OnDisable()
    {
        if (scheduleId != 0 && UiScheduler.Instance != null)
            UiScheduler.Instance.Unregister(scheduleId);
        scheduleId = 0;
        Release();
    }

    public void ResetForScene() => Release();

    private void OnDestroy()
    {
        if (scheduleId != 0 && UiScheduler.Instance != null)
            UiScheduler.Instance.Unregister(scheduleId);
        scheduleId = 0;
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
