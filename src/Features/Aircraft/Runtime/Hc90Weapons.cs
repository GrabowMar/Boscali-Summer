using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The HC-90's self-defence fit, taken from the game's own warships as real decks take theirs off the shelf: the destroyer's
/// CIWS and trainable SAM launcher on the deck-edge sponsons, the light carrier's laser beside the island and the frigate's
/// launch cells under the Bridge 3 hatches. They aim and fire by the Groza's battery mounts and patches.
/// </summary>
internal static class Hc90Weapons
{
    private const string CellPrefix = "VLS_Cell_";
    private const float SelfCheckM = 200f; // the ship is 180 m long
    private static readonly RaycastHit[] Ahead = new RaycastHit[32];

    internal static bool IsPointDefence(Turret turret) =>
        turret != null && !turret.firesWithoutAiming && Hc90Template.Is(turret.GetAttachedUnit() as Aircraft);

    // A naval mount's cut-out arcs, worked out from the ship itself: no turret takes a target behind the hull, the arms or a turning rotor.
    // Without it a mount follows a missile it will never have a line to, and leaves the ones it could shoot.
    internal static bool OwnShipInTheWay(Turret turret, Unit target)
    {
        if (!IsPointDefence(turret) || turret.elevationTransform == null) return false;
        Aircraft ship = (Aircraft)turret.GetAttachedUnit();
        Vector3 from = turret.elevationTransform.position, way = (target.transform.position - from).normalized;
        Hc90Flight flight = ship.GetComponent<Hc90Flight>();
        if (flight != null && flight.RotorAhead(from, way)) return true;
        int count = Physics.RaycastNonAlloc(from, way, Ahead, SelfCheckM, ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.MusicAreaMask), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!Ahead[i].collider.transform.IsChildOf(turret.transform) && AircraftParts.OwnerOf(Ahead[i].collider) == ship) return true;
        return false;
    }

    // Runs once, on the inactive template. A donor that is not found leaves its ring empty.
    internal static void Fit(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        GameObject clone = Place(aircraft, parts, nodes, Hc90Domain.Ciws, GroundDonor.Ciws, out AeroPart part);
        if (GroundGrafts.Find(clone, out Turret turret, out Gun gun))
        {
            GroundGrafts.SetGun(aircraft, turret, gun, Mount(part, 120f, 100f, -20f, 85f, 0.15f));
            Bind(clone, part, turret);
        }

        clone = Place(aircraft, parts, nodes, Hc90Domain.Laser, GroundDonor.Laser, out part);
        if (GroundGrafts.Find(clone, out turret, out Laser laser))
        {
            GroundGrafts.SetLaser(aircraft, turret, laser, Mount(part, 150f, 120f, -10f, 88f, 0.1f));
            Bind(clone, part, turret);
        }

        clone = Place(aircraft, parts, nodes, Hc90Domain.SamMount, GroundDonor.SamMount, out part);
        if (GroundGrafts.Find(clone, out turret, out MissileLauncher launcher))
        {
            Transform cradle = turret.elevationTransform;
            launcher.attachedUnit = aircraft;
            GroundGrafts.Wire(aircraft, turret, launcher, launcher.info, Mount(part, 90f, 60f, -5f, 80f, 0.4f));
            if (cradle != null) turret.elevationTransform = cradle;
            Bind(clone, part, turret);
        }

        clone = Place(aircraft, parts, nodes, Hc90Domain.Cells, GroundDonor.SamCells, out part);
        if (GroundGrafts.Find(clone, out turret, out launcher))
        {
            foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
                if (!(r is ParticleSystemRenderer)) r.enabled = false; // the hatches are part of our deck
            var cells = new List<Transform>();
            for (int i = 0; nodes.TryGetValue(CellPrefix + i.ToString("00"), out Transform hatch); i++)
                cells.Add(Pivot("HC90_Cell_" + i, clone.transform, hatch.position, aircraft.transform.rotation));
            GroundGrafts.SetCells(aircraft, clone, turret, launcher, Hc90Domain.CellRounds, 1.2f, 40f, 0.3f, Criticals(part));
            if (cells.Count > 0) GroundGrafts.StandCells(launcher, cells);
            Bind(clone, part, turret);
        }
    }

    internal static void Register(Aircraft aircraft)
    {
        MegaplaneGuns.Register(aircraft);
        // The pilot starts with the first station in hand, and a turret in hand no longer guards the ship by itself.
        List<WeaponStation> stations = aircraft.weaponStations;
        int cells = stations.FindIndex(s => s.Turrets.Count > 0 && s.Turrets[0].firesWithoutAiming);
        if (cells > 0) (stations[0], stations[cells]) = (stations[cells], stations[0]);
    }

    private static GameObject Place(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes,
        in Hc90Mount mount, GroundDonor donor, out AeroPart part)
    {
        if (!parts.TryGetValue(mount.Part, out part) || !nodes.TryGetValue("Ring_" + mount.Part, out Transform at))
        {
            Debug.LogWarning("[HC90] no mount ring for " + mount.Part + "; it does without.");
            return null;
        }
        Transform ring = Pivot("HC90_" + mount.Part + "_Ring", part.transform, at.position,
            aircraft.transform.rotation * Quaternion.Euler(0f, mount.RestYawDeg, 0f));
        GameObject clone = GroundGrafts.Clone(Hc90Domain.UnitName, donor, ring, "HC90_" + mount.Part + "_Turret");
        if (clone == null) return null;
        // Copies of ship launchers may still point at cells of the donor's prefab.
        foreach (MissileLauncher launcher in clone.GetComponentsInChildren<MissileLauncher>(true))
            launcher.launchTransforms = Array.FindAll(launcher.launchTransforms ?? Array.Empty<Transform>(),
                cell => cell != null && cell.IsChildOf(clone.transform));
        return clone;
    }

    private static GroundMount Mount(AeroPart part, float traverse, float elevation, float min, float max, float lockS) => new GroundMount
    {
        Parts = Criticals(part),
        TraverseRate = traverse, ElevationRate = elevation, MinElevation = min, MaxElevation = max,
        LockS = lockS, AssessS = 0.5f,
    };

    private static UnitPart[] Criticals(AeroPart part) => new UnitPart[] { part };

    private static void Bind(GameObject clone, AeroPart part, Turret turret) =>
        clone.AddComponent<MegaplaneBatteryMount>().Bind(part, turret);

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn)
    {
        var pivot = new GameObject(name) { layer = parent.gameObject.layer };
        pivot.transform.SetParent(parent, false);
        pivot.transform.SetPositionAndRotation(at, turn);
        return pivot.transform;
    }
}
