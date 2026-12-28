using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Shared steps for bosses, ARES and scenarios: spawn an AI aircraft without a hangar, wake its pilot, pick a loadout or
/// weapon, share a radar track, despawn a unit.
/// </summary>
internal static class MissionUnitOps
{
    private static readonly HashSet<ulong> knownSceneIds = new HashSet<ulong>();
    private static readonly System.Random sceneIdRandom = new System.Random();
    private static readonly byte[] sceneIdBytes = new byte[8];
    private static int knownSceneHandle = int.MinValue;

    internal static ulong FreshSceneId()
    {
        int handle = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (handle != knownSceneHandle)
        {
            knownSceneHandle = handle;
            knownSceneIds.Clear();
            var sceneIdRef = GameRefs.MirageRefs.NetworkIdentitySceneIdRef;
            if (sceneIdRef != null)
            {
                foreach (NetworkIdentity existing in Resources.FindObjectsOfTypeAll<NetworkIdentity>())
                {
                    if (existing != null)
                        knownSceneIds.Add(sceneIdRef(existing));
                }
            }
        }
        ulong id;
        do
        {
            sceneIdRandom.NextBytes(sceneIdBytes);
            id = BitConverter.ToUInt64(sceneIdBytes, 0);
        }
        while (id == 0 || !knownSceneIds.Add(id));
        return id;
    }

    internal static void AssignSceneId(NetworkIdentity identity)
    {
        var sceneIdRef = GameRefs.MirageRefs.NetworkIdentitySceneIdRef;
        if (identity != null && sceneIdRef != null)
            sceneIdRef(identity) = FreshSceneId();
    }

    internal static void DefaultLoadout(AircraftDefinition definition, out Loadout loadout, out float fuel)
    {
        loadout = null;
        fuel = 1f;
        if (definition == null || definition.aircraftParameters == null) return;
        StandardLoadout[] standard = definition.aircraftParameters.StandardLoadouts;
        if (standard == null) return;
        foreach (StandardLoadout option in standard)
        {
            if (option != null && !option.disabled && option.loadout != null)
            {
                loadout = option.loadout;
                fuel = option.FuelRatio > 0f ? option.FuelRatio : 1f;
                return;
            }
        }
    }

    // Server spawn of an AI-flown aircraft with no hangar and no player; null (and logged) on failure.
    internal static Aircraft SpawnAi(AircraftDefinition definition, FactionHQ hq, string uniqueName, string unitName, Loadout loadout,
        Vector3 at, Quaternion facing, Vector3 velocity)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (definition == null || definition.unitPrefab == null || spawner == null) return null;
        GameObject go = null;
        try
        {
            go = UnityEngine.Object.Instantiate(definition.unitPrefab, at, facing);
            Aircraft aircraft = go.GetComponent<Aircraft>();
            aircraft.NetworkHQ = hq;
            aircraft.NetworkUniqueName = uniqueName;
            aircraft.NetworkspawningHangar = null;
            aircraft.NetworkstartingVelocity = velocity;
            aircraft.Networkloadout = loadout;
            aircraft.NetworkfuelLevel = 1f;
            aircraft.skill = 1f;
            aircraft.bravery = 1f;
            aircraft.SetLiveryKey(default);
            aircraft.NetworkplayerRef = PlayerRef.Invalid;
            // shortcut: 0.35 stopped syncing Unit.unitName, so only the host shows this label; send it over NetHub if clients need it.
            aircraft.unitName = unitName;
            spawner.ServerObjectManager.Spawn(aircraft.Identity);
            return aircraft;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("[Spooktober] " + unitName + " spawn failed: " + e);
            if (go != null) UnityEngine.Object.Destroy(go);
            return null;
        }
    }

    internal static float CruiseSpeed(AircraftDefinition definition)
    {
        AircraftParameters p = definition != null ? definition.aircraftParameters : null;
        if (p == null) return 150f;
        if (p.takeoffSpeed < 5f) return 25f;
        return Mathf.Max(80f, Mathf.Clamp(p.cornerSpeed, p.takeoffSpeed * 1.5f, Mathf.Max(p.takeoffSpeed * 1.5f, p.maxSpeed * 0.75f)));
    }

    internal static void WakeAi(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0) return;
        Pilot pilot = aircraft.pilots[0];
        if (pilot == null) return;
        if (pilot.AICombatState != null) pilot.SwitchState(pilot.AICombatState);
        else if (pilot.AIHeloCombatState != null) pilot.SwitchState(pilot.AIHeloCombatState);
    }

    internal static void DespawnUnit(Unit unit, bool clearPilots = true)
    {
        if (unit == null) return;
        if (clearPilots && unit is Aircraft aircraft && aircraft.pilots != null)
        {
            foreach (Pilot pilot in aircraft.pilots)
                if (pilot != null) pilot.SwitchState(null);
        }
        GameAccess.Despawn(unit);
    }

    internal static void ResetPrevVelocity(GameObject root)
    {
        if (root == null) return;
        foreach (ImpactDetector detector in root.GetComponentsInChildren<ImpactDetector>(true))
            detector.velocityPrev = Vector3.zero;
        foreach (FuelTank tank in root.GetComponentsInChildren<FuelTank>(true))
            tank.velocityPrev = Vector3.zero;
    }

    internal static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.001f ? v.normalized : Vector3.forward;
    }

    // The weapon that suits one given target best; null when nothing aboard can hurt it.
    internal static WeaponStation BestStation(Unit searcher, List<WeaponStation> stations, TrackingInfo track, out float opportunity)
    {
        opportunity = 0f;
        if (track == null || stations == null) return null;
        WeaponStation best = null;
        foreach (WeaponStation station in stations)
        {
            if (station == null || station.Cargo || station.Ammo <= 0 || station.WeaponInfo == null) continue;
            float value = CombatAI.AnalyzeTarget(station, searcher, track, out _, 0f, -1f, 100f).opportunity;
            if (value <= opportunity) continue;
            opportunity = value;
            best = station;
        }
        return best;
    }

    internal static void FeedTracking(FactionHQ hq, Unit unit)
    {
        if (hq == null || unit == null || unit.disabled || unit.NetworkHQ == hq) return;
        TrackingInfo info = hq.GetTrackingData(unit.persistentID);
        // By RPC: a refresh on the host alone leaves a joined player's contact frozen. A fresh one is left alone.
        if (info == null || Time.timeSinceLevelLoad - info.lastSpottedTime > 1f) hq.RpcUpdateTrackingInfo(unit.persistentID);
    }
}
