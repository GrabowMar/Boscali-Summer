using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal struct GigaflyHangarMessage
{
    public byte Protocol;
    public bool Available;
}

internal static class GigaflyTemplate
{
    internal const string Key = "BS_Gigafly";
    // Fixed-wing (so AutopilotPlane flies it), internal gun, bomb pylons offering bomb_125_*.
    internal const string DonorKey = "COIN";
    private const int PrefabHash = 0x42534746;
    private const byte ProtocolVersion = 1;
    internal static AircraftDefinition Definition { get; private set; }
    private static Encyclopedia catalogue;
    private static GameObject holder;
    private static ClientObjectManager registeredManager;
    private static bool building;
    private static ConfigEntry<bool> hangarAvailableEntry;
    private static NetHub netHub;
    private static bool? remoteHangarOverride;

    internal static void Configure(ConfigEntry<bool> hangarAvailable, NetHub net)
    {
        hangarAvailableEntry = hangarAvailable;
        netHub = net;
        remoteHangarOverride = null;
    }

    internal static void TeardownConfig()
    {
        hangarAvailableEntry = null;
        netHub = null;
        remoteHangarOverride = null;
    }

    internal static bool HangarAvailable
    {
        get
        {
            if (GameAccess.IsServer()) return hangarAvailableEntry != null && hangarAvailableEntry.Value;
            return remoteHangarOverride ?? (hangarAvailableEntry != null && hangarAvailableEntry.Value);
        }
    }

    internal static void SetHangarAvailable(bool value)
    {
        if (!GameAccess.IsServer()) return;
        if (hangarAvailableEntry != null) hangarAvailableEntry.Value = value;
        remoteHangarOverride = null;
        if (value)
        {
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                MatchSupply(hq);
        }
        if (netHub != null)
            netHub.Broadcast(new GigaflyHangarMessage { Protocol = ProtocolVersion, Available = value });
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || netHub == null) return;
        netHub.SendTo(player, new GigaflyHangarMessage { Protocol = ProtocolVersion, Available = HangarAvailable });
    }

    internal static void ReceiveHangarState(INetworkPlayer _, GigaflyHangarMessage msg)
    {
        if (GameAccess.IsServer() || msg.Protocol != ProtocolVersion) return;
        remoteHangarOverride = msg.Available;
    }

    internal static void WriteHangarState(NetworkWriter writer, GigaflyHangarMessage msg)
    {
        writer.WriteByte(msg.Protocol);
        writer.WriteBoolean(msg.Available);
    }

    internal static GigaflyHangarMessage ReadHangarState(NetworkReader reader) => new GigaflyHangarMessage
    {
        Protocol = reader.ReadByte(),
        Available = reader.ReadBoolean()
    };

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (building || encyclopedia == null || encyclopedia.IndexLookup == null || Encyclopedia.Lookup == null ||
            Encyclopedia.WeaponLookup == null || Encyclopedia.Lookup.ContainsKey(Key)) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donor) || donor is not AircraftDefinition coin) return;
        building = true;
        try
        {
            catalogue = encyclopedia;
            if (Definition == null) Build(coin);
            var manager = GameAccess.NetworkManagerOrNull;
            ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
            if (objects != null)
            {
                objects.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
                registeredManager = objects;
            }
            encyclopedia.aircraft.Add(Definition);
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
            Encyclopedia.Lookup.Add(Key, Definition);
            encyclopedia.aircraftAndVehiclesCache = null;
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

    private static void Build(AircraftDefinition donor)
    {
        holder = new GameObject("GigaflyTemplates");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject prefab = Object.Instantiate(donor.unitPrefab, holder.transform);
        prefab.name = Key;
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
        Definition.description = "A housefly that skipped leg day never. One absolute unit rides it with an AK, white-hot eye beams and a bottomless crate of soy. Everything goes black and white when you climb on.";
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
        if (art.TryGetValue("CamPoint", out Transform eyes) && aircraft.cockpitViewPoint != null)
            aircraft.cockpitViewPoint.position = eyes.position;
    }

    internal static void IncludeInHangar(Hangar hangar)
    {
        AircraftDefinition aircraft = Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;
        bool allowed = MissionProfile.AllowsModule("gigafly") && HangarAvailable;
        int index = Array.IndexOf(available, aircraft);
        if (allowed)
        {
            if (index >= 0 || !Array.Exists(available, d => d != null && d.jsonKey == DonorKey)) return;
            Array.Resize(ref available, available.Length + 1);
            available[available.Length - 1] = aircraft;
            hangar.availableAircraft = available;
        }
        else if (index >= 0)
        {
            var trimmed = new AircraftDefinition[available.Length - 1];
            if (index > 0) Array.Copy(available, 0, trimmed, 0, index);
            if (index < available.Length - 1) Array.Copy(available, index + 1, trimmed, index, available.Length - index - 1);
            hangar.availableAircraft = trimmed;
        }
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule("gigafly") || !HangarAvailable) return;
        AircraftDefinition aircraft = Definition;
        if (hq == null || aircraft == null || hq.AircraftSupply.ContainsKey(aircraft) ||
            hq.restrictedAircraft.Contains(aircraft.jsonKey) || hq.restrictedAircraft.Contains(DonorKey)) return;
        if (Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donor) && hq.GetUnitSupply(donor) > 0)
            hq.ModifyUnitSupply(aircraft, 1);
    }

    // Vanilla AfterLoad rebuilds the network index from sorted lists; Register re-appends our entries after it.
    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (Definition != null) encyclopedia.aircraft.Remove(Definition);
        GigaflyArsenal.Unlist(encyclopedia);
    }

    internal static void Reset()
    {
        // The arsenal was appended after the airframe, so it leaves the index first.
        GigaflyArsenal.Reset();
        if (Definition != null)
        {
            if (catalogue != null)
            {
                catalogue.aircraft.Remove(Definition);
                catalogue.aircraftAndVehiclesCache = null;
                if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(Key, out UnitDefinition unit) && unit == Definition)
                    Encyclopedia.Lookup.Remove(Key);
                GigaflyArsenal.DropIndex(catalogue, Definition);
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
