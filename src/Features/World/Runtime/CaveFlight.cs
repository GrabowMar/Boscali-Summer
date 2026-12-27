using System.Runtime.CompilerServices;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>Hands for helicopters the computer flies on a map with caves: from a way in that is in sight, through the caves, and over their windows.
/// Everywhere else the game's own autopilot flies.</summary>
internal static class CaveFlight
{
    private const float Every = .2f, Sight = 3000f, MaxSink = 9f, MaxClimb = 7f;

    private sealed class Way
    {
        public float next = float.NegativeInfinity, pace;
        public bool ours;
        public CaveLeg leg;
        public Vec3 aim;
    }

    private static readonly ConditionalWeakTable<Autopilot, Way> ways = new ConditionalWeakTable<Autopilot, Way>();
    private static MapManifest known;
    private static CaveRoutes routes;
    private static TerrainField field;

    /// <summary>The loaded map's routes, or null.</summary>
    internal static CaveRoutes Routes()
    {
        MapEntry map = MapCatalog.Loaded();
        if (map?.Field == null) return null;
        if (!ReferenceEquals(known, map.Manifest))
        {
            known = map.Manifest;
            routes = CaveRoutes.From(known.caves);
        }
        field = map.Field;
        return routes;
    }

    internal static float Ground(Vec3 p) => field != null ? field.Height(p.X, p.Z) : 0f;

    /// <summary>Flies the helicopter this step if the caves call for it; else may move the game's destination to the way in.</summary>
    internal static bool Fly(AutopilotHelo pilot, ref GlobalPosition destination, float altitude)
    {
        if (pilot == null) return false;
        Aircraft a = pilot.aircraft;
        if (a == null || a.disabled) return false;
        Way way = ways.GetOrCreateValue(pilot);
        Vec3 at = a.GlobalPosition().ToVec3();
        float now = Time.timeSinceLevelLoad;
        if (now >= way.next || now < way.next - 1f)
        {
            way.next = now + Every;
            way.leg = CaveLeg.Free;
            CaveRoutes caves = Routes();
            bool had = way.ours;
            way.ours = false;
            if (caves != null)
            {
                Vec3 goal = destination.ToVec3();
                float reach = Mathf.Clamp(a.speed * 3.5f, 60f, 160f);
                way.leg = caves.Next(at, Ground(at), goal, Ground(goal), altitude, reach, out way.aim, out way.pace);
                way.ours = way.leg == CaveLeg.Follow || way.leg == CaveLeg.ToGate && (way.aim - at).Horizontal.Length < Sight &&
                    !Physics.Linecast(a.transform.position, way.aim.ToLocal(), PhysicsLayers.StaticsMask);
            }
            if (had && !way.ours)   // the game's autopilot smooths its waypoint: let it start from here, not from where it left off
            {
                Vector3 velocity = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
                pilot.smoothedWaypoint = (at + velocity.ToVec3() * 7f).ToUnity();
                pilot.waypointSmoothingVel = Vector3.zero;
                pilot.lastWaypointTime = float.NegativeInfinity;
            }
        }
        if (way.ours)
        {
            if (a.rb == null || pilot.controlInputs == null || pilot.hoverController == null) return false;
            Steer(pilot, way.aim - at, way.pace);
            return true;
        }
        if (way.leg == CaveLeg.ToGate) destination = way.aim.ToGlobal();
        return false;
    }

    /// <summary>The game's own hover law (Autopilot.Hover), with a speed to keep and the height taken along the way.</summary>
    private static void Steer(AutopilotHelo pilot, Vec3 off, float pace)
    {
        Aircraft a = pilot.aircraft;
        ControlInputs stick = pilot.controlInputs;
        Vector3 v = a.rb.linearVelocity, flat = new Vector3(off.X, 0f, off.Z), level = new Vector3(v.x, 0f, v.z);
        float far = flat.magnitude;
        Vector3 want = far > .5f ? flat / far * Mathf.Min(pace, far) : Vector3.zero;
        float sink = Mathf.Min(MaxSink, 3f + .4f * level.magnitude);   // faster, and the rotor sinks in its own downwash (RotorShaft.VRSThreshold)
        float climb = Mathf.Clamp(off.Y * Mathf.Max(level.magnitude, 8f) / Mathf.Max(far, 20f), -sink, MaxClimb);
        float lean = CaveRoutes.Tilt(v.magnitude) * (1f - .7f * Mathf.Clamp01((climb - v.y) / 6f));   // height first: at 2 km a heavy one has no thrust left to climb with when it leans
        Vector3 up = Vector3.up + Vector3.ClampMagnitude((want - level) * .1f, lean);
        Vector3 nose = level.magnitude > 8f ? level : a.transform.forward;   // slow, it flies sideways: a light one that turns fast while it leans falls over
        var error = new Vector3(TargetCalc.GetAngleOnAxis(a.transform.up, up, a.transform.right),
            -.25f * Mathf.Clamp(TargetCalc.GetAngleOnAxis(nose, a.transform.forward, a.transform.up), -20f, 20f),
            TargetCalc.GetAngleOnAxis(up, a.transform.up, a.transform.forward));
        stick.throttle = Mathf.Clamp01(pilot.hoverController.hoverThrottle + Mathf.Clamp((climb - v.y) * .25f, -1f, 1f));
        stick.brake = 0f;
        pilot.hoverController.ApplyInputs(stick, error, a.rb.transform.InverseTransformDirection(a.rb.angularVelocity));
        stick.pitch *= 2f;
        stick.roll *= 2f;
        stick.yaw *= 2f;
        if (pilot.compoundHelo) stick.customAxis1 = .5f;
        a.FilterInputs();
    }
}
