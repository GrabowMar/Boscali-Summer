using System;
using BoscaliSummer.Core.Ui;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// An anchor in the game's own list of nose HUD gauges. The game unfolds it at start-up, moves it to the visor when the pilot looks
/// away, and switches it off with its own gauges; the mod only draws on it.
/// </summary>
internal sealed class GlassMount : PhysicalHUDApp
{
    private static readonly Vector2 Centre = new Vector2(-255f, 167f);

    private static GlassMount mount;
    private RectTransform surface;

    public override Type LegacyAppType => null;
    public override void Refresh() { }

    /// <summary>Keeps a painter's surface on the mount. Coordinates stay view pixels, as on the visor.</summary>
    public static bool Ready(ref GlassPen pen, string name)
    {
        if (pen != null && pen.Alive) return true;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (mount == null || glass == null) return false;
        if (mount.surface == null) mount.surface = (RectTransform)HudGlass.Create(glass, mount.transform, "Surface", Vector2.zero).transform;
        return GlassPen.Ready(ref pen, mount.surface, name, Centre);
    }

    /// <summary>Adds the mount before the game's manager reads its list of gauges.</summary>
    public static void Raise(PhysicalHUDAppManager manager)
    {
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (glass == null || glass.HUDCenter == null || manager.GetComponentInChildren<GlassMount>(true) != null) return;
        var go = new GameObject("AngleOfAttack") { layer = glass.HMDCenter.gameObject.layer };
        go.transform.SetParent(manager.transform, false);
        float unit = HudGlass.Unit(glass);
        go.transform.SetPositionAndRotation(glass.HUDCenter.TransformPoint(new Vector3(Centre.x * unit, -Centre.y * unit, 0f)), glass.HUDCenter.rotation);
        mount = go.AddComponent<GlassMount>();
        mount.dockToVisorWhenOffBoresight = true;
    }
}
