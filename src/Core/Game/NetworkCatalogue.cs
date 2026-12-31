using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Tracks custom <see cref="Encyclopedia.IndexLookup"/> additions from World and Aircraft extensions, computes a
/// deterministic wire-compatible catalogue signature, and isolates modded lobbies via <see cref="Application.version"/>
/// while keeping client-only installs (zero custom network definitions) compatible with vanilla lobbies.
/// </summary>
internal static class NetworkCatalogue
{
    private static bool finalized;
    private static int vanillaCount;

    /// <summary>Deterministic 64-bit signature of custom Encyclopedia entries + ContentPack; 0L when vanilla-compatible.</summary>
    internal static long Signature { get; private set; }

    /// <summary>Number of custom definitions appended after vanilla's Encyclopedia entries.</summary>
    internal static int CustomCount { get; private set; }

    /// <summary>Bumped whenever <see cref="Signature"/> or finalization state changes so cached versions re-evaluate.</summary>
    internal static int VersionEpoch { get; private set; }

    internal static void Reset()
    {
        finalized = false;
        vanillaCount = 0;
        Signature = 0L;
        CustomCount = 0;
        VersionEpoch++;
    }

    /// <summary>Pure deterministic FNV-1a 64-bit signature over custom definition keys and content pack signature.</summary>
    internal static long ComputeSignature(IReadOnlyList<string> customEntries, long contentSignature)
    {
        if (customEntries == null || customEntries.Count == 0) return 0L;

        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offsetBasis;
        for (int i = 0; i < customEntries.Count; i++)
        {
            string entry = customEntries[i] ?? string.Empty;
            for (int c = 0; c < entry.Length; c++)
            {
                char ch = entry[c];
                hash ^= (byte)(ch & 0xFF);
                hash *= prime;
                hash ^= (byte)(ch >> 8);
                hash *= prime;
            }
            hash ^= 0xFFUL;
            hash *= prime;
        }

        ulong contentBits = unchecked((ulong)contentSignature);
        for (int b = 0; b < 8; b++)
        {
            hash ^= (contentBits >> (b * 8)) & 0xFFUL;
            hash *= prime;
        }

        long signed = unchecked((long)hash);
        return signed == 0L ? 1L : signed;
    }

    internal static string FormatSuffix(string pluginVersion, long signature)
    {
        if (signature == 0L) return string.Empty;
        uint shortHash = unchecked((uint)((ulong)signature ^ ((ulong)signature >> 32)));
        return "_boscalisummer-v" + pluginVersion + "-" + shortHash.ToString("x8");
    }

    private static string EntryIdentity(INetworkDefinition def)
    {
        if (def == null) return "null:";
        string key = def is UnitDefinition unit ? unit.jsonKey
            : def is WeaponMount mount ? mount.jsonKey
            : def.ToString();
        return def.GetType().Name + ":" + (key ?? string.Empty);
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
    internal static class CapturePatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.First)]
        private static void Postfix(Encyclopedia __instance)
        {
            try
            {
                vanillaCount = __instance != null && __instance.IndexLookup != null ? __instance.IndexLookup.Count : 0;
                finalized = false;
                Signature = 0L;
                CustomCount = 0;
                VersionEpoch++;
            }
            catch (Exception e)
            {
                PatchGuard.Report("NetworkCatalogue.Capture", e);
            }
        }
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
    internal static class FinalizePatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Normal)]
        [HarmonyAfter("com.marci.boscalisummer.module.world", "com.marci.boscalisummer.module.aircraft")]
        [HarmonyBefore("com.nikkorap.blueprinter")]
        private static void Postfix(Encyclopedia __instance)
        {
            try
            {
                List<INetworkDefinition> lookup = __instance != null ? __instance.IndexLookup : null;
                int total = lookup != null ? lookup.Count : 0;
                int start = vanillaCount >= 0 && vanillaCount <= total ? vanillaCount : total;
                int customCount = total - start;
                if (customCount <= 0)
                {
                    Signature = 0L;
                    CustomCount = 0;
                }
                else
                {
                    var keys = new string[customCount];
                    for (int i = 0; i < customCount; i++)
                        keys[i] = EntryIdentity(lookup[start + i]);
                    Signature = ComputeSignature(keys, ContentPack.Signature);
                    CustomCount = customCount;
                }
                finalized = true;
                VersionEpoch++;
                if (CustomCount > 0)
                    Plugin.Logger?.LogInfo($"[Catalogue] {CustomCount} custom network definition(s); lobby suffix '{FormatSuffix(Plugin.PluginVersion, Signature)}'.");
            }
            catch (Exception e)
            {
                PatchGuard.Report("NetworkCatalogue.Finalize", e);
            }
        }
    }

    [HarmonyPatch(typeof(Application), nameof(Application.version), MethodType.Getter)]
    internal static class VersionPatch
    {
        private static string lastBase;
        private static string lastVersion;
        private static int lastEpoch = -1;

        private static void Postfix(ref string __result)
        {
            if (!finalized || Signature == 0L) return;
            string current = __result;
            int epoch = VersionEpoch;
            if (epoch == lastEpoch && string.Equals(current, lastBase, StringComparison.Ordinal) && lastVersion != null)
            {
                __result = lastVersion;
                return;
            }
            lastEpoch = epoch;
            lastBase = current;
            __result = lastVersion = current + FormatSuffix(Plugin.PluginVersion, Signature);
        }
    }
}
