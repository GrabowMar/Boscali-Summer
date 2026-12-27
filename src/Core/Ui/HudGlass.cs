using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The game's 3D HUD as a drawing surface. A canvas made here is drawn by the game's HUD camera, so it glows and docks with the
/// game's own symbology. One canvas unit is one pixel at 1080p, at every resolution and zoom: the game moves the glass so that it always fills the view.
/// </summary>
internal static class HudGlass
{
    public const float Height = 1080f;

    /// <summary>True while the game draws its 3D HUD: flying, map closed, HUD not switched off.</summary>
    public static bool Up(out PhysicalHUDRoot glass)
    {
        glass = SceneSingleton<PhysicalHUDRoot>.i;
        return glass != null && glass.HUDOverlayCamera != null && glass.HUDOverlayCamera.isActiveAndEnabled;
    }

    /// <summary>World size of one canvas unit on the glass.</summary>
    public static float Unit(PhysicalHUDRoot glass) => 2f * glass.CollimatedHalfHeight / Height;

    /// <summary>The game's text size for the 3D HUD times the mod's own HUD size, whose normal value is 0.85.</summary>
    public static float K => Mathf.Clamp(PhysicalHUDScaling.TextFactor * (TacBoardState.Available ? TacBoardState.Scale / 0.85f : 1f), 0.7f, 1.5f);

    /// <summary>The whole view in canvas units.</summary>
    public static Vector2 View => new Vector2(Height * Screen.width / Mathf.Max(1, Screen.height), Height);

    /// <summary>A block's place for this screen shape, instrument span and text size.</summary>
    public static ZoneRect Zone(HudZone zone)
    {
        float width = View.x;
        return HudZones.Of(zone, width, HudFraming.Inset(width, Height, TacBoardState.Span), K);
    }

    public static Canvas Create(PhysicalHUDRoot glass, Transform parent, string name, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one * Unit(glass);
        rect.sizeDelta = size;
        go.layer = glass.HMDCenter.gameObject.layer;
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        return canvas;
    }
}
