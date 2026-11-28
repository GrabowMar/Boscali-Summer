using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BoscaliSummer.Core.Assets
{
    internal static class ModAssets
    {
        // The stream must outlive the bundle: LoadFromStream reads lazily.
        private static readonly Dictionary<string, KeyValuePair<AssetBundle, Stream>> open = new(StringComparer.Ordinal);

        // Cached, failures included, so callers keep their "attempted" semantics. Null if missing, over maxBytes or refused.
        internal static AssetBundle Bundle(string logicalName, long maxBytes)
        {
            if (open.TryGetValue(logicalName, out KeyValuePair<AssetBundle, Stream> entry)) return entry.Key;
            AssetBundle bundle = null;
            Stream stream = null;
            try
            {
                stream = typeof(ModAssets).Assembly.GetManifestResourceStream(logicalName);
                if (stream != null && stream.Length > 0 && stream.Length <= maxBytes) bundle = AssetBundle.LoadFromStream(stream);
            }
            catch (Exception error) { Debug.LogError("[Assets] " + logicalName + ": " + error.Message); }
            if (bundle == null && stream != null)
            {
                stream.Dispose();
                stream = null;
            }
            open[logicalName] = new KeyValuePair<AssetBundle, Stream>(bundle, stream);
            return bundle;
        }

        internal static void Release(string logicalName, bool unloadAllLoadedObjects)
        {
            if (!open.TryGetValue(logicalName, out KeyValuePair<AssetBundle, Stream> entry)) return;
            open.Remove(logicalName);
            if (entry.Key != null) entry.Key.Unload(unloadAllLoadedObjects);
            if (entry.Value != null) entry.Value.Dispose();
        }

        internal static void UseGameShaders(GameObject root)
        {
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials) UseGameShader(m);
        }

        internal static void UseGameShader(Material m)
        {
            Shader native = m != null && m.shader != null ? Shader.Find(m.shader.name) : null;
            if (native == null) return;
            int queue = m.renderQueue;
            m.shader = native;
            m.renderQueue = queue;
        }

        // Needs a readable RGBA32 texture. Normals become DXT5nm (r=1, g=y, a=x): URP's UnpackNormalmapRGorAG does a*=r and reads .ag,
        // so it decodes today's RGB (a=1) and this layout the same way.
        internal static void CompressGpu(Texture2D texture, bool normal)
        {
            if (normal)
            {
                Color32[] pixels = texture.GetPixels32();
                for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, pixels[i].g, 0, pixels[i].r);
                texture.SetPixels32(pixels);
            }
            texture.Apply(true, false);
            if (SystemInfo.SupportsTextureFormat(TextureFormat.DXT5)) texture.Compress(true);
            texture.Apply(false, true);
        }
    }
}
