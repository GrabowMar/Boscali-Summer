// Applies NVIDIA-recommended negative mipmap LOD bias (-log2(outputW / renderW)) to world
// textures only (skipping UI/font/icon atlases), restoring exact original values on disable.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Dlss;

internal sealed class DlssMipBiasController : IDisposable
{
    private const float RefreshIntervalSeconds = 30.0f;
    private const float PostSceneInitialDelaySeconds = 2.0f;
    private const float PostSceneRetryDelaySeconds = 8.0f;
    private const int MaxTrackedTextures = 4096;

    private readonly Dictionary<int, (WeakReference<Texture2D> Ref, float OriginalBias)> tracked =
        new Dictionary<int, (WeakReference<Texture2D>, float)>(512);
    private readonly List<int> deadKeys = new List<int>(64);

    private float activeBias;
    private float nextRefresh;
    private int pendingPostSceneScans;
    private float nextPostSceneScan;

    internal float ActiveBias => activeBias;

    internal void ScheduleSceneCatchup()
    {
        pendingPostSceneScans = 2;
        nextPostSceneScan = Time.unscaledTime + PostSceneInitialDelaySeconds;
    }

    internal void Update(float targetBias, bool forceScan = false)
    {
        bool changed = System.Math.Abs(targetBias - activeBias) > 0.01f;
        bool postSceneDue = pendingPostSceneScans > 0 && Time.unscaledTime >= nextPostSceneScan;

        if (!changed && !forceScan && !postSceneDue)
        {
            if (targetBias >= -0.001f || Time.unscaledTime < nextRefresh)
                return;
        }

        if (targetBias >= -0.001f)
        {
            RestoreAll();
            activeBias = 0f;
            return;
        }

        if (postSceneDue)
        {
            pendingPostSceneScans--;
            if (pendingPostSceneScans > 0)
                nextPostSceneScan = Time.unscaledTime + PostSceneRetryDelaySeconds;
        }

        activeBias = targetBias;
        nextRefresh = Time.unscaledTime + RefreshIntervalSeconds;
        ApplyToLoadedWorldTextures(targetBias);
    }

    internal void RestoreAll()
    {
        foreach (KeyValuePair<int, (WeakReference<Texture2D> Ref, float OriginalBias)> kvp in tracked)
        {
            if (kvp.Value.Ref.TryGetTarget(out Texture2D tex) && tex != null)
            {
                tex.mipMapBias = kvp.Value.OriginalBias;
            }
        }
        tracked.Clear();
        deadKeys.Clear();
        activeBias = 0f;
        nextRefresh = 0f;
        pendingPostSceneScans = 0;
        nextPostSceneScan = 0f;
    }

    public void Dispose() => RestoreAll();

    // Called only on mode/res change, scene catchup (+2s/+10s), or 30s steady-state cadence.
    private void ApplyToLoadedWorldTextures(float bias)
    {
        PruneDead();
        Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        for (int i = 0; i < textures.Length; i++)
        {
            Texture2D tex = textures[i];
            if (tex == null || tex.mipmapCount <= 1 || tex.width < 128 || tex.height < 128)
                continue;
            if (DlssMath.IsExcludedMipBiasTextureName(tex.name))
                continue;

            int id = tex.GetInstanceID();
            if (!tracked.TryGetValue(id, out (WeakReference<Texture2D> Ref, float OriginalBias) entry))
            {
                if (tracked.Count >= MaxTrackedTextures)
                    break;
                entry = (new WeakReference<Texture2D>(tex), tex.mipMapBias);
                tracked[id] = entry;
            }

            float desired = entry.OriginalBias + bias;
            if (System.Math.Abs(tex.mipMapBias - desired) > 0.01f)
                tex.mipMapBias = desired;
        }
    }

    private void PruneDead()
    {
        deadKeys.Clear();
        foreach (KeyValuePair<int, (WeakReference<Texture2D> Ref, float OriginalBias)> kvp in tracked)
        {
            if (!kvp.Value.Ref.TryGetTarget(out Texture2D tex) || tex == null)
                deadKeys.Add(kvp.Key);
        }
        for (int i = 0; i < deadKeys.Count; i++)
            tracked.Remove(deadKeys[i]);
        deadKeys.Clear();
    }
}
