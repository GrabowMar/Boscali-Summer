using System.Collections.Generic;

using HarmonyLib;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class FieldRegistry
    {
        public static float RefreshSeconds = 1f, ObstacleMaxRadarAlt = 3f;

        private sealed class Entry
        {
            public Airbase Airbase;
            public FieldTraffic Traffic;
            public Aircraft Queued;
            public Airbase.Runway Runway;
        }

        private static readonly List<Entry> fields = new List<Entry>();
        private static float sinceRefresh;

        public static FieldTraffic For(Airbase airbase)
        {
            foreach (Entry e in fields)
                if (ReferenceEquals(e.Airbase, airbase)) return e.Traffic;
            AirbaseSample sample = AirbaseAdapter.Read(airbase);
            if (!FieldTraffic.TryPickRunway(sample, out int runway, out bool reverse)) return null;
            var traffic = new FieldTraffic(sample, runway, reverse);
            var entry = new Entry { Airbase = airbase, Traffic = traffic };
            fields.Add(entry);

            Refresh(entry, WingService.Instance);
            WingLog.Logger.LogInfo($"[Ground] {sample.Name}: {traffic.Graph.NodeCount} nodes, {traffic.Graph.EdgeCount} edges, " +
                                  $"{sample.Hangars.Length} hangars, runway {runway}{(reverse ? " reversed" : "")} " +
                                  $"({sample.Runways[runway].Width:0} m wide)");
            return traffic;
        }

        public static void Step(float dt, WingService wing)
        {
            sinceRefresh += dt;
            bool refresh = sinceRefresh >= RefreshSeconds;
            if (refresh) sinceRefresh = 0f;
            for (int i = fields.Count - 1; i >= 0; i--)
            {
                Entry e = fields[i];
                if (e.Airbase == null)
                {
                    fields.RemoveAt(i);
                    continue;
                }
                if (refresh) Refresh(e, wing);
                e.Traffic.Step(dt);
                SyncTakeoffQueue(e, wing);
            }
        }

        private static readonly AccessTools.FieldRef<Airbase.Runway, Queue<Aircraft>> TakeoffQueueField = RunwayRef<Queue<Aircraft>>("takeoffQueue");
        private static readonly AccessTools.FieldRef<Airbase.Runway, List<Airbase.Runway>> CrossingRunwaysField = RunwayRef<List<Airbase.Runway>>("crossingRunways");

        private static AccessTools.FieldRef<Airbase.Runway, T> RunwayRef<T>(string name)
        {
            try { return AccessTools.Field(typeof(Airbase.Runway), name) == null ? null : AccessTools.FieldRefAccess<Airbase.Runway, T>(name); }
            catch { return null; }
        }

        private static bool QueueEmptyFor(Airbase.Runway runway, Aircraft self)
        {
            if (TakeoffQueueField == null || CrossingRunwaysField == null) return false;
            if (!QueueClear(runway, self)) return false;
            if (CrossingRunwaysField(runway) is List<Airbase.Runway> crossing)
                foreach (Airbase.Runway c in crossing)
                    if (c != null && !ReferenceEquals(c, runway) && !QueueClear(c, self)) return false;
            return true;
        }

        private static bool QueueClear(Airbase.Runway runway, Aircraft self)
        {
            if (!(TakeoffQueueField(runway) is Queue<Aircraft> queue) || queue.Count == 0) return true;
            return queue.TryPeek(out Aircraft head) && head == self;
        }

        private static void SyncTakeoffQueue(Entry e, WingService wing)
        {
            Airbase.Runway runway = RunwayOf(e);
            if (runway == null) return;
            if (!e.Traffic.Departures.RunwayLocked)
            {
                Dequeue(e, runway);
                return;
            }
            if (e.Queued != null && !e.Queued.disabled) return;
            e.Queued = null;
            Aircraft a = wing?.GroundAircraftOn(e.Traffic);
            if (a == null || !QueueEmptyFor(runway, a)) return;
            runway.SetUsageDirection(e.Traffic.Reverse);
            runway.QueueTakeoff(a);
            e.Queued = a;
        }

        private static void Dequeue(Entry e, Airbase.Runway runway)
        {
            if (e.Queued == null) return;
            runway.DequeueTakeoff(e.Queued);
            e.Queued = null;
        }

        private static Airbase.Runway RunwayOf(Entry e)
        {
            if (e.Runway != null) return e.Runway;
            if (e.Airbase.runways == null) return null;
            foreach (Airbase.Runway r in e.Airbase.runways)
                if (r != null && r.index == e.Traffic.Runway.Index) return e.Runway = r;
            return null;
        }

        public static bool LockedAgainst(Airbase.Runway runway, Aircraft querier)
        {
            if (runway == null || runway.airbase == null) return false;
            foreach (Entry e in fields)
                if (ReferenceEquals(e.Airbase, runway.airbase) && e.Traffic.Departures.RunwayLocked && e.Traffic.Runway.Index == runway.index)
                    return WingService.Instance == null || !WingService.Instance.IsMember(querier);
            return false;
        }

        public static void LogStates()
        {
            foreach (Entry e in fields) WingLog.Logger.LogInfo($"[Ground] state {e.Traffic.Field.Name}: {e.Traffic.Describe()}");
        }

        public static List<AirbaseSample> Samples()
        {
            var samples = new List<AirbaseSample>();
            foreach (Entry e in fields) samples.Add(e.Traffic.Field);
            return samples;
        }

        public static void Clear()
        {
            foreach (Entry e in fields)
                if (e.Airbase != null)
                {
                    Airbase.Runway runway = RunwayOf(e);
                    if (runway != null) Dequeue(e, runway);
                }
            fields.Clear();
        }

        private static void Refresh(Entry e, WingService wing)
        {
            FieldTraffic t = e.Traffic;
            t.Obstacles.Clear();
            float radius = t.Field.Radius > 0f ? t.Field.Radius : 3000f;
            foreach (Aircraft a in UnitRegistry.allAircraft)
            {
                if (a == null || a.disabled || a.radarAlt > ObstacleMaxRadarAlt || (wing != null && wing.IsMember(a))) continue;
                Vec3 p = a.GlobalPosition().ToVec3();
                if ((p - t.Field.Center).Horizontal.Length <= radius) t.Obstacles.Add(p);
            }
            t.Vehicles.Clear();
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is GroundVehicle) || u.disabled) continue;
                Vec3 p = u.GlobalPosition().ToVec3();
                if ((p - t.Field.Center).Horizontal.Length <= radius) t.Vehicles.Add(p);
            }
            bool landing = false;
            if (e.Airbase.runways != null)
                foreach (Airbase.Runway r in e.Airbase.runways)
                    if (r != null && r.index == t.Runway.Index && r.LandingsInProgress()) landing = true;
            t.Departures.NativeLandingPending = landing;
        }
    }
}
