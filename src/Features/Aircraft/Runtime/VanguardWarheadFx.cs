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

    internal static GameObject FindRootPrefab(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (rootPrefabs == null) rootPrefabs = ScanRootPrefabs();
        return rootPrefabs.TryGetValue(name, out GameObject found) && found != null ? found : null;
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
                Assign(warhead, "explosion_1kg", "explosion_1kg_armor", "explosion_1kg_dusty", "WaterSurfaceExplosion_1kg");
                break;

            // Zero-yield airframes, dispensers, and chutes: small debris/crash pop only if shot down or hitting terrain.
            case VanguardKeys.Blackout:
            case VanguardKeys.Glaive2D:
            case VanguardKeys.Kestrel:
            case VanguardKeys.Apogee:
            case VanguardKeys.BaitChute:
            case VanguardKeys.Hadrian:
                Assign(warhead, "fragments_small", "explosion_1kg", "explosion_1kg_dusty", "waterSplashSmall");
                break;

            // Smoke canister: tiny canister pop (no 100 kg HE fireball when deploying smoke).
            case VanguardKeys.Veil:
                Assign(warhead, "fragments_small", "fragments_small", "40mm_hit_dusty", "waterSplashSmall",
                    terrainFallback: "explosion_1kg_dusty");
                break;

            // Jettisoned fuel tank: light fuel/debris impact, not a 100 kg HE bomb.
            case VanguardKeys.DropTank:
                Assign(warhead, "fragments_small", "explosion_10kg", "explosion_10kg_dusty", "waterSplashMed",
                    waterFallback: "WaterSurfaceExplosion_10kg");
                break;

            // 18 kg directional aerial fragmentation mine.
            case VanguardKeys.Skyweb:
                Assign(warhead, "explosion_10kg", "explosion_10kg_armor", "explosion_10kg_dusty", "WaterSurfaceExplosion_10kg");
                break;

            // Medium warheads (60 – 150 kg).
            case VanguardKeys.Remora:
            case VanguardKeys.Manta:
            case VanguardKeys.HawcX:
                Assign(warhead, "explosion_100kg", "explosion_100kg", "explosion_100kg_dusty", "WaterSurfaceExplosion_100kg");
                break;

            // 450 kg heavyweight torpedo: ensure underwater & water surface blasts are wired.
            case VanguardKeys.Orca:
                Assign(warhead, "explosion_1000kg", "explosion_1000kg", "explosion_1000kg_dusty",
                    "WaterSurfaceExplosion_1000kg", underwater: "UnderwaterExplosion_1000kg");
                break;

            // 2500 kg two-stage fuel-air thermobaric bomb (donor bomb_500_glide only had fragments_small / explosion_1kg).
            case VanguardKeys.Tempest:
                Assign(warhead, "explosion_100kg_thermobaric", "explosion_100kg_thermobaric",
                    "explosion_100kg_dusty_thermobaric", "WaterSurfaceExplosion_1000kg",
                    airFallback: "explosion_1000kg", armorFallback: "explosion_1000kg", terrainFallback: "explosion_1000kg_dusty");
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
        string airFallback = null,
        string armorFallback = null,
        string terrainFallback = null,
        string waterFallback = null)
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
            GameObject uwFx = FindRootPrefab(underwater);
            if (uwFx != null) warhead.underwaterEffect = uwFx;
        }
    }

    private static Dictionary<string, GameObject> ScanRootPrefabs()
    {
        var map = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < all.Length; i++)
        {
            GameObject go = all[i];
            if (go == null || go.transform.parent != null) continue;
            if (!map.ContainsKey(go.name)) map.Add(go.name, go);
        }
        return map;
    }
}
