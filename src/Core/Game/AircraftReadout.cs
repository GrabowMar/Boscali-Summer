using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Game
{
    internal static class AircraftReadout
    {
        private static readonly FieldInfo CountermeasureStations = AccessTools.Field(typeof(CountermeasureManager), "countermeasureStations");

        public static Countermeasure ActiveCountermeasure(Aircraft aircraft)
        {
            CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
            if (manager == null) return null;
            if (CountermeasureStations?.GetValue(manager) is ICollection stations) return manager.activeIndex < stations.Count ? manager.GetActiveCountermeasure() : null;
            try { return manager.GetActiveCountermeasure(); }
            catch (ArgumentOutOfRangeException) { return null; }
        }

        private static FieldInfo stationName;
        private static FieldInfo stationParts;

        public static IList Stations(CountermeasureManager manager) => manager != null ? CountermeasureStations?.GetValue(manager) as IList : null;

        public static string StationName(object station)
        {
            if (station == null) return null;
            stationName ??= AccessTools.Field(station.GetType(), "displayName");
            return stationName?.GetValue(station) as string;
        }

        public static Countermeasure FirstCountermeasure(object station) =>
            station != null && (stationParts ??= AccessTools.Field(station.GetType(), "countermeasures"))?.GetValue(station) is List<Countermeasure> parts && parts.Count > 0 ? parts[0] : null;

        public static void AddRegisteredCountermeasures(Aircraft aircraft, List<Countermeasure> parts)
        {
            CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
            if (manager == null || !(CountermeasureStations?.GetValue(manager) is IList stations)) return;
            foreach (object station in stations)
            {
                if (station == null) continue;
                stationParts ??= AccessTools.Field(station.GetType(), "countermeasures");
                if (!(stationParts?.GetValue(station) is List<Countermeasure> registered)) continue;
                foreach (Countermeasure part in registered)
                    if (part != null && !parts.Contains(part)) parts.Add(part);
            }
        }

        public static int CountermeasureOrder(Aircraft aircraft, string[] names)
        {
            CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
            if (manager == null || !(CountermeasureStations?.GetValue(manager) is IList stations)) return 0;
            int n = 0;
            for (int i = 0; i < stations.Count && n < names.Length; i++)
            {
                object station = stations[i];
                if (station != null) names[n++] = StationName(station);
            }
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
            Vector3 v = cockpit.transform.InverseTransformDirection(cockpit.rb.velocity);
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
}
