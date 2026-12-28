using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// The wing's ground traffic per airbase: refreshes parked aircraft and vehicles as obstacles, and locks the runway against
/// other aircraft while wingmen line up and take off.
/// </summary>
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
        AirbaseSample sample = GroundOpsController.ReadAirbase(airbase, msg => WingLog.Logger?.LogWarning(msg));
        if (!FieldTraffic.TryPickRunway(sample, out int runway, out bool reverse)) return null;
        var traffic = new FieldTraffic(sample, runway, reverse);
        var entry = new Entry { Airbase = airbase, Traffic = traffic };
        fields.Add(entry);

        Refresh(entry, WingService.Instance);
        WingLog.Logger?.LogInfo($"[Ground] {sample.Name}: {traffic.Graph.NodeCount} nodes, {traffic.Graph.EdgeCount} edges, " +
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

    private static bool QueueEmptyFor(Airbase.Runway runway, Aircraft self)
    {
        if (!QueueClear(runway, self)) return false;
        if (runway.crossingRunways is List<Airbase.Runway> crossing)
            foreach (Airbase.Runway c in crossing)
                if (c != null && !ReferenceEquals(c, runway) && !QueueClear(c, self)) return false;
        return true;
    }

    private static bool QueueClear(Airbase.Runway runway, Aircraft self)
    {
        if (!(runway.takeoffQueue is Queue<Aircraft> queue) || queue.Count == 0) return true;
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

    public static void ReleaseRunways()
    {
        foreach (Entry e in fields)
            if (e.Airbase != null)
            {
                Airbase.Runway runway = RunwayOf(e);
                if (runway != null) Dequeue(e, runway);
            }
        sinceRefresh = RefreshSeconds;
    }

    public static void Clear()
    {
        ReleaseRunways();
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

internal sealed class HangarCancellation : MonoBehaviour
{
    private Hangar source;
    private GameObject before;
    private WingLedger.Charge charge;

    internal static Aircraft Delivery(Hangar hangar, GameObject previous)
    {
        if (hangar == null) return null;
        GameObject current = hangar.spawnedObject;
        return current != null && !ReferenceEquals(current, previous) ? current.GetComponent<Aircraft>() : null;
    }

    internal static void Watch(Hangar source, GameObject before, WingLedger.Charge charge)
    {
        if (source == null) return;
        var watch = source.gameObject.AddComponent<HangarCancellation>();
        watch.source = source;
        watch.before = before;
        watch.charge = charge;
    }

    private void Update()
    {
        if (source != null && charge.Hq != null && GameAccess.IsServer())
        {
            Aircraft delivery = Delivery(source, before);
            if (delivery != null) WingLedger.LateDelivery(charge, delivery);
            else if (!source.Available && source.IsFunctional()) return;
        }
        Destroy(this);
    }

    private void OnDestroy() => WingLedger.HangarClosed(charge);
}

internal static class NativeLandingBridge
{
    public static string Mode(Pilot p) =>
        p != null && p.currentState is AIPilotLandingState s ? s.landingMode.ToString() : "";

    public static bool Begin(WingMember m)
    {
        Pilot p = m.Pilot;
        PilotBaseState landing;
        if (p.pilotType == Pilot.PilotType.Plane) landing = p.AILandingState ?? (p.AILandingState = new AIPilotLandingState());
        else if (p.pilotType == Pilot.PilotType.Helo || p.pilotType == Pilot.PilotType.Tiltwing)
            landing = p.AIHeloLandingState ?? (p.AIHeloLandingState = new AIHeloLandingState());
        else return false;
        p.SwitchState(landing);
        return ReferenceEquals(p.currentState, landing);
    }

    public static bool Landing(Pilot p) =>
        p != null && p.currentState != null &&
        (ReferenceEquals(p.currentState, p.AILandingState) || ReferenceEquals(p.currentState, p.AIHeloLandingState));

    public static void TakeBack(WingMember m) => m.Pilot.SwitchState(m.State);

    public static Airbase Field(Pilot p)
    {
        if (p == null) return null;
        if (p.AILandingState != null && ReferenceEquals(p.currentState, p.AILandingState))
            return p.AILandingState.airbase;
        if (p.AIHeloLandingState != null && ReferenceEquals(p.currentState, p.AIHeloLandingState)) return p.AIHeloLandingState.nearestAirbase;
        return null;
    }

    public static void LeavePad(Pilot p, Aircraft a)
    {
        Airbase.VerticalLandingPoint pad = p != null && p.AIHeloLandingState != null ? p.AIHeloLandingState.landingPoint : null;
        Queue<Aircraft> queue = pad?.GetLandingQueue();
        if (queue == null) return;
        for (int i = queue.Count; i > 0; i--)
        {
            Aircraft x = queue.Dequeue();
            if (!ReferenceEquals(x, a)) queue.Enqueue(x);
        }
    }

    public static void Deregister(Airbase airbase, Aircraft a)
    {
        if (airbase == null || airbase.runways == null) return;
        foreach (Airbase.Runway r in airbase.runways)
            if (r != null) r.DeregisterLanding(a);
    }
}

/// <summary>
/// Teleports a stuck or parked wingman with all its separate parts to a given ground position, seats it on the real surface
/// and zeroes velocities so it takes no impact damage.
/// </summary>
internal static class SafeRelocate
{
    public static float SurfaceProbeHeight = 20f;

    private static readonly List<Rigidbody> bodies = new List<Rigidbody>();
    private static readonly List<GameObject> objects = new List<GameObject>();
    private static readonly RaycastHit[] surfaceHits = new RaycastHit[32];
    private static readonly float[] surfaceYs = new float[32];

    public static void Move(Aircraft a, WingPose to)
    {
        Transform root = a.transform;
        Vector3 target = to.Pos.ToLocal();
        int hitCount = Physics.RaycastNonAlloc(target + Vector3.up * SurfaceProbeHeight, Vector3.down, surfaceHits, 2f * SurfaceProbeHeight);
        int n = 0;
        for (int i = 0; i < hitCount; i++)
        {
            Collider col = surfaceHits[i].collider;
            if (col != null && AircraftParts.OwnerOf(col) != a) surfaceYs[n++] = surfaceHits[i].point.y;
        }
        float graphY = target.y;
        target.y = SurfacePick.Closest(target.y, surfaceYs, n, SurfaceProbeHeight);
        float surfaceY = target.y;
        target += Vector3.up * (a.definition != null ? a.definition.spawnOffset.y : 0f);
        Vector3 fwd = to.Fwd.Horizontal.SqrLength > 1e-4f ? to.Fwd.Horizontal.Normalized.ToUnity() : root.forward;
        Quaternion rest = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(a.definition != null ? a.definition.restRotation : Vector3.zero);

        Transform attitude = a.cockpit != null && a.cockpit.xform != null ? a.cockpit.xform : root;
        Quaternion turn = rest * Quaternion.Inverse(attitude.rotation);
        Vector3 origin = root.position;

        bodies.Clear();
        objects.Clear();
        objects.Add(a.gameObject);
        foreach (Rigidbody rb in a.GetComponentsInChildren<Rigidbody>()) bodies.Add(rb);
        if (a.partLookup != null)
            foreach (UnitPart part in a.partLookup)
            {
                if (part == null || part.IsDetached()) continue;
                if (part.rb != null && !bodies.Contains(part.rb)) bodies.Add(part.rb);
                if (!part.transform.IsChildOf(root)) objects.Add(part.gameObject);
            }
        WingLog.Verbose($"[Ground] relocating {(a.definition != null ? a.definition.unitName : null)}: {bodies.Count} bodies, {objects.Count - 1} parts apart from it, " +
                              $"from {origin} to {target} (graph y {graphY:0.00}, surface y {surfaceY:0.00} of {n} hits, offset " +
                              $"{(a.definition != null ? a.definition.spawnOffset.y : 0f):0.00})");
        foreach (Rigidbody rb in bodies)
        {
            Vector3 p = target + turn * (rb.position - origin);
            Quaternion r = turn * rb.rotation;
            rb.position = p;
            rb.rotation = r;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            if (!rb.transform.IsChildOf(root)) rb.transform.SetPositionAndRotation(p, r);
        }
        root.SetPositionAndRotation(target, rest);
        a.velocityPrev = Vector3.zero;
        if (a.pilots != null)
            foreach (Pilot pilot in a.pilots)
                if (pilot != null) pilot.velocityPrev = Vector3.zero;
        foreach (GameObject o in objects)
        {
            foreach (ImpactDetector d in o.GetComponentsInChildren<ImpactDetector>(true)) d.velocityPrev = Vector3.zero;
            foreach (FuelTank f in o.GetComponentsInChildren<FuelTank>(true)) f.velocityPrev = Vector3.zero;
        }
        WingLog.Logger?.LogInfo($"[Ground] moved {a.definition.unitName} to ({to.Pos.X:0}, {to.Pos.Z:0}) heading {Vec3.HeadingDeg(to.Fwd):0} (stuck, or towed round at its stand)");
        if (WingManager.Instance != null) WingManager.Instance.StartCoroutine(Watch(a, target));
    }

    private static IEnumerator Watch(Aircraft a, Vector3 target)
    {
        int frame = 0;
        foreach (int at in new[] { 1, 2, 5, 15, 60 })
        {
            while (frame < at)
            {
                yield return new WaitForFixedUpdate();
                frame++;
            }
            if (a == null) yield break;
            Rigidbody rb = a.rb;
            WingLog.Verbose($"[Ground] after relocation +{frame} frames: {(a.transform.position - target).magnitude:0.0} m from where it was put, " +
                                  $"v {(rb != null ? rb.linearVelocity.magnitude : 0f):0.0} m/s, w {(rb != null ? rb.angularVelocity.magnitude : 0f):0.00} rad/s, " +
                                  $"pitch {-a.transform.eulerAngles.x:0.0}, radar {a.radarAlt:0.0}, disabled {a.disabled}");
            if (a.disabled) yield break;
        }
    }
}
