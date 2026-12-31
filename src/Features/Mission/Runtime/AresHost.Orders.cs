using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// Waypoints from the game master. Vehicles and ships get the game's own move orders; aircraft are steered through their combat AI
// (AresAircraftOrderPatches), so they still dodge missiles and still go home when fuel runs low.
internal sealed partial class AresHost
{
    private const float LoiterRadius = 2500f, PlaneArrives = 1500f, HeloArrives = 300f, ShipArrives = 400f, VehicleArrives = 50f;

    internal sealed class Leg
    {
        public GlobalPosition At;
        public Unit Target;       // null = a place; otherwise At follows this unit
        public Vector3 Offset;
        public bool Attack;
    }

    private sealed class Tasking
    {
        public readonly AresRoute<Leg> Route = new AresRoute<Leg>();
        public float Height;            // metres above the ground an aircraft flies the route at
        public GlobalPosition? Sent;    // where a vehicle or ship was last told to go
    }

    // Static: the AI patches ask for every aircraft in every physics step.
    private static readonly Dictionary<Unit, Tasking> taskings = new Dictionary<Unit, Tasking>();
    private readonly List<Unit> ordered = new List<Unit>();
    private float nextOrderTick;

    internal static AresRoute<Leg> RouteOf(Unit unit) => unit != null && taskings.TryGetValue(unit, out Tasking task) ? task.Route : null;

    internal static bool Hostile(Unit unit, Unit other) =>
        unit != null && other != null && unit.NetworkHQ != null && other.NetworkHQ != null && unit.NetworkHQ != other.NetworkHQ;

    private static bool Hovers(Aircraft aircraft) => aircraft.autopilot is AutopilotHelo || aircraft.autopilot is AutopilotTiltwing;

    private static string CannotOrder(Unit unit)
    {
        if (Flown(unit)) return "a player flies that aircraft";
        if (!(unit is Aircraft) && !(unit is ICommandable)) return "buildings take no orders";
        return UnitControlState.GetPossessorName(unit.persistentID).Length > 0 ? "a player controls that unit" : null;
    }

    // Go there, attack an enemy or follow a friend. "queue" keeps the waypoints it has, "cycle" also makes the route repeat.
    public string Order(List<Unit> units, GlobalPosition at, Unit target, bool queue, bool cycle)
    {
        if (!Host(out string refusal)) return Say(refusal);
        Ground(at, out bool water);
        string problem = null;
        ordered.Clear();
        foreach (Unit unit in units)
        {
            if (unit == null || unit.disabled || unit == target) continue;
            string why = CannotOrder(unit);
            if (why == null && target == null && unit is Ship && !water) why = "ships need open water";
            if (why == null && target == null && unit is GroundVehicle && water) why = "ground units need land";
            if (why == null) ordered.Add(unit);
            else problem = why;
        }
        if (ordered.Count == 0) return Say("No order given" + (problem != null ? ": " + problem : "") + ".");

        if (target != null) at = target.GlobalPosition();
        Vector3 way = at - Centre(ordered).ToGlobalPosition();
        float heading = AresMath.HeadingFromDrag(way.x, way.z, 0f);
        var count = new int[5];
        var index = new int[5];
        foreach (Unit unit in ordered) count[(int)KindOf(unit)]++;
        int attacks = 0;
        foreach (Unit unit in ordered)
        {
            AresKind kind = KindOf(unit);
            bool attack = Hostile(unit, target);
            if (attack) attacks++;
            float spacing = AresMath.Spacing(kind);
            AresMath.Slot(index[(int)kind]++, count[(int)kind], spacing, out float right, out float forward);
            AresMath.Rotate(right, target != null ? forward - 2f * spacing : forward, heading, out float x, out float z);
            Vector3 offset = attack ? Vector3.zero : new Vector3(x, 0f, z);
            Give(unit, new Leg { At = at + offset, Target = target, Offset = offset, Attack = attack }, queue, cycle);
        }
        string what = target == null ? cycle ? "PATROL" : queue ? "WAYPOINT ADDED" : "MOVING"
            : (attacks > 0 ? "ATTACKING " : "FOLLOWING ") + NameOf(target).ToUpperInvariant();
        return Say(what + " · " + ordered.Count + (ordered.Count == 1 ? " unit" : " units") + (problem != null ? " · " + problem : ""));
    }

    private static void Give(Unit unit, Leg leg, bool queue, bool cycle)
    {
        bool known = taskings.TryGetValue(unit, out Tasking task);
        bool underWay = known && queue && !task.Route.Done;
        if (!known)
        {
            taskings[unit] = task = new Tasking();
            UnitControlState.Commanded.Add(unit.persistentID);
            // A patrol of one point runs between it and where the unit stands now.
            if (cycle) task.Route.Add(new Leg { At = unit.GlobalPosition() }, true, true);
        }
        task.Route.Add(leg, queue, cycle);
        if (underWay) return;
        task.Sent = null;
        if (!(unit is Aircraft aircraft)) return;
        task.Height = Mathf.Max(Agl(aircraft), Hovers(aircraft) ? 40f : 200f);
        if (AresCheats.TimeStop || !Airborne(aircraft) || aircraft.pilots == null || aircraft.pilots.Length == 0) return;
        MissionUnitOps.WakeAi(aircraft);
        Rethink(aircraft);
    }

    // The combat AI looks for targets every five seconds; an order should not wait for that.
    private static void Rethink(Aircraft aircraft)
    {
        PilotBaseState state = aircraft.pilots[0] != null ? aircraft.pilots[0].currentState : null;
        if (state is AIPilotCombatModes plane) plane.AssessHQTargets();
        else if (state is AIHeloCombatState helo) helo.AssessHQTargets();
    }

    // Vehicles and ships stop and stay; aircraft circle or hover where they are.
    public string Halt(List<Unit> units) => Each(units, "HOLDING", unit =>
    {
        string why = CannotOrder(unit);
        if (why != null) return why;
        Give(unit, new Leg { At = unit.GlobalPosition() }, false, false);
        Advance(unit, taskings[unit]);
        return null;
    });

    // Back to its own AI.
    public string Release(List<Unit> units) => Each(units, "RELEASED", unit =>
    {
        if (!taskings.ContainsKey(unit)) return "no orders to cancel";
        Forget(unit);
        if (frozen.TryGetValue(unit, out Frozen state)) state.Held = false;
        else Stay(unit, false);
        return null;
    });

    internal static float RouteHeight(Unit unit) => unit is Aircraft && taskings.TryGetValue(unit, out Tasking task) ? task.Height : 0f;

    internal static void SetRouteHeight(Unit unit, float height)
    {
        if (unit is Aircraft && taskings.TryGetValue(unit, out Tasking task)) task.Height = Mathf.Clamp(height, FloorPlane, 12000f);
    }

    private static void Forget(Unit unit)
    {
        taskings.Remove(unit);
        UnitControlState.Commanded.Remove(unit.persistentID);
    }

    private static void ForgetOrders()
    {
        taskings.Clear();
        UnitControlState.Commanded.Clear();
    }

    // After a move the old path no longer starts where the unit stands.
    private static void Resend(Unit unit)
    {
        if (taskings.TryGetValue(unit, out Tasking task)) task.Sent = null;
    }

    private static void Stay(Unit unit, bool on)
    {
        if (unit is GroundVehicle vehicle) vehicle.SetHoldPosition(on);
        else if (unit is Ship ship)
        {
            if (on) ship.UnitCommand.SetDestination(ship.GlobalPosition(), playerCommand: true);
            ship.SetHoldPosition(on);
        }
    }

    private static void Advance(Unit unit, Tasking task)
    {
        task.Sent = null;
        if (!task.Route.Advance()) Stay(unit, true);
        else if (unit is Aircraft aircraft && Airborne(aircraft)) Rethink(aircraft);
    }

    private void TickOrders()
    {
        // Orders given while time stands still wait until it runs again.
        if (taskings.Count == 0 || AresCheats.TimeStop || Time.time < nextOrderTick) return;
        nextOrderTick = Time.time + 0.5f;
        ordered.Clear();
        ordered.AddRange(taskings.Keys);
        foreach (Unit unit in ordered)
        {
            if (unit == null || unit.disabled || CannotOrder(unit) != null) Forget(unit);
            else Drive(unit, taskings[unit]);
        }
    }

    private static void Drive(Unit unit, Tasking task)
    {
        if (task.Route.Done) return;
        Leg leg = task.Route.Current;
        if (leg.Target != null && !leg.Target.disabled) leg.At = leg.Target.GlobalPosition() + leg.Offset;
        else if (!ReferenceEquals(leg.Target, null))
        {
            Advance(unit, task);
            return;
        }
        Vector3 way = leg.At - unit.GlobalPosition();
        way.y = 0f;
        float left = way.magnitude;
        if (unit is Aircraft aircraft)
        {
            if (leg.Target == null && left < (Hovers(aircraft) ? HeloArrives : PlaneArrives)) Advance(unit, task);
            return;
        }

        var vehicle = unit as GroundVehicle;
        float reach = leg.Attack ? Mathf.Clamp(unit.GetMaxRange() * 0.6f, 300f, 8000f) : unit is Ship ? ShipArrives : VehicleArrives;
        // A vehicle is sent to the nearest dry ground, which need not be the point itself.
        if (left < reach || (vehicle != null && task.Sent.HasValue && FastMath.InRange(vehicle.GlobalPosition(), vehicle.destination, VehicleArrives)))
        {
            if (leg.Target == null) Advance(unit, task);
            else if (task.Sent.HasValue)
            {
                Stay(unit, true);
                task.Sent = null;
            }
            return;
        }
        if (task.Sent.HasValue && FastMath.InRange(task.Sent.Value, leg.At, Mathf.Max(60f, left * 0.1f))) return;
        // The game drops an order given on a bridge without a word.
        if (vehicle != null && vehicle.pathfinder != null && vehicle.pathfinder.IsOnBridge()) return;
        Stay(unit, false);
        ((ICommandable)unit).UnitCommand.SetDestination(leg.At, playerCommand: true);
        task.Sent = leg.At;
    }

    // On its way an aircraft obeys: no targets of its own and no cargo drops until it arrives.
    internal static bool EnRoute(Aircraft aircraft) =>
        taskings.Count > 0 && aircraft != null && taskings.TryGetValue(aircraft, out Tasking task) && !task.Route.Done && !task.Route.Current.Attack;

    // Where an aircraft with nothing to shoot at should fly: along its route, then round the last point of it.
    internal static bool Steer(Aircraft aircraft, bool plane, out GlobalPosition to, out float height)
    {
        to = default;
        height = 0f;
        if (taskings.Count == 0 || aircraft == null || !taskings.TryGetValue(aircraft, out Tasking task)) return false;
        Leg leg = task.Route.Current;
        height = task.Height;
        GlobalPosition at = aircraft.GlobalPosition();
        to = plane && (task.Route.Done || leg.Target != null)
            ? ScenarioOrders.OnCircle(at, leg.At.x, leg.At.z, LoiterRadius)
            : new GlobalPosition(leg.At.x, at.y, leg.At.z);
        return true;
    }

    // The enemy this aircraft was told to attack, with the best weapon it still has; none left = fly there and circle.
    internal static void ForceTarget(Unit searcher, List<WeaponStation> stations, ref CombatAI.TargetSearchResults result)
    {
        if (taskings.Count == 0 || searcher == null || !taskings.TryGetValue(searcher, out Tasking task) || task.Route.Done) return;
        Leg leg = task.Route.Current;
        if (!leg.Attack || leg.Target == null || leg.Target.disabled || searcher.NetworkHQ == null) return;
        MissionUnitOps.FeedTracking(searcher.NetworkHQ, leg.Target);
        WeaponStation best = MissionUnitOps.BestStation(searcher, stations, searcher.NetworkHQ.GetTrackingData(leg.Target.persistentID), out float opportunity);
        result = best != null
            ? new CombatAI.TargetSearchResults(leg.Target, best, Mathf.Max(opportunity, 1f), result.outOfAmmo, false)
            : new CombatAI.TargetSearchResults(null, null, 0f, result.outOfAmmo, false);
    }
}
