using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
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

        public static WeaponMount Mount(string key) => key != null && Built.TryGetValue(key, out WeaponMount mount) ? mount : null;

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
            ((INetworkDefinition)definition).LookupIndex = e.IndexLookup.Count;
            e.IndexLookup.Add(definition);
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
            ((INetworkDefinition)mount).LookupIndex = e.IndexLookup.Count;
            e.IndexLookup.Add(mount);
            Built[recipe.Key] = mount;
            if (!recipe.AiPicks) AiSkipped.Add(mount);

            int sets = Place(e, recipe, mount);
            Adopt();
            Debug.Log("[Vanguard] runtime store " + recipe.Key + " (" + mount.mountName + ") from " + donor.jsonKey + ", index " +
                      ((INetworkDefinition)mount).LookupIndex + ", on " + sets + " stations");
        }

        private static int Place(Encyclopedia e, StoreRecipe recipe, WeaponMount mount)
        {
            var carriers = new HashSet<string>(recipe.Carriers ?? new string[0]);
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
                    options.Add(mount);
                    PlacedList.Add(new Placement { Store = recipe.Key, Aircraft = aircraft.jsonKey, Set = i });
                    count++;
                }
            }
            return count;
        }

        public static void Adopt()
        {
            foreach (Aircraft aircraft in UnityEngine.Object.FindObjectsOfType<Aircraft>()) Adopt(aircraft);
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

    internal interface IHiddenPod
    {
    }
}
