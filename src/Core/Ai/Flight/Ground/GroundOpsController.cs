using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Ground;

internal static class GroundOpsController
{
    public static AirbaseSample ReadAirbase(Airbase a, Action<string> logWarning = null)
    {
        var sample = new AirbaseSample
        {
            Name = a.name,
            Center = a.center != null ? a.center.GlobalPosition().ToVec3() : a.transform.GlobalPosition().ToVec3(),
            Radius = a.GetRadius(),
            Attached = a.AttachedAirbase,
        };
        var runways = new List<RunwaySample>();
        if (a.runways != null)
            foreach (Airbase.Runway r in a.runways)
            {
                if (r == null || r.Start == null || r.End == null) continue;
                runways.Add(new RunwaySample
                {
                    Index = r.index,
                    Start = r.Start.GlobalPosition().ToVec3(),
                    End = r.End.GlobalPosition().ToVec3(),
                    Width = r.GetWidth(),
                    Length = r.Length,
                    Reversable = r.Reversable,
                    Takeoff = r.Takeoff,
                    Landing = r.Landing,
                    Arrestor = r.Arrestor,
                    SkiJump = r.SkiJump,
                    Entries = Poses(r.entryPoints),
                    Exits = Poses(r.exitPoints),
                });
            }
        sample.Runways = runways.ToArray();

        var roads = new List<Vec3[]>();
        RoadPathfinding.RoadNetwork network = a.GetTaxiNetwork();
        if (network != null && network.roads != null)
            foreach (RoadPathfinding.Road road in network.roads)
            {
                if (road == null || road.points == null || road.points.Count < 2) continue;
                var points = new Vec3[road.points.Count];
                for (int i = 0; i < points.Length; i++) points[i] = road.points[i].ToVec3();
                roads.Add(points);
            }
        sample.Roads = roads.ToArray();

        var hangars = new List<HangarSample>();
        if (a.hangars != null)
            for (int i = 0; i < a.hangars.Count; i++)
            {
                Hangar h = a.hangars[i];
                Transform spawn = h != null ? h.GetSpawnTransform() : null;
                if (spawn == null) continue;
                hangars.Add(new HangarSample
                {
                    Index = i,
                    Spawn = new WingPose(spawn.GlobalPosition().ToVec3(), spawn.forward.ToVec3()),
                    Available = h.Available,
                    CarrierDoors = h.waitForOpenBeforeSpawn,
                });
            }
        sample.Hangars = hangars.ToArray();
        sample.ServicePoints = Poses(a.servicePoints);

        var pads = new List<WingPose>();
        if (a.verticalLandingPoints != null)
            foreach (Airbase.VerticalLandingPoint v in a.verticalLandingPoints)
                if (v != null && v.point != null) pads.Add(new WingPose(v.point.GlobalPosition().ToVec3(), v.point.forward.ToVec3()));
        sample.Pads = pads.ToArray();

        string dropped = FieldBounds.Prune(sample);
        if (dropped != null) logWarning?.Invoke("[Ground] " + a.name + ": not part of the field, not used: " + dropped);
        return sample;
    }

    public static bool TryReservePad(Aircraft aircraft, out Airbase airbase, out Airbase.VerticalLandingPoint pad)
    {
        airbase = null;
        pad = null;
        if (aircraft == null || aircraft.NetworkHQ == null) return false;
        var query = new RunwayQuery
        {
            RunwayType = RunwayQueryType.Vertical,
            MinSize = aircraft.maxRadius,
        };
        return aircraft.NetworkHQ.TryGetNearestAirbase(aircraft.transform.position, out airbase, query) &&
               airbase != null && airbase.TryRequestVerticalLanding(aircraft, query, out pad);
    }

    public static bool TryReserveRunway(
        Aircraft aircraft, float minSize, float landingSpeed, bool tailHook,
        out Airbase airbase, out Airbase.Runway.RunwayUsage usage)
    {
        airbase = null;
        usage = default;
        if (aircraft == null || aircraft.NetworkHQ == null) return false;
        var query = new RunwayQuery
        {
            RunwayType = RunwayQueryType.Landing,
            MinSize = minSize,
            LandingSpeed = landingSpeed,
            TailHook = tailHook,
        };
        airbase = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position, query);
        Airbase.Runway.RunwayUsage? result = airbase != null ? airbase.RequestLanding(aircraft, query) : null;
        if (!result.HasValue) return false;
        usage = result.Value;
        return true;
    }

    public static bool IsRunwaySuitable(Airbase.Runway runway, float minSize, float landingSpeed, bool tailHook)
    {
        if (runway == null) return false;
        var query = new RunwayQuery
        {
            RunwayType = RunwayQueryType.Landing,
            MinSize = minSize,
            LandingSpeed = landingSpeed,
            TailHook = tailHook,
        };
        return runway.IsSuitable(query);
    }

    public static void DeregisterPad(Airbase.VerticalLandingPoint pad, Aircraft aircraft)
    {
        if (pad == null || aircraft == null) return;
        Queue<Aircraft> queue = pad.GetLandingQueue();
        if (queue == null) return;
        for (int i = queue.Count; i > 0; i--)
        {
            Aircraft queued = queue.Dequeue();
            if (queued != null && queued != aircraft) queue.Enqueue(queued);
        }
    }

    public static void DeregisterRunway(Airbase airbase, Aircraft aircraft)
    {
        if (airbase == null || aircraft == null || airbase.runways == null) return;
        foreach (Airbase.Runway r in airbase.runways)
            if (r != null) r.DeregisterLanding(aircraft);
    }

    public static float SampleSeverity(Aircraft aircraft, bool baseline, ref float startHitPoints)
    {
        if (aircraft == null) return 0f;
        IList<UnitPart> parts = aircraft.partLookup;
        if (parts == null || parts.Count == 0) parts = aircraft.GetComponentsInChildren<UnitPart>(true);
        int count = parts == null ? 0 : parts.Count;
        float hp = 0f;
        for (int i = 0; i < count; i++)
        {
            UnitPart part = parts[i];
            if (part != null) hp += part.hitPoints;
        }
        if (baseline) startHitPoints = hp;
        return AirframeSeverity.FromParts(count, hp, startHitPoints, 0);
    }

    private static WingPose[] Poses(Transform[] transforms)
    {
        var poses = new List<WingPose>();
        if (transforms != null)
            foreach (Transform t in transforms)
                if (t != null) poses.Add(new WingPose(t.GlobalPosition().ToVec3(), t.forward.ToVec3()));
        return poses.ToArray();
    }
}
