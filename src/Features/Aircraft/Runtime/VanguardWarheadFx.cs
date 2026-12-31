using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Normalizes Vanguard missile warhead detonation prefabs to match each munition's actual yield class.
/// Nuclear Option plays Missile.Warhead effect prefabs unscaled, so content-pack missiles cloned from heavy donors
/// otherwise detonate with 1000 kg fireballs on 0-2 kg decoys, drones, and darts, while FAE-500 Tempest inherited 1 kg puffs.
/// The yield-class table lives in <see cref="VanguardWarheadFxPolicy"/>, which the offline tests guard.
/// </summary>
internal static class VanguardWarheadFx
{
    private static readonly HashSet<MissileDefinition> Normalized = new HashSet<MissileDefinition>();
    private static readonly HashSet<string> Warned = new HashSet<string>(StringComparer.Ordinal);
    private static Dictionary<string, GameObject> rootPrefabs;
    private static bool particleScanDone;
    private static bool fullScanDone;

    internal static void Reset()
    {
        Normalized.Clear();
        Warned.Clear();
        rootPrefabs = null;
        particleScanDone = false;
        fullScanDone = false;
    }

    internal static GameObject FindRootPrefab(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        rootPrefabs ??= new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        if (rootPrefabs.TryGetValue(name, out GameObject found) && found != null) return found;
        if (!particleScanDone)
        {
            particleScanDone = true;
            ScanParticleEffectRoots(rootPrefabs);
            if (rootPrefabs.TryGetValue(name, out found) && found != null) return found;
        }
        if (!fullScanDone)
        {
            fullScanDone = true;
            ScanAllRootPrefabs(rootPrefabs);
            if (rootPrefabs.TryGetValue(name, out found) && found != null) return found;
        }
        return null;
    }

    internal static void Apply(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || encyclopedia.missiles == null) return;
        rootPrefabs ??= new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        SeedFromEncyclopedia(encyclopedia, rootPrefabs);
        for (int i = 0; i < encyclopedia.missiles.Count; i++)
        {
            MissileDefinition def = encyclopedia.missiles[i];
            if (def == null || def.unitPrefab == null || string.IsNullOrEmpty(def.jsonKey)) continue;
            if (!def.jsonKey.StartsWith("VG_", StringComparison.Ordinal) || !Normalized.Add(def)) continue;

            Missile missile = def.unitPrefab.GetComponent<Missile>();
            if (missile == null || missile.warhead == null) continue;
            WarheadFxResolution resolution = VanguardWarheadFxPolicy.Resolve(def.jsonKey, missile.blastYield, out WarheadFxSpec spec, out string className);
            if (resolution == WarheadFxResolution.Custom || resolution == WarheadFxResolution.None || spec == null) continue;
            if (resolution == WarheadFxResolution.YieldFallback && Warned.Add(def.jsonKey))
                Debug.LogWarning("[Vanguard] warhead FX policy fallback for " + def.jsonKey + " (" + className + ", yield " + missile.blastYield.ToString("0.##") + " kg TNT)");
            Assign(missile.warhead, spec);
        }
    }

    private static void Assign(Missile.Warhead warhead, WarheadFxSpec spec)
    {
        GameObject airFx = PickPrefab(spec.Air, spec.AirFallback);
        GameObject armorFx = PickPrefab(spec.Armor, spec.ArmorFallback);
        GameObject terrainFx = PickPrefab(spec.Terrain, spec.TerrainFallback);
        GameObject waterFx = PickPrefab(spec.Water, spec.WaterFallback);
        if (airFx != null) warhead.airEffect = airFx;
        if (armorFx != null) warhead.armorEffect = armorFx;
        if (terrainFx != null) warhead.terrainEffect = terrainFx;
        if (waterFx != null) warhead.waterSurfaceEffect = waterFx;
        if (!string.IsNullOrEmpty(spec.Underwater))
        {
            GameObject underwaterFx = PickPrefab(spec.Underwater, spec.UnderwaterFallback);
            if (underwaterFx != null) warhead.underwaterEffect = underwaterFx;
        }
        if (!string.IsNullOrEmpty(spec.Fizzle))
        {
            GameObject fizzleFx = FindRootPrefab(spec.Fizzle);
            if (fizzleFx != null) warhead.fizzleEffect = fizzleFx;
        }
    }

    private static GameObject PickPrefab(string primary, string fallback)
    {
        GameObject found = FindRootPrefab(primary);
        return found != null ? found : FindRootPrefab(fallback);
    }

    private static void RecordRoot(Dictionary<string, GameObject> map, GameObject go)
    {
        if (go == null) return;
        GameObject root = go.transform.root != null ? go.transform.root.gameObject : go;
        if (root == null || root.scene.IsValid()) return;
        if (!map.ContainsKey(root.name)) map.Add(root.name, root);
    }

    private static void SeedFromEncyclopedia(Encyclopedia encyclopedia, Dictionary<string, GameObject> map)
    {
        for (int i = 0; i < encyclopedia.missiles.Count; i++)
        {
            MissileDefinition def = encyclopedia.missiles[i];
            if (def == null || def.unitPrefab == null) continue;
            Missile missile = def.unitPrefab.GetComponent<Missile>();
            Missile.Warhead w = missile != null ? missile.warhead : null;
            if (w == null) continue;
            RecordRoot(map, w.airEffect);
            RecordRoot(map, w.armorEffect);
            RecordRoot(map, w.terrainEffect);
            RecordRoot(map, w.waterSurfaceEffect);
            RecordRoot(map, w.underwaterEffect);
            RecordRoot(map, w.fizzleEffect);
        }
    }

    private static void ScanParticleEffectRoots(Dictionary<string, GameObject> map)
    {
        ParticleSystem[] systems = Resources.FindObjectsOfTypeAll<ParticleSystem>();
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null) continue;
            RecordRoot(map, ps.gameObject);
        }
    }

    private static void ScanAllRootPrefabs(Dictionary<string, GameObject> map)
    {
        GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < all.Length; i++)
            {
                GameObject go = all[i];
                if (go == null || go.transform.parent != null || map.ContainsKey(go.name)) continue;
                // Prefer loaded assets over transient scene instances so a destroyed blast cannot poison the cache.
                if (pass == 0 && go.scene.IsValid()) continue;
                map.Add(go.name, go);
            }
        }
    }
}
