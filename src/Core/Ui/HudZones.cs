using System;

namespace BoscaliSummer.Core.Ui;

using Math = System.Math;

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
    public const float Margin = 0f, Gap = 8f, RefHeight = 1080f, FullWidth = 1920f;
    /// <summary>Text never gets smaller than 14 px, nor so large that the blocks leave no sky.</summary>
    public const float MinK = 0.78f, MaxK = 1.5f, WideK = 1.04f, LeftMaxK = 1.15f;

    public const float WeaponW = 440f, DefenceW = 220f, SystemsW = 172f, InfoW = 184f, RowH = 104f, PlateGap = 16f;
    public const float BarW = WeaponW + DefenceW + SystemsW + InfoW, StackW = WeaponW + DefenceW, LowRowH = 84f, StackH = RowH + 4f + LowRowH;

    public const float ColumnW = 356f, ThreatH = 256f, ShotRow = 26f, WingH = 156f, GaugeH = 28f;
    public const int ShotRows = 6, MinShotRows = 1, GaugeRows = 2;

    /// <summary>Both sides are one frame, mirrored. Counted from the edge: signs, words, the axis of every round instrument, and where the large figures beside them begin.</summary>
    public const float SignX = 22f, TextX = 40f, AxisX = 110f, FigureX = 224f;
    /// <summary>Lines of the top strip, the same in the event log and in the bar.</summary>
    public const float TopLine = 18f, TopStep = 27f;

    /// <summary>The two round instruments, route on the left and radar warning on the right: same height, same size at all times.</summary>
    public const float DialY = 140f, DialR = 92f;
    /// <summary>Every page of the right column has a place of its own, counted from the column's top, whether or not the others are up.</summary>
    public const float WingTop = ThreatH + Gap, GaugeTop = WingTop + WingH + Gap, ShotTop = GaugeTop + GaugeRows * GaugeH + 4f + Gap, ShotPad = 28f;

    /// <summary>The lane of the warnings ends where the numbers of the game's compass start.</summary>
    public const float LaneW = 448f, LaneH = 80f, LaneRim = 5f, CompassTop = 194f;

    public const float LogW = 640f, LogMinW = 281f, RouteW = 340f, WideRouteW = 490f, RouteH = 138f, KeyRow = 24.5f, MinKeyRow = 20.5f, KeysBottom = 736f, KeysW = 281f;

    /// <summary>The game's map stands below the left column, the camera cards and the damage picture below the right one.</summary>
    public const float CardW = 276f, CardH = 204f, CardPitch = CardW + Gap, Floor = 1080f;

    /// <summary>Speech is a plate that stands on the lower edge of the screen, between the map and the camera pictures.</summary>
    public const float SpeechW = 780f;

    /// <summary>The game's map fills the lower left corner, wider than it is high.</summary>
    public const float MapH = 312f, MapMinW = 312f, MapMaxW = 440f;
    public static float MapW(float width) => Math.Max(MapMinW, Math.Min(MapMaxW, width * 0.23f));

    // Half widths of what the game draws around the middle: its fuel arc to the left, its throttle and nozzle gauges to the right.
    private const float FuelSide = 425f, ThrottleSide = 442f;

    public static float KeepLeft(float width) => width * 0.5f - FuelSide;
    public static float KeepRight(float width) => width * 0.5f + ThrottleSide;
}

/// <summary>Where the blocks stand for one screen shape, instrument span, text size and bar layout. Every block has a size factor of its own.</summary>
internal readonly struct HudPlan
{
    public readonly bool Stack;
    public readonly float Width, Left, Right, BarK, ColumnK, LeftK, LaneK, CardK, RouteW;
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

        LeftK = Clamp(k, HudZones.MinK, Math.Min(HudZones.LeftMaxK, (HudZones.KeepLeft(width) - Left) / HudZones.RouteW));

        // On a narrow screen the route keeps its small dial, or it would reach the game's fuel arc.
        RouteW = HudZones.WideRouteW * LeftK <= HudZones.KeepLeft(width) - Left ? HudZones.WideRouteW : HudZones.RouteW;

        // The lane stands over the compass. The stacked bar may reach under it, and it steps aside to the left.
        float laneLeft = Left + HudZones.LogMinW + HudZones.Gap, laneRight = Stack ? Bar.X - HudZones.Gap : Right;
        float laneTop = Stack ? HudZones.Margin : Bar.Bottom + 6f;
        LaneK = Clamp(k, 0.7f, Math.Min((HudZones.CompassTop - HudZones.LaneRim - laneTop) / HudZones.LaneH, (laneRight - laneLeft) / HudZones.LaneW));
        float laneW = HudZones.LaneW * LaneK, laneH = HudZones.LaneH * LaneK;
        Lane = new ZoneRect(Math.Max(laneLeft, Math.Min(width * 0.5f - laneW * 0.5f, laneRight - laneW)), HudZones.CompassTop - HudZones.LaneRim - laneH, laneW, laneH);

        Log = new ZoneRect(Left, HudZones.Margin, Clamp(Math.Min(Lane.X, Bar.X) - 2f * HudZones.Gap - Left, HudZones.LogMinW, HudZones.LogW * Math.Max(1f, LeftK)), HudZones.RowH * LeftK);

        CardK = Clamp(k, HudZones.MinK, 1f);
        float top = Bar.Bottom + HudZones.Gap;
        // With the fewest rows of shots the column still ends above the cards and the damage picture that stands on them.
        float least = HudZones.ShotTop + HudZones.MinShotRows * HudZones.ShotRow + HudZones.ShotPad;
        ColumnK = Clamp(k, HudZones.MinK, Math.Min((Right - HudZones.KeepRight(width)) / HudZones.ColumnW, (AirframeTop(true) - top) / least));
        float columnW = HudZones.ColumnW * ColumnK;
        Column = new ZoneRect(Right - columnW, top, columnW, 0f);
    }

    public ZoneRect Card(int index) =>
        new ZoneRect(Right - (index * HudZones.CardPitch + HudZones.CardW) * CardK, HudZones.Floor - HudZones.CardH * CardK, HudZones.CardW * CardK, HudZones.CardH * CardK);

    /// <summary>The damage picture on the right edge: at the floor, or on top of the camera cards while they are up. A hurt aircraft is shown larger, as far as the column leaves room.</summary>
    public ZoneRect Airframe(bool cards, float hurt = 0f)
    {
        float floor = cards ? HudZones.Floor - HudZones.CardH * CardK - HudZones.Gap : HudZones.Floor - 12f;
        float least = Column.Y + (HudZones.ShotTop + HudZones.MinShotRows * HudZones.ShotRow + HudZones.ShotPad) * ColumnK;
        float small = (cards ? 86f : 112f) * CardK, large = Math.Max(small, Math.Min((cards ? 124f : 184f) * CardK, (floor - least) / 1.4f));
        float w = small + (large - small) * hurt, h = w * 1.4f;
        return new ZoneRect(Right - 24f * CardK - w, floor - h, w, h);
    }

    private float AirframeTop(bool cards) => HudZones.Floor - HudZones.CardH * CardK - HudZones.Gap - (cards ? 86f * 1.4f * CardK : 0f);

    /// <summary>Rows of shots that fit below the other pages.</summary>
    public int ShotRows(bool cards, float hurt = 0f) =>
        (int)Clamp((((cards ? Airframe(true, hurt).Y : AirframeTop(false)) - Column.Y) / ColumnK - HudZones.ShotTop - HudZones.ShotPad) / HudZones.ShotRow + 0.01f, HudZones.MinShotRows, HudZones.ShotRows);

    // The upper limit gives way to the lower one: too small to read is worse than a little too wide.
    private static float Clamp(float v, float min, float max) => Math.Max(min, Math.Min(max, v));
}

internal enum LeftBlock : byte { Log, Route, Cue, Notice, Keys }

/// <summary>The left column from the top down. Every home is level with one on the right: the route with the radar warning, news with the gauges. A block keeps its own place and moves down only when one above it needs the room.</summary>
internal static class LeftColumn
{
    private static readonly float[] home =
    {
        HudZones.Margin, HudZones.RowH + HudZones.Gap,
        HudZones.RowH + HudZones.Gap + HudZones.GaugeTop, HudZones.RowH + HudZones.Gap + HudZones.GaugeTop, HudZones.RowH + HudZones.Gap + HudZones.GaugeTop,
    };
    private static readonly float[] bottoms = new float[home.Length];

    /// <summary>Brightness of the blocks while the instruments start up.</summary>
    public static float BootAlpha = 1f;

    /// <summary>Lower edge of the notice, wherever it stands, or 0 while there is none.</summary>
    public static float NoticeBottom;
    public static bool NoticeUp => NoticeBottom > 0f;

    public static float Top(LeftBlock block)
    {
        float top = home[(int)block];
        for (int i = 0; i < (int)block; i++) top = Math.Max(top, (bottoms[i] > 0f ? bottoms[i] + HudZones.Gap : 0f));
        return top;
    }

    /// <summary>Lower edge of a block that is up, or 0 for one that is not.</summary>
    public static void Set(LeftBlock block, float bottom) => bottoms[(int)block] = bottom;

    public static float Bottom(LeftBlock block) => bottoms[(int)block];

    /// <summary>Where the last block that is up ends, or 0.</summary>
    public static float Lowest
    {
        get
        {
            float low = NoticeBottom;
            foreach (float bottom in bottoms) low = Math.Max(low, bottom);
            return low;
        }
    }

    public static void Reset()
    {
        Array.Clear(bottoms, 0, bottoms.Length);
        BootAlpha = 1f;
        NoticeBottom = 0f;
    }
}

/// <summary>How a block of a column moves: one that is up glides to its new place, a new one waits for the room and then lights up there.</summary>
internal struct BlockGlide
{
    public const float WaitS = 0.1f, RiseS = 0.3f;
    private const float LagS = 0.07f;
    private float at, age;
    private bool up;

    public bool Moving { get; private set; }

    public readonly float Alpha
    {
        get
        {
            float v = Math.Max(0f, Math.Min(1f, (age - WaitS) / (RiseS - WaitS)));
            return v * v * (3f - 2f * v);
        }
    }

    /// <summary>The top of the block now, before it is drawn. Still means no movement at all.</summary>
    public float Step(float target, float seconds, bool still)
    {
        if (still || !up) at = target;
        else at += (target - at) * (1f - (float)Math.Exp(-seconds / LagS));
        if (Math.Abs(target - at) < 0.5f) at = target;
        age = still ? RiseS : up ? age + seconds : 0f;
        Moving = up && (at != target || age < RiseS);
        return at;
    }

    /// <summary>Whether the block was drawn, after it.</summary>
    public void Land(bool drawn)
    {
        Moving = drawn && (Moving || age < RiseS);
        up = drawn;
    }
}

/// <summary>What steps back while something more important is up.</summary>
internal static class HudFocus
{
    public const float Low = 0.45f, RiseS = 0.2f, FallS = 0.6f, HoldS = 5f;
    private const float NewsS = 6f, SettleS = 2f;
    private static float until = float.NegativeInfinity;

    /// <summary>Brightness of a line of news by its age: full while it is new, then it steps back.</summary>
    public static float Settle(float age) => 1f - (1f - Low) * Math.Max(0f, Math.Min(1f, (age - NewsS) / SettleS));

    /// <summary>Brightness of what only informs: full in peace, lower from the first missile until some seconds after the last one.</summary>
    public static float Quiet { get; private set; } = 1f;

    public static void Step(bool danger, float now, float seconds)
    {
        if (danger) until = now + HoldS;
        bool low = now < until;
        float step = (1f - Low) * Math.Max(0f, seconds) / (low ? RiseS : FallS);
        Quiet = low ? Math.Max(Low, Quiet - step) : Math.Min(1f, Quiet + step);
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
    /// <summary>The ace card, in pixels from the middle of the view, or empty.</summary>
    public static ZoneRect Card;
    public static bool CardUp => Card.W > 0f;
    public static bool LineUp;
    /// <summary>A warning (not a caution) holds the lane: comms dim and queue.</summary>
    public static bool WarningUp;
}
