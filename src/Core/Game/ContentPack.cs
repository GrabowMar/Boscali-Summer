using System;
using System.Collections;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Game;

// First-party loader for the mod's content bundle (Skylark art, Vanguard weapons, the container ship). The bundle
// references game assets by name only: its manifest lists where each one goes. This repairs those references, lists the
// bundle's definitions in the encyclopedia and adds its weapons to aircraft hardpoints. The bundle is never unloaded.
internal static class ContentPack
{
    internal const string EntryName = "BoscaliSummer.Content.bundle";
    private const string BundleName = "boscalisummer";
    private const string Tag = "[ContentPack] ";

    private static AssetBundle bundle;
    private static bool opened, prepared;
    private static ContentManifest manifest;
    // In encyclopedia append order.
    private static readonly List<INetworkDefinition> entries = new List<INetworkDefinition>();
    private static readonly Dictionary<string, Type> types = new Dictionary<string, Type>(StringComparer.Ordinal);
    private static readonly HashSet<Object> normalized = new HashSet<Object>();
    private static readonly HashSet<string> absentAircraft = new HashSet<string>(StringComparer.Ordinal);

    // The shipped containers carry the pack. Cheap, and valid as soon as AssetStore is mounted.
    internal static bool Present => AssetStore.Has(EntryName);

    // Bump when runtime adaptation changes the network catalogue without changing the source bundle (2 = Vanguard 2.0).
    private const long CatalogueRevision = 2;
    // shortcut: byte length stands in for a hash; hash the entry if two builds ever share a length.
    internal static long Signature => Present ? (CatalogueRevision << 48) | AssetStore.StreamBytes(EntryName) : 0L;

    internal static AssetBundle Bundle
    {
        get
        {
            if (!opened) Open();
            return bundle;
        }
    }

    // Loads a bundle asset by container path and binds its materials to the game's shaders. Null when it is not there.
    internal static T Load<T>(string path) where T : Object => Load(path, typeof(T)) as T;

    // Encyclopedia.AfterLoad postfix: appends the pack's definitions after everything already indexed.
    internal static void Register(Encyclopedia encyclopedia, Action<List<INetworkDefinition>> adapt)
    {
        if (encyclopedia == null || Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null ||
            encyclopedia.IndexLookup == null || Bundle == null) return;
        if (!prepared)
        {
            prepared = true;
            try
            {
                Prepare(adapt);
            }
            catch (Exception error)
            {
                Plugin.Logger?.LogError(Tag + "Preparation failed: " + error);
            }
        }
        int added = 0;
        foreach (INetworkDefinition entry in entries)
            if (Append(encyclopedia, entry)) added++;
        Plugin.Logger?.LogInfo(Tag + "Registered " + added + " of " + entries.Count + " encyclopedia entries.");
    }

    // Encyclopedia.AfterLoad prefix: vanilla rebuilds its indexes from the typed lists, so the pack's entries leave them
    // first and Register appends them again in the same order.
    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || entries.Count == 0) return;
        encyclopedia.missiles.RemoveAll(d => entries.Contains(d));
        encyclopedia.vehicles.RemoveAll(d => entries.Contains(d));
        encyclopedia.ships.RemoveAll(d => entries.Contains(d));
        encyclopedia.weaponMounts.RemoveAll(m => entries.Contains(m));
    }

    // Offers the pack's weapons on aircraft prefabs. Runs after the airframe templates have cloned their donors.
    internal static void ApplyHardpoints(Func<AircraftDefinition, HardpointSet, WeaponMount, bool> admits = null)
    {
        if (manifest == null || Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null) return;
        foreach (ContentManifest.Hardpoint op in manifest.Hardpoints)
        {
            if (!Encyclopedia.WeaponLookup.TryGetValue(op.Weapon, out WeaponMount mount) || mount == null)
            {
                ModLog.WarnOnce("ContentPack.Hardpoint." + op.Weapon, "weapon is not registered; it is offered on no aircraft");
                continue;
            }
            foreach (KeyValuePair<string, int[]> target in op.Aircraft)
            {
                if (!Encyclopedia.Lookup.TryGetValue(target.Key, out UnitDefinition unit) || !(unit is AircraftDefinition))
                {
                    // The manifest names vanilla aircraft only; a game update can rename or drop one.
                    if (absentAircraft.Add(target.Key))
                        Plugin.Logger?.LogDebug(Tag + "Aircraft " + target.Key + " is not installed; its hardpoint options are skipped.");
                    continue;
                }
                WeaponManager manager = unit.unitPrefab != null ? unit.unitPrefab.GetComponentInChildren<WeaponManager>(true) : null;
                if (manager == null || manager.hardpointSets == null)
                {
                    ModLog.WarnOnce("ContentPack.Hardpoint." + target.Key, "aircraft has no weapon manager");
                    continue;
                }
                foreach (int index in target.Value)
                {
                    HardpointSet set = index >= 0 && index < manager.hardpointSets.Length ? manager.hardpointSets[index] : null;
                    if (set == null)
                    {
                        ModLog.WarnOnce("ContentPack.Hardpoint." + target.Key + "." + index, "no such hardpoint set");
                        continue;
                    }
                    if (set.weaponOptions == null) set.weaponOptions = new List<WeaponMount>();
                    if (admits != null && !admits((AircraftDefinition)unit, set, mount)) continue;
                    if (!set.weaponOptions.Contains(mount)) set.weaponOptions.Add(mount);
                }
            }
        }
    }

    private static void Open()
    {
        opened = true;
        try
        {
            bundle = AssetStore.OpenBundle(EntryName, long.MaxValue);
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("ContentPack.Open", error);
        }
        if (bundle != null) return;

        // Unity refuses a second copy of a loaded bundle: a stale DLL that still embeds the pack, loaded by Blueprinter.
        foreach (AssetBundle loaded in AssetBundle.GetAllLoadedAssetBundles())
        {
            if (loaded == null || loaded.name != BundleName) continue;
            bundle = loaded;
            Plugin.Logger?.LogWarning(Tag + "Bundle '" + BundleName + "' was already loaded by another plugin; using that copy. Remove old Boscali Summer files.");
            return;
        }
        Plugin.Logger?.LogError(Tag + EntryName + " could not be opened. Skylark, Vanguard weapons and the container ship are unavailable.");
    }

    private static Dictionary<(string Path, Type Type), Object> prepareAssets;
    private static Dictionary<string, List<ContentManifest.Segment>> preparePaths;

    private static Object Load(string path, Type type)
    {
        AssetBundle pack = Bundle;
        if (pack == null || string.IsNullOrEmpty(path) || type == null) return null;
        if (prepareAssets != null && prepareAssets.TryGetValue((path, type), out Object cached))
            return cached;
        Object asset = pack.LoadAsset(path, type);
        if (asset != null && normalized.Add(asset))
        {
            if (asset is GameObject root) AssetStore.UseGameShaders(root);
            else if (asset is Material material) AssetStore.UseGameShader(material);
        }
        if (prepareAssets != null)
            prepareAssets[(path, type)] = asset;
        return asset;
    }

    private static void Prepare(Action<List<INetworkDefinition>> adapt)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        TextAsset text = bundle.LoadAsset<TextAsset>("patch_manifest");
        manifest = text != null ? ContentManifest.Parse(text.text) : null;
        if (manifest == null)
        {
            Plugin.Logger?.LogError(Tag + "The bundle has no readable patch_manifest; nothing from it is registered.");
            return;
        }
        foreach (string op in manifest.UnknownOps) ModLog.WarnOnce("ContentPack.Op." + op, "unsupported manifest op, ignored");

        prepareAssets = new Dictionary<(string Path, Type Type), Object>(64);
        preparePaths = new Dictionary<string, List<ContentManifest.Segment>>(64, StringComparer.Ordinal);
        int applied;
        int total;
        try
        {
            applied = ApplyFixups(out total);

            foreach (ContentManifest.AssetRef entry in manifest.Entries)
            {
                Object asset = Load(entry.Locator, TypeOf(entry.Type));
                if ((asset is MissileDefinition || asset is ShipDefinition || asset is WeaponMount) && !string.IsNullOrWhiteSpace(Key(asset)))
                {
                    entries.Add((INetworkDefinition)asset);
                    if (asset is UnitDefinition unit && unit.unitPrefab != null && normalized.Add(unit.unitPrefab))
                        AssetStore.UseGameShaders(unit.unitPrefab);
                    else if (asset is WeaponMount mount && mount.prefab != null && normalized.Add(mount.prefab))
                        AssetStore.UseGameShaders(mount.prefab);
                }
                else
                    ModLog.WarnOnce("ContentPack.Entry." + entry.Name, "not a usable missile, ship or weapon mount definition");
            }
        }
        finally
        {
            prepareAssets = null;
            preparePaths = null;
        }

        Plugin.Logger?.LogInfo(Tag + "Loaded " + entries.Count + " of " + manifest.Entries.Count +
            " manifest entries before adaptation.");
        // Adapt bundled templates before initialization, sorting or assigning shared network indexes.
        try { adapt(entries); }
        catch (Exception error) { ModLog.WarnOnce("ContentPack.Adapt", error); }
        entries.Sort((a, b) => ContentManifest.Order(Key(a), a.GetType().FullName, Key(b), b.GetType().FullName));

        // Vanilla order: a mount reads its missile's cached mass.
        foreach (INetworkDefinition entry in entries)
            if (entry is UnitDefinition unit) Initialize(unit.jsonKey, unit.CacheMass);
        foreach (INetworkDefinition entry in entries)
            if (entry is WeaponMount mount) Initialize(mount.jsonKey, mount.Initialize);

        Plugin.Logger?.LogInfo(Tag + "Prepared " + entries.Count + " definitions and " + applied + "/" + total +
            " game references from '" + bundle.name + "' in " + clock.ElapsedMilliseconds + " ms.");
    }

    private static void Initialize(string key, Action initialize)
    {
        try
        {
            initialize();
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("ContentPack.Initialize." + key, error);
        }
    }

    private static string Key(object definition) =>
        definition is UnitDefinition unit ? unit.jsonKey : definition is WeaponMount mount ? mount.jsonKey : null;

    private static bool Append(Encyclopedia encyclopedia, INetworkDefinition entry)
    {
        if (entry is WeaponMount mount)
        {
            if (Encyclopedia.WeaponLookup.TryGetValue(mount.jsonKey, out WeaponMount other))
            {
                if (other != mount) ModLog.WarnOnce("ContentPack.Duplicate." + mount.jsonKey, "weapon key is already registered; the pack's copy is skipped");
                return false;
            }
            if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
            Encyclopedia.WeaponLookup.Add(mount.jsonKey, mount);
        }
        else
        {
            var unit = (UnitDefinition)entry;
            if (Encyclopedia.Lookup.TryGetValue(unit.jsonKey, out UnitDefinition other))
            {
                if (other != unit) ModLog.WarnOnce("ContentPack.Duplicate." + unit.jsonKey, "unit key is already registered; the pack's copy is skipped");
                return false;
            }
            if (unit is MissileDefinition missile)
            {
                if (!encyclopedia.missiles.Contains(missile)) encyclopedia.missiles.Add(missile);
            }
            else if (unit is ShipDefinition ship && !encyclopedia.ships.Contains(ship)) encyclopedia.ships.Add(ship);
            Encyclopedia.Lookup.Add(unit.jsonKey, unit);
        }
        entry.LookupIndex = encyclopedia.IndexLookup.Count;
        encyclopedia.IndexLookup.Add(entry);
        return true;
    }

    // Game 0.35 renamed its hit effects to cannonHit_<calibre>_<surface>; packs built against 0.34 still name the old ones.
    // shortcut: alias table for 0.34-built packs; drop it once Phase 3 of plans/game-0.35-port re-points the pack prefabs.
    private static readonly Dictionary<string, string> Renamed035 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["groundHit_20mm"] = "cannonHit_20mm_dirt",
        ["cannonHit_50mm_dusty"] = "cannonHit_50mm_dirt",
        ["ShellSplash_1kg"] = "cannonHit_50mm_water",
    };

    private static int ApplyFixups(out int total)
    {
        total = 0;
        int fixupCount = manifest.Fixups.Count;
        if (fixupCount == 0) return 0;

        // Find every game asset before any pack asset loads, so a pack asset can never stand in for a game one of the same name.
        var game = new Dictionary<Type, Dictionary<string, Object>>(16);
        var neededTypes = new List<Type>(16);
        var fixupTypes = new Type[fixupCount];
        for (int i = 0; i < fixupCount; i++)
        {
            ContentManifest.Fixup fixup = manifest.Fixups[i];
            total += fixup.Targets.Count;
            Type type = TypeOf(fixup.Game.Type);
            fixupTypes[i] = type;
            if (type != null && !game.ContainsKey(type))
            {
                game[type] = new Dictionary<string, Object>(StringComparer.OrdinalIgnoreCase);
                neededTypes.Add(type);
            }
        }

        ScanAll(neededTypes, game);

        var sources = new Object[fixupCount];
        for (int i = 0; i < fixupCount; i++)
        {
            Type type = fixupTypes[i];
            if (type == null) continue;
            ContentManifest.Fixup fixup = manifest.Fixups[i];
            Dictionary<string, Object> byName = game[type];
            string name = fixup.Game.Name.Length > 0 ? fixup.Game.Name : fixup.Game.Locator;
            if (!byName.TryGetValue(name, out sources[i]) &&
                !(Renamed035.TryGetValue(name, out string renamed) && byName.TryGetValue(renamed, out sources[i])))
                ModLog.WarnOnce("ContentPack.Game." + type.Name + "." + name, "game asset not found; " + fixup.Targets.Count + " references stay empty");
        }

        int applied = 0;
        for (int i = 0; i < sources.Length; i++)
        {
            if (sources[i] == null) continue;
            foreach (ContentManifest.Target target in manifest.Fixups[i].Targets)
                if (Apply(sources[i], target)) applied++;
        }
        return applied;
    }

    // Single native-heap pass across all needed game asset types; case-insensitive name, root objects only, first match wins.
    private static void ScanAll(List<Type> neededTypes, Dictionary<Type, Dictionary<string, Object>> game)
    {
        if (neededTypes.Count == 0) return;
        if (neededTypes.Count == 1)
        {
            Type single = neededTypes[0];
            Dictionary<string, Object> byName = game[single];
            foreach (Object candidate in Resources.FindObjectsOfTypeAll(single))
            {
                if (candidate == null || (candidate is GameObject node && node.transform.parent != null)) continue;
                string name = candidate.name;
                if (!byName.ContainsKey(name)) byName.Add(name, candidate);
            }
            return;
        }

        var bucketsByRuntimeType = new Dictionary<Type, Dictionary<string, Object>[]>(64);
        foreach (Object candidate in Resources.FindObjectsOfTypeAll(typeof(Object)))
        {
            if (candidate == null || (candidate is GameObject node && node.transform.parent != null)) continue;
            Type runtimeType = candidate.GetType();
            if (!bucketsByRuntimeType.TryGetValue(runtimeType, out Dictionary<string, Object>[] buckets))
            {
                buckets = ResolveBuckets(runtimeType, neededTypes, game);
                bucketsByRuntimeType[runtimeType] = buckets;
            }
            if (buckets.Length == 0) continue;
            string name = candidate.name;
            for (int b = 0; b < buckets.Length; b++)
            {
                Dictionary<string, Object> byName = buckets[b];
                if (!byName.ContainsKey(name)) byName.Add(name, candidate);
            }
        }
    }

    private static Dictionary<string, Object>[] ResolveBuckets(
        Type runtimeType,
        List<Type> neededTypes,
        Dictionary<Type, Dictionary<string, Object>> game)
    {
        List<Dictionary<string, Object>> matched = null;
        for (int i = 0; i < neededTypes.Count; i++)
        {
            Type needed = neededTypes[i];
            if (!needed.IsAssignableFrom(runtimeType)) continue;
            matched ??= new List<Dictionary<string, Object>>(2);
            matched.Add(game[needed]);
        }
        return matched != null ? matched.ToArray() : Array.Empty<Dictionary<string, Object>>();
    }

    private static Type TypeOf(string name)
    {
        if (types.TryGetValue(name, out Type type)) return type;
        try
        {
            type = GameRefs.ContentRefs.TypeByName(name);
            // Unity 6 renamed PhysicMaterial; 2022.3-built packs still name the old type, whose stub never has instances.
            // shortcut: rename map for 2022.3-built packs; drop it once Phase 3 of plans/game-0.35-port rebuilds them in Unity 6.
            if (type?.FullName == "UnityEngine.PhysicMaterial") type = typeof(PhysicsMaterial);
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("ContentPack.Type." + name, error);
        }
        if (type == null) ModLog.WarnOnce("ContentPack.Type." + name, "unknown type in the pack manifest");
        types[name] = type;
        return type;
    }

    private static bool Apply(Object source, ContentManifest.Target target)
    {
        try
        {
            Object root = Load(target.Asset.Locator.Length > 0 ? target.Asset.Locator : target.Asset.Name, TypeOf(target.Asset.Type));
            Object site = root != null ? Resolve(root, target) : null;
            if (site == null)
            {
                ModLog.WarnOnce("ContentPack.Target." + target.Asset.Name + "/" + target.HierarchyPath + "#" + target.ComponentType,
                    "pack object not found; " + target.MemberPath + " stays empty");
                return false;
            }
            if (Set(site, target.MemberPath, source)) return true;
            ModLog.WarnOnce("ContentPack.Set." + site.GetType().Name + "." + target.MemberPath, "could not be set on " + target.Asset.Name);
        }
        catch (Exception error)
        {
            ModLog.WarnOnce("ContentPack.Set." + target.Asset.Name + "." + target.MemberPath, error);
        }
        return false;
    }

    private static Object Resolve(Object root, ContentManifest.Target target)
    {
        if (target.HierarchyPath.Length == 0 && target.ComponentType.Length == 0) return root;
        if (!(root is GameObject prefab)) return null;
        Transform at = prefab.transform;
        if (target.HierarchyPath.Length > 0)
        {
            at = at.Find(target.HierarchyPath);
            if (at == null) return null;
        }
        if (target.ComponentType.Length == 0) return at.gameObject;
        Type type = TypeOf(target.ComponentType);
        if (type == null) return null;
        Component[] found = at.GetComponents(type);
        return target.ComponentIndex >= 0 && target.ComponentIndex < found.Length ? found[target.ComponentIndex] : null;
    }

    private static bool TryGetParsedPath(string path, out List<ContentManifest.Segment> segments)
    {
        if (preparePaths != null && preparePaths.TryGetValue(path, out segments))
            return segments != null;
        bool ok = ContentManifest.TryParsePath(path, out segments);
        if (!ok) segments = null;
        if (preparePaths != null)
            preparePaths[path] = segments;
        return ok;
    }

    private static bool Set(Object site, string path, Object source)
    {
        const string Texture = "materialTexture::", Mixer = "outputAudioMixerGroup::";
        if (path.StartsWith(Texture, StringComparison.Ordinal))
            return SetTexture(site as Material, path.Substring(Texture.Length), source as Texture);

        object value = source;
        if (path.StartsWith(Mixer, StringComparison.Ordinal))
        {
            AudioMixerGroup[] groups = source is AudioMixer mixer ? mixer.FindMatchingGroups(path.Substring(Mixer.Length)) : null;
            if (groups == null || groups.Length == 0) return false;
            value = groups[0];
            path = "outputAudioMixerGroup";
        }
        if (!TryGetParsedPath(path, out List<ContentManifest.Segment> segments)) return false;
        ContentManifest.Segment last = segments[segments.Count - 1];

        // A renderer hands out a copy of its material array, so the whole array is written back. On a prefab
        // "materials" means the shared ones too.
        if (site is Renderer renderer && segments.Count == 2 && last.Name == null &&
            (segments[0].Name == "sharedMaterials" || segments[0].Name == "materials"))
        {
            Material[] materials = renderer.sharedMaterials;
            if (!(source is Material material) || last.Index >= materials.Length) return false;
            materials[last.Index] = material;
            renderer.sharedMaterials = materials;
            return true;
        }

        // shortcut: a value-type step is edited as a boxed copy and never written back; add write-back when a manifest path crosses a struct.
        object current = site;
        for (int i = 0; i < segments.Count - 1 && current != null; i++)
        {
            ContentManifest.Segment step = segments[i];
            if (step.Name != null) GameRefs.ContentRefs.TryGet(current, step.Name, out current);
            else current = current is IList items && step.Index < items.Count ? items[step.Index] : null;
        }
        if (current == null) return false;
        if (last.Name != null) return GameRefs.ContentRefs.TrySet(current, last.Name, value);
        if (!(current is IList list) || last.Index >= list.Count) return false;
        list[last.Index] = value;
        return true;
    }

    private static bool SetTexture(Material material, string property, Texture texture)
    {
        if (material == null || texture == null || property.Length == 0 || !material.HasProperty(property)) return false;
        Shader shader = material.shader;
        int index = shader != null ? shader.FindPropertyIndex(property) : -1;
        if (index < 0 || shader.GetPropertyType(index) != ShaderPropertyType.Texture) return false;
        material.SetTexture(property, texture);
        return true;
    }
}
