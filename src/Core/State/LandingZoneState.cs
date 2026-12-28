using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal static class LandingZones
{
    private static readonly Dictionary<Unit, GlobalPosition> ByLauncher = new Dictionary<Unit, GlobalPosition>();
    private static readonly List<Unit> Stale = new List<Unit>();

    public static bool TryGet(Unit launcher, out GlobalPosition point)
    {
        point = default;
        if (launcher == null || !ByLauncher.TryGetValue(launcher, out point)) return false;
        if (!launcher.disabled) return true;
        ByLauncher.Remove(launcher);
        return false;
    }

    public static void Order(Unit launcher, GlobalPosition? point)
    {
        if (launcher == null) return;
        Stale.Clear();
        foreach (KeyValuePair<Unit, GlobalPosition> pair in ByLauncher)
            if (pair.Key == null || pair.Key.disabled) Stale.Add(pair.Key);
        for (int i = 0; i < Stale.Count; i++) ByLauncher.Remove(Stale[i]);
        if (point.HasValue) ByLauncher[launcher] = point.Value;
        else ByLauncher.Remove(launcher);
    }

    public static void Clear() => ByLauncher.Clear();
}

/// <summary>
/// Reads, sets and clears the local player's cargo or paratroop landing zone for HUD, map and radial menu; the marks of all
/// aircraft are in LandingZones.
/// </summary>
internal static class LandingZoneState
{
    internal static readonly StateSlot<ILandingZonePort> LandingZoneSlot = new StateSlot<ILandingZonePort>("Theater.LandingZone");

    public static bool Available => LandingZoneSlot.Available;
    public static bool HasLocal { get { ILandingZonePort p = LandingZoneSlot.Current; return p != null && p.HasLocal; } }

    public static bool TryGetLocal(out GlobalPosition point)
    {
        ILandingZonePort p = LandingZoneSlot.Current;
        if (p != null) return p.TryGetLocal(out point);
        point = default;
        return false;
    }

    public static void SetLocal(GlobalPosition point) { ILandingZonePort p = LandingZoneSlot.Current; if (p != null) p.SetLocal(point); }
    public static void ClearLocal() { ILandingZonePort p = LandingZoneSlot.Current; if (p != null) p.ClearLocal(); }
    public static float ReachM(bool halo, float heightAboveZone) { ILandingZonePort p = LandingZoneSlot.Current; return p != null ? p.ReachM(halo, heightAboveZone) : 0f; }

    public static void Bind(ILandingZonePort port) => LandingZoneSlot.Bind(port);

    public static void Unbind() => LandingZoneSlot.Unbind();

    public static void ResetForScene()
    {
        LandingZones.Clear();
    }

    public static void ClearBindings() => LandingZoneSlot.Unbind();
}
