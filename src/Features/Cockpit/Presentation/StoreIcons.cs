using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>The game's weapon pictures as clean white masks, so they take the HUD's own colour and no black box darkens the glass.</summary>
internal static class StoreIcons
{
    private sealed class Baked
    {
        public Texture2D Texture;
        public ArtBounds Ink;
    }

    private static readonly List<Sprite> sprites = new List<Sprite>(80);
    private static readonly Dictionary<Sprite, int> ids = new Dictionary<Sprite, int>(80);
    private static readonly StoreMaskCache<Baked> masks = new StoreMaskCache<Baked>();
    private static readonly HashSet<int> failed = new HashSet<int>();

    public static int Id(Sprite sprite)
    {
        if (sprite == null) return 0;
        if (ids.TryGetValue(sprite, out int id)) return id;
        sprites.Add(sprite);
        return ids[sprite] = sprites.Count;
    }

    /// <summary>The mask of a picture and the part of it that has ink; it is made on first use.</summary>
    public static bool TryGet(int id, out Texture2D mask, out ArtBounds ink)
    {
        mask = null;
        ink = ArtBounds.Whole;
        Sprite sprite = id > 0 && id <= sprites.Count ? sprites[id - 1] : null;
        if (sprite == null || sprite.texture == null) return false;
        int key = sprite.GetInstanceID();
        if (!masks.TryGet(key, out Baked baked))
        {
            if (failed.Contains(key)) return false;
            try { baked = Bake(sprite); }
            catch (Exception e) { PatchGuard.Report("Hud.StoreMask", e); }
            if (baked == null) { failed.Add(key); return false; }
            Release(masks.Add(key, baked));
        }
        mask = baked.Texture;
        ink = baked.Ink;
        return true;
    }

    private static Baked Bake(Sprite sprite)
    {
        Texture source = sprite.texture;
        Rect part = sprite.packed ? sprite.textureRect : sprite.rect;
        int w = Mathf.RoundToInt(part.width), h = Mathf.RoundToInt(part.height);
        if (w < 1 || h < 1 || Math.Max(w, h) > StoreMask.MaxSide) return null;
        RenderTexture previous = RenderTexture.active, temporary = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "BoscaliHud_StoreMask_" + sprite.name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        bool ok = false;
        try
        {
            Graphics.Blit(source, temporary, new Vector2(part.width / source.width, part.height / source.height), new Vector2(part.x / source.width, part.y / source.height));
            RenderTexture.active = temporary;
            texture.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, false);
            byte[] pixels = texture.GetRawTextureData();
            if (!StoreMask.Convert(pixels, w, h, out ArtBounds ink)) return null;
            texture.LoadRawTextureData(pixels);
            texture.Apply(false, true);
            ok = true;
            return new Baked { Texture = texture, Ink = ink };
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);
            if (!ok) UnityEngine.Object.Destroy(texture);
        }
    }

    private static void Release(Baked baked)
    {
        if (baked != null && baked.Texture != null) UnityEngine.Object.Destroy(baked.Texture);
    }

    public static void Clear()
    {
        masks.Clear(Release);
        failed.Clear();
        sprites.Clear();
        ids.Clear();
    }
}

internal readonly struct ArtSlot
{
    public readonly int Icon;
    public readonly ArtPlace Place;
    public readonly ScopeTone Tone;
    public readonly float Alpha;
    public readonly bool Mask;

    public ArtSlot(int icon, in ArtPlace place, ScopeTone tone, float alpha, bool mask) { Icon = icon; Place = place; Tone = tone; Alpha = alpha; Mask = mask; }
}
