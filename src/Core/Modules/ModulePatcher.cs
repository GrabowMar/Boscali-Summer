using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;

namespace BoscaliSummer.Core.Modules;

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
    public static void ValidateOwnership(IReadOnlyList<FeatureModule> modules)
    {
        var claimedPatchTypes = new HashSet<Type>();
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

    public static int Apply(FeatureModule module, Harmony harmony, ManualLogSource logger)
    {
        Type[] patchTypes = module.PatchTypes ?? Array.Empty<Type>();
        int failed = 0;
        for (int i = 0; i < patchTypes.Length; i++)
        {
            Type patchType = patchTypes[i];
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
        var landed = new Dictionary<string, HashSet<Type>>(StringComparer.Ordinal);
        for (int i = 0; i < loaded.Count; i++)
            landed[loaded[i].Harmony.Id] = new HashSet<Type>();
        var names = new List<string>();
        foreach (MethodBase method in Harmony.GetAllPatchedMethods())
        {
            Patches info = Harmony.GetPatchInfo(method);
            if (info == null) continue;
            foreach (string owner in info.Owners)
                if (landed.ContainsKey(owner)) names.Add(method.DeclaringType?.Name + "." + method.Name);
            Note(info.Prefixes, landed);
            Note(info.Postfixes, landed);
            Note(info.Transpilers, landed);
            Note(info.Finalizers, landed);
        }
        names.Sort(StringComparer.Ordinal);
        logger.LogInfo("Harmony patched " + names.Count + " method(s): " +
            string.Join(", ", names.ToArray()));

        var idle = new List<string>();
        for (int i = 0; i < loaded.Count; i++)
        {
            ModulePatchEntry entry = loaded[i];
            HashSet<Type> types = landed[entry.Harmony.Id];
            Type[] patchTypes = entry.Module.PatchTypes ?? Array.Empty<Type>();
            for (int p = 0; p < patchTypes.Length; p++)
                if (!types.Contains(patchTypes[p])) idle.Add(entry.Metadata.Id + ":" + patchTypes[p].Name);
        }
        if (idle.Count > 0)
            logger.LogInfo(idle.Count + " patch class(es) applied nothing (setting off, or the game no longer has the target): " +
                string.Join(", ", idle.ToArray()));
    }

    private static void Note(IEnumerable<Patch> patches, Dictionary<string, HashSet<Type>> landed)
    {
        foreach (Patch patch in patches)
            if (patch.PatchMethod?.DeclaringType != null && landed.TryGetValue(patch.owner, out HashSet<Type> types))
                types.Add(patch.PatchMethod.DeclaringType);
    }
}
