using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Marks a Harmony patch class as dedicated-server-only (<see cref="Application.isBatchMode"/>).
/// <see cref="ModulePatcher"/> skips it on desktop clients without reporting it as an idle/missing patch,
/// while keeping its <c>Prepare()</c> free of Unity icalls so offline patch probes can verify its target.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class DedicatedServerOnlyPatchAttribute : Attribute
{
}

internal readonly struct ModulePatchEntry
{
    public readonly FeatureModule Module;
    public readonly ModuleMetadata Metadata;
    public readonly Harmony Harmony;

    public ModulePatchEntry(FeatureModule module, ModuleMetadata metadata, Harmony harmony)
    {
        Module = module;
        Metadata = metadata;
        Harmony = harmony;
    }
}

/// <summary>
/// Validates exclusive Harmony patch ownership, applies/reverts module patch sets, and reports landed patch coverage.
/// </summary>
internal static class ModulePatcher
{
    private static readonly Dictionary<Type, bool> batchModeOnlyCache = new Dictionary<Type, bool>();

    public static void ValidateOwnership(IReadOnlyList<FeatureModule> modules)
    {
        int totalPatchTypes = 0;
        for (int i = 0; i < modules.Count; i++)
        {
            Type[] types = modules[i].PatchTypes;
            if (types != null) totalPatchTypes += types.Length;
        }
        var claimedPatchTypes = new HashSet<Type>(totalPatchTypes);
        for (int moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
        {
            FeatureModule module = modules[moduleIndex];
            Type[] patchTypes = module.PatchTypes ?? Array.Empty<Type>();
            for (int patchIndex = 0; patchIndex < patchTypes.Length; patchIndex++)
            {
                Type patchType = patchTypes[patchIndex];
                if (patchType == null)
                    throw new InvalidOperationException(
                        "Module '" + module.Metadata.Id + "' contains a null patch type.");
                if (!claimedPatchTypes.Add(patchType))
                    throw new InvalidOperationException(
                        "Harmony patch class is owned by more than one module: " + patchType.FullName);
            }
        }
    }

    internal static bool IsBatchModeOnly(Type patchType)
    {
        if (patchType == null) return false;
        lock (batchModeOnlyCache)
        {
            if (batchModeOnlyCache.TryGetValue(patchType, out bool cached)) return cached;
            bool defined = Attribute.IsDefined(patchType, typeof(DedicatedServerOnlyPatchAttribute), inherit: false);
            batchModeOnlyCache[patchType] = defined;
            return defined;
        }
    }

    internal static bool ShouldApply(Type patchType, bool isBatchMode) =>
        patchType != null && (isBatchMode || !IsBatchModeOnly(patchType));

    public static int Apply(FeatureModule module, Harmony harmony, ManualLogSource logger)
    {
        Type[] patchTypes = module.PatchTypes;
        if (patchTypes == null || patchTypes.Length == 0) return 0;
        bool isBatchMode = Application.isBatchMode;
        int failed = 0;
        for (int i = 0; i < patchTypes.Length; i++)
        {
            Type patchType = patchTypes[i];
            if (!ShouldApply(patchType, isBatchMode)) continue;
            try
            {
                RuntimeHelpers.RunClassConstructor(patchType.TypeHandle);
                harmony.PatchAll(patchType);
            }
            catch (Exception e)
            {
                failed++;
                logger.LogError("Patch not applied (game changed?): " + patchType.FullName + ": " +
                    (e.InnerException ?? e).Message);
            }
        }
        return failed;
    }

    public static void Unpatch(Harmony harmony, ModuleMetadata metadata, ManualLogSource logger)
    {
        if (harmony == null) return;
        try { harmony.UnpatchSelf(); }
        catch (Exception e)
        {
            logger.LogError("Module failed to unpatch: " + metadata.DisplayName + ": " + e);
        }
    }

    // One pass over the patches: Harmony.GetPatchedMethods looks every method up again for each owner it is asked for.
    public static void ReportLanded(IReadOnlyList<ModulePatchEntry> loaded, ManualLogSource logger)
    {
        var landed = new Dictionary<string, HashSet<Type>>(loaded.Count, StringComparer.Ordinal);
        int totalPatchTypes = 0;
        for (int i = 0; i < loaded.Count; i++)
        {
            int count = loaded[i].Module.PatchTypes?.Length ?? 0;
            totalPatchTypes += count;
            landed[loaded[i].Harmony.Id] = new HashSet<Type>(count);
        }
        var names = new List<string>(totalPatchTypes);
        foreach (MethodBase method in Harmony.GetAllPatchedMethods())
        {
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) continue;
            string methodName = null;
            if (info.Owners is IList<string> ownerList)
            {
                for (int o = 0; o < ownerList.Count; o++)
                {
                    if (!landed.ContainsKey(ownerList[o])) continue;
                    methodName ??= method.DeclaringType?.Name + "." + method.Name;
                    names.Add(methodName);
                }
            }
            else if (info.Owners != null)
            {
                foreach (string owner in info.Owners)
                {
                    if (!landed.ContainsKey(owner)) continue;
                    methodName ??= method.DeclaringType?.Name + "." + method.Name;
                    names.Add(methodName);
                }
            }
            Note(info.Prefixes, landed);
            Note(info.Postfixes, landed);
            Note(info.Transpilers, landed);
            Note(info.Finalizers, landed);
        }
        names.Sort(StringComparer.Ordinal);
        logger.LogInfo("Harmony patched " + names.Count + " method(s): " +
            string.Join(", ", names));

        bool isBatchMode = Application.isBatchMode;
        var idle = new List<string>();
        for (int i = 0; i < loaded.Count; i++)
        {
            ModulePatchEntry entry = loaded[i];
            HashSet<Type> types = landed[entry.Harmony.Id];
            Type[] patchTypes = entry.Module.PatchTypes;
            if (patchTypes == null) continue;
            for (int p = 0; p < patchTypes.Length; p++)
                if (ShouldApply(patchTypes[p], isBatchMode) && !types.Contains(patchTypes[p]))
                    idle.Add(entry.Metadata.Id + ":" + patchTypes[p].Name);
        }
        if (idle.Count > 0)
            logger.LogInfo(idle.Count + " patch class(es) applied nothing (setting off, or the game no longer has the target): " +
                string.Join(", ", idle));
    }

    private static void Note(IEnumerable<Patch> patches, Dictionary<string, HashSet<Type>> landed)
    {
        if (patches == null) return;
        if (patches is IList<Patch> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Patch patch = list[i];
                Type declaring = patch.PatchMethod?.DeclaringType;
                if (declaring != null && landed.TryGetValue(patch.owner, out HashSet<Type> types))
                    types.Add(declaring);
            }
            return;
        }
        foreach (Patch patch in patches)
        {
            Type declaring = patch.PatchMethod?.DeclaringType;
            if (declaring != null && landed.TryGetValue(patch.owner, out HashSet<Type> types))
                types.Add(declaring);
        }
    }
}
