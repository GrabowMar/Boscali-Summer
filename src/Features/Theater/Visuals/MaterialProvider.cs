using System;
using UnityEngine;

namespace BoscaliSummer.Features.Theater.Visuals;

/// <summary>
/// Borrows the game's own sling load rope material for the fast ropes of air assaults, and falls back to pillbox concrete
/// when no aircraft has a cargo hook.
/// </summary>
internal static class MaterialProvider
{
    private static Material cachedConcrete;
    private static Material cachedCargoHookRope;
    private static bool cargoHookRopeSearched;

    public static Material GetCargoHookRopeMaterial()
    {
        if (cachedCargoHookRope == null && !cargoHookRopeSearched)
        {
            cargoHookRopeSearched = true;
            cachedCargoHookRope = FindCargoHookRope();
        }
        return cachedCargoHookRope != null ? cachedCargoHookRope : GetConcreteMaterial();
    }

    private static Material FindCargoHookRope()
    {
        if (UnitRegistry.allAircraft != null)
        {
            for (int i = 0; i < UnitRegistry.allAircraft.Count; i++)
            {
                Aircraft ac = UnitRegistry.allAircraft[i];
                if (ac == null) continue;
                SlingloadHook hook = ac.GetComponentInChildren<SlingloadHook>(true);
                if (hook != null)
                {
                    LineRenderer lr = hook.GetComponentInChildren<LineRenderer>();
                    if (lr != null && lr.sharedMaterial != null) return lr.sharedMaterial;
                }
            }
        }
        if (Encyclopedia.i != null && Encyclopedia.i.aircraft != null)
        {
            for (int i = 0; i < Encyclopedia.i.aircraft.Count; i++)
            {
                AircraftDefinition def = Encyclopedia.i.aircraft[i];
                if (def == null || def.unitPrefab == null) continue;
                SlingloadHook hook = def.unitPrefab.GetComponentInChildren<SlingloadHook>(true);
                if (hook != null)
                {
                    LineRenderer lr = hook.GetComponentInChildren<LineRenderer>();
                    if (lr != null && lr.sharedMaterial != null) return lr.sharedMaterial;
                }
            }
        }
        return null;
    }

    public static Material GetConcreteMaterial()
    {
        if (cachedConcrete != null) return cachedConcrete;

        BuildingDefinition pillbox = ResolveDef("pillbox");
        if (pillbox != null && pillbox.unitPrefab != null)
        {
            Renderer r = pillbox.unitPrefab.GetComponentInChildren<Renderer>();
            if (r != null && r.sharedMaterial != null)
                return cachedConcrete = r.sharedMaterial;
        }

        BuildingDefinition bunker = ResolveDef("gabionBunker1");
        if (bunker != null && bunker.unitPrefab != null)
        {
            Renderer r = bunker.unitPrefab.GetComponentInChildren<Renderer>();
            if (r != null && r.sharedMaterial != null)
                return cachedConcrete = r.sharedMaterial;
        }

        return null;
    }

    private static BuildingDefinition ResolveDef(string key)
    {
        Encyclopedia encyclopedia = Encyclopedia.i;
        if (encyclopedia == null || encyclopedia.buildings == null) return null;
        for (int i = 0; i < encyclopedia.buildings.Count; i++)
        {
            BuildingDefinition def = encyclopedia.buildings[i];
            if (def != null && string.Equals(def.jsonKey, key, StringComparison.OrdinalIgnoreCase))
                return def;
        }
        return null;
    }
}
