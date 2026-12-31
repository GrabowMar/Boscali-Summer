using System;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum UnitMenuItem : byte
{
    View,
    Binoculars,
    NightVision,
    Turrets,
    Leave,
    NextUnit,
    Deploy,
    Cargo,
    Radar,
    FireMap,
    Launch,
    Load,
    Dive,
}

/// <summary>The unit radial: one ring holding only what this unit can do, clockwise from the top.</summary>
internal static class UnitMenu
{
    public const int MaxItems = 11;

    public static int Build(UnitHudSnapshot s, bool hasNextUnit, UnitMenuItem[] into)
    {
        int n = 0;
        into[n++] = UnitMenuItem.View;
        into[n++] = UnitMenuItem.Binoculars;
        into[n++] = UnitMenuItem.NightVision;
        if (s.WeaponSlotCount > 1) into[n++] = UnitMenuItem.Turrets;
        if (hasNextUnit) into[n++] = UnitMenuItem.NextUnit;
        if (s.CanDive) into[n++] = UnitMenuItem.Dive;
        else if (s.CanDeploy) into[n++] = UnitMenuItem.Deploy;
        else if (s.CanDeployCargo) into[n++] = UnitMenuItem.Cargo;
        if (s.HasOnboardRadar) into[n++] = UnitMenuItem.Radar;
        if (s.FireControlMap.Supported) into[n++] = UnitMenuItem.FireMap;
        if (s.CanLaunchDrone)
        {
            into[n++] = UnitMenuItem.Launch;
            into[n++] = UnitMenuItem.Load;
        }

        // Leaving always sits at the bottom, so it keeps its place and never neighbours VIEW.
        int bottom = (n + 1) / 2;
        for (int i = n; i > bottom; i--) into[i] = into[i - 1];
        into[bottom] = UnitMenuItem.Leave;
        return n + 1;
    }

    /// <summary>The sector under a pointer offset (x right, y up), or -1 inside the dead zone.</summary>
    public static int Pick(float x, float y, int count, float deadZone)
    {
        if (count <= 0 || x * x + y * y < deadZone * deadZone) return -1;
        float turn = MathF.Atan2(x, y) / (2f * MathF.PI);
        int i = (int)MathF.Round(turn * count);
        return (i % count + count) % count;
    }
}
