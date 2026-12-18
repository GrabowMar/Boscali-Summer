using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Normalizes Vanguard missile warhead detonation prefabs to match each munition's actual yield class.
/// Nuclear Option plays Missile.Warhead effect prefabs unscaled, so content-pack missiles cloned from heavy donors
/// otherwise detonate with 1000 kg fireballs on 0–2 kg decoys, drones, and darts, while FAE-500 Tempest inherited 1 kg puffs.
/// </summary>
internal static class VanguardWarheadFx
{
    private static readonly HashSet<MissileDefinition> Normalized = new HashSet<MissileDefinition>();
    private static Dictionary<string, GameObject> rootPrefabs;

    internal static void Reset()
    {
        Normalized.Clear();
        rootPrefabs = null;
    }

    internal static GameObject FindRootPrefab(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (rootPrefabs == null) rootPrefabs = ScanRootPrefabs();
        if (rootPrefabs.TryGetValue(name, out GameObject found) && found != null) return found;
        rootPrefabs = ScanRootPrefabs();
        return rootPrefabs.TryGetValue(name, out found) && found != null ? found : null;
    }

    internal static void Apply(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || encyclopedia.missiles == null) return;
        for (int i = 0; i < encyclopedia.missiles.Count; i++)
        {
            MissileDefinition def = encyclopedia.missiles[i];
            if (def == null || def.unitPrefab == null || string.IsNullOrEmpty(def.jsonKey)) continue;
            if (!def.jsonKey.StartsWith("VG_", StringComparison.Ordinal) || !Normalized.Add(def)) continue;

            Missile missile = def.unitPrefab.GetComponent<Missile>();
            if (missile == null || missile.warhead == null) continue;
            ApplyFor(def.jsonKey, missile.warhead);
        }
    }

    private static void ApplyFor(string key, Missile.Warhead warhead)
    {
        switch (key)
        {
            // Micro warheads (0.08 – 2 kg): crisp 1 kg burst instead of 1000 kg / 10 kg donor blasts.
            case VanguardKeys.AegisDart:
            case VanguardKeys.GlaiveMicro:
            case VanguardKeys.Wasp:
            case VanguardKeys.Hornet:
            case VanguardKeys.AleX:
            case VanguardKeys.MaldX:
            case VanguardKeys.Hamilcar:
                Assign(warhead, "explosion_1kg", "explosion_1kg_armor", "explosion_1kg_dusty", "WaterSurfaceExplosion_1kg",
                    underwater: "WaterSurfaceExplosion_1kg", fizzle: "fizzle_small");
                break;

            // Zero-yield airframes, dispensers, and chutes: small debris/crash pop only if shot down or hitting terrain.
            case VanguardKeys.Blackout:
            case VanguardKeys.Glaive2D:
            case VanguardKeys.Kestrel:
            case VanguardKeys.Apogee:
            case VanguardKeys.BaitChute:
                Assign(warhead, "fragments_small", "explosion_1kg", "explosion_1kg_dusty", "waterSplashSmall",
                    underwater: "WaterSurfaceExplosion_1kg", fizzle: "fizzle_small");
                break;
            case VanguardKeys.Hadrian:
                Assign(warhead, "fragments_small", "explosion_1kg", "explosion_1kg_dusty", "waterSplashSmall",
                    underwater: "WaterSurfaceExplosion_1kg", fizzle: "fizzle_medium");
                break;

            // Smoke canister: tiny canister pop (no 100 kg HE fireball when deploying smoke).
            case VanguardKeys.Veil:
                Assign(warhead, "fragments_small", "fragments_small", "40mm_hit_dusty", "waterSplashSmall",
                    underwater: "WaterSurfaceExplosion_1kg", terrainFallback: "explosion_1kg_dusty", fizzle: "fizzle_small");
                break;

            // Jettisoned fuel tank: light fuel/debris impact, not a 100 kg HE bomb.
            case VanguardKeys.DropTank:
                Assign(warhead, "fragments_small", "explosion_10kg", "explosion_10kg_dusty", "waterSplashMed",
                    underwater: "WaterSurfaceExplosion_10kg", waterFallback: "WaterSurfaceExplosion_10kg", fizzle: "fizzle_medium");
                break;

            // 18 kg directional aerial fragmentation mine and 14 kg micro-ATGM: standard 10 kg class.
            case VanguardKeys.Skyweb:
            case VanguardKeys.FenrirAt:
                Assign(warhead, "explosion_10kg", "explosion_10kg_armor", "explosion_10kg_dusty", "WaterSurfaceExplosion_10kg",
                    underwater: "WaterSurfaceExplosion_10kg", fizzle: "fizzle_small");
                break;

            // Medium warheads (60 – 150 kg): match the basegame 100 kg class, underwater splash included.
            case VanguardKeys.Remora:
            case VanguardKeys.Manta:
            case VanguardKeys.HawcX:
                Assign(warhead, "explosion_100kg", "explosion_100kg", "explosion_100kg_dusty", "WaterSurfaceExplosion_100kg",
                    underwater: "WaterSurfaceExplosion_100kg", fizzle: "fizzle_medium");
                break;

            // 450 kg heavyweight torpedo: ensure underwater & water surface blasts are wired.
            case VanguardKeys.Orca:
                Assign(warhead, "explosion_1000kg", "explosion_1000kg", "explosion_1000kg_dusty",
                    "WaterSurfaceExplosion_1000kg", underwater: "UnderwaterExplosion_1000kg", fizzle: "fizzle_medium");
                break;

            // 2500 kg two-stage fuel-air thermobaric bomb (donor bomb_500_glide only had fragments_small / explosion_1kg).
            case VanguardKeys.Tempest:
                Assign(warhead, "explosion_100kg_thermobaric", "explosion_100kg_thermobaric",
                    "explosion_100kg_dusty_thermobaric", "WaterSurfaceExplosion_1000kg",
                    underwater: "UnderwaterExplosion_1000kg", fizzle: "fizzle_medium",
                    airFallback: "explosion_1000kg", armorFallback: "explosion_1000kg",
                    terrainFallback: "explosion_1000kg_dusty", waterFallback: "WaterSurfaceExplosion_1000kg");
                break;

            // 1400 kg deep-penetrating bomb: the 1000 kg blast class matches its yield and the basegame penetrator's armor/terrain FX.
            case VanguardKeys.Tecton:
                Assign(warhead, "explosion_1000kg", "explosion_1000kg", "explosion_1000kg_dusty",
                    "WaterSurfaceExplosion_1000kg", underwater: "UnderwaterExplosion_1000kg",
                    fizzle: "fizzle_medium", terrainFallback: "explosion_1000kg_dusty");
                break;
        }
    }

    private static GameObject PickPrefab(string primary, string fallback)
    {
        GameObject found = FindRootPrefab(primary);
        return found != null ? found : FindRootPrefab(fallback);
    }

    private static void Assign(
        Missile.Warhead warhead,
        string air,
        string armor,
        string terrain,
        string water,
        string underwater = null,
        string fizzle = null,
        string airFallback = null,
        string armorFallback = null,
        string terrainFallback = null,
        string waterFallback = null,
        string underwaterFallback = null)
    {
        GameObject airFx = PickPrefab(air, airFallback);
        GameObject armorFx = PickPrefab(armor, armorFallback);
        GameObject terrainFx = PickPrefab(terrain, terrainFallback);
        GameObject waterFx = PickPrefab(water, waterFallback);
        if (airFx != null) warhead.airEffect = airFx;
        if (armorFx != null) warhead.armorEffect = armorFx;
        if (terrainFx != null) warhead.terrainEffect = terrainFx;
        if (waterFx != null) warhead.waterSurfaceEffect = waterFx;
        if (!string.IsNullOrEmpty(underwater))
        {
            GameObject uwFx = PickPrefab(underwater, underwaterFallback);
            if (uwFx != null) warhead.underwaterEffect = uwFx;
        }
        if (!string.IsNullOrEmpty(fizzle))
        {
            GameObject fizzleFx = FindRootPrefab(fizzle);
            if (fizzleFx != null) warhead.fizzleEffect = fizzleFx;
        }
    }

    private static Dictionary<string, GameObject> ScanRootPrefabs()
    {
        var map = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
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
        return map;
    }
}
