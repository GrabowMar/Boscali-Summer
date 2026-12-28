using System;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Base class of every panel widget: it measures its height for a given width, is placed in a slot, recolours on a theme
/// change and tells the surrounding layout when its size changed.
/// </summary>
public abstract class AvPart
{
    public RectTransform Rect { get; protected set; }

    public float Grow;
    public virtual float Measure(float width) => Rect != null ? Rect.rect.height : 0f;
    public virtual void Place(AvSlot slot) { if (Rect != null) AvLay.Place(Rect, slot); }
    public virtual void Restyle() { }

    internal AvFlow Owner;
    internal AvPart Parent;
    internal float PlacedWidth = -1f, PlacedHeight = -1f;
    internal bool PlacedShown = true;

    public bool Shown => Rect == null || Rect.gameObject.activeSelf;

    public void Changed() { if (Owner != null) Owner.MarkChanged(this); else Parent?.Changed(); }

    public void SetShown(bool shown)
    {
        if (Rect == null || Rect.gameObject.activeSelf == shown) return;
        Rect.gameObject.SetActive(shown);
        Changed();
    }
}

internal sealed class AvRestyleHook : AvPart
{
    private readonly Action restyle;
    public AvRestyleHook(Action restyle) { this.restyle = restyle; }
    public override void Restyle() => restyle();
    public override void Place(AvSlot slot) { }
}

public static class AvInk
{
    public static Color Ink => AvTheme.Unity(AvStyleHost.Palette.Ink);
    public static Color Dim => AvTheme.Unity(AvStyleHost.Palette.InkDim);
    public static Color Muted => AvTheme.Unity(AvStyleHost.Palette.InkMuted);
    public static Color Hairline => AvTheme.Unity(AvStyleHost.Palette.Hairline);
    public static Color Frame => AvTheme.Unity(AvStyleHost.Palette.Frame);
    public static Color Select => AvTheme.Unity(AvStyleHost.Palette.Select);
    public static Color Friendly => AvTheme.Unity(AvStyleHost.Palette.RoleFriendly);
    public static Color Hostile => AvTheme.Unity(AvStyleHost.Palette.RoleHostile);
    public static Color Inert => AvTheme.Unity(AvStyleHost.Palette.SurfaceInert);
    public static Color Raised => AvTheme.Unity(AvStyleHost.Palette.SurfaceRaised);
    public static Color Surface => AvTheme.Unity(AvStyleHost.Palette.Surface);
    public static Color Ground => AvTheme.Unity(AvStyleHost.Palette.Ground);
    public static Color Key => AvTheme.Unity(AvStyleHost.Palette.Key);

    public static Color State(AvState s) => AvTheme.Unity(AvStyleHost.Palette.State(s));
}
