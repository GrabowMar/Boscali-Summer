using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Gives the vehicles and aircraft of Hell's Army their burning look and their own orange icon colour on the map, and takes
/// both back when a unit leaves that side.
/// </summary>
internal static class HellArmy
{
    private const float RecolourCooldown = 0.5f;

    internal static readonly Color MapInk = new Color(1f, 0.34f, 0.14f, 1f);
    internal static readonly Color MapInkSelected = new Color(1f, 0.68f, 0.28f, 1f);

    private static readonly HashSet<Unit> Members = new HashSet<Unit>();
    private static readonly HashSet<Unit> Previews = new HashSet<Unit>();
    private static readonly Dictionary<Unit, RadGhostLook.Handle> Looks = new Dictionary<Unit, RadGhostLook.Handle>();
    private static readonly List<Unit> Released = new List<Unit>();
    private static float nextRefresh, nextRecolour = float.NegativeInfinity;

    internal static bool IsHell(Unit unit) => unit != null &&
        (HellSide.Side.Owns(unit.NetworkHQ) || (Previews.Count > 0 && Previews.Contains(unit)));

    internal static void Enlist(Unit unit)
    {
        if (unit == null) return;
        if (!HellSide.Side.Owns(unit.NetworkHQ)) Previews.Add(unit);
        else Previews.Remove(unit);
        bool added = Members.Add(unit);
        Dress(unit);
        if (added) RecolourIcons();
    }

    internal static void Frame(float now)
    {
        if (now < nextRefresh) return;
        nextRefresh = now + 1f;

        Released.Clear();
        foreach (KeyValuePair<Unit, RadGhostLook.Handle> pair in Looks)
            if (pair.Key == null || pair.Key.disabled || !IsHell(pair.Key) || !pair.Value.Alive)
                Released.Add(pair.Key);
        for (int i = 0; i < Released.Count; i++)
        {
            Unit unit = Released[i];
            Looks[unit].Remove();
            Looks.Remove(unit);
        }
        Released.Clear();

        bool changed = Members.RemoveWhere(unit => unit == null || unit.disabled || !IsHell(unit)) > 0;
        Previews.RemoveWhere(unit => unit == null);
        if (UnitRegistry.allUnits != null)
        {
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit unit = UnitRegistry.allUnits[i];
                if (unit == null || unit.disabled || !(unit is GroundVehicle || unit is Aircraft) || !HellSide.Side.Owns(unit.NetworkHQ))
                    continue;
                Previews.Remove(unit);
                changed |= Members.Add(unit);
                Dress(unit);
            }
        }
        if (changed) RecolourIcons();
    }

    private static void Dress(Unit unit)
    {
        if (unit == null || unit.disabled || unit is Building || Looks.ContainsKey(unit)) return;
        RadGhostLook.Handle handle = RadGhostLook.Apply(unit.gameObject, RadGhostLook.Profile.HellVehicle);
        if (handle != null) Looks.Add(unit, handle);
    }

    internal static void Clear()
    {
        foreach (RadGhostLook.Handle handle in Looks.Values) handle.Remove();
        Looks.Clear();
        Previews.Clear();
        Members.Clear();
        Released.Clear();
        nextRefresh = 0f;
        nextRecolour = float.NegativeInfinity;
        RecolourIcons(force: true);
    }

    internal static void RecolourIcons(bool force = false)
    {
        float unscaled = Time.unscaledTime;
        if (!force && unscaled < nextRecolour) return;
        nextRecolour = unscaled + RecolourCooldown;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapIcons == null) return;
        for (int i = 0; i < map.mapIcons.Count; i++)
        {
            MapIcon icon = map.mapIcons[i];
            if (icon != null) icon.UpdateColor();
        }
    }
}
