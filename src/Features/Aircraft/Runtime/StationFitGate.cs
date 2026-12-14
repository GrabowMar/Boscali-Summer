using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Measures stores and stations on aircraft prefabs for <see cref="StationFit"/> (offers made by carrier matching and by
/// the content pack), keeps folded Remora racks a span apart, clears whatever a carried Manta's folded wings cover,
/// and holds AI picks to the same blockers players get.
/// A mount prefab's own frame is its station's frame once hung, so boxes are measured there once per mount.
/// </summary>
internal static class StationFitGate
{
    private const string RemoraRack = "VG_Remora_ARM1_single";
    private const float RemoraSpanM = 2.1f; // folded 2.0 m wing; FS-20 and KR-67 inner/outer pylons sit 1.6 m apart

    private static readonly Dictionary<WeaponMount, StoreBox?> Boxes = new Dictionary<WeaponMount, StoreBox?>();
    private static readonly Dictionary<AircraftDefinition, float> Grounds = new Dictionary<AircraftDefinition, float>();

    internal static bool Admits(AircraftDefinition aircraft, HardpointSet set, WeaponMount store)
    {
        if (aircraft == null || aircraft.unitPrefab == null || set == null || store == null || !StationFit.IsVanguard(store.jsonKey))
            return true;
        StoreBox? stock = Stock(set, out float heaviest);
        // The Manta rides two pylons (MantaPartners blocks its partner), so no one station takes its mass.
        if (store.jsonKey != VanguardKeys.MantaMount && !StationFit.MassFits(store.mass, heaviest)) return false;
        StoreBox? own = Box(store);
        if (!own.HasValue || !stock.HasValue) return true;
        if (Enclosed(set) && !StationFit.FitsBay(own.Value, stock.Value)) return false;
        Transform root = aircraft.unitPrefab.transform;
        return StationFit.ClearsGround(Lowest(root, set, own.Value), Lowest(root, set, stock.Value), Ground(aircraft));
    }

    internal static bool Blocks(HardpointSet set, Loadout loadout)
    {
        if (set == null || loadout == null || loadout.weapons == null) return false;
        WeaponMount manta = RuntimeStores.Mount(VanguardKeys.MantaMount);
        bool mantas = manta != null && loadout.weapons.Contains(manta);
        if (!mantas && !Carries(loadout, RemoraRack)) return false;
        if (!HadrianStore.TryResolveOwner(set, out AircraftDefinition aircraft, out int self) || aircraft == null || aircraft.unitPrefab == null)
            return false;
        WeaponManager wm = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        if (wm == null || wm.hardpointSets == null || self < 0 || self >= wm.hardpointSets.Length || self >= loadout.weapons.Count) return false;
        Transform root = aircraft.unitPrefab.transform;
        StoreBox? mine = mantas ? Stock(wm.hardpointSets[self], out _) : null;
        for (int other = 0; other < loadout.weapons.Count && other < wm.hardpointSets.Length; other++)
        {
            if (other == self) continue;
            if (IsRemora(loadout.weapons[self]) && IsRemora(loadout.weapons[other]) &&
                HadrianStore.SetsCloserThan(wm.hardpointSets[self], wm.hardpointSets[other], RemoraSpanM * RemoraSpanM)) return true;
            // Folded Manta wings cover more than their partner pylon (the XF-72 special module): what they reach is taken.
            if (mine.HasValue && loadout.weapons[other] == manta && Box(manta) is StoreBox wings &&
                Reaches(root, wm.hardpointSets[other], wings, wm.hardpointSets[self], mine.Value)) return true;
        }
        return false;
    }

    private static bool Reaches(Transform root, HardpointSet from, StoreBox box, HardpointSet to, StoreBox space)
    {
        foreach (Hardpoint a in from.hardpoints)
            foreach (Hardpoint b in to.hardpoints)
                if (a != null && b != null && StationFit.Overlaps(Hung(root, a, box), Hung(root, b, space))) return true;
        return false;
    }

    // The AI picker draws each station on its own and never asks the blockers: drop a Vanguard pick a blocker refuses.
    internal static void DropBlocked(HardpointSet[] sets, Loadout loadout)
    {
        if (sets == null || loadout == null || loadout.weapons == null) return;
        for (int i = 0; i < sets.Length && i < loadout.weapons.Count; i++)
        {
            WeaponMount pick = loadout.weapons[i];
            if (pick != null && sets[i] != null && StationFit.IsVanguard(pick.jsonKey) && sets[i].BlockedByOtherHardpoint(loadout))
                loadout.weapons[i] = null;
        }
    }

    private static bool IsRemora(WeaponMount mount) => mount != null && mount.jsonKey == RemoraRack;

    private static bool Carries(Loadout loadout, string key)
    {
        foreach (WeaponMount m in loadout.weapons) if (m != null && m.jsonKey == key) return true;
        return false;
    }

    private static StoreBox? Stock(HardpointSet set, out float heaviest)
    {
        heaviest = 0f;
        StoreBox? envelope = null;
        if (set.weaponOptions == null) return null;
        foreach (WeaponMount m in set.weaponOptions)
        {
            if (m == null || StationFit.IsVanguard(m.jsonKey)) continue;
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
