using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using BoscaliSummer.Features.Progression.Runtime;

namespace BoscaliSummer.Features.Progression.Presentation
{
    internal static class EmblemRenderer
    {
        public const int CardSize = 128;

        public const int PaintSize = 512;

        private const int MaximumCachedDesigns = 64;
        private const int MaximumCachedFiles = 16;

        private static readonly Dictionary<EmblemDesign, Sprite> designs = new Dictionary<EmblemDesign, Sprite>();
        private static readonly Queue<EmblemDesign> designOrder = new Queue<EmblemDesign>(MaximumCachedDesigns);
        private static readonly Dictionary<string, Sprite> files =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private static readonly byte[] cardPixels = new byte[CardSize * CardSize * 4];

        public static string Directory
        {
            get
            {
                try { return Path.Combine(BepInEx.Paths.ConfigPath, "BoscaliSummer", "Emblems"); }
                catch (Exception) { return string.Empty; }
            }
        }

        public static string[] ScanFiles()
        {
            try
            {
                string dir = Directory;
                if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir))
                    return Array.Empty<string>();
                string[] found = System.IO.Directory.GetFiles(dir, "*.png", SearchOption.TopDirectoryOnly);
                Array.Sort(found, StringComparer.OrdinalIgnoreCase);
                var result = new List<string>(Mathf.Min(found.Length, MaximumCachedFiles));
                for (int i = 0; i < found.Length && result.Count < MaximumCachedFiles; i++)
                {
                    try
                    {
                        if (new FileInfo(found[i]).Length <= 1 << 20) result.Add(found[i]);
                    }
                    catch (Exception) { }
                }
                return result.ToArray();
            }
            catch (Exception) { return Array.Empty<string>(); }
        }

        public static Sprite Procedural(EmblemDesign design)
        {
            if (designs.TryGetValue(design, out Sprite cached) && cached != null) return cached;
            if (designs.Count >= MaximumCachedDesigns && designOrder.Count > 0)
            {
                EmblemDesign oldest = designOrder.Dequeue();
                if (designs.TryGetValue(oldest, out Sprite evicted) && evicted != null)
                {
                    UnityEngine.Object.Destroy(evicted.texture);
                    UnityEngine.Object.Destroy(evicted);
                }
                designs.Remove(oldest);
            }
            Sprite sprite = Wrap(Card(design));
            if (!designs.ContainsKey(design)) designOrder.Enqueue(design);
            designs[design] = sprite;
            return sprite;
        }

        public static byte[] PaintPixels(EmblemDesign design, EmblemFinish finish)
        {
            var pixels = new byte[PaintSize * PaintSize * 4];
            EmblemRaster.Render(design, finish, PaintSize, false, pixels);
            return pixels;
        }

        public static Texture2D PaintTexture(byte[] pixels)
        {
            Texture2D texture = Blank(PaintSize, "BoscaliEmblemPaint");
            texture.SetPixelData(pixels, 0);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return texture;
        }

        internal static Texture2D Card(EmblemDesign design, Texture2D reuse = null)
        {
            EmblemRaster.Render(design, EmblemFinish.Colour, CardSize, true, cardPixels);
            Texture2D texture = reuse != null ? reuse : Blank(CardSize, "BoscaliEmblem");
            texture.SetPixelData(cardPixels, 0);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return texture;
        }

        internal static Sprite Wrap(Texture2D texture)
        {
            Sprite sprite = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = texture.name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static Texture2D Blank(int size, string name) =>
            new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = name,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };

        public static Sprite File(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (files.TryGetValue(path, out Sprite cached) && cached != null) return cached;
            if (files.Count >= MaximumCachedFiles) return null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 1 << 20) return null;
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "BoscaliEmblem_" + Path.GetFileNameWithoutExtension(path),
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                if (!ImageConversion.LoadImage(texture, System.IO.File.ReadAllBytes(path), false) ||
                    texture.width < 8 || texture.height < 8 || texture.width > 512 || texture.height > 512)
                {
                    UnityEngine.Object.Destroy(texture);
                    return null;
                }
                Sprite sprite = Wrap(texture);
                files[path] = sprite;
                return sprite;
            }
            catch (Exception) { return null; }
        }
    }

    internal sealed class EmblemCanvas
    {
        private Texture2D texture;
        private Sprite sprite;
        private EmblemDesign drawn;

        public Sprite Draw(EmblemDesign design)
        {
            if (sprite != null && drawn == design) return sprite;
            texture = EmblemRenderer.Card(design, texture);
            if (sprite == null) sprite = EmblemRenderer.Wrap(texture);
            drawn = design;
            return sprite;
        }
    }
}
