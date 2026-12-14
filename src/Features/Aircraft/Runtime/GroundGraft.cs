using System;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Copies a part (a turret, launcher or sensor subtree) of another stock vehicle prefab into a template. Instantiate
// only rewires references inside the copied subtree; whatever still points into the source prefab is rebound: its root
// GameObject or a root component -> ours (same component type, or null if we have none), anything else in it -> null.
internal static class GroundGraft
{
    // The copy, under parent with its source local pose, or null (logged) when the donor or path is missing.
    internal static Transform Clone(GroundBuild build, string donorKey, string path, Transform parent, string name = null)
    {
        if (!Encyclopedia.Lookup.TryGetValue(donorKey, out UnitDefinition donor) || donor == null || donor.unitPrefab == null)
        {
            ModLog.WarnOnce("ground.graft." + donorKey, "graft donor " + donorKey + " not found for " + build.Spec.JsonKey);
            return null;
        }
        Transform donorRoot = donor.unitPrefab.transform;
        Transform source = donorRoot.Find(path);
        if (source == null)
        {
            ModLog.WarnOnce("ground.graft." + donorKey + "/" + path, donorKey + " has no " + path + " to graft onto " + build.Spec.JsonKey);
            return null;
        }
        if (source.GetComponentInChildren<ShipPart>(true) != null)
            throw new InvalidOperationException(donorKey + "/" + path + " carries ShipParts; ground vehicles graft ground parts only");
        if (source.GetComponentInChildren<NetworkIdentity>(true) != null)
            throw new InvalidOperationException(donorKey + "/" + path + " carries a NetworkIdentity and cannot be grafted");

        GameObject copy = Object.Instantiate(source.gameObject, parent, false);
        copy.name = name ?? source.name;
        GameObject ours = build.Prefab;
        Object Rebind(Object reference)
        {
            Transform at = reference is Component c ? c.transform : reference is GameObject g ? g.transform : null;
            if (at == null || !at.IsChildOf(donorRoot)) return reference;
            if (at != donorRoot) return null;
            return reference is GameObject ? ours : (Object)ours.GetComponent(reference.GetType());
        }
        // shortcut: only game-assembly components are rebound (Unity constraints and particle systems keep their source
        // references); extend GroundRefs.RemapSerializedReferences once a graft carries an AimConstraint or similar.
        foreach (Component part in copy.GetComponentsInChildren<Component>(true))
            if (part != null) GameRefs.GroundRefs.RemapSerializedReferences(part, Rebind);
        return copy.transform;
    }
}
