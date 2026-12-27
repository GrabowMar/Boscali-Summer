namespace BoscaliSummer.Core.Ui;

internal enum HudZone { Log, Comms, Info, Shots, News, Task, Actions, Threat, Steer, Lane, Callout, Notice, Chips, Gauges, Keys, Wing, CardA, CardB }

internal readonly struct ZoneRect
{
    public readonly float X, Y, W, H;
    public ZoneRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    public float Right => X + W;
    public float Bottom => Y + H;
    public float MidX => X + W * 0.5f;
    public float MidY => Y + H * 0.5f;
    public bool Overlaps(in ZoneRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
}

/// <summary>
/// Where every block of the visor stands, in pixels at 1080p from the middle of the view, x right and y down. The two sides mirror each other:
/// left is what reaches you (events, comms, threats), right is what you do (sky, shots, steering). Top centre is the job in hand, under the
/// nose is the state of the aircraft. The middle and the space around it belong to the game's own symbology.
/// </summary>
internal static class HudZones
{
    public const float Margin = 12f, RefHeight = 1080f, Edge = 24f;
    public const float DialR = 84f, Row = 26f, KeyRow = 24f, CardW = 264f, CardH = 167f;
    public const int LogRows = 4, ShotRows = 5, KeyRows = 8, ActionRows = 2;
    /// <summary>Lower edge of the game's flat weapon panel and capacitor strip, for as long as the pilot keeps those instead of the mod's.</summary>
    public const float FlatPanelBottom = -390f;

    private const float Top = -516f, DialTop = -496f, DialSide = 282f, DialW = 224f;

    /// <summary>Lower edge of the game's flat message box while it is up, in the same coordinates; comms keep below it.</summary>
    public static float FeedBottom = float.NegativeInfinity;
    /// <summary>True while the game's flat weapon panel stands top right; the right column starts below it.</summary>
    public static bool FlatPanel;

    /// <summary>Width is the view at 1080p, inset moves the side columns in on wide screens, k is the size of the words.</summary>
    public static ZoneRect Of(HudZone zone, float width, float inset = 0f, float k = 1f)
    {
        float half = width * 0.5f, left = -half + inset + Edge, right = -left;
        // Both columns end before the dials beside the compass.
        float column = System.Math.Clamp(-514f - left, 180f, 520f), second = LogRows * Row * k + 16f;
        float rightTop = FlatPanel ? FlatPanelBottom : Top;
        switch (zone)
        {
            case HudZone.Log: return new ZoneRect(left, Top, column, LogRows * Row * k);
            // Ends above the countermeasure labels, as the shots end above the weapon.
            case HudZone.Comms: return new ZoneRect(left, Top + second, column, System.Math.Min(154f * k, -176f - Top - second));
            case HudZone.Info: return new ZoneRect(right - column, rightTop, column, 3f * Row * k);
            case HudZone.Shots: return new ZoneRect(right - column, rightTop + second, column, System.Math.Min((1 + ShotRows) * Row * k, -176f - rightTop - second));
            case HudZone.News: return new ZoneRect(-500f, -528f, 1000f, 20f * k);
            case HudZone.Task: return new ZoneRect(-280f, -528f + 23f * k, 560f, 34f * k);
            case HudZone.Actions: return new ZoneRect(-270f, -528f + 58f * k, 540f, ActionRows * Row * k);
            case HudZone.Threat: return new ZoneRect(-DialSide - DialW, DialTop, DialW, 2f * DialR + 6f + 2f * KeyRow * k);
            case HudZone.Steer: return new ZoneRect(DialSide, DialTop, DialW, 2f * DialR + 6f + 2f * KeyRow * k);
            case HudZone.Lane: return new ZoneRect(-400f, -222f, 800f, 56f * k);
            case HudZone.Callout: return new ZoneRect(-140f, 118f - 17f * k, 280f, 34f * k);
            case HudZone.Chips: return new ZoneRect(-330f, 124f + 17f * k, 660f, 28f * k);
            // Two rows; it comes and goes, so it stands below what stays.
            case HudZone.Notice: return new ZoneRect(-330f, 130f + 45f * k, 660f, 54f * k);
            case HudZone.Gauges: return new ZoneRect(512f, 118f * System.Math.Max(1f, k), System.Math.Max(0f, right - 512f), 66f * k);
            // Grows upwards: the game's map stands right below, the countermeasure labels to the right.
            case HudZone.Keys: return new ZoneRect(left, 212f - KeyRows * KeyRow * k, System.Math.Max(0f, System.Math.Min(290f, -526f - 120f * k - left)), KeyRows * KeyRow * k);
            // Between the game's map and the camera cards.
            case HudZone.Wing: return new ZoneRect(-half + 374f, 516f - 176f * k, System.Math.Min(560f, width - 692f - 2f * CardW), 176f * k);
            // Beside the game's damage schematic, which hugs the screen edge whatever the inset.
            case HudZone.CardA: return new ZoneRect(half - 286f - CardW, 349f, CardW, CardH);
            default: return new ZoneRect(half - 302f - 2f * CardW, 349f, CardW, CardH);
        }
    }
}

/// <summary>The one lane under the compass: an alert takes it, the ace card waits for it, comms queue while a warning holds it.</summary>
internal static class TopCentre
{
    public static bool CardUp;
    public static bool LineUp;
    /// <summary>A warning (not a caution) holds the lane: comms dim and queue.</summary>
    public static bool WarningUp;
}
