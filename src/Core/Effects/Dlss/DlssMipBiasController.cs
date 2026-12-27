// Applies NVIDIA-recommended negative mipmap LOD bias (-log2(outputW / renderW)) to world
// textures only (skipping UI/font/icon atlases), restoring exact original values on disable.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Dlss;

internal sealed class DlssMipBiasController : IDisposable
{
    private const float RefreshIntervalSeconds = 3.0f;
    private const int MaxTrackedTextures = 4096;

    private readonly Dictionary<int, (WeakReference<Texture2D> Ref, float OriginalBias)> tracked =
        new Dictionary<int, (WeakReference<Texture2D>, float)>(512);
    private readonly List<int> deadKeys = new List<int>(64);

    private float activeBias;
    private float nextRefresh;

    internal float ActiveBias => activeBias;

    internal void Update(float targetBias, bool forceScan = false)
    {
        bool changed = System.Math.Abs(targetBias - activeBias) > 0.01f;
        if (!changed && !forceScan)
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
    }

    public void Dispose() => RestoreAll();

    // Called only on low-frequency cadence (3s) or DLSS mode change — never from Update/LateUpdate/FixedUpdate.
    private void ApplyToLoadedWorldTextures(float bias)
    {
        PruneDead();
        Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        for (int i = 0; i < textures.Length; i++)
        {
            Texture2D tex = textures[i];
            if (tex == null || tex.mipmapCount <= 1 || tex.width < 128 || tex.height < 128)
                continue;
            if (IsExcludedUiOrFont(tex))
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

    private static bool IsExcludedUiOrFont(Texture2D tex)
    {
        string name = tex.name;
        if (string.IsNullOrEmpty(name)) return false;
        return name.IndexOf("Font", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("SDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Atlas", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Cursor", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Icon", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("LUT", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Noise", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Ramp", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("NOAvionics", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
