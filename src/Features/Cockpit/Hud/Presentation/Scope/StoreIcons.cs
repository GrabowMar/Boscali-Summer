using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
    internal enum ArtKind : byte { None, Mask, Additive }

    internal static class StoreIcons
    {
        private struct Entry
        {
            public Sprite Sprite;
            public ArtBounds Ink;
        }

        private sealed class Baked
        {
            public Texture2D Texture;
            public ArtBounds Ink;
        }

        private static readonly List<Entry> entries = new List<Entry>(80);
        private static readonly Dictionary<Sprite, int> ids = new Dictionary<Sprite, int>(80);
        private static readonly StoreMaskCache<Baked> masks = new StoreMaskCache<Baked>();

        private static readonly HashSet<int> failed = new HashSet<int>();

        private static readonly int[] queue = new int[8];
        private static int queued;

        public static Material Material;

        public static int Id(Sprite sprite)
        {
            if (sprite == null) return 0;
            if (ids.TryGetValue(sprite, out int id)) return id;
            if (!StoreArtBounds.TryGet(sprite.name, out ArtBounds ink)) ink = ArtBounds.Whole;
            entries.Add(new Entry { Sprite = sprite, Ink = ink });
            id = entries.Count;
            ids[sprite] = id;
            return id;
        }

        private static Sprite SpriteOf(int id) => id > 0 && id <= entries.Count ? entries[id - 1].Sprite : null;

        public static Sprite Get(int id)
        {
            Sprite sprite = SpriteOf(id);
            return sprite != null && !sprite.packed && sprite.texture != null ? sprite : null;
        }

        public static ArtKind Pick(int id, out ArtBounds ink, out float width, out float height)
        {
            ink = ArtBounds.Whole;
            width = height = 0f;
            Sprite sprite = SpriteOf(id);
            if (sprite == null || sprite.texture == null) return ArtKind.None;
            int key = sprite.GetInstanceID();
            if (masks.TryGet(key, out Baked baked))
            {
                ink = baked.Ink;
                width = baked.Texture.width;
                height = baked.Texture.height;
                return ArtKind.Mask;
            }
            if (!failed.Contains(key))
            {
                Queue(id);
                return ArtKind.None;
            }
            sprite = Get(id);
            if (sprite == null || Material == null) return ArtKind.None;
            ink = entries[id - 1].Ink;
            width = sprite.rect.width;
            height = sprite.rect.height;
            return ArtKind.Additive;
        }

        public static Texture2D MaskOf(int id)
        {
            Sprite sprite = SpriteOf(id);
            return sprite != null && masks.TryGet(sprite.GetInstanceID(), out Baked baked) ? baked.Texture : null;
        }

        private static void Queue(int id)
        {
            for (int i = 0; i < queued; i++) if (queue[i] == id) return;
            if (queued < queue.Length) queue[queued++] = id;
        }

        public static void Bake()
        {
            while (queued > 0)
            {
                int id = queue[0];
                Array.Copy(queue, 1, queue, 0, --queued);
                Sprite sprite = SpriteOf(id);
                if (sprite == null || sprite.texture == null) continue;
                int key = sprite.GetInstanceID();
                if (failed.Contains(key) || masks.TryGet(key, out _)) continue;
                Baked baked = null;
                try { baked = BakeOne(sprite); }
                catch (Exception e) { BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.StoreMask", e); }
                if (baked == null) failed.Add(key);
                else Release(masks.Add(key, baked));
                return;
            }
        }

        private static Baked BakeOne(Sprite sprite)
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
                texture.Apply(false, false);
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
            if (baked == null || baked.Texture == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(baked.Texture);
            else UnityEngine.Object.DestroyImmediate(baked.Texture);
        }

        public static void Clear()
        {
            masks.Clear(Release);
            failed.Clear();
            queued = 0;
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
}
