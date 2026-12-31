using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Finds things on a unit by its damage parts. A flying aircraft's parts are scene roots of their own: the game unparents them
/// when it switches to full physics (the player's aircraft from its first frame, others while they are near), so searches below
/// or above the aircraft miss wings, tail, cockpit and every weapon mounted on them. Before that switch both ways work.
/// </summary>
internal static class AircraftParts
{
    /// <summary>Everything of this type on the unit and on the parts still attached to it.</summary>
    internal static List<T> Find<T>(Unit unit, bool inactive = true)
    {
        var found = new List<T>();
        if (unit == null) return found;
        unit.GetComponentsInChildren(inactive, found);
        var seen = new HashSet<T>(found);
        foreach (UnitPart part in unit.GetAllParts())
        {
            if (part == null || part.IsDetached() || part.transform.IsChildOf(unit.transform)) continue;
            foreach (T piece in part.GetComponentsInChildren<T>(inactive))
                if (seen.Add(piece)) found.Add(piece);
        }
        return found;
    }

    internal static T First<T>(Unit unit, bool inactive = true) where T : class
    {
        List<T> all = Find<T>(unit, inactive);
        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>The unit this piece still belongs to; null for scenery and for parts that broke off.</summary>
    internal static Unit OwnerOf(Component piece)
    {
        if (piece == null) return null;
        UnitPart part = piece.GetComponentInParent<UnitPart>(true);
        if (part == null || part.parentUnit == null) return piece.GetComponentInParent<Unit>(true);
        return part.IsDetached() ? null : part.parentUnit;
    }

    /// <summary>The piece of its own aircraft that a gun's round or a laser's beam would strike, or null: the game's do hit it.</summary>
    internal static Collider InTheWay(Weapon weapon)
    {
        if (weapon is Laser laser)
        {
            // To its target, or straight ahead without one. Not its own direction: that stands still while the laser rests.
            Vector3 from = laser.directionTransform.position;
            Vector3 to = laser.currentTargetTransform != null ? laser.currentTargetTransform.position : laser.transform.position + laser.transform.forward * 20000f;
            return Struck(laser.attachedUnit, from + (to - from).normalized * laser.nearClip, to);
        }
        if (!(weapon is Gun gun)) return null;
        Vector3 carried = gun.velocityInherit != null ? gun.velocityInherit.linearVelocity : Vector3.zero;
        foreach (Transform muzzle in gun.muzzles)
        {
            Collider own = muzzle != null ? InTheWay(gun.attachedUnit, muzzle, muzzle.forward * gun.muzzleVelocity + carried) : null;
            if (own != null) return own;
        }
        return null;
    }

    // The first trace of a bullet reaches one and a half to three ticks ahead, past an aircraft that stands still in it. From then on the
    // aircraft flies on beside its round, and the largest are longer than that first trace.
    internal static Collider InTheWay(Unit unit, Transform muzzle, Vector3 velocity)
    {
        Vector3 from = muzzle.position, beside = velocity - (unit.rb != null ? unit.rb.linearVelocity : Vector3.zero);
        Collider own = Struck(unit, from, from + velocity * (3f * Time.fixedDeltaTime));
        return own != null ? own : Struck(unit, from, from + beside.normalized * (2f * unit.maxRadius));
    }

    private static Collider Struck(Unit unit, Vector3 from, Vector3 to) =>
        Physics.Linecast(from, to, out RaycastHit hit, ~(int)PhysicsLayers.ExclusionZonesMask) && OwnerOf(hit.collider) == unit ? hit.collider : null;
}
