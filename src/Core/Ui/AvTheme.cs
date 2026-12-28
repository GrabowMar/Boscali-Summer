using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The colours our pages paint with: friendly, hostile, warning and alert follow the game's active colour theme every
/// frame, surfaces and text come from fixed design values.
/// </summary>
public static class AvTheme
{
    public delegate bool LiveThemeReader(
        out object themeKey,
        out Color accent,
        out Color friendly,
        out Color warning,
        out Color alert,
        out Color hostile,
        out Color neutral,
        out Color selected);

    public static LiveThemeReader ReadLiveTheme { get; set; }

    private static int cachedFrame = -1;
    private static int liveRevision;
    private static object lastThemeKey;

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
        LiveThemeReader reader = ReadLiveTheme;
        if (reader == null) return;
        try
        {
            if (!reader(
                out object nextKey,
                out Color nextAccent,
                out Color nextFriendly,
                out Color nextWarning,
                out Color nextAlert,
                out Color nextHostile,
                out Color nextNeutral,
                out Color nextSelected))
                return;

            if (ReferenceEquals(nextKey, lastThemeKey) &&
                accent == nextAccent && friendly == nextFriendly &&
                warning == nextWarning && alert == nextAlert &&
                hostile == nextHostile && neutral == nextNeutral &&
                selected == nextSelected)
                return;

            lastThemeKey = nextKey;
            accent = nextAccent;
            friendly = nextFriendly;
            warning = nextWarning;
            alert = nextAlert;
            hostile = nextHostile;
            neutral = nextNeutral;
            selected = nextSelected;
            liveRevision++;
        }
        catch (System.Exception ex)
        {
            AvStyleHost.WarnOnce("AvTheme.Live", ex);
        }
    }

    public static Color Accent { get { RefreshLive(); return accent; } }
    public static Color Friendly { get { RefreshLive(); return friendly; } }
    public static Color Warning { get { RefreshLive(); return warning; } }
    public static Color Alert { get { RefreshLive(); return alert; } }
    public static Color Hostile { get { RefreshLive(); return hostile; } }
    public static Color Neutral { get { RefreshLive(); return neutral; } }
    public static Color Selected { get { RefreshLive(); return selected; } }
    public static readonly Color Picked = new Color(1f, 0.72f, 0f, 1f);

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
}
