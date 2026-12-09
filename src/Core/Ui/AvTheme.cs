using NuclearOption.UIStyleSystem;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvTheme
{
    private static int cachedFrame = -1;
    private static int liveRevision;
    private static ThemeGroup lastGroup;
    private static ColorTheme lastTheme;

    private static Color accent = new Color(0.30f, 1.00f, 0.35f, 1f);
    private static Color friendly = new Color(0.45f, 0.95f, 0.55f, 1f);
    private static Color warning = new Color(1.00f, 0.55f, 0.20f, 1f);
    private static Color alert = new Color(1.00f, 0.18f, 0.12f, 1f);
    private static Color hostile = new Color(1.00f, 0.08f, 0.04f, 1f);
    private static Color neutral = new Color(0.50f, 0.50f, 0.50f, 1f);
    private static Color selected = new Color(0.30f, 1.00f, 0.35f, 1f);

    internal static int LiveRevision
    {
        get
        {
            RefreshLive();
            return liveRevision;
        }
    }

    private static void RefreshLive()
    {
        int frame = Time.frameCount;
        if (cachedFrame == frame) return;
        cachedFrame = frame;
        try
        {
            ThemeGroup active = ThemeManager.Active;
            ColorTheme theme = active != null ? active.ColorTheme : null;
            if (theme == null) return;
            if (active == lastGroup && theme == lastTheme &&
                accent == theme.AllClear && friendly == theme.MapIconFriendly &&
                warning == theme.Warning && alert == theme.Alert &&
                hostile == theme.HudUnitHostile && neutral == theme.HudUnitNeutral &&
                selected == theme.HudUnitSelected)
                return;

            lastGroup = active;
            lastTheme = theme;
            accent = theme.AllClear;
            friendly = theme.MapIconFriendly;
            warning = theme.Warning;
            alert = theme.Alert;
            hostile = theme.HudUnitHostile;
            neutral = theme.HudUnitNeutral;
            selected = theme.HudUnitSelected;
            liveRevision++;
        }
        catch (System.Exception ex)
        {
            ModLog.WarnOnce("AvTheme.Live", ex);
        }
    }

    public static Color Accent { get { RefreshLive(); return accent; } }
    public static Color Friendly { get { RefreshLive(); return friendly; } }
    public static Color Warning { get { RefreshLive(); return warning; } }
    public static Color Alert { get { RefreshLive(); return alert; } }
    public static Color Hostile { get { RefreshLive(); return hostile; } }
    public static Color Neutral { get { RefreshLive(); return neutral; } }
    public static Color Selected { get { RefreshLive(); return selected; } }
    public static readonly Color Picked = new Color(0xE5 / 255f, 0x84 / 255f, 1f, 1f);
    public static readonly Color Bg = new Color(0x08 / 255f, 0x0C / 255f, 0x11 / 255f, 1f);

    public static Color TextPrimary => Unity(AvTokens.TextPrimary);
    public static Color Dim => Unity(AvTokens.TextDim);
    public static Color Disabled => Unity(AvTokens.TextMuted);
    public static Color TextInk => Unity(AvTokens.TextInk);
    public static Color Frame => Unity(AvTokens.Frame);
    public static Color Hairline => Unity(AvTokens.Hairline);
    public static Color Surface => Unity(AvTokens.Surface);
    public static Color SurfaceRaised => Unity(AvTokens.SurfaceRaised);
    public static Color SurfaceInert => Unity(AvTokens.SurfaceInert);
    public static Color SurfaceSunken => Unity(AvTokens.Ground);
    public static Color Ground => Unity(AvTokens.Ground);

    public static Color RailReady => Accent;
    public static Color RailCaution => Warning;
    public static Color RailDanger => Alert;
    public static Color RailInfo => Unity(AvTokens.RailInfo);
    public static Color RailInert => Unity(AvTokens.RailInert);

    public static Color Unity(Rgba c) => new Color(c.R, c.G, c.B, c.A);

    public static Rgba ToRgba(this Color c) => new Rgba(c.r, c.g, c.b, c.a);

    public static Color WithAlpha(this Color color, float alpha) =>
        new Color(color.r, color.g, color.b, alpha);

    public static string Truncate(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= max ? s : s.Substring(0, max);
    }
}
