using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Core.Ui;

internal enum UiScheduleTier
{
    Immediate = 0,
    Fast = 1,
    Anim = 2,
    Slow = 3,
    Custom = 4,
}

internal sealed class UiScheduler : MonoBehaviour, ISceneService
{
    private const float FastInterval = 0.1f;
    private const float AnimInterval = 1f / 15f;
    private const float SlowInterval = 0.5f;

    private struct TaskEntry
    {
        public int Id;
        public UiScheduleTier Tier;
        public float Interval;
        public float NextRun;
        public Action Callback;
        public Func<bool> IsVisible;
        public bool Dirty;
        public bool Persistent;
    }

    private readonly List<TaskEntry> entries = new List<TaskEntry>(32);
    private int nextId = 1;
    private bool dispatching;
    private bool pendingCompact;

    internal static UiScheduler Instance { get; private set; }

    internal static UiScheduler Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("BoscaliSummer.UiScheduler") { hideFlags = HideFlags.HideAndDontSave };
        if (Application.isPlaying) DontDestroyOnLoad(go);
        return go.AddComponent<UiScheduler>();
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    internal int Register(
        UiScheduleTier tier,
        Action callback,
        Func<bool> isVisible = null,
        float customIntervalSeconds = 0.25f,
        bool persistent = true)
    {
        if (callback == null) return 0;
        int id = nextId++;
        float interval = tier switch
        {
            UiScheduleTier.Immediate => 0f,
            UiScheduleTier.Fast => FastInterval,
            UiScheduleTier.Anim => AnimInterval,
            UiScheduleTier.Slow => SlowInterval,
            _ => customIntervalSeconds <= 0f ? 0f : customIntervalSeconds,
        };
        entries.Add(new TaskEntry
        {
            Id = id,
            Tier = tier,
            Interval = interval,
            NextRun = 0f,
            Callback = callback,
            IsVisible = isVisible,
            Dirty = tier == UiScheduleTier.Immediate,
            Persistent = persistent,
        });
        return id;
    }

    internal void Unregister(int id)
    {
        if (id <= 0) return;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Id != id) continue;
            if (dispatching)
            {
                TaskEntry e = entries[i];
                e.Id = 0;
                e.Callback = null;
                e.IsVisible = null;
                entries[i] = e;
                pendingCompact = true;
            }
            else
            {
                entries.RemoveAt(i);
            }
            return;
        }
    }

    internal void MarkDirty(int id)
    {
        if (id <= 0) return;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Id != id) continue;
            TaskEntry e = entries[i];
            e.Dirty = true;
            e.NextRun = 0f;
            entries[i] = e;
            return;
        }
    }

    public void ResetForScene()
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Id <= 0) continue;
            if (!entries[i].Persistent)
            {
                if (dispatching)
                {
                    TaskEntry dead = entries[i];
                    dead.Id = 0;
                    dead.Callback = null;
                    dead.IsVisible = null;
                    entries[i] = dead;
                    pendingCompact = true;
                }
                else
                {
                    entries.RemoveAt(i);
                }
                continue;
            }
            TaskEntry e = entries[i];
            e.NextRun = 0f;
            entries[i] = e;
        }
        if (!dispatching) pendingCompact = false;
    }

    private void OnDestroy()
    {
        entries.Clear();
        if (!dispatching) pendingCompact = false;
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (entries.Count == 0) return;
        float now = Time.unscaledTime;
        dispatching = true;
        try
        {
            for (int i = 0; i < entries.Count; i++)
            {
                TaskEntry e = entries[i];
                if (e.Id <= 0) continue;
                if (e.IsVisible != null)
                {
                    bool visible;
                    try { visible = e.IsVisible(); }
                    catch (Exception ex) { PatchGuard.Report("UiScheduler.Visible", ex); continue; }
                    if (!visible || entries[i].Id <= 0) continue;
                }

                if (e.Tier == UiScheduleTier.Immediate)
                {
                    if (!e.Dirty) continue;
                    e.Dirty = false;
                    entries[i] = e;
                }
                else if (e.Interval > 0f)
                {
                    if (now < e.NextRun) continue;
                    e.NextRun = now + e.Interval;
                    entries[i] = e;
                }

                try
                {
                    e.Callback();
                }
                catch (Exception ex)
                {
                    PatchGuard.Report("UiScheduler.Run", ex);
                }
            }
        }
        finally
        {
            dispatching = false;
            if (pendingCompact)
            {
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    if (entries[i].Id <= 0) entries.RemoveAt(i);
                }
                pendingCompact = false;
            }
        }
    }
}
