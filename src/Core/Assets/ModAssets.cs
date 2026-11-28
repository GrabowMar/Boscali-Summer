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
    }
}
