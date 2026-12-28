using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects;

/// <summary>Keeps one shared material per name alive across scenes until it is released, and sets materials up for transparent or additive blending.</summary>
internal static class MaterialPool
{
    private static readonly Dictionary<string, Material> persistent = new Dictionary<string, Material>(StringComparer.Ordinal);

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

    public static void ConfigureTransparent(
        Material mat,
        bool zWrite = false,
        BlendMode srcBlend = BlendMode.SrcAlpha,
        BlendMode dstBlend = BlendMode.OneMinusSrcAlpha,
        CullMode cull = CullMode.Off)
    {
        if (mat == null) return;
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = (int)RenderQueue.Transparent;
        SetFloatIfPresent(mat, ShaderIds.Surface, 1f);
        SetFloatIfPresent(mat, ShaderIds.Blend, dstBlend == BlendMode.One ? 2f : 0f);
        SetFloatIfPresent(mat, ShaderIds.SrcBlend, (float)srcBlend);
        SetFloatIfPresent(mat, ShaderIds.DstBlend, (float)dstBlend);
        SetFloatIfPresent(mat, ShaderIds.SrcBlendAlpha, (float)BlendMode.One);
        SetFloatIfPresent(mat, ShaderIds.DstBlendAlpha, (float)BlendMode.OneMinusSrcAlpha);
        SetFloatIfPresent(mat, ShaderIds.ZWrite, zWrite ? 1f : 0f);
        SetFloatIfPresent(mat, ShaderIds.Cull, (float)cull);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.EnableKeyword("_ALPHABLEND_ON");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
    }

    private static void SetFloatIfPresent(Material mat, int propertyId, float value)
    {
        if (mat.HasProperty(propertyId)) mat.SetFloat(propertyId, value);
    }

    public static void Release(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (persistent.TryGetValue(key, out Material perm))
        {
            persistent.Remove(key);
            if (perm != null) UnityEngine.Object.Destroy(perm);
        }
    }

    public static void ReleaseAll()
    {
        foreach (Material perm in persistent.Values)
            if (perm != null) UnityEngine.Object.Destroy(perm);
        persistent.Clear();
    }
}
