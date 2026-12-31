using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the GIGAFLY, the giant ridable fly, from the stock COIN aircraft and registers it for spawning by key only, not
/// in the public aircraft list.
/// </summary>
internal static class GigaflyTemplate
{
    internal const string Key = "BS_Gigafly";
    // Fixed-wing (so AutopilotPlane flies it), internal gun, bomb pylons offering bomb_125_*.
    internal const string DonorKey = "COIN";
    private const int PrefabHash = 0x42534746;
    internal static AircraftDefinition Definition { get; private set; }
    private static Encyclopedia catalogue;
    private static GameObject holder;
    private static ClientObjectManager registeredManager;
    private static bool building;

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (building || encyclopedia == null || encyclopedia.IndexLookup == null || Encyclopedia.Lookup == null ||
            Encyclopedia.WeaponLookup == null || Encyclopedia.Lookup.ContainsKey(Key)) return;
        if (!AssetStore.Has("BoscaliSummer.Gigafly.gigafly.bundle")) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donor) || donor is not AircraftDefinition coin) return;
        building = true;
        try
        {
            catalogue = encyclopedia;
            if (Definition == null) Build(coin);
            var manager = GameAccess.NetworkManagerOrNull;
            ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
            RegisterPrefab(objects);
            // The Misc actions and saved units resolve Gigafly by key. The public aircraft list feeds the spawn catalogues.
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
            Encyclopedia.Lookup.Add(Key, Definition);
            GigaflyArsenal.Register(encyclopedia, objects);
            Debug.Log("[Gigafly] Registered " + Definition.unitName + " as " + Key + " from " + DonorKey + ".");
        }
        catch (Exception e)
        {
            Reset();
            PatchGuard.Report("Gigafly.Registration", e);
        }
        finally { building = false; }
    }

    internal static void RegisterPrefab(ClientObjectManager objects)
    {
        if (objects == null || Definition == null || Definition.unitPrefab == null) return;
        objects.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
        registeredManager = objects;
    }

    private static void Build(AircraftDefinition donor)
    {
        holder = new GameObject("GigaflyTemplates");
        holder.transform.SetParent(AirframePrefabBank.Root, false);
        GameObject prefab = Object.Instantiate(donor.unitPrefab, holder.transform);
        // Unit copies this name to the spawned root. The donor's engine display finds its IEngine by that name.
        prefab.name = donor.unitPrefab.name;
        prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        prefab.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
        Definition = Object.Instantiate(donor);
        Definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
        Definition.name = Key;
        Definition.jsonKey = Key;
        Definition.WorkshopTag = Key;
        Definition.code = "GF-1";
        Definition.unitName = "GIGAFLY";
        Definition.bogeyName = "Giant fly";
        Definition.description = "A housefly that skipped leg day never. One absolute unit rides it in a strapped gaming chair with an AK, white-hot eye beams, and a belly JSID-500 canister firing endless Sloplent missiles. Everything goes black and white when you climb on.";
        Definition.unitPrefab = prefab;
        AircraftParameters parameters = Definition.aircraftParameters;
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = Definition.unitName;
        // Airfoil IDs are allocated by the native jobs system on the original airfoil instances.
        parameters.airfoils = donor.aircraftParameters.airfoils;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = Definition;
        Dictionary<string, Transform> art = GigaflyVisuals.Install(aircraft, Definition);
        GigaflyVisuals.UseBuzz(aircraft);
        GigaflyArsenal.Install(aircraft, parameters, art, holder.transform);
    }

    internal static void Reset()
    {
        // The arsenal was appended after the airframe, so it leaves the index first.
        GigaflyArsenal.Reset();
        if (Definition != null)
        {
            if (catalogue != null)
            {
                if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(Key, out UnitDefinition unit) && unit == Definition)
                    Encyclopedia.Lookup.Remove(Key);
                AirframePrefabBank.DropNetworkIndex(catalogue, (INetworkDefinition)Definition);
            }
            if (registeredManager != null && Definition.unitPrefab != null)
                registeredManager.UnregisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            Object.Destroy(Definition.aircraftParameters);
            Object.Destroy(Definition);
            Definition = null;
        }
        if (holder != null) Object.Destroy(holder);
        holder = null;
        registeredManager = null;
        catalogue = null;
        GigaflyVisuals.Release();
    }
}
