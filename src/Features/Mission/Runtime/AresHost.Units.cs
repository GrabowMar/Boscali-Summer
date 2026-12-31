using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The part of ARES that works on existing units: repair, rearm and refuel, freeze and thaw for time stop, move or
/// teleport, and seating the player in another aircraft.
/// </summary>
internal sealed partial class AresHost
{
    private sealed class Frozen
    {
        public Rigidbody[] Bodies;
        public bool[] Kinematic;
        public Vector3[] Velocity, Spin;        // in the body's own directions, so an aircraft turned meanwhile flies on forwards
        public PilotBaseState[] Pilots;
        public bool Held, HeldByPlayer;
    }

    private readonly Dictionary<Unit, Frozen> frozen = new Dictionary<Unit, Frozen>();

    private System.Collections.IEnumerator Seat(Spawner spawner, AircraftDefinition definition, Vector3 position, Quaternion rotation,
        Vector3 velocity, FactionHQ hq, NuclearOption.Networking.Player player, NuclearOption.SavedMission.Loadout loadout, float fuel)
    {
        yield return new WaitForFixedUpdate();
        yield return new WaitForFixedUpdate();
        if (!CanUse || spawner != NetworkSceneSingleton<Spawner>.i) yield break;
        position += 2f * Time.fixedDeltaTime * velocity;
        Aircraft mine = spawner == null ? null : SpawnAircraft(spawner, definition, position, rotation, hq,
            "ARES:pilot:" + Guid.NewGuid().ToString("N").Substring(0, 8), player, velocity, loadout, fuel);
        Say(mine != null ? "YOU HAVE CONTROL of the " + (definition.unitName ?? "aircraft").ToUpperInvariant() + "." : "The game refused the seat.");
        if (mine == null || !EditorOpen) yield break;
        yield return null;   // the player gets the new aircraft, then the editor's orbit hold moves to it
        if (EditorOpen) UnitControlState.HoldHomeAircraft(true);
    }

    private static bool RepairUnit(Unit unit)
    {
        if (unit is Building building)
        {
            if (building.disabled) building.Networkdisabled = false;
            building.Repair(null, 1e9f);
        }
        if (unit.partLookup != null)
        {
            Dictionary<string, UnitPart> spawned = unit is Aircraft ? PrefabParts(unit) : null;
            foreach (UnitPart part in unit.partLookup)
            {
                if (part == null || part.IsDetached()) continue;
                FieldRepair.Set(part, 100f);
                if (part.hostedParticles != null)
                {
                    foreach (DamageParticles fx in part.hostedParticles)
                        if (fx != null) Destroy(fx.gameObject);
                    part.hostedParticles.Clear();
                }
                UnitPart source = null;
                if (spawned != null) spawned.TryGetValue(part.gameObject == unit.gameObject ? "" : part.name, out source);
                RestorePart(part, source);
            }
            // shortcut: blown-off pieces do not come back for anyone; respawn them if ARES repair becomes a gameplay feature.
            FieldRepair.Send(unit, systems: true);
        }
        if (unit.spawnedEffects != null)
        {
            foreach (DamageParticles fx in unit.spawnedEffects)
                if (fx != null) Destroy(fx.gameObject);
            unit.spawnedEffects.Clear();
        }
        if (unit is Aircraft aircraft) RepairAircraftSystems(aircraft);
        return true;
    }

    // Undoes what damage changed beyond the hit points.
    private static void RestorePart(UnitPart part, UnitPart source)
    {
        if (part.fragmented && part.disintegrateObjects != null)
        {
            part.fragmented = false;
            GameObject[] spares = source != null ? source.disintegrateObjects : null;
            for (int i = 0; i < part.disintegrateObjects.Length; i++)
            {
                GameObject piece = part.disintegrateObjects[i];
                if (piece == null) continue;
                if (piece.TryGetComponent(out Renderer renderer)) renderer.enabled = true;
                GameObject spare = spares != null && i < spares.Length ? spares[i] : null;
                piece.layer = spare != null && spare.name == piece.name ? spare.layer : part.gameObject.layer;
            }
        }
    }

    private static Dictionary<string, UnitPart> PrefabParts(Unit unit)
    {
        GameObject prefab = unit.definition != null ? unit.definition.unitPrefab : null;
        if (prefab == null) return null;
        var parts = new Dictionary<string, UnitPart>();
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
        {
            string key = part.gameObject == prefab ? "" : part.name;
            // A name used twice is ambiguous: keep the key with no source, so neither twin copies the wrong part.
            parts[key] = parts.ContainsKey(key) ? null : part;
        }
        return parts;
    }

    internal static void RepairAircraftSystems(Aircraft aircraft)
    {
        foreach (FuelTank tank in AircraftParts.Find<FuelTank>(aircraft))
        {
            if (tank == null) continue;
            // The stock fire loop (FuelTank.FuelTankFire) never reads onFire and ends only with the tank, so starve it instead.
            // shortcut: a repaired tank that re-ignites burns without damage until respawn; restore fireIntensity from definition.unitPrefab's tank if repair becomes a gameplay feature.
            if (tank.onFire || tank.fireEffectSpawn != null) tank.fireIntensity = 0f;
            tank.leakRate = 0f;
            tank.isLeaking = false;
            tank.onFire = false;
            tank.ruptured = false;
            if (tank.leakSystem != null)
            {
                tank.leakSystem.Stop();
                Destroy(tank.leakSystem.gameObject);
                tank.leakSystem = null;
            }
            if (tank.fireEffectSpawn != null)
            {
                Destroy(tank.fireEffectSpawn);
                tank.fireEffectSpawn = null;
            }
            tank.fireParticles = null;
        }
        if (aircraft.pilots != null)
            foreach (Pilot pilot in aircraft.pilots)
                if (pilot != null && !pilot.dead) pilot.hitPoints = 100f;
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        if (ui != null && GameManager.IsLocalAircraft(aircraft)) ui.pilotHitPoints = 100f; // the hurt overlay fades at the healthy rate
        if (aircraft.engineStates == null) return;
        // shortcut: a killed engine stays dead (KillEngine unhooked its damage handlers; nozzle thrust, FBW and cockpit displays have no
        // restore API), respawn the aircraft as TakeControl does if ARES ever has to revive engines.
        foreach (IEngine engine in aircraft.engineStates)
        {
            if (engine is Turbojet jet && jet != null)
            {
                if (!jet.operable) continue;
                jet.condition = 1f;
                jet.engineFire = false;
                jet.parasiticThrustLoss = 0f;
            }
            else if (engine is Turbofan fan && fan != null)
            {
                if (!fan.operable) continue;
                fan.condition = 1f;
                fan.hitPoints = 100f;
                fan.parasiticThrustLoss = 0f;
            }
            else if (engine is TurbineEngine turbine && turbine != null)
            {
                if (turbine.operable) turbine.condition = 1f;
            }
        }
    }

    private static bool RearmUnit(Unit unit) => RearmUnit(unit, true);

    private static bool RearmUnit(Unit unit, bool refuel)
    {
        bool any = false;
        if (unit.weaponStations != null && unit.weaponStations.Count > 0 && unit.NetworkHQ != null)
        {
            var stations = new int[unit.weaponStations.Count];
            for (int i = 0; i < stations.Length; i++)
            {
                WeaponStation w = unit.weaponStations[i];
                stations[i] = w == null || w.Cargo ? 0 : System.Math.Max(0, w.FullAmmo - w.GetAmmoTotal());
                any |= stations[i] > 0;
            }
            if (any) unit.RpcRearm(new RearmEventArgs { Rearmer = unit, Stations = stations });
        }
        if (unit is Aircraft aircraft)
        {
            // Another player's flares are refilled on their own machine, by the game's rearm call.
            bool theirs = aircraft.Player != null && !GameManager.IsLocalAircraft(aircraft);
            if (!any && theirs && unit.weaponStations != null && unit.NetworkHQ != null)
                unit.RpcRearm(new RearmEventArgs { Rearmer = unit, Stations = new int[unit.weaponStations.Count] });
            if (!any && aircraft.countermeasureManager != null)
                aircraft.countermeasureManager.Rearm(new RearmEventArgs { Rearmer = aircraft });
            if (refuel)
            {
                aircraft.NetworkfuelLevel = 1f;
                // Their game gets the new level at the next sync, after a refuel called right now.
                if (theirs && Active != null) Active.StartCoroutine(RefuelSoon(aircraft));
                else aircraft.Refuel(aircraft);
            }
        }
        return true;
    }

    private static IEnumerator RefuelSoon(Aircraft aircraft)
    {
        // Avoid static WaitForSecondsRealtime reuse: it is a stateful CustomYieldInstruction unsafe across concurrent coroutines.
        float until = Time.realtimeSinceStartup + 0.3f;
        while (Time.realtimeSinceStartup < until) yield return null;
        if (aircraft != null && !aircraft.disabled) aircraft.Refuel(aircraft);
    }

    private bool Freeze(Unit unit)
    {
        if (unit == null || unit.disabled || frozen.ContainsKey(unit) || unit is Building) return false;
        var state = new Frozen();
        if (unit is Aircraft aircraft)
        {
            state.Pilots = new PilotBaseState[aircraft.pilots != null ? aircraft.pilots.Length : 0];
            for (int i = 0; i < state.Pilots.Length; i++)
            {
                Pilot pilot = aircraft.pilots[i];
                if (pilot == null) continue;
                state.Pilots[i] = pilot.currentState;
                pilot.SwitchState(null);
            }
            state.Bodies = Bodies(aircraft);
            state.Kinematic = new bool[state.Bodies.Length];
            state.Velocity = new Vector3[state.Bodies.Length];
            state.Spin = new Vector3[state.Bodies.Length];
            for (int i = 0; i < state.Bodies.Length; i++)
            {
                Rigidbody body = state.Bodies[i];
                state.Kinematic[i] = body.isKinematic;
                state.Velocity[i] = Quaternion.Inverse(body.rotation) * body.linearVelocity;
                state.Spin[i] = Quaternion.Inverse(body.rotation) * body.angularVelocity;
                body.isKinematic = true;
            }
            ForgetVelocity(aircraft);   // else the game reads the stop as a crash of a thousand g and kills the pilot
        }
        else if (unit is GroundVehicle vehicle)
        {
            state.Held = vehicle.GetHoldPosition();
            state.HeldByPlayer = vehicle.GetHoldOrderedByPlayer();
            vehicle.StopImmediately();
            vehicle.SetHoldPosition(true);
        }
        else if (unit is Ship ship)
        {
            state.Held = ship.holdPosition;
            ship.SetHoldPosition(true);
        }
        else return false;
        frozen[unit] = state;
        return true;
    }

    private bool Thaw(Unit unit)
    {
        if (unit == null || !frozen.TryGetValue(unit, out Frozen state)) return false;
        frozen.Remove(unit);
        if (unit is Aircraft aircraft)
        {
            if (state.Bodies != null)
                for (int i = 0; i < state.Bodies.Length; i++)
                {
                    Rigidbody body = state.Bodies[i];
                    if (body == null) continue;
                    body.isKinematic = state.Kinematic[i];
                    if (body.isKinematic) continue;
                    body.linearVelocity = body.rotation * state.Velocity[i];
                    body.angularVelocity = body.rotation * state.Spin[i];
                }
            if (aircraft.disabled || aircraft.Player != null) return true;
            // Back to what it was doing: a parked or landing aircraft must not wake up in the middle of a dogfight.
            for (int i = 0; i < state.Pilots.Length; i++)
                if (aircraft.pilots[i] != null && state.Pilots[i] != null) aircraft.pilots[i].SwitchState(state.Pilots[i]);
            if (!taskings.ContainsKey(aircraft) || !Airborne(aircraft)) return true;
            MissionUnitOps.WakeAi(aircraft);
            Rethink(aircraft);
        }
        else
        {
            // Back to how it was, unless an order given during the stop has changed it since.
            AresRoute<Leg> route = RouteOf(unit);
            bool hold = state.Held || (route != null && route.Done);
            if (unit is GroundVehicle vehicle && vehicle.GetHoldPosition()) vehicle.SetHoldPosition(hold, state.HeldByPlayer);
            else if (unit is Ship ship && ship.holdPosition) ship.SetHoldPosition(hold);
            Resend(unit);   // the freeze dropped the path of an order still under way
        }
        return true;
    }

    private static bool Teleport(Aircraft aircraft, Vector3 to)
    {
        if (aircraft == null || aircraft.disabled) return false;
        Vector3 from = aircraft.transform.position;
        float agl = Mathf.Max(150f, from.y - GroundY(from));
        Pose(aircraft, new Vector3(to.x, Mathf.Max(GroundY(to) + agl, Datum.LocalSeaY + 150f), to.z), 0f);
        return true;
    }

    // Puts a unit somewhere else, turned by so many degrees about its own centre. An aircraft keeps its speed.
    private static void Pose(Unit unit, Vector3 to, float turn)
    {
        Transform root = unit.transform;
        Vector3 from = root.position;
        Quaternion spin = Quaternion.Euler(0f, turn, 0f);
        if (unit is Aircraft aircraft)
        {
            foreach (Rigidbody rb in Bodies(aircraft))
            {
                Vector3 p = to + spin * (rb.position - from);
                Quaternion q = spin * rb.rotation;
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = spin * rb.linearVelocity;
                    rb.angularVelocity = spin * rb.angularVelocity;
                }
                rb.position = p;
                rb.rotation = q;
                if (!rb.transform.IsChildOf(root)) rb.transform.SetPositionAndRotation(p, q);
            }
            root.SetPositionAndRotation(to, spin * root.rotation);
            ForgetVelocity(aircraft);
            if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.CheckOriginShift();
            return;
        }
        root.SetPositionAndRotation(to, spin * root.rotation);
        if (unit.rb != null)
        {
            if (!unit.rb.isKinematic) unit.rb.linearVelocity = unit.rb.angularVelocity = Vector3.zero;
            unit.rb.position = to;
            unit.rb.rotation = root.rotation;
        }
        if (!(unit is GroundVehicle vehicle)) return;
        // As when a sling lets go: it wakes up, settles on the new ground and only then parks again.
        vehicle.StopImmediately();
        vehicle.anchored = false;
        vehicle.resetStationary = true;
        vehicle.NetworknetworkStationary = false;
    }

    // The game takes a change of speed from one physics step to the next for an impact, unless the last speed was zero.
    private static void ForgetVelocity(Aircraft aircraft)
    {
        aircraft.velocityPrev = Vector3.zero;
        if (aircraft.pilots != null)
            foreach (Pilot pilot in aircraft.pilots)
                if (pilot != null) pilot.velocityPrev = Vector3.zero;
        MissionUnitOps.ResetPrevVelocity(aircraft.gameObject);
        if (aircraft.partLookup != null)
            foreach (UnitPart part in aircraft.partLookup)
                if (part != null && !part.transform.IsChildOf(aircraft.transform)) MissionUnitOps.ResetPrevVelocity(part.gameObject);
    }

    private static Rigidbody[] Bodies(Aircraft aircraft)
    {
        var bodies = new List<Rigidbody>(aircraft.GetComponentsInChildren<Rigidbody>());
        if (aircraft.partLookup != null)
            foreach (UnitPart part in aircraft.partLookup)
                if (part != null && !part.IsDetached() && part.rb != null && !bodies.Contains(part.rb)) bodies.Add(part.rb);
        return bodies.ToArray();
    }
}
