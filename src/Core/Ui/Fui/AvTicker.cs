using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

public enum AvTickRate { Fast, Slow }

/// <summary>
/// Runs the refresh callbacks of a visible panel ten times or twice a second, skipping those of tabs that are not open, and
/// recolours all its widgets when the theme changes.
/// </summary>
public sealed class AvTicker : MonoBehaviour
{
    public const int MaxEntries = 512;

    public AvConsole Console { get; internal set; }
    private static readonly ProfilerMarker TickMarker = new ProfilerMarker("NOA.UI.Tick");
    private static readonly ProfilerMarker RestyleMarker = new ProfilerMarker("NOA.UI.Restyle");

    private struct Entry { public int Page; public AvTickRate Rate; public Action Tick; }
    private readonly List<Entry> entries = new List<Entry>(32);
    private readonly List<AvPart> parts = new List<AvPart>(64);
    private float nextFast, nextSlow;
    private int generation = -1;
    private int liveRevision = -1;
    private int lookRevision = -1;
    private long nextLayoutPass;
    private Canvas ownCanvas;
    private bool canvasChecked, wasInvisible;

    internal long LayoutPass { get; private set; }

    private int activePage;
    public int ActivePage
    {
        get => activePage;
        set
        {
            if (activePage == value) return;
            activePage = value;
            nextFast = nextSlow = float.NegativeInfinity;
        }
    }

    public Action Shown;
    public Action Frame;

    private void OnDestroy()
    {
        Console?.Unregister();
        Console = null;
    }

    private void OnEnable()
    {
        nextFast = nextSlow = float.NegativeInfinity;
        if (Application.isPlaying) Shown?.Invoke();
    }

    public bool Add(int page, AvTickRate rate, Action tick)
    {
        if (tick == null || entries.Count >= MaxEntries) return false;
        entries.Add(new Entry { Page = page, Rate = rate, Tick = tick });
        return true;
    }

    public void Register(AvPart part) { if (part != null && parts.Count < 4096) parts.Add(part); }

    public void RestyleAll()
    {
        using (RestyleMarker.Auto())
            for (int i = 0; i < parts.Count; i++) parts[i].Restyle();
        generation = AvStyleHost.FuiGeneration;
        liveRevision = AvTheme.LiveRevision;
        lookRevision = AvConsoleLook.Revision;
    }

    private bool IsCanvasVisible()
    {
        if (!gameObject.activeInHierarchy) return false;
        if (!canvasChecked)
        {
            canvasChecked = true;
            ownCanvas = GetComponentInParent<Canvas>();
        }
        if (ownCanvas == null) return true;
        Canvas root = ownCanvas.rootCanvas;
        return ownCanvas.isActiveAndEnabled && (root == null || root.isActiveAndEnabled);
    }

    private void Update()
    {
        if (!IsCanvasVisible())
        {
            wasInvisible = true;
            return;
        }
        if (wasInvisible)
        {
            wasInvisible = false;
            nextFast = nextSlow = float.NegativeInfinity;
        }
        Frame?.Invoke();
        if (generation != AvStyleHost.FuiGeneration ||
            liveRevision != AvTheme.LiveRevision ||
            lookRevision != AvConsoleLook.Revision)
            RestyleAll();
        if (entries.Count == 0) return;
        float now = Time.unscaledTime;
        bool fast = now >= nextFast, slow = now >= nextSlow;
        if (!fast && !slow) return;
        if (fast) nextFast = now + 0.1f;
        if (slow) nextSlow = now + 0.5f;
        Run(fast, slow);
    }

    public void TickNow(bool slow = true) => Run(true, slow);

    private void Run(bool fast, bool slow)
    {
        using (TickMarker.Auto())
        {
            long previousPass = LayoutPass;
            LayoutPass = ++nextLayoutPass;
            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    Entry e = entries[i];
                    if (e.Page >= 0 && e.Page != ActivePage) continue;
                    if ((e.Rate == AvTickRate.Fast && fast) || (e.Rate == AvTickRate.Slow && slow))
                    {
                        try { e.Tick(); }
                        catch (Exception ex) { Debug.LogWarning("[NOAvionics] tick failed and was removed: " + ex.Message); entries.RemoveAt(i); i--; }
                    }
                }
            }
            finally { LayoutPass = previousPass; }
        }
    }
}
