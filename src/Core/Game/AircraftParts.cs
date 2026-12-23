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
}
