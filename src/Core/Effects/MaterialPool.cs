using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects;

internal static class MaterialPool
{
    private static readonly Dictionary<string, Material> persistent = new Dictionary<string, Material>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Material> sceneClones = new Dictionary<string, Material>(StringComparer.Ordinal);

    public static bool IsUsable(Shader shader) => shader != null && shader.isSupported;

    public static Material GetOrCreate(string key, Shader shader)
    {
        if (string.IsNullOrEmpty(key) || !IsUsable(shader)) return null;
        if (persistent.TryGetValue(key, out Material existing) && existing != null && existing.shader == shader)
            return existing;

        if (existing != null) UnityEngine.Object.Destroy(existing);
        var created = new Material(shader) { name = key, hideFlags = HideFlags.HideAndDontSave };
        persistent[key] = created;
        return created;
    }

    public static Material Clone(string key, Material source)
    {
        if (string.IsNullOrEmpty(key) || source == null) return null;
        if (sceneClones.TryGetValue(key, out Material existing) && existing != null)
            return existing;

        var created = new Material(source) { name = key, hideFlags = HideFlags.DontSave };
        sceneClones[key] = created;
        return created;
    }

    public static void Release(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (persistent.TryGetValue(key, out Material perm))
        {
            persistent.Remove(key);
            if (perm != null) UnityEngine.Object.Destroy(perm);
        }
        if (sceneClones.TryGetValue(key, out Material clone))
        {
            sceneClones.Remove(key);
            if (clone != null) UnityEngine.Object.Destroy(clone);
        }
    }

    public static void ReleaseScene()
    {
        foreach (Material clone in sceneClones.Values)
            if (clone != null) UnityEngine.Object.Destroy(clone);
        sceneClones.Clear();
    }

    public static void ReleaseAll()
    {
        ReleaseScene();
        foreach (Material perm in persistent.Values)
            if (perm != null) UnityEngine.Object.Destroy(perm);
        persistent.Clear();
    }
}
