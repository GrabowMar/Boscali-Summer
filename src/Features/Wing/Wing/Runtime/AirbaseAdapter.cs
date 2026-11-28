using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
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
    internal static class AirbaseAdapter
    {
        private static readonly FieldInfo ServicePointsField = AccessTools.Field(typeof(Airbase), "servicePoints");
        private static readonly FieldInfo CarrierDoorsField = AccessTools.Field(typeof(Hangar), "waitForOpenBeforeSpawn");

        public static AirbaseSample Read(Airbase a)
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
                        Reversable = r.Reversable, Takeoff = r.Takeoff, Landing = r.Landing, Arrestor = r.Arrestor, SkiJump = r.SkiJump,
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
                        CarrierDoors = CarrierDoorsField != null && CarrierDoorsField.GetValue(h) is bool doors && doors,
                    });
                }
            sample.Hangars = hangars.ToArray();
            sample.ServicePoints = Poses(ServicePointsField?.GetValue(a) as Transform[]);

            var pads = new List<WingPose>();
            if (a.verticalLandingPoints != null)
                foreach (Airbase.VerticalLandingPoint v in a.verticalLandingPoints)
                    if (v != null && v.point != null) pads.Add(new WingPose(v.point.GlobalPosition().ToVec3(), v.point.forward.ToVec3()));
            sample.Pads = pads.ToArray();

            string dropped = FieldBounds.Prune(sample);
            if (dropped != null) WingLog.Logger.LogWarning("[Ground] " + a.name + ": not part of the field, not used: " + dropped);
            return sample;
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
}
