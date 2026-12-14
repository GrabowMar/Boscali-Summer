using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Mission.Runtime;

internal sealed partial class AresHost
{
    private sealed class Frozen
    {
        public Rigidbody[] Bodies;
        public bool[] Kinematic;
    }

    private readonly Dictionary<Unit, Frozen> frozen = new Dictionary<Unit, Frozen>();

    public string TakeControl()
    {
        if (!Host(out string refusal)) return Say(refusal);
        List<Unit> units = Selection();
        if (units.Count != 1 || !(units[0] is Aircraft source) || source.disabled) return Say("Select exactly one flying aircraft.");
        if (!(source.definition is AircraftDefinition definition)) return Say("That aircraft has no definition.");
        if (definition == GigaflyBoss.Airframe()) return Say("Use Play as Gigachad to fly Gigafly.");
        if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player)) return Say("No local player.");
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return Say("No spawner in this scene.");
        Rigidbody body = source.CockpitRB();
        Vector3 position = source.transform.position, velocity = body != null ? body.velocity : source.transform.forward * 150f;
        Quaternion rotation = source.transform.rotation;
        FactionHQ hq = source.NetworkHQ;
        NuclearOption.SavedMission.Loadout loadout = source.Networkloadout;
        float fuel = source.NetworkfuelLevel;
        Remove(source);
        StartCoroutine(Seat(spawner, definition, position, rotation, velocity, hq, player, loadout, fuel));
        return Say("TAKING CONTROL of the " + (definition.unitName ?? "aircraft").ToUpperInvariant() + "...");
    }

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
            // shortcut: repair is host-local; clients keep the damage visuals until respawn, add a net message if ARES repair is used in MP.
            Dictionary<string, UnitPart> spawned = unit is Aircraft ? PrefabParts(unit) : null;
            foreach (UnitPart part in unit.partLookup)
            {
                if (part == null || part.IsDetached()) continue;
                part.Repair();
                if (part.damageMaterial != null && part.damageMaterial.renderers != null)
                {
                    foreach (Renderer renderer in part.damageMaterial.renderers)
                        if (renderer != null && renderer.material != null) renderer.material.SetFloat(ShaderIds.HitPoints, 100f);
                }
                if (part.hostedParticles != null)
                {
                    foreach (DamageParticles fx in part.hostedParticles)
                        if (fx != null) Destroy(fx.gameObject);
                    part.hostedParticles.Clear();
                }
                UnitPart source = null;
                if (spawned != null) spawned.TryGetValue(part.gameObject == unit.gameObject ? "" : part.name, out source);
                RestorePart(unit, part, source);
            }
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

    // Undoes what damage changed beyond HP. No onApplyDamage on purpose: engines read any event as fresh damage (FAULT lamps), and
    // Kr37PartMaterials stops polling on it before it restores the clean paint.
    private static void RestorePart(Unit unit, UnitPart part, UnitPart source)
    {
        if (source != null && source.damageEffects != null) part.damageEffects = new List<DamageEffect>(source.damageEffects);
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
        // What AeroPart.ApplyDamage sets at full HP: spawn joint strength (x10) and full wing effectiveness.
        if (!(part is AeroPart aero)) return;
        aero.wingEffectiveness = 1f;
        if (!unit.LocalSim || aero.joints == null) return;
        foreach (PartJoint joint in aero.joints)
            if (joint != null && joint.joint != null)
            {
                joint.joint.breakForce = joint.breakForce * 10f;
                joint.joint.breakTorque = joint.breakTorque * 10f;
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

    private static void RepairAircraftSystems(Aircraft aircraft)
    {
        foreach (FuelTank tank in aircraft.GetComponentsInChildren<FuelTank>(true))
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
                stations[i] = w == null || w.Cargo ? 0 : Math.Max(0, w.FullAmmo - w.GetAmmoTotal());
                any |= stations[i] > 0;
            }
            if (any) unit.RpcRearm(new RearmEventArgs { Rearmer = unit, Stations = stations });
        }
        if (unit is Aircraft aircraft)
        {
            if (!any && aircraft.countermeasureManager != null)
                aircraft.countermeasureManager.Rearm(new RearmEventArgs { Rearmer = aircraft });
            if (refuel)
            {
                aircraft.NetworkfuelLevel = 1f;
                aircraft.Refuel(aircraft);
            }
        }
        return true;
    }

    private bool Freeze(Unit unit)
    {
        if (unit == null || unit.disabled || frozen.ContainsKey(unit) || unit is Building) return false;
        var state = new Frozen();
        if (unit is Aircraft aircraft)
        {
            if (aircraft.pilots != null)
                foreach (Pilot pilot in aircraft.pilots)
                    if (pilot != null) pilot.SwitchState(null);
            state.Bodies = Bodies(aircraft);
            state.Kinematic = new bool[state.Bodies.Length];
            for (int i = 0; i < state.Bodies.Length; i++)
            {
                state.Kinematic[i] = state.Bodies[i].isKinematic;
                state.Bodies[i].isKinematic = true;
            }
        }
        else if (unit is GroundVehicle vehicle)
        {
            vehicle.StopImmediately();
            vehicle.SetHoldPosition(true);
        }
        else if (unit is Ship ship) ship.SetHoldPosition(true);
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
                    if (state.Bodies[i] != null) state.Bodies[i].isKinematic = state.Kinematic[i];
            if (!aircraft.disabled && aircraft.Player == null) MissionUnitOps.WakeAi(aircraft);
        }
        else if (unit is GroundVehicle vehicle) vehicle.SetHoldPosition(false);
        else if (unit is Ship ship) ship.SetHoldPosition(false);
        return true;
    }

    private static bool Teleport(Unit unit, Vector3 to)
    {
        if (unit == null || unit.disabled || unit is Building) return false;
        Transform root = unit.transform;
        Vector3 from = root.position;
        Vector3 ground = Ground(to.ToGlobalPosition(), out bool water);
        if (unit is Aircraft aircraft)
        {
            float agl = Mathf.Max(150f, from.y - GroundY(from));
            Vector3 target = new Vector3(to.x, Mathf.Max(ground.y + agl, Datum.LocalSeaY + 150f), to.z);
            foreach (Rigidbody rb in Bodies(aircraft))
            {
                Vector3 p = target + (rb.position - from);
                rb.position = p;
                if (!rb.transform.IsChildOf(root)) rb.transform.position = p;
            }
            root.position = target;
            aircraft.velocityPrev = Vector3.zero;
            if (aircraft.pilots != null)
                foreach (Pilot pilot in aircraft.pilots)
                    if (pilot != null) pilot.velocityPrev = Vector3.zero;
            MissionUnitOps.ResetPrevVelocity(aircraft.gameObject);
            if (aircraft.partLookup != null)
                foreach (UnitPart part in aircraft.partLookup)
                    if (part != null && !part.transform.IsChildOf(root)) MissionUnitOps.ResetPrevVelocity(part.gameObject);
            if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.CheckOriginShift();
            return true;
        }
        if (unit is Ship)
        {
            if (!water) return false;
            root.position = new Vector3(to.x, Datum.LocalSeaY, to.z);
        }
        else
        {
            if (water) return false;
            float lift = unit.definition != null ? unit.definition.spawnOffset.y : 0f;
            root.position = ground + Vector3.up * lift;
            if (unit is GroundVehicle vehicle) vehicle.StopImmediately();
        }
        if (unit.rb != null)
        {
            unit.rb.position = root.position;
            unit.rb.velocity = Vector3.zero;
        }
        return true;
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
