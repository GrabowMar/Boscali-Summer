using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class HellArmy
    {
        internal static readonly Color MapInk = new Color(0.82f, 0.32f, 1f, 1f);
        internal static readonly Color MapInkSelected = new Color(1f, 0.86f, 1f, 1f);

        private static readonly HashSet<Unit> Members = new HashSet<Unit>();
        private static readonly HashSet<Unit> Previews = new HashSet<Unit>();
        private static readonly Dictionary<Unit, RadGhostLook.Handle> Fallback = new Dictionary<Unit, RadGhostLook.Handle>();
        private static readonly List<Unit> Released = new List<Unit>();
        private static float nextRefresh;

        internal static bool IsHell(Unit unit) => unit != null &&
            (HellSide.Side.Owns(unit.NetworkHQ) || Previews.Count > 0 && Previews.Contains(unit));

        internal static void Enlist(Unit unit)
        {
            if (unit == null) return;
            if (!HellSide.Side.Owns(unit.NetworkHQ)) Previews.Add(unit);
            else Previews.Remove(unit);
            bool added = Members.Add(unit);
            Dress(unit);
            if (added) RecolourIcons();
        }

        internal static int Count => Members.Count;
        internal static int ShellCount => HellVehicleLook.Count;
        internal static int HiddenRenderers => HellVehicleLook.HiddenRenderers;

        internal static void Frame(float now)
        {
            if (now < nextRefresh) return;
            nextRefresh = now + 1f;
            HellVehicleLook.Refresh();
            Released.Clear();
            foreach (KeyValuePair<Unit, RadGhostLook.Handle> pair in Fallback)
                if (pair.Key == null || pair.Key.disabled || !IsHell(pair.Key)) Released.Add(pair.Key);
            foreach (Unit unit in Released) { Fallback[unit].Remove(); Fallback.Remove(unit); }
            Released.Clear();
            bool changed = Members.RemoveWhere(unit => unit == null || unit.disabled || !IsHell(unit)) > 0;
            Previews.RemoveWhere(unit => unit == null);
            if (UnitRegistry.allUnits != null)
                foreach (Unit unit in UnitRegistry.allUnits)
                {
                    if (unit == null || unit.disabled || !(unit is GroundVehicle || unit is Aircraft) || !HellSide.Side.Owns(unit.NetworkHQ)) continue;
                    Previews.Remove(unit);
                    changed |= Members.Add(unit);
                    Dress(unit);
                }
            if (changed) RecolourIcons();
        }

        private static void Dress(Unit unit)
        {
            if (unit is Building) return;
            if (HellVehicleLook.Apply(unit))
            {
                if (Fallback.TryGetValue(unit, out RadGhostLook.Handle previous)) { previous.Remove(); Fallback.Remove(unit); }
                return;
            }
            if (Fallback.ContainsKey(unit)) return;
            RadGhostLook.Handle handle = RadGhostLook.Apply(unit.gameObject, RadGhostLook.Profile.HellVehicle);
            if (handle != null) Fallback.Add(unit, handle);
        }

        internal static void Clear()
        {
            HellVehicleLook.Clear();
            foreach (RadGhostLook.Handle handle in Fallback.Values) handle.Remove();
            Fallback.Clear();
            Previews.Clear();
            Members.Clear();
            Released.Clear();
            nextRefresh = 0f;
            RecolourIcons();
        }

        internal static void RecolourIcons()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null || map.mapIcons == null) return;
            foreach (MapIcon icon in map.mapIcons)
                if (icon != null) icon.UpdateColor();
        }
    }
}
