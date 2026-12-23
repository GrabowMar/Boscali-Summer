using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

/// <summary>
/// The airfield circles over one of the game's own map pictures (the big map when the 3D chart is off; any other map
/// frame can use it). The native airport pictures stay where they are but unseen, so a click on one still does what the
/// game does.
/// </summary>
internal sealed class AirfieldMapLayer
{
    private struct Fact
    {
        public string Name;
        public AirfieldUse Use;
        public float Until;
    }

    private readonly Dictionary<Airbase, Fact> facts = new(32);
    private readonly List<AirbaseMapIcon> unseen = new(32);
    private readonly List<AirbaseMapIcon> drawn = new(32); // in the order of the marks
    private RectTransform root;
    private AvVector ink;
    private AirfieldMarks marks;

    /// <summary>Marks every airfield the game shows inside <paramref name="frame"/>, under or over its siblings.</summary>
    internal void Show(DynamicMap map, RectTransform frame, Airbase chosen, bool under, Vector2? pointer)
    {
        if (map == null || map.airbaseIconLookup == null || frame == null)
        {
            Hide();
            return;
        }
        if (root == null || root.parent != frame) Build(frame);
        if (under) root.SetAsFirstSibling();
        else root.SetAsLastSibling();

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
            Fact fact = Read(map, field);
            marks.Add(at, fact.Name, fact.Use, field.CurrentHQ == map.HQ ? AvInk.Friendly : AvInk.Hostile,
                icon == pointed, icon.isSelected || field == chosen);
            drawn.Add(icon);
        }
        marks.Layout(bounds, 1f);
        ink.Buffer.Clear();
        marks.Paint(ink.Buffer);
        ink.Commit();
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
        drawn.Clear();
        facts.Clear();
    }

    private Fact Read(DynamicMap map, Airbase field)
    {
        float now = Time.unscaledTime;
        if (facts.TryGetValue(field, out Fact fact) && now < fact.Until) return fact;
        fact = new Fact
        {
            Name = fact.Name ?? MfdAirbaseFormatter.Format(field),
            Use = AirfieldState.Use(field, map.HQ),
            Until = now + .5f
        };
        facts[field] = fact;
        return fact;
    }

    private void Build(RectTransform frame)
    {
        Destroy();
        root = AvLay.Child(frame, "BoscaliAirfields");
        AvLay.Fill(root);
        AvLay.Nest(root, false);
        ink = AvVector.Create(root, "Marks", AirfieldMarks.Room);
        ink.rectTransform.pivot = new Vector2(.5f, .5f); // same origin as the positions and the names
        marks = new AirfieldMarks(root);
    }
}
