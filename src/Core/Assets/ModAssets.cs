using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Util;
using UnityEngine;

namespace BoscaliSummer.Core.Assets
{
    internal static class ModAssets
    {
        private static readonly Dictionary<string, AssetBundle> open = new(StringComparer.Ordinal);

        // Cached, failures included, so callers keep their "attempted" semantics. Null if missing, over maxBytes or refused.
        // LoadFromMemory, not LoadFromStream: Unity reads a stream lazily from its native threads (async texture upload,
        // mip-limit reloads) relying on one shared position, and that race crashed the D3D12 texture code (2026-11-28/29 dumps).
        internal static AssetBundle Bundle(string logicalName, int maxBytes)
        {
            if (open.TryGetValue(logicalName, out AssetBundle cached)) return cached;
            AssetBundle bundle = null;
            try
            {
                byte[] bytes = EmbeddedResources.ReadAll(typeof(ModAssets).Assembly, logicalName, maxBytes);
                if (bytes != null) bundle = AssetBundle.LoadFromMemory(bytes);
            }
            catch (Exception error) { Debug.LogError("[Assets] " + logicalName + ": " + error.Message); }
            open[logicalName] = bundle;
            return bundle;
        }

        internal static void Release(string logicalName, bool unloadAllLoadedObjects)
        {
            if (!open.TryGetValue(logicalName, out AssetBundle bundle)) return;
            open.Remove(logicalName);
            if (bundle != null) bundle.Unload(unloadAllLoadedObjects);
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
