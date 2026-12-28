using System;

namespace BoscaliSummer.Core.Ui;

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

/// <summary>Sizes and home places of the visor's blocks, in pixels at 1080p from the top left corner of a 1920 wide view.</summary>
internal static class HudZones
{
    public const float Margin = 12f, Gutter = 16f, Gap = 8f, RefHeight = 1080f, FullWidth = 1920f;
    /// <summary>Text never gets smaller than 14 px, nor so large that the blocks leave no sky.</summary>
    public const float MinK = 0.78f, MaxK = 1.5f, WideK = 1.04f, LeftMaxK = 1.15f;

    public const float WeaponW = 326f, DefenceW = 204f, SystemsW = 210f, InfoW = 184f, RowH = 88f;
    public const float BarW = WeaponW + DefenceW + SystemsW + InfoW, StackW = WeaponW + DefenceW, StackH = 2f * RowH + 4f;

    public const float ColumnW = 356f, ThreatH = 216f, ShotRow = 26f, WingH = 156f, GaugeH = 28f;
    public const int ShotRows = 6, MinShotRows = 2, GaugeRows = 2;

    /// <summary>The lane of the warnings ends where the numbers of the game's compass start.</summary>
    public const float LaneW = 448f, LaneH = 80f, LaneRim = 5f, CompassTop = 194f;

    public const float LogW = 562f, LogMinW = 281f, LogRow = 28f, RouteW = 340f, RouteH = 138f, KeyRow = 26f, KeysW = 281f;
    public const int LogRows = 4;

    /// <summary>The game's map stands below the left column, the camera cards and the damage picture below the right one.</summary>
    public const float MapTop = 760f, CardW = 276f, CardH = 204f, CardPitch = CardW + Margin, Floor = 1072f;

    // Half widths of what the game draws around the middle: its fuel arc to the left, its throttle and nozzle gauges to the right.
    private const float FuelSide = 425f, ThrottleSide = 442f;

    public static float KeepLeft(float width) => width * 0.5f - FuelSide;
    public static float KeepRight(float width) => width * 0.5f + ThrottleSide;
}

/// <summary>Where the blocks stand for one screen shape, instrument span, text size and bar layout. Every block has a size factor of its own.</summary>
internal readonly struct HudPlan
{
    public readonly bool Stack;
    public readonly float Width, Left, Right, BarK, ColumnK, LeftK, LaneK, CardK;
    public readonly ZoneRect Bar, Column, Lane, Log;

    public HudPlan(float width, float inset, float k, bool stack)
    {
        Width = width;
        Left = inset + HudZones.Margin;
        Right = width - Left;
        k = Clamp(k, HudZones.MinK, HudZones.MaxK);
        Stack = stack || Right - Left < HudZones.FullWidth - 2f * HudZones.Margin - 0.5f || k > HudZones.WideK;

        BarK = k;
        // Beside the stacked bar there is room for the event log and the warning lane.
        if (Stack) BarK = Clamp(k, HudZones.MinK, (Right - Left - HudZones.LogMinW - 2f * HudZones.Gap - HudZones.LaneW * HudZones.MinK) / HudZones.StackW);
        float barW = (Stack ? HudZones.StackW : HudZones.BarW) * BarK, barH = (Stack ? HudZones.StackH : HudZones.RowH) * BarK;
        Bar = new ZoneRect(Right - barW, HudZones.Margin, barW, barH);

        LeftK = Clamp(k, HudZones.MinK, System.Math.Min(HudZones.LeftMaxK, (HudZones.KeepLeft(width) - Left) / HudZones.RouteW));

        // The lane stands over the compass. The stacked bar may reach under it, and it steps aside to the left.
        float laneLeft = Left + HudZones.LogMinW + HudZones.Gap, laneRight = Stack ? Bar.X - HudZones.Gap : Right;
        float laneTop = Stack ? HudZones.Margin : Bar.Bottom + 6f;
        LaneK = Clamp(k, 0.7f, System.Math.Min((HudZones.CompassTop - HudZones.LaneRim - laneTop) / HudZones.LaneH, (laneRight - laneLeft) / HudZones.LaneW));
        float laneW = HudZones.LaneW * LaneK, laneH = HudZones.LaneH * LaneK;
        Lane = new ZoneRect(System.Math.Max(laneLeft, System.Math.Min(width * 0.5f - laneW * 0.5f, laneRight - laneW)), HudZones.CompassTop - HudZones.LaneRim - laneH, laneW, laneH);

        Log = new ZoneRect(Left, HudZones.Margin, Clamp(System.Math.Min(Lane.X, Bar.X) - 2f * HudZones.Gap - Left, HudZones.LogMinW, HudZones.LogW * System.Math.Max(1f, LeftK)), HudZones.LogRows * HudZones.LogRow * LeftK);

        CardK = Clamp(k, HudZones.MinK, 1f);
        float top = Bar.Bottom + HudZones.Gap;
        // With the fewest rows of shots the column still ends above the cards and the damage picture that stands on them.
        float least = HudZones.ThreatH + (1 + HudZones.MinShotRows) * HudZones.ShotRow + HudZones.WingH + HudZones.GaugeRows * HudZones.GaugeH + 3f * HudZones.Gap;
        ColumnK = Clamp(k, HudZones.MinK, System.Math.Min((Right - HudZones.KeepRight(width)) / HudZones.ColumnW, (AirframeTop(true) - top) / least));
        float columnW = HudZones.ColumnW * ColumnK;
        Column = new ZoneRect(Right - columnW, top, columnW, 0f);
    }

    public ZoneRect Card(int index) =>
        new ZoneRect(Right - (index * HudZones.CardPitch + HudZones.CardW) * CardK, HudZones.Floor - HudZones.CardH * CardK, HudZones.CardW * CardK, HudZones.CardH * CardK);

    /// <summary>The damage picture: bottom right, on top of the camera cards while they are up.</summary>
    public ZoneRect Airframe(bool cards)
    {
        float w = (cards ? 86f : 128f) * CardK, h = w * 1.4f, bottom = cards ? HudZones.Floor - HudZones.CardH * CardK - HudZones.Gap : HudZones.Floor - 8f;
        return new ZoneRect(Right - (cards ? 24f : 18f) * CardK - w, bottom - h, w, h);
    }

    private float AirframeTop(bool cards) => HudZones.Floor - HudZones.CardH * CardK - HudZones.Gap - (cards ? 86f * 1.4f * CardK : 0f);

    /// <summary>Rows of shots under their header that fit while the other pages of the column take this much height, in block pixels.</summary>
    public int ShotRows(bool cards, float others) =>
        (int)Clamp((AirframeTop(cards) - Column.Y) / ColumnK / HudZones.ShotRow - others / HudZones.ShotRow - 1f, HudZones.MinShotRows, HudZones.ShotRows);

    // The upper limit gives way to the lower one: too small to read is worse than a little too wide.
    private static float Clamp(float v, float min, float max) => System.Math.Max(min, System.Math.Min(max, v));
}

internal enum LeftBlock : byte { Log, Comms, Cue, Notice, Route, Keys }

/// <summary>The left column from the top down. A block keeps its own place and moves down only when one above it needs the room.</summary>
internal static class LeftColumn
{
    private static readonly float[] home = { HudZones.Margin, 130f, 300f, 378f, 436f, 584f };
    private static readonly float[] bottoms = new float[home.Length];

    /// <summary>Brightness of the blocks while the instruments start up.</summary>
    public static float BootAlpha = 1f;

    /// <summary>The menu that lies over the left side, in the view's pixels, or empty: what it would cover steps aside.</summary>
    public static ZoneRect Cover;
    public static bool Covered => Cover.W > 0f;

    public static float Top(LeftBlock block)
    {
        float top = home[(int)block];
        for (int i = 0; i < (int)block; i++) top = System.Math.Max(top, bottoms[i] + HudZones.Gap);
        return top;
    }

    /// <summary>Lower edge of a block that is up, or 0 for one that is not.</summary>
    public static void Set(LeftBlock block, float bottom) => bottoms[(int)block] = bottom;

    public static float Bottom(LeftBlock block) => bottoms[(int)block];

    public static void Reset()
    {
        Array.Clear(bottoms, 0, bottoms.Length);
        BootAlpha = 1f;
        Cover = default;
    }
}

/// <summary>What steps back while something more important is up.</summary>
internal static class HudFocus
{
    public const float Low = 0.6f, RiseS = 0.2f, FallS = 0.6f, HoldS = 5f;
    private static float until = float.NegativeInfinity;

    /// <summary>Brightness of what only informs: full in peace, lower from the first missile until some seconds after the last one.</summary>
    public static float Quiet { get; private set; } = 1f;

    public static void Step(bool danger, float now, float seconds)
    {
        if (danger) until = now + HoldS;
        bool low = now < until;
        float step = (1f - Low) * System.Math.Max(0f, seconds) / (low ? RiseS : FallS);
        Quiet = low ? System.Math.Max(Low, Quiet - step) : System.Math.Min(1f, Quiet + step);
    }

    public static void Reset()
    {
        until = float.NegativeInfinity;
        Quiet = 1f;
    }
}

/// <summary>The one lane over the compass: a warning takes it, the ace card waits for it, comms queue while a warning holds it.</summary>
internal static class TopCentre
{
    public const float LabelPt = NativeType.Label;
    /// <summary>The ace card, in pixels from the middle of the view, or empty.</summary>
    public static ZoneRect Card;
    public static bool CardUp => Card.W > 0f;
    public static bool LineUp;
    /// <summary>A warning (not a caution) holds the lane: comms dim and queue.</summary>
    public static bool WarningUp;
}
