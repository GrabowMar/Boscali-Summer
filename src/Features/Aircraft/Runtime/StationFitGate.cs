using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Measures stores and stations on aircraft prefabs for <see cref="StationFit"/> (offers made by carrier matching and by
/// the content pack), keeps folded Remora racks a span apart, and holds AI picks to the same blockers players get.
/// A mount prefab's own frame is its station's frame once hung, so boxes are measured there once per mount.
/// </summary>
internal static class StationFitGate
{
    private static readonly Dictionary<WeaponMount, StoreBox?> Boxes = new Dictionary<WeaponMount, StoreBox?>();
    private static readonly Dictionary<AircraftDefinition, float> Grounds = new Dictionary<AircraftDefinition, float>();

    /// <summary>Drops cached bounds after a mount prefab's visual art or station offset is replaced at runtime.</summary>
    internal static void Invalidate(WeaponMount mount)
    {
        if (mount != null) Boxes.Remove(mount);
    }

    internal static bool Admits(AircraftDefinition aircraft, HardpointSet set, WeaponMount store)
    {
        if (aircraft == null || aircraft.unitPrefab == null || set == null || store == null || !StationFit.IsVanguard(store.jsonKey))
            return true;
        WeaponManager wm = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        if (wm != null && StationFit.ShootsItsOwnNose(store.jsonKey, aircraft.jsonKey, System.Array.IndexOf(wm.hardpointSets, set))) return false;
        StoreBox? stock = Stock(set, out float heaviest);
        // Manta availability is governed by the heavy-carrier rule in Vanguard2EwWiring.
        if (store.jsonKey != VanguardKeys.MantaMount && !StationFit.MassFits(store.mass, heaviest)) return false;
        StoreBox? own = Box(store);
        if (!own.HasValue || !stock.HasValue) return true;
        if (Enclosed(set) && !StationFit.FitsBay(own.Value, stock.Value)) return false;
        // Heavy-carrier rule already limits the folded Manta; its stacked wings hang below the pylons on jets where the model clips the ground otherwise.
        if (store.jsonKey == VanguardKeys.MantaMount) return true;
        Transform root = aircraft.unitPrefab.transform;
        return StationFit.ClearsGround(Lowest(root, set, own.Value), Lowest(root, set, stock.Value), Ground(aircraft));
    }

    // Whether the store fits a station that neither a carrier list nor the content pack names for it.
    internal static bool AutoFits(AircraftDefinition aircraft, HardpointSet set, WeaponMount store)
    {
        if (!StationFit.IsVanguard(store.jsonKey) || StationFit.HasOwnRule(store.jsonKey) || store.info == null || store.Cargo || store.Troops)
            return false;
        if (set.weaponOptions == null || set.hardpoints == null || set.hardpoints.Count == 0) return false;
        if (StationFit.NeedsPower(store.jsonKey) &&
            (!aircraft.unitPrefab.TryGetComponent(out Aircraft prefab) || prefab.GetPowerSupply() == null)) return false;
        StoreBox? stock = Stock(set, out float heaviest, hungOnly: true), own = Box(store);
        if (!stock.HasValue || !own.HasValue) return false;
        bool closed = Enclosed(set);
        return (!closed || DropsClear(store)) && StationFit.AutoFits(own.Value, store.mass, stock.Value, heaviest, closed, !float.IsNaN(Ground(aircraft))) &&
            Admits(aircraft, set, store);
    }

    // Out of a closed bay a store has to fall: a rail, a pod or a gun would fire into the bay wall.
    private static bool DropsClear(WeaponMount store)
    {
        if (store.missileBay) return true;
        Weapon[] weapons = store.prefab.GetComponentsInChildren<Weapon>(true);
        foreach (Weapon weapon in weapons)
            if (!(weapon is MountedMissile round) || GameRefs.AircraftRefs.MountedMissileRailDirectionRef == null ||
                GameRefs.AircraftRefs.MountedMissileRailDirectionRef(round) != MountedMissile.RailDirection.Down) return false;
        return weapons.Length > 0;
    }

    internal static bool Blocks(HardpointSet set, Loadout loadout)
    {
        if (set == null || loadout == null || loadout.mounts == null) return false;
        if (!CarriesSpacedRack(loadout)) return AutoClashes(set, loadout);
        if (!HadrianStore.TryResolveOwner(set, out AircraftDefinition aircraft, out int self) || aircraft == null || aircraft.unitPrefab == null)
            return false;
        WeaponManager wm = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        if (wm == null || wm.hardpointSets == null || self < 0 || self >= wm.hardpointSets.Length || self >= loadout.mounts.Count) return false;
        WeaponMount selected = loadout.mounts[self].WeaponMount;
        if (selected == null) return false;
        float spacing = StationFit.RackSpacingM(selected.jsonKey);
        Transform root = aircraft.unitPrefab.transform;
        for (int other = 0; other < loadout.mounts.Count && other < wm.hardpointSets.Length; other++)
        {
            WeaponMount adjacent = loadout.mounts[other].WeaponMount;
            if (other == self || adjacent == null) continue;
            float otherSpacing = StationFit.RackSpacingM(adjacent.jsonKey);
            if (spacing <= 0f && otherSpacing <= 0f) continue;
            if (spacing > 0f && otherSpacing > 0f)
            {
                float minGap = 0.5f * (spacing + otherSpacing);
                if (HadrianStore.SetsCloserThan(wm.hardpointSets[self], wm.hardpointSets[other], minGap * minGap)) return true;
            }
            if (HungClashes(root, wm.hardpointSets[self], selected, wm.hardpointSets[other], adjacent)) return true;
        }
        return AutoClashes(set, loadout);
    }

    // An automatically fitted store gives way to what hangs beside it, never the other way round; of two such stores the later station gives way.
    private static bool AutoClashes(HardpointSet set, Loadout loadout)
    {
        if (!HadrianStore.TryResolveOwner(set, out AircraftDefinition aircraft, out int self) || aircraft == null || aircraft.unitPrefab == null ||
            self >= loadout.mounts.Count) return false;
        WeaponMount selected = loadout.mounts[self].WeaponMount;
        if (!RuntimeStores.AutoFitted(set, selected)) return false;
        WeaponManager wm = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        if (wm == null || wm.hardpointSets == null || self >= wm.hardpointSets.Length) return false;
        for (int other = 0; other < loadout.mounts.Count && other < wm.hardpointSets.Length; other++)
        {
            WeaponMount adjacent = loadout.mounts[other].WeaponMount;
            if (other == self || adjacent == null || (other > self && RuntimeStores.AutoFitted(wm.hardpointSets[other], adjacent))) continue;
            if (HungClashes(aircraft.unitPrefab.transform, wm.hardpointSets[self], selected, wm.hardpointSets[other], adjacent)) return true;
        }
        return false;
    }

    private static bool HungClashes(Transform root, HardpointSet setA, WeaponMount mountA, HardpointSet setB, WeaponMount mountB)
    {
        if (setA == null || setB == null || setA.hardpoints == null || setB.hardpoints == null) return false;
        StoreBox? boxA = Box(mountA);
        StoreBox? boxB = Box(mountB);
        if (!boxA.HasValue || !boxB.HasValue) return false;
        for (int a = 0; a < setA.hardpoints.Count; a++)
        {
            Hardpoint hpA = setA.hardpoints[a];
            if (hpA == null || hpA.transform == null) continue;
            StoreBox hungA = Hung(root, hpA, boxA.Value);
            for (int b = 0; b < setB.hardpoints.Count; b++)
            {
                Hardpoint hpB = setB.hardpoints[b];
                if (hpB == null || hpB.transform == null) continue;
                if (StationFit.Clashes(hungA, Hung(root, hpB, boxB.Value))) return true;
            }
        }
        return false;
    }

    // The AI picker draws each station on its own and never asks the blockers: drop a Vanguard pick a blocker refuses.
    // stockToo: drop the game's own stores too (a mod airframe whose stations share a space).
    internal static void DropBlocked(HardpointSet[] sets, Loadout loadout, bool stockToo = false)
    {
        if (sets == null || loadout == null || loadout.mounts == null) return;
        for (int i = 0; i < sets.Length && i < loadout.mounts.Count; i++)
        {
            WeaponMount pick = loadout.mounts[i].WeaponMount;
            if (pick != null && sets[i] != null && (stockToo || StationFit.IsVanguard(pick.jsonKey)) && sets[i].BlockedByOtherHardpoint(loadout))
                loadout.mounts[i] = Loadout.Mount.Empty;
        }
    }

    private static bool CarriesSpacedRack(Loadout loadout)
    {
        foreach (Loadout.Mount mount in loadout.mounts)
            if (mount.WeaponMount != null && StationFit.RackSpacingM(mount.WeaponMount.jsonKey) > 0f) return true;
        return false;
    }

    // hungOnly: leaves out holds, turrets, radars and the mod's built-in arms (BS_), which say nothing about what a pylon takes.
    private static StoreBox? Stock(HardpointSet set, out float heaviest, bool hungOnly = false)
    {
        heaviest = 0f;
        StoreBox? envelope = null;
        if (set.weaponOptions == null) return null;
        foreach (WeaponMount m in set.weaponOptions)
        {
            if (m == null || StationFit.IsVanguard(m.jsonKey)) continue;
            if (hungOnly && (m.Cargo || m.Troops || m.turret || m.radar || (m.jsonKey != null && m.jsonKey.StartsWith("BS_", System.StringComparison.Ordinal)))) continue;
            heaviest = Mathf.Max(heaviest, m.mass);
            StoreBox? box = Box(m);
            if (box.HasValue) envelope = envelope.HasValue ? envelope.Value.Union(box.Value) : box;
        }
        return envelope;
    }

    private static bool Enclosed(HardpointSet set)
    {
        foreach (Hardpoint hp in set.hardpoints) if (hp != null && hp.bayDoors != null && hp.bayDoors.Length > 0) return true;
        return false;
    }

    // Lowest corner of the box hung on any of the set's hardpoints, in the aircraft's frame.
    private static float Lowest(Transform root, HardpointSet set, StoreBox box)
    {
        float lowest = float.PositiveInfinity;
        foreach (Hardpoint hp in set.hardpoints) if (hp != null) lowest = Mathf.Min(lowest, Hung(root, hp, box).MinY);
        return lowest;
    }

    // shortcut: aircraft-frame bounds of the hung box, a little loose on canted pylons; use an oriented test if one misjudges.
    private static StoreBox Hung(Transform root, Hardpoint hp, StoreBox box)
    {
        Matrix4x4 toAircraft = root.worldToLocalMatrix * hp.transform.localToWorldMatrix;
        StoreBox? hung = null;
        for (int c = 0; c < 8; c++)
        {
            Vector3 p = toAircraft.MultiplyPoint3x4(new Vector3((c & 1) == 0 ? box.MinX : box.MaxX,
                (c & 2) == 0 ? box.MinY : box.MaxY, (c & 4) == 0 ? box.MinZ : box.MaxZ));
            var point = new StoreBox(p.x, p.y, p.z, p.x, p.y, p.z);
            hung = hung.HasValue ? hung.Value.Union(point) : point;
        }
        return hung.Value;
    }

    // Lowest tyre in the aircraft's frame, or NaN when some stock store already sits below it (gear stowed on the prefab).
    private static float Ground(AircraftDefinition aircraft)
    {
        if (Grounds.TryGetValue(aircraft, out float ground)) return ground;
        Transform root = aircraft.unitPrefab.transform;
        ground = float.NaN;
        foreach (LandingGear gear in aircraft.unitPrefab.GetComponentsInChildren<LandingGear>(true))
        {
            if (gear == null || gear.wheels == null) continue;
            foreach (Transform wheel in gear.wheels)
            {
                if (wheel == null) continue;
                float bottom = root.InverseTransformPoint(wheel.position).y - gear.wheelRadius;
                if (float.IsNaN(ground) || bottom < ground) ground = bottom;
            }
        }
        float lowestStock = float.PositiveInfinity;
        WeaponManager wm = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        if (wm != null && wm.hardpointSets != null)
            foreach (HardpointSet set in wm.hardpointSets)
            {
                StoreBox? stock = set != null ? Stock(set, out _) : null;
                if (stock.HasValue) lowestStock = Mathf.Min(lowestStock, Lowest(root, set, stock.Value));
            }
        if (!StationFit.GearTrusted(ground, lowestStock)) ground = float.NaN;
        Grounds[aircraft] = ground;
        return ground;
    }

    // Shown meshes under the mount, in its own frame; null without any.
    private static StoreBox? Box(WeaponMount mount)
    {
        if (Boxes.TryGetValue(mount, out StoreBox? cached)) return cached;
        StoreBox? box = null;
        Transform top = mount.prefab != null ? mount.prefab.transform : null;
        if (top != null)
            foreach (Renderer r in top.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = r is SkinnedMeshRenderer skinned ? skinned.sharedMesh
                    : r is MeshRenderer && r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                if (mesh == null || !r.enabled || !Shown(r.transform, top)) continue;
                Matrix4x4 toTop = top.worldToLocalMatrix * r.transform.localToWorldMatrix;
                Bounds b = mesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 p = toTop.MultiplyPoint3x4(new Vector3((c & 1) == 0 ? b.min.x : b.max.x,
                        (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z));
                    var point = new StoreBox(p.x, p.y, p.z, p.x, p.y, p.z);
                    box = box.HasValue ? box.Value.Union(point) : point;
                }
            }
        Boxes[mount] = box;
        return box;
    }

    private static bool Shown(Transform t, Transform top)
    {
        for (; t != null && t != top; t = t.parent) if (!t.gameObject.activeSelf) return false;
        return true;
    }
}
