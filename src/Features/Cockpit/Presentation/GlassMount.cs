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
    private const float NozzleGaugeWidth = 112f;

    public static GlassMount Weapons { get; private set; }
    public static GlassMount Countermeasures { get; private set; }

    private Vector2 centre;
    private float shift;
    private RectTransform surface;

    /// <summary>How far the block may reach to the right, in its own coordinates: the edge of the view, less what a nozzle gauge pushed it out.</summary>
    public static float RightEdge => HudGlass.View.x * 0.5f - HudZones.Edge - (Weapons != null ? Weapons.shift : 0f);

    public override Type LegacyAppType => null;
    public override void Refresh() { }

    /// <summary>Keeps a painter's surface on a mount. Coordinates stay view pixels, as on the visor.</summary>
    public static bool Ready(GlassMount mount, ref GlassPen pen, string name)
    {
        if (pen != null && pen.Alive) return true;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (mount == null || glass == null) return false;
        if (mount.surface == null) mount.surface = (RectTransform)HudGlass.Create(glass, mount.transform, "Surface", Vector2.zero).transform;
        return GlassPen.Ready(ref pen, mount.surface, name, mount.centre);
    }

    /// <summary>Adds the mounts before the game's manager reads its list of gauges.</summary>
    public static void Raise(PhysicalHUDAppManager manager)
    {
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (glass == null || glass.HUDCenter == null || manager.GetComponentInChildren<GlassMount>(true) != null) return;
        float shift = manager.GetComponentInChildren<PhysicalNozzleGauge>(true) != null ? NozzleGaugeWidth : 0f;
        Weapons = Add(glass, manager.transform, "Weapons", new Vector2(600f, 0f), shift);
        Countermeasures = Add(glass, manager.transform, "Countermeasures", new Vector2(-560f, 0f), 0f);
    }

    private static GlassMount Add(PhysicalHUDRoot glass, Transform parent, string name, Vector2 centre, float shift)
    {
        var go = new GameObject(name) { layer = glass.HMDCenter.gameObject.layer };
        go.transform.SetParent(parent, false);
        float unit = HudGlass.Unit(glass);
        var local = new Vector3((centre.x + shift) * unit, -centre.y * unit, 0f);
        go.transform.SetPositionAndRotation(glass.HUDCenter.TransformPoint(local), glass.HUDCenter.rotation);
        GlassMount mount = go.AddComponent<GlassMount>();
        mount.dockToVisorWhenOffBoresight = true;
        mount.centre = centre;
        mount.shift = shift;
        return mount;
    }
}
