using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Text;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class StoreRecipe
{
    public string Key;

    public string Donor;

    public string[] Carriers;

    public Func<bool> Ready;

    public Action<WeaponMount> Build;

    public bool AiPicks;
}

internal static class RuntimeStores
{
    private const float WarnSeconds = 120f;
    private static readonly List<StoreRecipe> Recipes = new List<StoreRecipe>();
    private static readonly HashSet<WeaponMount> AiSkipped = new HashSet<WeaponMount>();
    private static readonly Dictionary<string, WeaponMount> Built = new Dictionary<string, WeaponMount>();
    private static readonly List<Placement> PlacedList = new List<Placement>();
    private static GameObject holder;
    private static int next, placedFor;

    private static readonly Dictionary<string, HashSet<string>> Visited = new Dictionary<string, HashSet<string>>();
    private static float waitingSince = -1f;

    internal struct Placement
    {
        public string Store;
        public string Aircraft;
        public int Set;
    }

    public static IReadOnlyList<Placement> Placed => PlacedList;

    public static void Add(StoreRecipe recipe)
    {
        if (!Recipes.Exists(r => r.Key == recipe.Key)) Recipes.Add(recipe);
    }

    // Registers a deterministic missile-only / standalone build step (no donor WeaponMount) in the same strict IndexLookup sequence.
    public static void AddStep(string key, Func<bool> ready)
    {
        Add(new StoreRecipe { Key = key, Donor = null, Ready = ready });
    }

    public static WeaponMount Mount(string key) => key != null && Built.TryGetValue(key, out WeaponMount mount) ? mount : null;

    // Every recipe has cloned its donor: a donor mount edited after this does not leak into a runtime store.
    public static bool Settled => next >= Recipes.Count;

    // Settled for one donor: no unbuilt recipe will clone it, whatever later, unrelated recipes still wait on.
    public static bool DonorSettled(string donorKey)
    {
        for (int i = next; i < Recipes.Count; i++)
            if (Recipes[i].Donor == donorKey) return false;
        return true;
    }

    public static bool AiSkips(WeaponMount mount) => mount != null && AiSkipped.Contains(mount);

    public static Transform Holder
    {
        get
        {
            if (holder == null)
            {
                holder = new GameObject("VanguardRuntimeTemplates");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
            }
            return holder.transform;
        }
    }

    public static GameObject Template(GameObject source, string name)
    {
        GameObject copy = UnityEngine.Object.Instantiate(source, Holder);
        copy.name = name;
        return copy;
    }

    public static WeaponMount FindMount(string keyOrName)
    {
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null || string.IsNullOrEmpty(keyOrName)) return null;
        if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(keyOrName, out WeaponMount byKey) && byKey != null)
            return byKey;
        foreach (WeaponMount mount in e.weaponMounts)
            if (mount != null && (mount.jsonKey == keyOrName || mount.name == keyOrName)) return mount;
        return null;
    }

    public static void AppendMissile(MissileDefinition definition)
    {
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null || definition == null || e.missiles.Contains(definition)) return;
        definition.CacheMass();
        e.missiles.Add(definition);
        if (Encyclopedia.Lookup != null) Encyclopedia.Lookup[definition.jsonKey] = definition;
        AppendIndexLookup(e, definition);
    }

    public static void AppendVehicle(VehicleDefinition definition)
    {
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null || definition == null || e.vehicles.Contains(definition)) return;
        definition.CacheMass();
        e.vehicles.Add(definition);
        if (Encyclopedia.Lookup != null) Encyclopedia.Lookup[definition.jsonKey] = definition;
        AppendIndexLookup(e, definition);
    }

    internal static void AppendIndexLookup(Encyclopedia e, INetworkDefinition definition)
    {
        definition.LookupIndex = e.IndexLookup.Count;
        e.IndexLookup.Add(definition);
    }

    internal static void DestroyComponents<T>(GameObject root) where T : Component
    {
        foreach (T c in root.GetComponentsInChildren<T>(true)) UnityEngine.Object.DestroyImmediate(c);
    }

    public static void Tick()
    {
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null || Encyclopedia.WeaponLookup == null) return;
        if (next >= Recipes.Count)
        {
            if (e.aircraft.Count == placedFor) return;
            placedFor = e.aircraft.Count;
            int added = 0;
            foreach (StoreRecipe built in Recipes) if (Built.TryGetValue(built.Key, out WeaponMount store)) added += Place(e, built, store);
            if (added == 0) return;
            MantaPartners.Invalidate();
            Adopt();
            return;
        }
        while (next < Recipes.Count)
        {
            StoreRecipe recipe = Recipes[next];
            if (recipe.Donor == null)
            {
                bool done = false;
                try { done = recipe.Ready == null || recipe.Ready(); }
                catch (Exception error) { PatchGuard.Report("Vanguard.RuntimeStores." + recipe.Key, error); done = true; }
                if (!done)
                {
                    if (waitingSince < 0f) waitingSince = Time.unscaledTime;
                    else if (waitingSince > 0f && Time.unscaledTime - waitingSince > WarnSeconds)
                    {
                        Debug.LogWarning("[Vanguard] runtime store step " + recipe.Key + " is still waiting; it and later stores are not built");
                        waitingSince = 0f;
                    }
                    return;
                }
                waitingSince = -1f;
                next++;
                continue;
            }
            WeaponMount existing = FindMount(recipe.Key);
            if (existing != null)
            {
                Built[recipe.Key] = existing;
                next++;
                continue;
            }
            WeaponMount donor = FindMount(recipe.Donor);
            if (donor == null || (recipe.Ready != null && !recipe.Ready()))
            {
                if (waitingSince < 0f) waitingSince = Time.unscaledTime;
                else if (waitingSince > 0f && Time.unscaledTime - waitingSince > WarnSeconds)
                {
                    Debug.LogWarning("[Vanguard] runtime store " + recipe.Key + " is still waiting for donor " + recipe.Donor + "; it and later stores are not built");
                    waitingSince = 0f;
                }
                return;
            }
            waitingSince = -1f;
            try { Build(e, recipe, donor); }
            catch (Exception error) { PatchGuard.Report("Vanguard.RuntimeStores." + recipe.Key, error); }
            next++;
        }
    }

    private static void Build(Encyclopedia e, StoreRecipe recipe, WeaponMount donor)
    {
        WeaponMount mount = UnityEngine.Object.Instantiate(donor);
        mount.name = recipe.Key;
        mount.jsonKey = recipe.Key;
        mount.prefab = Template(donor.prefab, recipe.Key);
        recipe.Build?.Invoke(mount);
        mount.Initialize();

        e.weaponMounts.Add(mount);
        Encyclopedia.WeaponLookup[recipe.Key] = mount;
        AppendIndexLookup(e, mount);
        Built[recipe.Key] = mount;
        if (!recipe.AiPicks) AiSkipped.Add(mount);

        int sets = Place(e, recipe, mount);
        Adopt();
        Debug.Log("[Vanguard] runtime store " + recipe.Key + " (" + mount.mountName + ") from " + donor.jsonKey + ", index " +
                  ((INetworkDefinition)mount).LookupIndex + ", on " + sets + " stations");
    }

    private static int Place(Encyclopedia e, StoreRecipe recipe, WeaponMount mount)
    {
        var carriers = new HashSet<string>(recipe.Carriers ?? Array.Empty<string>());
        if (!Visited.TryGetValue(recipe.Key, out HashSet<string> visited)) Visited[recipe.Key] = visited = new HashSet<string>();
        int count = 0;
        foreach (AircraftDefinition aircraft in e.aircraft)
        {
            if (aircraft == null || !visited.Add(aircraft.jsonKey)) continue;
            WeaponManager manager = aircraft != null && aircraft.unitPrefab != null ? aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true) : null;
            if (manager == null) continue;
            for (int i = 0; i < manager.hardpointSets.Length; i++)
            {
                List<WeaponMount> options = manager.hardpointSets[i].weaponOptions;
                if (options.Contains(mount) || !options.Exists(w => w != null && (carriers.Contains(w.jsonKey) || carriers.Contains(w.name)))) continue;
                if (!StationFitGate.Admits(aircraft, manager.hardpointSets[i], mount)) continue;
                options.Add(mount);
                PlacedList.Add(new Placement { Store = recipe.Key, Aircraft = aircraft.jsonKey, Set = i });
                count++;
            }
        }
        return count;
    }

    public static void Adopt()
    {
        foreach (Aircraft aircraft in UnitRegistry.allAircraft) Adopt(aircraft);
    }

    public static void Adopt(Aircraft aircraft)
    {
        WeaponManager prefab = aircraft.definition != null && aircraft.definition.unitPrefab != null
            ? aircraft.definition.unitPrefab.GetComponentInChildren<WeaponManager>(true) : null;
        HardpointSet[] sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
        for (int i = 0; prefab != null && sets != null && i < sets.Length && i < prefab.hardpointSets.Length; i++)
            foreach (WeaponMount option in prefab.hardpointSets[i].weaponOptions)
                if (!sets[i].weaponOptions.Contains(option)) sets[i].weaponOptions.Add(option);
    }
}

internal sealed class RuntimeStoreService : MonoBehaviour, ISceneService
{
    public void ResetForScene() => RuntimeStores.Tick();

    private void Update() => RuntimeStores.Tick();
}

internal sealed class VanguardPricing : MonoBehaviour, ISceneService
{
    private float nextProbe;

    public void ResetForScene()
    {
        nextProbe = 0f;
        Apply();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextProbe) return;
        nextProbe = Time.unscaledTime + 1f;
        if (Drifted()) Apply();
    }

    private int labelledMounts;
    private bool labelledSettled;

    private bool Drifted()
    {
        Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
        if (encyclopedia == null) return false;
        // Settling re-labels once: the Remora rack art waits for the stores that clone its mount.
        if (encyclopedia.weaponMounts.Count != labelledMounts || RuntimeStores.Settled != labelledSettled) return true;
        foreach (MissileDefinition def in encyclopedia.missiles)
            if (def != null && def.jsonKey == VanguardKeys.MaldX)
                return def.value != VanguardPrices.Munition(VanguardKeys.MaldX) || def.unitName != VanguardLabels.MaldXName;
        return false;
    }

    private void Apply()
    {
        Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
        if (encyclopedia == null) return;
        WeaponInfo[] allWeaponInfos = Resources.FindObjectsOfTypeAll<WeaponInfo>();
        labelledSettled = RuntimeStores.Settled;
        VanguardLabels.Apply(encyclopedia, allWeaponInfos);
        labelledMounts = encyclopedia.weaponMounts.Count;
        foreach (MissileDefinition def in encyclopedia.missiles)
        {
            float price = def != null ? VanguardPrices.Munition(def.jsonKey) : 0f;
            if (price <= 0f) continue;
            def.value = price;
            WeaponInfo info = def.unitPrefab != null && def.unitPrefab.TryGetComponent(out Missile missile) ? missile.GetWeaponInfo() : null;
            if (info != null) info.costPerRound = price;
        }
        foreach (WeaponInfo info in allWeaponInfos)
        {
            float price = VanguardPrices.Gun(info.name);
            if (price > 0f) info.costPerRound = price;
        }
    }
}

internal static class VanguardLabels
{
    private struct Label
    {
        public string Name, Short, Icon, Description;
        public Label(string name, string shortName, string icon, string description = null)
        {
            Name = name; Short = shortName; Icon = icon; Description = description;
        }
    }

    private static readonly Dictionary<string, Label> Labels = new Dictionary<string, Label>
    {
        ["WI_VG_MaldX"] = new Label("ADM-160X Bait", "ADM-160X", "MaldX",
            "Copies the launch aircraft's radar signature, draws active radar-guided missiles away from nearby friendly aircraft, and jinks while spoofing. It still reports ground and ship radars and lays chaff."),
        ["WI_VG_MaldJ"] = new Label("ADM-160J Shadow", "ADM-160J", "MaldJ",
            "Designate a target before launch. Shadow jams it on approach and releases a brief EMP pulse at a 50-metre stand-off."),
        ["WI_VG_Remora"] = new Label("XQ-58V Remora", "XQ-58V", "Remora"),
        ["WI_VG_RemoraGun"] = new Label("20mm Drone Cannon", "GUN 20MM", null),
        ["WI_VG_Manta"] = new Label("XQ-90 Manta", "XQ-90", "Manta"),
        [ApogeeRules.Info] = new Label("ASAT-79 Apogee", "ASAT-79", "Apogee"),
        ["WI_VG_Sa74N"] = new Label("SA-74N Flashback", "SA-74N", "Sa74N",
            "Heavy three-stage strategic ICBM delivering a 15-74 Mt thermonuclear warhead in airburst or surface burst mode."),
        ["WI_VG_HawcX"] = new Label("HGV-20 Hawc", "HGV-20", "HawcX",
            "Boost-glide strike vehicle. During glide or dive, designate a nearby replacement target when the scope shows RETASK. The plasma sheath interrupts retasking."),
        ["WI_VG_AegisDart"] = new Label("AIM-14 Aegis", "AIM-14", "AegisPod"),
        ["WI_VG_Lance"] = new Label("RG-12 Lance Railgun", "RG-12", "Lance"),
        ["WI_VG_Glaive2D"] = new Label(GlaiveSwarm.Name, "GLAIVE", "Glaive2D", GlaiveSwarm.Description),
        ["WI_VG_Orca"] = new Label("AGT-80 Orca", "AGT-80", "Orca"),
        ["WI_VG_AleX"] = new Label("ALE-X Flare and ECM Pod", "ALE-X", "AleXPod",
            "Select ALE-X in the countermeasure menu. Each cartridge hangs behind the aircraft for ten seconds, drawing heat seekers and disrupting radar-guided missiles."),
        ["WI_VG_Kestrel"] = new Label("KS-01 Kestrel", "KS-01", "Saker"),
        ["WI_VG_Hamilcar"] = new Label("CG-9 Hamilcar", "CG-9", "Hamilcar"),
        ["WI_VG_Skywell"] = new Label("Skywell Service Kit", "SERVICE KIT", "SkywellKit"),
        ["WI_VG_Torch"] = new Label("SRB-2 Torch", "SRB-2", "Torch"),
        ["WI_VG_Sunspear"] = new Label("HEL-60 Sunspear", "LASER 60KW", "Sunspear"),
    };

    private static readonly Regex Count = new Regex(@" x\d+$");
    private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

    public static string MaldXName => Labels["WI_VG_MaldX"].Name;

    public static void Apply(Encyclopedia e, WeaponInfo[] allWeaponInfos = null)
    {
        foreach (MissileDefinition def in e.missiles)
        {
            WeaponInfo info = def != null && def.unitPrefab != null && def.unitPrefab.TryGetComponent(out Missile missile) ? missile.GetWeaponInfo() : null;
            if (info != null && Write(info))
            {
                def.unitName = info.weaponName;
                if (Labels[info.name].Description != null) def.description = info.description;
            }
        }
        foreach (WeaponMount mount in e.weaponMounts)
        {
            KestrelVisuals.FitMountedModel(mount);
            RemoraVisuals.FitMountedModel(mount);
            HawcxVisuals.FitMountedPair(mount);
            if (mount == null || mount.info == null || !Write(mount.info)) continue;
            if (mount.jsonKey == AlexScreenProfile.MountKey) mount.countermeasure = true;
            Match count = Count.Match(mount.mountName ?? "");
            mount.mountName = mount.info.weaponName + (count.Success ? count.Value : "");
        }
        if (allWeaponInfos == null) allWeaponInfos = Resources.FindObjectsOfTypeAll<WeaponInfo>();
        foreach (WeaponInfo info in allWeaponInfos) Write(info);
        Vanguard2EwWiring.ApplyLabels(e, allWeaponInfos);
        Vanguard2OrdnanceWiring.ApplyLabels(e, allWeaponInfos);
        Vanguard2GroundWiring.ApplyLabels(e, allWeaponInfos);
    }

    private static bool Write(WeaponInfo info)
    {
        if (!Labels.TryGetValue(info.name, out Label label)) return false;
        info.weaponName = label.Name;
        info.shortName = label.Short;
        if (label.Description != null) info.description = label.Description;
        if (info.name == "WI_VG_MaldJ") MaldjService.Configure(info);
        Sprite icon = label.Icon != null ? Icon(label.Icon) : null;
        if (icon != null) info.weaponIcon = icon;
        return true;
    }

    private static Sprite Icon(string name)
    {
        if (Sprites.TryGetValue(name, out Sprite cached)) return cached;
        Sprite sprite = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons." + name + "_Icon.png", 100f, 1024 * 1024);
        if (sprite == null) Debug.LogWarning("[Vanguard] icon " + name + " is not embedded; the store keeps its baked icon");
        Sprites[name] = sprite;
        return sprite;
    }
}

internal static class StoreArt
{
    public const string Torch = "Torch", Sunspear = "Sunspear", Stormcell = "Stormcell", Watchtower = "Watchtower", Manta = "Manta", Apogee = "Apogee";
    public const string Remora = "Remora", Saker = "Saker", Blackout = "Blackout", BaitChute = "BaitChute";
    public const string Hailstorm = "Hailstorm", WaspPod = "WaspPod", Wasp = "Wasp", HornetPod = "HornetPod", Hornet = "Hornet";
    public const string Crockett = "Crockett", Tecton = "Tecton", Hadrian = "Hadrian", Fenrir = "Fenrir";
    public const string Albatross = "Albatross", Veil = "Veil", Tempest = "Tempest", Viper = "Viper", Skyweb = "Skyweb";
    private const string Resource = "BoscaliSummer.Vanguard.vanguard-stores.bundle";
    private static readonly string[] Names = { Torch, Sunspear, Stormcell, Watchtower, Manta, Apogee };
    private static readonly string[] OptionalV2Names =
    {
        Remora, Saker, Blackout, BaitChute, Hailstorm, WaspPod, Wasp, HornetPod, Hornet,
        Crockett, Tecton, Hadrian, Fenrir, Albatross, Veil, Tempest, Viper, Skyweb,
    };
    private static Dictionary<string, GameObject> prefabs;

    public static GameObject Prefab(string name)
    {
        if (prefabs == null) prefabs = Load();
        return name != null && prefabs.TryGetValue(name, out GameObject prefab) && prefab != null ? prefab : null;
    }

    public static GameObject Spawn(string name, Transform parent)
    {
        GameObject prefab = Prefab(name);
        if (prefab == null) return null;
        GameObject copy = UnityEngine.Object.Instantiate(prefab, parent, false);
        copy.name = "StoreArt_" + name;
        copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        copy.transform.localScale = Vector3.one;
        if (parent != null)
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer;
        return copy;
    }

    public static bool Bounds(Transform space, Transform of, out Bounds bounds, Func<MeshFilter, bool> skip = null)
    {
        bounds = new Bounds();
        bool any = false;
        foreach (MeshFilter f in of.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.sharedMesh == null || (skip != null && skip(f))) continue;
            Matrix4x4 m = space.worldToLocalMatrix * f.transform.localToWorldMatrix;
            Bounds b = f.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1) * 2f - Vector3.one));
                if (any) bounds.Encapsulate(corner); else { bounds = new Bounds(corner, Vector3.zero); any = true; }
            }
        }
        return any;
    }

    public static GameObject Replace(Transform root, string name, Func<MeshFilter, bool> keep = null)
    {
        if (Prefab(name) == null) return null;
        bool had = Bounds(root, root, out Bounds old, keep);
        foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true)) UnityEngine.Object.DestroyImmediate(group);
        foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (keep != null && keep(f)) continue;
            if (f.TryGetComponent(out MeshRenderer r)) UnityEngine.Object.DestroyImmediate(r);
            UnityEngine.Object.DestroyImmediate(f);
        }
        GameObject art = Spawn(name, root);
        if (had && Bounds(root, art.transform, out Bounds now))
            art.transform.localPosition = new Vector3(old.center.x - now.center.x, old.max.y - now.max.y, old.center.z - now.center.z);
        return art;
    }

    public static Transform Joint(Transform art, string name)
    {
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    private static Dictionary<string, GameObject> Load()
    {
        var found = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 64 * 1024 * 1024);
            if (bundle == null)
            {
                Debug.LogWarning("[Vanguard] vanguard-stores.bundle is not embedded or unreadable; stores keep their vanilla parts (nomodkit/mods/boscalisummer/aircraft/vanguard/tools/Compile-VanguardStoreArt.ps1)");
                return found;
            }
            foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
            {
                if (Array.IndexOf(Names, go.name) < 0 && Array.IndexOf(OptionalV2Names, go.name) < 0) continue;
                AssetStore.UseGameShaders(go);
                found[go.name] = go;
            }
            var missingList = new List<string>();
            for (int i = 0; i < Names.Length; i++)
                if (!found.ContainsKey(Names[i])) missingList.Add(Names[i]);
            string missing = string.Join(", ", missingList);
            Debug.Log("[Vanguard] vanguard-stores.bundle loaded: " + string.Join(", ", found.Keys) + (missing.Length > 0 ? "; missing " + missing : ""));
        }
        catch (Exception error) { Debug.LogError("[Vanguard] vanguard-stores.bundle: " + error.Message); }
        return found;
    }
}

internal static class TorchBoost
{
    private const string Name = "SRB-2 Torch";
    private const float AxisBelowSaddle = 0.273f;
    private const float NozzleX = 0.182f;

    public static void Register(ModuleContext context)
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.TorchMount,
            Donor = "AGM_heavy_single",
            Carriers = new[] { "AGM_heavy_single", "AGM_heavy_triple", "ARM1_single" },
            Ready = () => GameAccess.VlsBoosterOrNull() != null,
            Build = Build
        });
        context.AddSceneService<TorchHud>(60);
    }

    private static void Build(WeaponMount mount)
    {
        GameObject root = mount.prefab;
        Vector3 at = Vector3.zero;
        Quaternion turn = Quaternion.identity;
        Weapon[] rails = root.GetComponentsInChildren<Weapon>(true);
        if (rails.Length > 0)
        {
            at = root.transform.InverseTransformPoint(rails[0].transform.position);
            turn = Quaternion.Inverse(root.transform.rotation) * rails[0].transform.rotation;
        }
        foreach (Weapon rail in rails)
            if (rail != null) UnityEngine.Object.DestroyImmediate(rail.transform == root.transform ? (UnityEngine.Object)rail : rail.gameObject);

        VLSBooster source = GameAccess.VlsBoosterOrNull();
        GameObject bottle = UnityEngine.Object.Instantiate(source.gameObject, root.transform);
        bottle.name = "TorchBottle";
        foreach (MonoBehaviour part in bottle.GetComponentsInChildren<MonoBehaviour>(true))
            if (part != null && !(part is TrailEmitter)) UnityEngine.Object.DestroyImmediate(part);
        foreach (Collider collider in bottle.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);

        MeshFilter shape = bottle.GetComponent<MeshFilter>();
        Vector3 size = Vector3.Scale(shape != null && shape.sharedMesh != null ? shape.sharedMesh.bounds.size : Vector3.forward, source.transform.lossyScale);
        int axis = size.x > size.y ? (size.x > size.z ? 0 : 2) : (size.y > size.z ? 1 : 2);
        Vector3 along = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
        bottle.transform.SetLocalPositionAndRotation(at, turn * Quaternion.FromToRotation(along, Vector3.forward));
        bottle.transform.localScale = source.transform.localScale * (TorchProfile.BottleLength / Mathf.Max(.01f, size[axis]));
        if (StoreArt.Prefab(StoreArt.Torch) != null)
        {
            GameObject plume = bottle;
            plume.name = "TorchPlume";
            bottle = new GameObject("TorchBottle");
            bottle.transform.SetParent(root.transform, false);
            bottle.transform.SetLocalPositionAndRotation(at, turn);
            GameObject model = StoreArt.Spawn(StoreArt.Torch, bottle.transform);
            model.transform.localPosition = Vector3.up * AxisBelowSaddle;
            StoreArt.Bounds(bottle.transform, model.transform, out Bounds body);
            StoreArt.Bounds(bottle.transform, plume.transform, out Bounds casing);
            plume.transform.SetParent(bottle.transform, true);
            plume.transform.localPosition += Vector3.forward * (body.min.z - casing.min.z);
            if (plume.TryGetComponent(out MeshRenderer drum)) UnityEngine.Object.DestroyImmediate(drum);
            if (plume.TryGetComponent(out MeshFilter drumShape)) UnityEngine.Object.DestroyImmediate(drumShape);

            GameObject twin = UnityEngine.Object.Instantiate(plume, bottle.transform);
            twin.name = "TorchPlume";
            foreach (AudioSource roar in twin.GetComponentsInChildren<AudioSource>(true)) UnityEngine.Object.DestroyImmediate(roar);
            twin.transform.localPosition = plume.transform.localPosition + Vector3.right * NozzleX;
            plume.transform.localPosition -= Vector3.right * NozzleX;
        }
        TorchFx.Quiet(bottle);
        bottle.AddComponent<TorchFx>();

        WeaponInfo info = UnityEngine.Object.Instantiate(mount.info);
        info.name = "WI_VG_Torch";
        info.weaponPrefab = null;
        info.weaponName = Name;
        info.shortName = "SRB-2";
        info.description = "Strap-on boost rockets, burned like a throttle: hold fire and every TORCH bottle pushes along the nose at nearly two g, let go and they wait. Thirty seconds of full thrust per load; bottles on one wing only yaw the jet away from that side; dry casings drop away, and the burn shows up hot to heat seekers.";
        info.effectiveness = default;
        info.targetRequirements = new TargetRequirements { maxRange = 1000f };
        info.pK = 0f;
        info.fireInterval = 0f;
        info.muzzleVelocity = 0f;
        info.maxSpeed = 0f;
        info.pierceDamage = 0f;
        info.blastDamage = 0f;
        info.visibilityWhenFired = 0f;
        info.costPerRound = TorchProfile.Cost;
        info.massPerRound = TorchProfile.FuelKg;
        info.missile = info.bomb = info.glideBomb = info.boresight = info.laserGuided = info.overHorizon = info.nuclear = info.strategic = false;
        info.useWeaponDoors = false;

        TorchPod pod = bottle.AddComponent<TorchPod>();
        pod.info = info;
        pod.Rearmable = true;

        mount.info = info;
        mount.mountName = Name;
        mount.ammo = 1;
        mount.emptyMass = TorchProfile.EmptyKg;
        mount.mass = TorchProfile.EmptyKg + TorchProfile.FuelKg;
    }
}

internal sealed class TorchPod : Weapon
{
    private sealed class FlightBurn
    {
        public readonly List<TorchPod> Pods = new List<TorchPod>();
        public float HeldUntil, NextReplay;
        public float PhysicsAt = float.NegativeInfinity;
    }

    private static readonly Dictionary<Aircraft, FlightBurn> Fleet = new Dictionary<Aircraft, FlightBurn>();
    private Aircraft craft;
    private FlightBurn flight;
    private TorchFx fx;
    private bool burning, spent;
    private float throttle, fuel, forceThrottle;

    public static bool ReadBurn(Aircraft aircraft, out int lit, out float left, out float thrust)
    {
        lit = 0;
        left = thrust = 0f;
        if (aircraft == null || aircraft.disabled || !Fleet.TryGetValue(aircraft, out FlightBurn burn)) return false;
        bool selected = false;
        WeaponStation station = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        if (station != null)
            foreach (Weapon weapon in station.Weapons)
                if (weapon is TorchPod && weapon != null && weapon.IsAttached()) { selected = true; break; }
        foreach (TorchPod pod in burn.Pods)
        {
            if (pod == null || !pod.isActiveAndEnabled || !pod.IsAttached()) continue;
            left = Mathf.Max(left, TorchProfile.SecondsLeft(pod.fuel));
            if (!pod.burning) continue;
            lit++;
            thrust += pod.throttle;
        }
        if (lit > 0) thrust /= lit;
        return selected || lit > 0;
    }

    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint point, WeaponMount weaponMount)
    {
        if (flight != null && craft == aircraft && hardpoint == point) return;
        LeaveFlight();
        base.AttachToHardpoint(aircraft, point, weaponMount);
        craft = aircraft;
        fx = GetComponent<TorchFx>();
        ammo = 1;
        spent = false;
        if (fx != null) fx.Restore();
        fuel = info.massPerRound;
        point.ModifyMass(fuel);
        if (!Fleet.TryGetValue(aircraft, out flight)) Fleet[aircraft] = flight = new FlightBurn();
        flight.Pods.Add(this);
    }

    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
    {
        if (craft == null || flight == null || !IsAttached()) return;
        float now = Time.timeSinceLevelLoad;

        bool replay = !aimpoint.Equals(default(GlobalPosition));
        if (replay)
        {
            if (craft.LocalSim) return;
            flight.HeldUntil = now + TorchProfile.ReplayHold;
            if (station == null) return;
            station.weaponIndex = -1;
            station.Ammo += 1;
            return;
        }
        flight.HeldUntil = now + TorchProfile.HoldGrace;
        if (station == null || !craft.LocalSim || now < flight.NextReplay || !Lit(flight)) return;
        flight.NextReplay = now + TorchProfile.ReplayInterval;
        GlobalPosition ahead = craft.GlobalPosition() + craft.transform.forward * 50000f;
        if (craft.IsServer) craft.RpcLaunchMissile(station.Number, target, ahead);
        else if (craft.HasAuthority) craft.CmdLaunchMissile(station.Number, target, ahead);
    }

    public override void Rearm(int ammoToRearm, WeaponStation station)
    {
        if (hardpoint == null || !IsAttached()) return;
        if (burning) Quench();
        if (fuel >= info.massPerRound && !spent) return;
        hardpoint.ModifyMass(info.massPerRound - fuel);
        fuel = info.massPerRound;
        spent = false;
        throttle = 0f;
        ammo = 1;
        if (fx != null) fx.Restore();
        if (station != null) station.weaponIndex = 0;
        ReportReloading(false);
    }

    public override int GetAmmoLoaded() => ammo;

    public override int GetAmmoTotal() => ammo;

    public override int GetFullAmmo() => 1;

    private static bool Lit(FlightBurn flight)
    {
        foreach (TorchPod pod in flight.Pods) if (pod != null && pod.burning) return true;
        return false;
    }

    private void FixedUpdate()
    {
        if (craft == null || flight == null || flight.PhysicsAt == Time.fixedTime) return;
        flight.PhysicsAt = Time.fixedTime;
        float dt = Time.fixedDeltaTime;
        bool held = !craft.disabled && Time.timeSinceLevelLoad < flight.HeldUntil;
        int lit = 0;
        // Advance every bottle before sharing thrust, so the first bottle to ignite or run dry cannot skew the whole rack.
        foreach (TorchPod pod in flight.Pods)
        {
            if (pod == null || !pod.isActiveAndEnabled) continue;
            pod.Step(held, dt);
            if (pod.forceThrottle > 0f) lit++;
        }
        if (lit == 0 || !craft.LocalSim || craft.disabled || craft.rb == null) return;
        Vector3 com = craft.rb.worldCenterOfMass;
        Vector3 right = craft.transform.right;
        Vector3 forward = craft.transform.forward;
        float mass = craft.GetMass();
        foreach (TorchPod pod in flight.Pods)
        {
            if (pod == null || !pod.isActiveAndEnabled || pod.forceThrottle <= 0f) continue;
            float side = Vector3.Dot(pod.transform.position - com, right) * TorchProfile.Steer;
            craft.rb.AddForceAtPosition(forward * TorchProfile.Force(mass, lit, pod.forceThrottle), com + right * side);
        }
    }

    private void Step(bool held, float dt)
    {
        forceThrottle = 0f;
        if (spent) return;
        if (!IsAttached())
        {
            Burnout(dropCasing: false);
            return;
        }
        throttle = TorchProfile.Throttle(throttle, held, dt);
        if (throttle > 0f && !burning)
        {
            burning = true;
            if (fx != null) fx.Ignite(craft);
        }
        if (!burning) return;
        float used = TorchProfile.Burn(fuel, throttle, dt);
        forceThrottle = dt > 0f ? used / (TorchProfile.FuelRate * dt) : 0f;
        fuel -= used;
        hardpoint.ModifyMass(-used);
        if (fuel <= 0f) Burnout(dropCasing: true);
        else if (throttle <= 0f) Quench();
    }

    private void Update()
    {
        if (burning && fx != null) fx.Tick(throttle);
    }

    private void Quench()
    {
        burning = false;
        throttle = 0f;
        if (fx != null) fx.Out();
    }

    private void Burnout(bool dropCasing)
    {
        Quench();
        spent = true;
        ammo = 0;
        if (fuel > 0f) hardpoint.ModifyMass(-fuel);
        fuel = 0f;
        if (dropCasing && fx != null) fx.Separate();
        if (weaponStation != null) weaponStation.Ammo = Mathf.Max(0, weaponStation.Ammo - 1);
    }

    private void OnDisable()
    {
        if (burning) Quench();
    }

    private void OnDestroy() => LeaveFlight();

    private void LeaveFlight()
    {
        if (flight == null) return;
        if (burning) Quench();
        if (hardpoint != null && fuel > 0f) hardpoint.ModifyMass(-fuel);
        fuel = 0f;
        flight.Pods.Remove(this);
        if (flight.Pods.Count == 0) Fleet.Remove(craft);
        flight = null;
    }
}

internal static class SunspearPod
{
    private const string Donor = "laser_EW1";
    private static readonly string[] Shells = { "JammingPod1", "ECMPod1" };

    public static void Register(ModuleContext context) => RuntimeStores.Add(new StoreRecipe
    {
        Key = VanguardKeys.SunspearMount,
        Donor = Donor,
        Carriers = new[] { "SpecialFlarePod", "ECMPod1", "ARM1_single", Donor },
        Build = Build,
        AiPicks = true
    });

    private static void Build(WeaponMount mount)
    {
        GameObject root = mount.prefab;
        Laser laser = root.GetComponentInChildren<Laser>(true);
        if (laser == null) throw new InvalidOperationException("laser_EW1 prefab has no Laser");
        var log = new StringBuilder("[Vanguard] SUNSPEAR template before: ").Append(Describe(root));

        RuntimeStores.DestroyComponents<Countermeasure>(root);
        RuntimeStores.DestroyComponents<PowerSupply>(root);
        mount.countermeasure = mount.radar = false;

        WeaponInfo info = UnityEngine.Object.Instantiate(mount.info);
        info.name = SunspearProfile.Info;
        info.weaponName = SunspearProfile.Name;
        info.shortName = SunspearProfile.ShortName;
        info.description = "Wide-angle defense laser for incoming missiles and light aircraft. It draws from the aircraft's electrical reserve. Fit a Stormcell to extend the reserve and shorten the recharge.";
        info.costPerRound = 0f;
        info.massPerRound = 0f;
        RoleIdentity role = info.effectiveness;
        role.antiMissile = SunspearProfile.AntiMissile;
        role.antiAir = SunspearProfile.AntiAir;
        info.effectiveness = role;
        TargetRequirements need = info.targetRequirements;
        need.maxRange = SunspearProfile.RangeM;
        need.minAlignment = SunspearProfile.MaxAngleDeg;
        info.targetRequirements = need;

        laser.info = info;
        laser.power = SunspearProfile.Power;
        laser.maxAngle = SunspearProfile.MaxAngleDeg;
        laser.fireDamage = SunspearProfile.FireDamage;
        laser.damageAtRange = AnimationCurve.Linear(0f, 1f, SunspearProfile.RangeM, 0f);

        if (laser.transform != root.transform) laser.transform.rotation = root.transform.rotation;
        Renderer beam = laser.beamRenderer;
        void PlaceMuzzle(Vector3 at)
        {
            Transform dir = laser.directionTransform;
            if (dir != null && dir != root.transform) dir.position = at;
            if (beam != null && beam.transform != root.transform) beam.transform.position = at;
            ParticleSystem[] flash = laser.muzzleParticles;
            if (flash != null) foreach (ParticleSystem p in flash) if (p != null && p.transform != root.transform) p.transform.position = at;
        }
        GameObject art = StoreArt.Replace(root.transform, StoreArt.Sunspear, f => beam != null && f.gameObject == beam.gameObject);
        Transform aperture = art != null ? StoreArt.Joint(art.transform, "Aperture") : null;
        if (aperture != null)
        {
            PlaceMuzzle(aperture.position);
            root.AddComponent<SunspearTurret>();
            log.Append("; baked pod, beam at the aperture");
        }

        bool hasBody = BodyBounds(root.transform, beam, out Bounds body);
        if (art == null && SunspearProfile.NeedsShell(hasBody, body.size.z))
        {
            WeaponMount shell = null;
            foreach (string key in Shells) if (shell == null) shell = RuntimeStores.FindMount(key);
            if (shell != null && shell.prefab != null) AddShell(root.transform, shell.prefab.transform);
            hasBody = BodyBounds(root.transform, beam, out body);
            log.Append("; pod shell from ").Append(shell != null ? shell.jsonKey : "none");
        }
        if (art == null && hasBody)
            PlaceMuzzle(root.transform.TransformPoint(new Vector3(body.center.x, body.center.y, body.max.z)));

        WeaponMount pod = RuntimeStores.FindMount("ECMPod1");
        if (pod == null) pod = RuntimeStores.FindMount("JammingPod1");
        if (pod != null) { mount.drag = pod.drag; mount.emptyDrag = pod.emptyDrag; mount.RCS = pod.RCS; mount.emptyRCS = pod.emptyRCS; }
        mount.info = info;
        mount.mountName = SunspearProfile.Name;
        mount.ammo = Mathf.Max(1, mount.ammo);
        mount.emptyMass = mount.mass = SunspearProfile.MassKg;
        mount.emptyCost = SunspearProfile.Cost;

        log.Append("\n  after: ").Append(Describe(root)).Append("\n  body ").Append(hasBody ? body.size.ToString("F2") : "none")
            .Append(", drag/RCS from ").Append(pod != null ? pod.jsonKey : "donor (no pod mount found)")
            .Append(", ammo ").Append(mount.ammo);
        Debug.Log(log.ToString());
    }

    private static bool BodyBounds(Transform root, Renderer beam, out Bounds bounds) =>
        StoreArt.Bounds(root, root, out bounds, beam == null ? null : (Func<MeshFilter, bool>)(f => f.gameObject == beam.gameObject));

    private static void AddShell(Transform root, Transform source)
    {
        foreach (MeshFilter f in source.GetComponentsInChildren<MeshFilter>(true))
        {
            MeshRenderer r = f.GetComponent<MeshRenderer>();
            if (f.sharedMesh == null || r == null) continue;
            Matrix4x4 m = source.worldToLocalMatrix * f.transform.localToWorldMatrix;
            var part = new GameObject("SunspearShell_" + f.name) { layer = f.gameObject.layer };
            part.transform.SetParent(root, false);
            part.transform.SetLocalPositionAndRotation(m.GetColumn(3), m.rotation);
            part.transform.localScale = m.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
        }
    }

    private static string Describe(GameObject root)
    {
        var counts = new SortedDictionary<string, int>();
        foreach (Component c in root.GetComponentsInChildren<Component>(true))
        {
            string name = c == null ? "missing" : c.GetType().Name;
            counts[name] = counts.TryGetValue(name, out int n) ? n + 1 : 1;
        }
        var sb = new StringBuilder();
        foreach (KeyValuePair<string, int> pair in counts) sb.Append(pair.Key).Append('x').Append(pair.Value).Append(' ');
        return sb.ToString().TrimEnd();
    }
}

internal sealed class SunspearTurret : MonoBehaviour
{
    private Transform turret, aperture, dir;
    private Quaternion rest;

    private void Awake()
    {
        Laser laser = GetComponentInChildren<Laser>(true);
        Transform art = transform.Find("StoreArt_" + StoreArt.Sunspear);
        turret = art != null ? StoreArt.Joint(art, "Turret") : null;
        aperture = art != null ? StoreArt.Joint(art, "Aperture") : null;
        dir = laser != null ? laser.directionTransform : null;
        if (turret == null || dir == null) { enabled = false; return; }
        rest = Quaternion.Inverse(transform.rotation) * turret.rotation;
    }

    private void LateUpdate()
    {
        turret.rotation = Quaternion.FromToRotation(transform.forward, dir.forward) * transform.rotation * rest;
        if (aperture != null) dir.position = aperture.position;
    }
}

internal static class StormcellPod
{
    internal static readonly string[] Carriers = { "SpecialFlarePod", "ECMPod1", "ARM1_single" };

    private static readonly Dictionary<PowerSupply, RateBoost> Boosts = new Dictionary<PowerSupply, RateBoost>();
    private static readonly List<PowerSupply> Gone = new List<PowerSupply>();
    private static bool logged;

    private sealed class RateBoost
    {
        public float Original, OriginalMax;
        public int Pods;
    }

    public static void Register(ModuleContext context) =>
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.StormcellMount, Donor = "ECMPod1", Carriers = Carriers,
            Build = mount => HidePod<StormcellUnit>(mount, "PCU-9 Stormcell", 180f, 0.4f, StoreArt.Stormcell)
        });

    internal static void HidePod<T>(WeaponMount mount, string name, float massKg, float cost, string art) where T : Weapon
    {
        Debug.Log("[Vanguard] " + name + " donor " + mount.jsonKey + ": emptyMass " + mount.emptyMass + ", emptyCost " + mount.emptyCost);
        RuntimeStores.DestroyComponents<Weapon>(mount.prefab);
        RuntimeStores.DestroyComponents<Countermeasure>(mount.prefab);
        StoreArt.Replace(mount.prefab.transform, art);
        mount.prefab.AddComponent<T>();
        mount.countermeasure = mount.radar = mount.turret = false;
        mount.info = null;
        mount.mountName = name;
        mount.emptyMass = massKg;
        mount.emptyCost = cost;
    }

    internal static float Fit(PowerSupply supply)
    {
        PruneDestroyed();

        if (!Boosts.TryGetValue(supply, out RateBoost boost))
        {
            boost = new RateBoost { Original = supply.chargePerRPM, OriginalMax = supply.maxCharge };
            Boosts[supply] = boost;
            supply.chargePerRPM = boost.Original * PodRules.ChargeRateScale;
        }
        boost.Pods++;
        float baseMax = boost.OriginalMax;
        float extra = PodRules.ExtraCapacity(baseMax);
        supply.ModifyCapacitance(extra);
        supply.enabled = true;
        if (!logged)
        {
            logged = true;
            Debug.Log("[Vanguard] STORMCELL: vanilla maxCharge " + baseMax + " -> +" + extra + ", chargePerRPM " + supply.chargePerRPM);
        }
        return extra;
    }

    internal static void Unfit(PowerSupply supply, float extra)
    {
        supply.ModifyCapacitance(-extra);
        supply.charge = Mathf.Min(supply.charge, supply.maxCharge);
        if (Boosts.TryGetValue(supply, out RateBoost boost) && --boost.Pods <= 0)
        {
            supply.chargePerRPM = boost.Original;
            Boosts.Remove(supply);
        }
        supply.enabled = true;
    }

    internal static int Fitted(PowerSupply supply) =>
        supply != null && Boosts.TryGetValue(supply, out RateBoost boost) ? boost.Pods : 0;

    private static void PruneDestroyed()
    {
        foreach (PowerSupply key in Boosts.Keys) if (key == null) Gone.Add(key);
        for (int i = 0; i < Gone.Count; i++) Boosts.Remove(Gone[i]);
        Gone.Clear();
    }
}

internal abstract class DetachedPartPod : Weapon
{
    protected Aircraft carrier;
    protected UnitPart mountedPart;

    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
    {
        DetachListener();
        base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
        carrier = aircraft;
        mountedPart = hardpoint.part;
        if (mountedPart != null) mountedPart.onPartDetached += HandleDetached;
    }

    public override float GetMass() => 0f;

    protected void DetachListener()
    {
        if (mountedPart != null) mountedPart.onPartDetached -= HandleDetached;
        mountedPart = null;
    }

    private void HandleDetached(UnitPart _) => OnPodDetached();

    protected virtual void OnPodDetached() => DetachListener();

    protected virtual void OnDestroy() => DetachListener();
}

internal sealed class StormcellUnit : DetachedPartPod
{
    private PowerSupply supply;
    private float extra;
    private Transform rotor;

    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
    {
        base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
        if (rotor == null) rotor = StoreArt.Joint(transform, "Rotor");
        if (isActiveAndEnabled) BindSupply();
    }

    private void Update()
    {
        if (rotor != null && carrier != null && !carrier.disabled)
            rotor.Rotate(transform.forward, Mathf.Min(carrier.speed * 30f, 4300f) * Time.deltaTime, Space.World);
    }

    private void OnEnable() => BindSupply();

    private void BindSupply()
    {
        bool attached = mountedPart == null || !mountedPart.IsDetached();
        PowerSupply next = carrier != null && !carrier.disabled && attached ? carrier.GetPowerSupply() : null;
        if (next == supply) return;
        ReleaseSupply();
        supply = next;
        if (supply != null) extra = StormcellPod.Fit(supply);
    }

    private void OnDisable() => ReleaseSupply();

    protected override void OnPodDetached() => ReleaseSupply();

    protected override void OnDestroy()
    {
        base.OnDestroy();
        ReleaseSupply();
    }

    private void ReleaseSupply()
    {
        if (supply != null) StormcellPod.Unfit(supply, extra);
        supply = null;
        extra = 0f;
    }
}

internal static class WatchtowerPod
{
    private static readonly Dictionary<Aircraft, int> Fitted = new Dictionary<Aircraft, int>();
    private static MissileWarning raised;
    private static float originalRange, appliedRange;

    public static void Register(ModuleContext context)
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.WatchtowerMount, Donor = "JammingPod1", Carriers = StormcellPod.Carriers,
            Build = mount => StormcellPod.HidePod<WatchtowerUnit>(mount, "ASQ-30 Watchtower", 150f, 0.5f, StoreArt.Watchtower)
        });
        context.AddSceneService<WatchtowerService>(60);
    }

    public static float LinkScale(Unit launcher) => PodRules.LinkScale(launcher is Aircraft aircraft && IsFitted(aircraft));

    internal static bool IsFitted(Aircraft aircraft) => aircraft != null && !aircraft.disabled && Fitted.ContainsKey(aircraft);

    internal static void Add(Aircraft aircraft)
    {
        if (aircraft == null) return;
        Fitted.TryGetValue(aircraft, out int n);
        Fitted[aircraft] = n + 1;
    }

    internal static void Remove(Aircraft aircraft)
    {
        if (ReferenceEquals(aircraft, null) || !Fitted.TryGetValue(aircraft, out int n)) return;
        if (n > 1) { Fitted[aircraft] = n - 1; return; }
        Fitted.Remove(aircraft);
        MissileWarning warning = aircraft != null ? aircraft.GetMissileWarningSystem() : null;
        if (warning != null && warning == raised) SetWarning(null);
    }

    internal static void Reset()
    {
        Fitted.Clear();
        SetWarning(null);
    }

    internal static void Snapshot(List<Aircraft> into)
    {
        into.Clear();
        foreach (Aircraft aircraft in Fitted.Keys) into.Add(aircraft);
    }

    internal static bool SetWarning(Aircraft aircraft)
    {
        MissileWarning warning = IsFitted(aircraft) ? aircraft.GetMissileWarningSystem() : null;
        if (ReferenceEquals(raised, warning)) return warning != null;
        if (raised != null && Mathf.Approximately(raised.detectionRange, appliedRange)) raised.detectionRange = originalRange;
        raised = warning;
        if (raised == null) return false;
        originalRange = raised.detectionRange;
        appliedRange = PodRules.MawsRange(originalRange);
        raised.detectionRange = appliedRange;
        return true;
    }
}

internal sealed class WatchtowerService : MonoBehaviour, ISceneService
{
    private const string Channel = "vg.watchtower";
    private readonly List<Aircraft> carriers = new List<Aircraft>();
    private readonly List<Unit> scratch = new List<Unit>();
    private readonly HashSet<(FactionHQ, PersistentID)> reported = new HashSet<(FactionHQ, PersistentID)>();
    private float nextMaws, nextIrst, nextEsm;
    private HudLineHandle line;

    public void ResetForScene()
    {
        WatchtowerPod.Reset();
        nextMaws = nextIrst = nextEsm = 0f;
        line?.Release();
        line = null;
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (!MissionProfile.AllowsModule("vanguard"))
        {
            if (line != null) UpdateHud(false, false);
            return;
        }
        float now = Time.time;
        if (now < nextMaws && now < nextIrst && now < nextEsm) return;
        try
        {
            if (now >= nextMaws)
            {
                nextMaws = now + 1f;
                GameManager.GetLocalAircraft(out Aircraft me);
                bool warning = WatchtowerPod.SetWarning(me);
                UpdateHud(WatchtowerPod.IsFitted(me), warning);
            }
            bool irst = now >= nextIrst, esm = now >= nextEsm;
            if (irst) nextIrst = now + PodRules.IrstPeriodS;
            if (esm) nextEsm = now + PodRules.EsmPeriodS;
            if ((!irst && !esm) || !GameAccess.IsServer()) return;
            WatchtowerPod.Snapshot(carriers);
            reported.Clear();
            foreach (Aircraft aircraft in carriers)
            {
                if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) continue;
                if (irst) Irst(aircraft);
                if (esm) Esm(aircraft);
            }
        }
        catch (Exception error) { PatchGuard.Report("Vanguard.Watchtower", error); }
    }

    private void UpdateHud(bool fitted, bool warning)
    {
        if (!fitted || !HudBus.Bound)
        {
            line?.Release();
            line = null;
            return;
        }
        VanguardHudFeeds.DeclareChannel(Channel, "WATCHTOWER");
        line ??= VanguardHudFeeds.Acquire("vanguard.watchtower", Channel, "status");
        line?.Set(HudTone.Info, "RELAY ×" + PodRules.RelayScale, warning ? "MAWS/IRST/ESM" : "IRST/ESM", 1f);
    }

    private void Irst(Aircraft aircraft)
    {
        Vector3 pos = aircraft.transform.position, forward = aircraft.transform.forward;
        FactionHQ hq = aircraft.NetworkHQ;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(aircraft.GlobalPosition(), PodRules.IrstRangeM, scratch);
        foreach (Unit unit in scratch)
            if (unit is Aircraft && unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                PodRules.InIrst(forward, unit.transform.position - pos, PodRules.IrstRangeM) && unit.LineOfSight(pos, 1000f))
                Report(hq, unit);
    }

    private void Esm(Aircraft aircraft)
    {
        FactionHQ hq = aircraft.NetworkHQ;
        GlobalPosition origin = aircraft.GlobalPosition();
        BattlefieldGrid.GetUnitsInRangeNonAlloc(origin, PodRules.EsmRangeM, scratch);
        foreach (Unit unit in scratch)
            if (unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                (unit.GlobalPosition() - origin).sqrMagnitude <= PodRules.EsmRangeM * PodRules.EsmRangeM && unit.HasRadarEmission())
                Report(hq, unit);
    }

    private void Report(FactionHQ hq, Unit unit)
    {
        if (reported.Add((hq, unit.persistentID))) hq.RpcUpdateTrackingInfo(unit.persistentID);
    }
}

internal sealed class WatchtowerUnit : DetachedPartPod
{
    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
    {
        Unfit();
        base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
        WatchtowerPod.Add(aircraft);
    }

    protected override void OnPodDetached() => Unfit();

    protected override void OnDestroy() => Unfit();

    private void Unfit()
    {
        DetachListener();
        WatchtowerPod.Remove(carrier);
        carrier = null;
    }
}

internal static class MantaStore
{
    private const string DonorMount = "VG_Remora_ARM1_single";

    private static MissileDefinition definition;
    private static WeaponInfo info;
    private static GameObject prefab;
    private static bool failed;
    private static ClientObjectManager registeredWith;

    public static void Register(ModuleContext context)
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.MantaMount,
            Donor = DonorMount,
            Carriers = new[] { "ARM1_single" },
            Ready = BuildMissile,
            Build = BuildMount,
        });
        context.AddSceneService<MantaPartners>(60);
    }

    private static bool BuildMissile()
    {
        if (definition != null) return true;
        if (failed || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(VanguardKeys.Remora, out UnitDefinition donor) || !(donor is MissileDefinition remora) || remora.unitPrefab == null)
            return false;
        try
        {
            prefab = RuntimeStores.Template(remora.unitPrefab, VanguardKeys.Manta);
            if (!UseArt(prefab.transform, folded: false)) prefab.transform.localScale *= MantaRules.Scale;
            Missile missile = prefab.GetComponent<Missile>();
            float area = MantaRules.Scale * MantaRules.Scale;

            info = UnityEngine.Object.Instantiate(missile.GetWeaponInfo());
            info.name = "WI_" + VanguardKeys.Manta;
            info.weaponName = "XQ-90 Manta";
            info.shortName = "XQ-90";
            info.description = "Heavy escort drone, a bigger REMORA on two wing stations: four radar missiles with shoot-look-shoot, twelve flare bursts, a body-guard slot toward whatever locks you, a 20 km passive sensor that reveals enemy aircraft, fifteen minutes of endurance. DESIGNATE an aircraft and it hunts inside 16 km; a ground unit and it dives in as a guided bomb. Out of rounds it stays on your wing as a decoy.";
            info.massPerRound = MantaRules.Mass;
            info.costPerRound = VanguardPrices.Munition(VanguardKeys.Manta);
            info.blastDamage = MantaRules.BlastYield;
            info.pierceDamage = MantaRules.PierceDamage;
            info.weaponPrefab = prefab;

            definition = UnityEngine.Object.Instantiate(remora);
            definition.name = definition.jsonKey = VanguardKeys.Manta;
            definition.unitName = "XQ-90 Manta";
            definition.description = info.description;
            definition.value = VanguardPrices.Munition(VanguardKeys.Manta);
            definition.mass = MantaRules.Mass;
            definition.radarSize = MantaRules.RadarSize;
            definition.length *= MantaRules.Scale;
            definition.width *= MantaRules.Scale;
            definition.height *= MantaRules.Scale;
            definition.unitPrefab = prefab;

            missile.definition = definition;
            missile.info = info;
            missile.mass = MantaRules.Mass;
            missile.finArea *= area;
            missile.gLimit = MantaRules.GLimit;
            missile.maxTurnRate = MantaRules.TurnRate;
            missile.blastYield = MantaRules.BlastYield;
            missile.pierceDamage = MantaRules.PierceDamage;
            foreach (Missile.Motor motor in missile.motors)
            {
                motor.thrust = MantaRules.Thrust;
                motor.burnTime = MantaRules.BurnTime;
                motor.fuelMass = MantaRules.Mass * MantaRules.FuelFraction;
            }
            prefab.GetComponent<NetworkIdentity>().PrefabHash = MantaRules.PrefabHash;

            RuntimeStores.AppendMissile(definition);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception error)
        {
            failed = true;
            PatchGuard.Report("Vanguard.MantaStore.Missile", error);
            return false;
        }
    }

    private static void BuildMount(WeaponMount mount)
    {
        mount.info = info;
        mount.mountName = "XQ-90 Manta";
        mount.drag *= 3f;
        mount.RCS *= 4f;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = info;
            if (UseArt(station.transform, folded: true)) continue;
            Transform visual = station.transform.Find("VanguardVisual");
            if (visual != null) visual.localScale *= MantaRules.Scale;
        }
        mount.prefab.AddComponent<MantaSeat>();
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || prefab == null) return;
        if (byGame)
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (definition != null && encyclopedia != null && encyclopedia.missiles.Contains(definition)) registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        objects.RegisterPrefab(prefab.GetComponent<NetworkIdentity>());
    }

    private static bool UseArt(Transform parent, bool folded)
    {
        if (StoreArt.Prefab(StoreArt.Manta) == null) return false;
        Transform old = parent.Find("VanguardVisual");
        Bounds before = default;
        bool had = old != null && StoreArt.Bounds(parent, old, out before);
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
        GameObject art = StoreArt.Spawn(StoreArt.Manta, parent);
        art.name = "VanguardVisual";
        if (folded) WeaponArticulation.FoldManta(art.transform, parent, 180f);
        if (folded && had && StoreArt.Bounds(parent, art.transform, out Bounds now))
            art.transform.localPosition = new Vector3(before.center.x - now.center.x, before.max.y - now.max.y, before.center.z - now.center.z);
        if (!folded)
            foreach (Collider c in parent.GetComponentsInChildren<Collider>(true))
                switch (c)
                {
                    case BoxCollider box: box.size *= MantaRules.Scale; box.center *= MantaRules.Scale; break;
                    case CapsuleCollider cap: cap.radius *= MantaRules.Scale; cap.height *= MantaRules.Scale; cap.center *= MantaRules.Scale; break;
                    case SphereCollider ball: ball.radius *= MantaRules.Scale; ball.center *= MantaRules.Scale; break;
                }
        return true;
    }
}

internal sealed class MantaPartners : MonoBehaviour, ISceneService
{
    private static readonly Dictionary<string, Dictionary<int, int>> Pairs = new Dictionary<string, Dictionary<int, int>>();
    private static readonly Dictionary<HardpointSet, KeyValuePair<string, int>> Owners = new Dictionary<HardpointSet, KeyValuePair<string, int>>();
    private static bool resolved;

    public void ResetForScene()
    {
        Owners.Clear();
        Resolve();
    }

    private void Update() => Resolve();

    public static int PartnerOf(string aircraft, int set)
    {
        Resolve();
        return Pairs.TryGetValue(aircraft, out Dictionary<int, int> map) && map.TryGetValue(set, out int partner) ? partner : -1;
    }

    public static bool Blocks(HardpointSet set, Loadout loadout)
    {
        Resolve();
        WeaponMount manta = RuntimeStores.Mount(VanguardKeys.MantaMount);
        if (manta == null || Pairs.Count == 0 || loadout == null || loadout.weapons == null || !loadout.weapons.Contains(manta)) return false;
        KeyValuePair<string, int> owner = OwnerOf(set);
        if (owner.Value < 0 || !Pairs.TryGetValue(owner.Key, out Dictionary<int, int> map)) return false;
        foreach (KeyValuePair<int, int> pair in map)
            if (pair.Value == owner.Value && pair.Key < loadout.weapons.Count && loadout.weapons[pair.Key] == manta) return true;
        return false;
    }

    public static void Invalidate() => resolved = false;

    public static void Resolve()
    {
        if (resolved) return;
        WeaponMount manta = RuntimeStores.Mount(VanguardKeys.MantaMount);
        if (manta == null || GameAccess.EncyclopediaOrNull == null) return;
        resolved = true;
        var leads = new Dictionary<string, List<int>>();
        foreach (RuntimeStores.Placement placed in RuntimeStores.Placed)
        {
            if (placed.Store != VanguardKeys.MantaMount) continue;
            if (!leads.TryGetValue(placed.Aircraft, out List<int> list)) leads[placed.Aircraft] = list = new List<int>();
            list.Add(placed.Set);
        }
        foreach (KeyValuePair<string, List<int>> entry in leads)
        {
            if (Pairs.ContainsKey(entry.Key)) continue;
            if (entry.Key == "BS_Megaplane") continue;
            HardpointSet[] sets = PrefabSets(entry.Key);
            if (sets == null) continue;
            Vector3[][] points = Points(entry.Key, sets);
            var taken = new HashSet<int>();
            var map = new Dictionary<int, int>();
            entry.Value.Sort();
            foreach (int lead in entry.Value)
            {
                int partner = taken.Contains(lead) ? -1 : MantaRules.Partner(lead, points, taken);
                if (partner < 0) { Prune(entry.Key, lead, manta); continue; }
                taken.Add(lead);
                taken.Add(partner);
                map[lead] = partner;
                Prune(entry.Key, partner, manta);
            }
            Pairs[entry.Key] = map;
            Debug.Log("[Vanguard] MANTA on " + entry.Key + ": " + map.Count + " two-station pairs of " + entry.Value.Count + " ARM stations");
        }
    }

    private static HardpointSet[] PrefabSets(string aircraft)
    {
        if (Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(aircraft, out UnitDefinition def) || !(def is AircraftDefinition ad) || ad.unitPrefab == null) return null;
        WeaponManager manager = ad.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        return manager != null ? manager.hardpointSets : null;
    }

    private static Vector3[][] Points(string aircraft, HardpointSet[] sets)
    {
        Transform root = ((AircraftDefinition)Encyclopedia.Lookup[aircraft]).unitPrefab.transform;
        var points = new Vector3[sets.Length][];
        for (int i = 0; i < sets.Length; i++)
        {
            var list = new List<Vector3>();
            foreach (Hardpoint hardpoint in sets[i].hardpoints)
                if (hardpoint != null && hardpoint.transform != null) list.Add(root.InverseTransformPoint(hardpoint.transform.position));
            points[i] = list.ToArray();
        }
        return points;
    }

    private static void Prune(string aircraft, int set, WeaponMount manta)
    {
        PrefabSets(aircraft)[set].weaponOptions.Remove(manta);
        foreach (Aircraft live in UnitRegistry.allAircraft)
        {
            HardpointSet[] sets = live.definition != null && live.definition.jsonKey == aircraft && live.weaponManager != null ? live.weaponManager.hardpointSets : null;
            if (sets != null && set < sets.Length) sets[set].weaponOptions.Remove(manta);
        }
    }

    private static KeyValuePair<string, int> OwnerOf(HardpointSet set)
    {
        if (Owners.TryGetValue(set, out KeyValuePair<string, int> known)) return known;
        var found = new KeyValuePair<string, int>(null, -1);
        foreach (string key in Pairs.Keys)
        {
            int index = Array.IndexOf(PrefabSets(key) ?? Array.Empty<HardpointSet>(), set);
            if (index >= 0) { found = new KeyValuePair<string, int>(key, index); break; }
        }
        if (found.Value < 0)
            foreach (Aircraft live in UnitRegistry.allAircraft)
            {
                int index = live.weaponManager != null && live.definition != null && Pairs.ContainsKey(live.definition.jsonKey) ? Array.IndexOf(live.weaponManager.hardpointSets, set) : -1;
                if (index >= 0) { found = new KeyValuePair<string, int>(live.definition.jsonKey, index); break; }
            }
        Owners[set] = found;
        return found;
    }
}

internal sealed class MantaSeat : MonoBehaviour
{
    private void Awake()
    {
        try { Seat(); }
        catch (Exception error) { PatchGuard.Report("Vanguard.MantaSeat", error); }
    }

    private void Seat()
    {
        Aircraft aircraft = GetComponentInParent<Aircraft>();
        Transform hardpoint = transform.parent;
        HardpointSet[] sets = aircraft != null && aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
        if (sets == null || hardpoint == null || aircraft.definition == null) return;
        int lead = -1;
        for (int i = 0; i < sets.Length && lead < 0; i++)
            foreach (Hardpoint h in sets[i].hardpoints)
                if (h != null && h.transform == hardpoint) { lead = i; break; }
        int partner = MantaPartners.PartnerOf(aircraft.definition.jsonKey, lead);
        if (partner < 0) return;
        Transform nearest = null;
        float best = float.MaxValue;
        foreach (Hardpoint h in sets[partner].hardpoints)
        {
            float gap = h != null && h.transform != null ? Vector3.Distance(h.transform.position, hardpoint.position) : float.MaxValue;
            if (gap < best) { best = gap; nearest = h.transform; }
        }
        if (nearest == null) return;
        Vector3 shift = (nearest.position - hardpoint.position) * 0.5f;
        foreach (MountedMissile station in GetComponentsInChildren<MountedMissile>(true)) station.transform.position += shift;
    }
}
