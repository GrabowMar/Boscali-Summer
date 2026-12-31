using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The airfield circles over one of the game's own map pictures (the big map when the 3D chart is off; any other map
/// frame can use it). The native airport pictures stay where they are but unseen, so a click on one still does what the
/// game does.
/// </summary>
internal sealed class AirfieldMapLayer
{
    private readonly List<AirbaseMapIcon> unseen = new(32);
    private readonly List<AirbaseMapIcon> drawn = new(32); // in the order of the marks
    private RectTransform root;
    private AvVector ink;
    private AirfieldMarks marks;
    private int drawnSignature = int.MinValue;
    private int drawnStyleGen = -1;

    /// <summary>Marks every airfield the game shows inside <paramref name="frame"/>, under or over its siblings.</summary>
    internal void Show(DynamicMap map, RectTransform frame, Airbase chosen, bool under, Vector2? pointer)
    {
        if (map == null || map.airbaseIconLookup == null || frame == null)
        {
            Hide();
            return;
        }
        if (root == null || root.parent != frame) Build(frame);
        if (under) AvBind.SiblingFirst(root);
        else AvBind.SiblingLast(root);

        // The ring shows on the field a click would pick, by the marks of the last frame.
        int over = pointer.HasValue ? marks.Hit(pointer.Value) : -1;
        AirbaseMapIcon pointed = over >= 0 ? drawn[over] : null;
        marks.Clear();
        unseen.Clear();
        drawn.Clear();
        Rect bounds = root.rect;
        foreach (var entry in map.airbaseIconLookup)
        {
            Airbase field = entry.Key;
            AirbaseMapIcon icon = entry.Value;
            if (field == null || icon == null || icon.airbase != field || icon.iconImage == null || !icon.iconImage.isActiveAndEnabled) continue;
            icon.iconImage.canvasRenderer.SetAlpha(0f);
            unseen.Add(icon);
            Vector2 at = root.InverseTransformPoint(icon.iconImage.transform.position);
            if (!bounds.Contains(at)) continue;
            bool ring = MapAirfields.Ringed(field, icon.isSelected, chosen, out bool home);
            marks.Add(at, AirfieldState.Name(field, map.HQ), AirfieldState.Use(field, map.HQ),
                field.CurrentHQ == map.HQ ? AvInk.Friendly : AvInk.Hostile, icon == pointed, ring, named: false, home: home);
            drawn.Add(icon);
        }
        if (drawn.Count == 0)
        {
            AvBind.Active(root, false);
            return;
        }
        marks.Layout(bounds, 1f);
        int styleGen = AvStyleHost.FuiGeneration;
        if (marks.Signature != drawnSignature || styleGen != drawnStyleGen)
        {
            drawnSignature = marks.Signature;
            drawnStyleGen = styleGen;
            ink.Buffer.Clear();
            marks.Paint(ink.Buffer);
            ink.Commit();
        }
        AvBind.Active(root, true);
    }

    /// <summary>The airfield whose circle or name is under a screen point, as drawn last; null for none.</summary>
    internal AirbaseMapIcon At(Vector2 screen, Camera eye)
    {
        if (root == null || !root.gameObject.activeInHierarchy ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, eye, out Vector2 at)) return null;
        int i = marks.Hit(at);
        return i >= 0 && drawn[i] != null ? drawn[i] : null;
    }

    internal void Hide()
    {
        foreach (AirbaseMapIcon icon in unseen)
            if (icon != null && icon.iconImage != null) icon.iconImage.canvasRenderer.SetAlpha(1f);
        unseen.Clear();
        if (root != null) AvBind.Active(root, false);
    }

    internal void Destroy()
    {
        Hide();
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
        ink = null;
        marks = null;
        drawnSignature = int.MinValue;
        drawnStyleGen = -1;
        drawn.Clear();
    }

    private void Build(RectTransform frame)
    {
        Destroy();
        root = AvLay.Child(frame, "BoscaliAirfields");
        AvLay.Fill(root);
        // Keep TexCoord1|2 local to this sub-canvas (for AirfieldMarks TMP labels) without mutating DynamicMap's root canvas.
        if (!root.TryGetComponent<Canvas>(out Canvas c)) c = root.gameObject.AddComponent<Canvas>();
        c.overrideSorting = false;
        c.pixelPerfect = false;
        c.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        ink = AvVector.Create(root, "Marks", AirfieldMarks.Room);
        ink.rectTransform.pivot = new Vector2(.5f, .5f); // same origin as the positions and the names
        marks = new AirfieldMarks(root);
    }
}
