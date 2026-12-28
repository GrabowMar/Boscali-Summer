using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Game;

internal sealed class SkywellDeckAnchor : MonoBehaviour { }

internal static class BallisticShell
{
    internal static bool Is(MissileDefinition definition)
    {
        if (definition == null || definition.unitPrefab == null) return false;
        GameObject prefab = definition.unitPrefab;
        return prefab.GetComponentInChildren<BallisticMissileGuidance>(true) != null
            || prefab.GetComponentInChildren<InertialSeekerShell>(true) != null
            || prefab.GetComponentInChildren<OpticalSeekerShell>(true) != null
            || prefab.GetComponentInChildren<OpticalSeekerBomb>(true) != null;
    }
}

/// <summary>
/// Reads an aircraft's fuel fraction, G load, G limit, angle of attack, pilot in the first seat and selected
/// countermeasure, with safe answers when parts are missing.
/// </summary>
internal static class AircraftReadout
{
    public static Countermeasure ActiveCountermeasure(Aircraft aircraft)
    {
        CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
        if (manager == null) return null;
        if (manager.countermeasureStations != null) return manager.activeIndex < manager.countermeasureStations.Count ? manager.GetActiveCountermeasure() : null;
        try { return manager.GetActiveCountermeasure(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    public static IList Stations(CountermeasureManager manager) => manager != null ? manager.countermeasureStations : null;

    public static string StationName(object station) => (station as CountermeasureManager.CountermeasureStation)?.displayName;

    public static Countermeasure FirstCountermeasure(object station) =>
        station is CountermeasureManager.CountermeasureStation s && s.countermeasures is List<Countermeasure> parts && parts.Count > 0 ? parts[0] : null;

    public static void AddRegisteredCountermeasures(Aircraft aircraft, List<Countermeasure> parts)
    {
        CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
        if (manager == null || manager.countermeasureStations == null) return;
        foreach (CountermeasureManager.CountermeasureStation station in manager.countermeasureStations)
        {
            if (!(station?.countermeasures is List<Countermeasure> registered)) continue;
            foreach (Countermeasure part in registered)
                if (part != null && !parts.Contains(part)) parts.Add(part);
        }
    }

    public static int CountermeasureOrder(Aircraft aircraft, string[] names)
    {
        CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
        List<CountermeasureManager.CountermeasureStation> stations = manager != null ? manager.countermeasureStations : null;
        if (stations == null) return 0;
        int n = 0;
        for (int i = 0; i < stations.Count && n < names.Length; i++)
            if (stations[i] != null) names[n++] = stations[i].displayName;
        return n;
    }

    public static Pilot PrimaryPilot(Aircraft aircraft) =>
        aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;

    public static float Fuel(Aircraft aircraft) => aircraft == null ? 0f : Mathf.Clamp01(aircraft.GetFuelLevel());

    public static float GLimit(Aircraft aircraft)
    {
        AircraftParameters parameters = aircraft != null ? aircraft.GetAircraftParameters() : null;
        return parameters != null && parameters.aircraftGLimit > 1f ? parameters.aircraftGLimit : FlightLoad.DefaultLimit;
    }

    public static float AngleOfAttack(Aircraft aircraft)
    {
        UnitPart cockpit = aircraft != null ? aircraft.cockpit : null;
        if (cockpit == null || cockpit.rb == null || aircraft.speed <= FlightLoad.AoaMinSpeed) return float.NaN;
        Vector3 v = cockpit.transform.InverseTransformDirection(cockpit.rb.linearVelocity);
        return FlightLoad.AngleOfAttackDeg(v.y, v.z);
    }

    public static float LoadFactor(Aircraft aircraft)
    {
        if (aircraft == null) return 1f;
        Pilot seat = PrimaryPilot(aircraft);
        Vector3 accel = seat != null ? seat.GetAccel() : aircraft.accel;
        Vector3 up = aircraft.transform.up;
        return FlightLoad.Factor(accel.x, accel.y, accel.z, up.x, up.y, up.z);
    }
}
