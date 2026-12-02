using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BoscaliSummer.Core.Util;
using UnityEngine;

namespace BoscaliSummer.Core.Assets
{
    internal static class ModAssets
    {
        private static readonly Dictionary<string, AssetBundle> open = new(StringComparer.Ordinal);

        // Cached, failures included, so callers keep their "attempted" semantics. Null if missing, over maxBytes or refused.
        // Never LoadFromStream: Unity reads a stream lazily from its native threads (async texture upload, mip-limit
        // reloads) relying on one shared position, and that race crashed the D3D12 texture code (2026-11-28/29 dumps).
        internal static AssetBundle Bundle(string logicalName, int maxBytes)
        {
            if (open.TryGetValue(logicalName, out AssetBundle cached)) return cached;
            AssetBundle bundle = null;
            try { bundle = Load(typeof(ModAssets).Assembly, logicalName, maxBytes); }
            catch (Exception error) { Debug.LogError("[Assets] " + logicalName + ": " + error.Message); }
            open[logicalName] = bundle;
            return bundle;
        }

        private static bool pruned;

        // From a file in BepInEx/cache: LoadFromMemory held every bundle twice, as a managed array (Mono never returns
        // that heap) and again as Unity's native copy. Any cache trouble falls back to LoadFromMemory.
        private static AssetBundle Load(Assembly assembly, string logicalName, int maxBytes)
        {
            try
            {
                string file = Extract(assembly, logicalName, maxBytes);
                AssetBundle fromFile = file != null ? AssetBundle.LoadFromFile(file) : null;
                if (fromFile != null) return fromFile;
            }
            catch (Exception error) { Debug.LogWarning("[Assets] " + logicalName + " cache: " + error.Message); }
            byte[] bytes = EmbeddedResources.ReadAll(assembly, logicalName, maxBytes);
            return bytes != null ? AssetBundle.LoadFromMemory(bytes) : null;
        }

        private static string Extract(Assembly assembly, string logicalName, int maxBytes)
        {
            using (Stream resource = assembly.GetManifestResourceStream(logicalName))
            {
                if (resource == null || resource.Length <= 0 || resource.Length > maxBytes) return null;
                // Keyed by build id, so a new DLL never reads an old bundle; older builds' folders are removed once.
                // Own subfolder: the parent is shared with the voice, radio and scenario media caches.
                string home = Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer", "Bundles");
                string folder = Path.Combine(home, assembly.ManifestModule.ModuleVersionId.ToString("N"));
                string file = Path.Combine(folder, logicalName);
                if (File.Exists(file) && new FileInfo(file).Length == resource.Length) return file;
                Directory.CreateDirectory(folder);
                if (!pruned)
                {
                    pruned = true;
                    foreach (string other in Directory.GetDirectories(home))
                        if (!string.Equals(other, folder, StringComparison.OrdinalIgnoreCase))
                            try { Directory.Delete(other, true); } catch (Exception) { }
                }
                string partial = file + ".tmp";
                using (FileStream output = File.Create(partial)) resource.CopyTo(output);
                if (File.Exists(file)) File.Delete(file);
                File.Move(partial, file);
                return file;
            }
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
