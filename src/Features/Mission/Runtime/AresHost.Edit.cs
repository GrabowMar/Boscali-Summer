using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// What the live editor does to the units it has selected.
internal sealed partial class AresHost
{
    private const float FloorPlane = 60f;

    private readonly struct Copied
    {
        public readonly UnitDefinition Definition;
        public readonly Vector3 Offset;
        public readonly float Heading, Height, Skill;
        public readonly bool Parked;
        public readonly NuclearOption.SavedMission.Loadout Loadout;
        public readonly FactionHQ Side;

        public Copied(Unit unit, Vector3 centre)
        {
            Definition = unit.definition;
            Offset = unit.transform.position - centre;
            Offset.y = 0f;
            Heading = unit.transform.eulerAngles.y;
            Height = Airborne(unit) ? Agl(unit) : 0f;
            Skill = SkillOf(unit);
            Parked = unit is Aircraft && !Airborne(unit);
            Loadout = unit is Aircraft aircraft ? aircraft.Networkloadout : null;
            Side = unit.NetworkHQ;
        }
    }

    private readonly List<Copied> copies = new List<Copied>();

    // One move or delete, so Undo can take it back. "Batches" is how many placements came before it.
    private sealed class Edit
    {
        public int Batches;
        public readonly List<(Unit Unit, GlobalPosition At, float Yaw, float RouteHeight)> Moved = new List<(Unit, GlobalPosition, float, float)>();
        public readonly List<(Unit Unit, GlobalPosition At, Copied Was)> Deleted = new List<(Unit, GlobalPosition, Copied)>();
    }

    private readonly List<Edit> edits = new List<Edit>();

    internal bool CanUndo => Spawned > 0 || edits.Count > 0;

    private void Keep(Edit edit)
    {
        if (edit.Moved.Count + edit.Deleted.Count == 0) return;
        edit.Batches = batches.Count;
        edits.Add(edit);
        if (edits.Count > MaxBatches) edits.RemoveAt(0);
    }

    private int Revert(Edit edit, ref string problem)
    {
        int done = 0;
        for (int i = 0; i < edit.Moved.Count; i++)
        {
            (Unit unit, GlobalPosition at, float yaw, float routeHeight) = edit.Moved[i];
            if (unit == null || unit.disabled) continue;
            Vector3 to = at.ToLocalPosition();
            float lift = Airborne(unit) ? to.y - GroundY(to) - Agl(unit) : 0f;
            string why = Put(ref unit, to, Mathf.DeltaAngle(unit.transform.eulerAngles.y, yaw), lift);
            if (why != null) { problem = why; continue; }
            if (routeHeight > 0f) SetRouteHeight(unit, routeHeight);
            done++;
        }
        var made = new List<Unit>(1);
        foreach ((Unit unit, GlobalPosition at, Copied was) in edit.Deleted.ToArray())
        {
            made.Clear();
            problem = SpawnOne(NetworkSceneSingleton<Spawner>.i, was.Definition, at, was.Heading, was.Side, made, was) ?? problem;
            if (made.Count == 0) continue;
            Replace(unit, made[0]);
            TrackForLocal(made[0]);
            done++;
        }
        return done;
    }

    // A unit that was put up again takes the place of the old one in the history.
    private void Replace(Unit old, Unit now)
    {
        foreach (List<Unit> batch in batches)
        {
            int at = batch.IndexOf(old);
            if (at >= 0) batch[at] = now;
        }
        foreach (Edit edit in edits)
            for (int i = 0; i < edit.Moved.Count; i++)
                if (ReferenceEquals(edit.Moved[i].Unit, old)) edit.Moved[i] = (now, edit.Moved[i].At, edit.Moved[i].Yaw, edit.Moved[i].RouteHeight);
    }

    // The units of the last placement, so the editor can select them.
    internal List<Unit> LastPlaced => batches.Count > 0 ? batches[batches.Count - 1] : null;

    internal static AresKind KindOf(Unit unit) => unit switch
    {
        Aircraft _ => AresKind.Air,
        Ship _ => AresKind.Naval,
        Building _ => AresKind.Structure,
        _ => AresKind.Ground,
    };

    internal static string NameOf(Unit unit)
    {
        if (unit is Aircraft aircraft && aircraft.Player != null && unit.definition != null) return aircraft.Player.GetDisplayName(PlayerNameContext.Other) + " · " + unit.definition.unitName;
        return unit.definition != null && !string.IsNullOrEmpty(unit.definition.unitName) ? unit.definition.unitName : unit.unitName ?? "?";
    }

    internal static Vector3 Centre(List<Unit> units)
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        foreach (Unit unit in units)
            if (unit != null) { sum += unit.transform.position; n++; }
        return n > 0 ? sum / n : sum;
    }

    internal static bool Airborne(Unit unit) => unit is Aircraft aircraft && aircraft.radarAlt > 3f;
    internal static float Agl(Unit unit) => unit.transform.position.y - GroundY(unit.transform.position);

    internal static float Health01(Unit unit)
    {
        if (unit == null || unit.disabled) return 0f;
        if (unit.partLookup != null && unit.partLookup.Count > 0)
        {
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < unit.partLookup.Count; i++)
            {
                UnitPart part = unit.partLookup[i];
                if (part == null) continue;
                sum += Mathf.Clamp01(part.hitPoints / 100f);
                n++;
            }
            if (n > 0) return sum / n;
        }
        return unit.disabled ? 0f : 1f;
    }

    internal static float Fuel01(Unit unit) => unit is Aircraft ac && ac != null ? Mathf.Clamp01(ac.GetFuelLevel()) : -1f;

    internal static bool CanCaptureAndFly(Unit unit) =>
        unit is Aircraft ac && ac != null && !ac.disabled && ac.Player == null && ac.LocalSim &&
        !ac.HasEjected() && ac.pilots != null && ac.pilots.Length > 0 && ac.pilots[0] != null && !ac.pilots[0].dead &&
        GameManager.GetLocalHQ(out FactionHQ hq) && hq != null && ac.NetworkHQ != hq;

    public bool CaptureForLocal(Unit unit)
    {
        if (!Host(out _)) return false;
        if (unit == null || unit.disabled || Flown(unit)) return false;
        if (!GameManager.GetLocalHQ(out FactionHQ hq) || hq == null) return false;
        if (unit.NetworkHQ == hq) return true;
        unit.NetworkHQ = hq;
        if (unit.TryGetComponent(out VehicleDepot depot)) depot.ChangeFactionHq(hq);
        TrackForLocal(unit);
        return true;
    }

    public string ToggleInvulnerable(List<Unit> units)
    {
        if (!Host(out string refusal)) return Say(refusal);
        bool turnOn = false;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit != null && !unit.disabled && !AresCheats.IsInvulnerable(unit)) { turnOn = true; break; }
        }
        return Each(units, turnOn ? "INVULN ON FOR" : "INVULN OFF FOR", unit =>
        {
            AresCheats.SetInvulnerable(unit, turnOn);
            if (turnOn) RepairUnit(unit);
            return null;
        });
    }

    public string FullRestore(List<Unit> units) => Each(units, "RESTORED", unit =>
    {
        RepairUnit(unit);
        RearmUnit(unit, true);
        return null;
    });

    public string CycleSide(List<Unit> units)
    {
        if (!Host(out string refusal)) return Say(refusal);
        int current = -1;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit != null && !unit.disabled) { current = SideOf(unit); break; }
        }
        for (int step = 1; step <= SideLabels.Length; step++)
        {
            int next = ((current + step) % SideLabels.Length + SideLabels.Length) % SideLabels.Length;
            if (SideHq(next) != null) return GiveTo(units, next);
        }
        return Say("No available sides.");
    }

    private static bool Flown(Unit unit) => unit is Aircraft aircraft && aircraft.Player != null;

    // The map's own buildings: other players' games hold their own copy, so the host can only destroy them.
    private static bool PartOfMap(Unit unit) => unit is Building && unit.Identity != null && unit.Identity.IsSceneObject;

    private static string Tally(int done, string verb, string problem) =>
        (done > 0 ? verb + " " + done + (done == 1 ? " UNIT" : " UNITS") : "Nothing done") + (problem != null ? " · " + problem : ".");

    // The editor draws where units will go with these two, so the preview and the move agree.
    internal static Vector3 Moved(Vector3 from, Vector3 centre, Vector3 by, float turn) => centre + Quaternion.Euler(0f, turn, 0f) * (from - centre) + by;

    // An aircraft on the ground stays there: thrown up without speed it would only fall.
    internal static float HeightAt(Unit unit, Vector3 to, float lift) => unit is Ship ? unit.transform.position.y
        : GroundY(to) + (Airborne(unit) ? Mathf.Max(Agl(unit) + lift, FloorPlane) : Agl(unit));

    // Moves the group, turns it about its centre and lifts its aircraft, in one step.
    public string Shift(List<Unit> units, Vector3 by, float turn, float lift)
    {
        if (!Host(out string refusal)) return Say(refusal);
        Vector3 centre = Centre(units);
        int done = 0;
        string problem = null;
        var undo = new Edit();
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit == null || unit.disabled) continue;
            Vector3 to = Moved(unit.transform.position, centre, by, turn);
            GlobalPosition at = unit.GlobalPosition();
            float yaw = unit.transform.eulerAngles.y, routeHeight = RouteHeight(unit);
            string why = Put(ref unit, to, turn, lift);
            units[i] = unit;
            if (why != null) { problem = why; continue; }
            undo.Moved.Add((unit, at, yaw, routeHeight));
            done++;
        }
        Keep(undo);
        return Say(Tally(done, "MOVED", problem));
    }

    private string Put(ref Unit unit, Vector3 to, float turn, float lift)
    {
        Vector3 ground = Ground(to.ToGlobalPosition(), out bool water);
        switch (unit)
        {
            case Aircraft aircraft:
                bool mine = GameManager.IsLocalAircraft(aircraft);
                if (Flown(aircraft) && !mine) return "a player flies that aircraft";
                to.y = HeightAt(aircraft, to, lift);
                Pose(aircraft, to, turn);
                if (mine) UnitControlState.HoldHomeAircraft(true);
                if (lift != 0f && taskings.TryGetValue(aircraft, out Tasking task)) task.Height = to.y - ground.y;
                return null;
            case Ship _:
                if (!water) return "ships need open water";
                Pose(unit, new Vector3(to.x, unit.transform.position.y, to.z), turn);
                Resend(unit);
                return null;
            case Building building:
                if (PartOfMap(building)) return "that building is part of the map";
                return Rebuild(ref unit, to, turn);
            case GroundVehicle _:
                if (water) return "ground units need land";
                Pose(unit, ground + Vector3.up * (unit.definition.spawnOffset.y + 0.2f), turn);
                Resend(unit);
                return null;
            default:
                return "that cannot be moved";
        }
    }

    // Nobody else's game follows a building that moves, so it goes up again in the new place.
    private string Rebuild(ref Unit unit, Vector3 to, float turn)
    {
        var made = new List<Unit>(1);
        string problem = SpawnOne(NetworkSceneSingleton<Spawner>.i, unit.definition, to.ToGlobalPosition(),
            unit.transform.eulerAngles.y + turn, unit.NetworkHQ, made);
        if (made.Count == 0) return problem;
        Replace(unit, made[0]);
        Remove(unit);
        unit = made[0];
        return null;
    }

    public string Delete(List<Unit> units)
    {
        var undo = new Edit();
        string said = Each(units, "DELETED", unit =>
        {
            if (Flown(unit)) return "a player flies that aircraft";
            if (PartOfMap(unit)) return "that building is part of the map";
            if (unit.definition != null && unit.definition.unitPrefab != null)
                undo.Deleted.Add((unit, unit.GlobalPosition(), new Copied(unit, unit.transform.position)));
            Remove(unit);
            return null;
        });
        Keep(undo);
        return said;
    }

    public string Destroy(List<Unit> units) => Each(units, "DESTROYED", unit =>
    {
        if (Flown(unit)) return "a player flies that aircraft";
        if (!(unit is Building) && unit.partLookup != null)
            foreach (UnitPart part in unit.partLookup.ToArray())
                if (part != null) part.TakeDamage(0f, 0f, 1f, 0f, 1e6f, PersistentID.None);
        if (!unit.disabled) unit.DisableUnit();
        return null;
    });

    public string Repair(List<Unit> units) => Each(units, "REPAIRED", unit => RepairUnit(unit) ? null : "cannot repair that");

    public string Rearm(List<Unit> units) => Each(units, "REARMED", unit => RearmUnit(unit) ? null : "cannot rearm that");

    // Index into SideLabels, or -1.
    internal static int SideOf(Unit unit)
    {
        for (int i = 0; i < SideLabels.Length; i++)
            if (unit.NetworkHQ != null && unit.NetworkHQ == SideHq(i)) return i;
        return -1;
    }

    public string GiveTo(List<Unit> units, int side)
    {
        FactionHQ hq = SideHq(side);
        if (hq == null) return Say("This mission has no " + SideName(side) + " side.");
        return Each(units, "GAVE " + SideName(side), unit =>
        {
            if (Flown(unit)) return "a player flies that aircraft";
            if (unit.NetworkHQ == hq) return null;
            unit.NetworkHQ = hq;
            if (unit.TryGetComponent(out VehicleDepot depot)) depot.ChangeFactionHq(hq);
            return null;
        });
    }

    internal static float SkillOf(Unit unit) => unit switch
    {
        Aircraft aircraft => aircraft.skill,
        GroundVehicle vehicle => vehicle.skill,
        Ship ship => ship.skill,
        _ => -1f,
    };

    public string SetSkill(List<Unit> units, float skill) => Each(units, "SKILL " + Mathf.RoundToInt(skill * 100f) + "% FOR",
        unit => PutSkill(unit, skill) ? null : "buildings have no skill");

    private static bool PutSkill(Unit unit, float skill)
    {
        if (unit is Aircraft aircraft) aircraft.skill = skill;
        else if (unit is GroundVehicle vehicle) vehicle.skill = skill;
        else if (unit is Ship ship) ship.skill = skill;
        else return false;
        return true;
    }

    private string Each(List<Unit> units, string verb, System.Func<Unit, string> act)
    {
        if (!Host(out string refusal)) return Say(refusal);
        int done = 0;
        string problem = null;
        foreach (Unit unit in units)
        {
            if (unit == null || unit.disabled) continue;
            string why = act(unit);
            if (why == null) done++;
            else problem = why;
        }
        return Say(Tally(done, verb, problem));
    }

    public string Copy(List<Unit> units)
    {
        if (!Host(out string refusal)) return Say(refusal);
        copies.Clear();
        Vector3 centre = Centre(units);
        foreach (Unit unit in units)
            if (unit != null && !unit.disabled && unit.NetworkHQ != null && unit.definition != null && unit.definition.unitPrefab != null)
                copies.Add(new Copied(unit, centre));
        return Say(copies.Count == 0 ? "Select units to copy first." : Tally(copies.Count, "COPIED", null));
    }

    public string Paste(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (copies.Count == 0) return Say("Nothing copied.");
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        var batch = new List<Unit>(copies.Count);
        string problem = null;
        foreach (Copied copy in copies)
            problem = SpawnOne(spawner, copy.Definition, at + copy.Offset, copy.Heading, copy.Side, batch, copy) ?? problem;
        if (batch.Count > 0) Keep(batch);
        return Say(Tally(batch.Count, "PASTED", problem));
    }
}
