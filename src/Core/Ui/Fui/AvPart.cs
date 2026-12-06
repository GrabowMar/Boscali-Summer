using System;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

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
    public static Color Ink => AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
    public static Color Dim => AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
    public static Color Muted => AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
    public static Color Hairline => AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
    public static Color Frame => AvStyleHost.FuiColor("frame", AvTheme.Frame);
    public static Color Select => AvStyleHost.FuiColor("select", AvTheme.Accent);
    public static Color Friendly => AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
    public static Color Hostile => AvStyleHost.FuiColor("hostile", AvTheme.Hostile);
    public static Color Inert => AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
    public static Color Raised => AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
    public static Color Surface => AvStyleHost.FuiColor("surface", AvTheme.Surface);
    public static Color Ground => AvStyleHost.FuiColor("ground", AvTheme.Ground);
    public static Color Key => AvStyleHost.FuiColor("key", AvTheme.RailInfo);
    public static Color Effort => AvStyleHost.FuiColor("effort", AvTheme.RailCaution);

    public static Color State(AvState s)
    {
        switch (s)
        {
            case AvState.Ready: return AvStyleHost.FuiColor("ready", AvTheme.RailReady);
            case AvState.Caution: return AvStyleHost.FuiColor("caution", AvTheme.RailCaution);
            case AvState.Danger: return AvStyleHost.FuiColor("danger", AvTheme.RailDanger);
            case AvState.Info: return AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            default: return AvStyleHost.FuiColor("inert", AvTheme.RailInert).WithAlpha(1f);
        }
    }
}
