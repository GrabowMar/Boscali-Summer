using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal enum HudZone { Log, Comms, Cue, Notice, Route, TargetCam, Map, Lane, Callout, BoardTop, BoardSpine, Feeds, Centre, Keys }

internal readonly struct ZoneRect
{
    public readonly float X, Y, W, H;
    public ZoneRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    public float Right => X + W;
    public float Bottom => Y + H;
    public bool Overlaps(in ZoneRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
}

internal static class HudZones
{
    public const float Margin = 12f, Gutter = 16f, RefHeight = 1080f, FullWidth = 1920f;
    private const float NarrowMin = 281f;

    public const float WideLog = 562f, CommsHeight = 154f;
    public const float StackW = 381f, StackTopH = 172f, StackSpineTop = 197f, SpineBottom = 666f;
    private const float CentreW = 740f;

    private enum Side { Left, Centre, Right }

    private static void Base(HudZone z, out Side side, out float x, out float y, out float w, out float h)
    {
        switch (z)
        {
            case HudZone.Log: side = Side.Left; x = 12; y = 12; w = 562; h = 101; break;
            case HudZone.Comms: side = Side.Left; x = 12; y = 129; w = 562; h = CommsHeight; break;
            case HudZone.Cue: side = Side.Left; x = 12; y = 299; w = 281; h = 96; break;
            case HudZone.Notice: side = Side.Left; x = 12; y = 411; w = 562; h = 16; break;
            case HudZone.Route: side = Side.Left; x = 12; y = 443; w = 281; h = 133; break;
            case HudZone.Keys: side = Side.Left; x = 12; y = 588; w = 281; h = 216; break;
            case HudZone.TargetCam: side = Side.Right; x = 1370; y = 889; w = 264; h = 167; break;
            case HudZone.Map: side = Side.Left; x = 12; y = 808; w = 281; h = 260; break;
            case HudZone.Lane: side = Side.Centre; x = 960f - TopCentre.Width * 0.5f; y = TopCentre.LineTop; w = TopCentre.Width; h = TopCentre.CardHeight; break;
            case HudZone.Callout: side = Side.Centre; x = 890; y = 641; w = 140; h = 38; break;
            // Default: the wide visor bar across the top right with the threat column under it; otherwise a strip under the game's weapon panel.
            case HudZone.BoardTop:
                side = Side.Right;
                if (HudLooks.Default) { x = 1105; y = 12; w = 803; h = 82; }
                else { x = 1534; y = 152; w = 374; h = 30; }
                break;
            case HudZone.BoardSpine: side = Side.Right; x = 1534; y = HudLooks.Default ? 107 : 190; w = 374; h = SpineBottom - y; break;
            case HudZone.Feeds: side = Side.Right; x = 1644; y = 714; w = 264; h = 342; break;
            default: side = Side.Centre; x = 960f - CentreW * 0.5f; y = 324; w = CentreW; h = 432; break;
        }
    }

    public static ZoneRect Ref(HudZone zone, float refW)
    {
        Base(zone, out Side side, out float x, out float y, out float w, out float h);
        if (side == Side.Right) x = refW - (FullWidth - x);
        else if (side == Side.Centre) x = refW * 0.5f + (x - 960f);
        if (zone == HudZone.Log || zone == HudZone.Comms || zone == HudZone.Notice)
        {
            float laneLeft = refW * 0.5f - TopCentre.Width * 0.5f;
            w = System.Math.Max(NarrowMin, System.Math.Min(WideLog, laneLeft - Gutter - Margin));
        }
        if (!Narrow(refW)) return new ZoneRect(x, y, w, h);

        float centreW = System.Math.Max(0f, System.Math.Min(CentreW, refW - 2f * (Margin + StackW + Gutter))), centreLeft = refW * 0.5f - centreW * 0.5f;
        switch (zone)
        {
            case HudZone.BoardTop when HudLooks.Default: return new ZoneRect(refW - Margin - StackW, Margin, StackW, StackTopH);
            case HudZone.BoardSpine when HudLooks.Default: return new ZoneRect(refW - Margin - StackW, StackSpineTop, StackW, SpineBottom - StackSpineTop);
            case HudZone.Centre: return new ZoneRect(centreLeft, y, centreW, h);
            case HudZone.Notice: return new ZoneRect(x, y, System.Math.Min(w, centreLeft - Gutter - Margin), h);
        }
        return new ZoneRect(x, y, w, h);
    }

    public static ZoneRect Of(HudZone zone, float canvasW, float canvasH)
    {
        if (canvasH <= 0f) return default;
        float k = canvasH / RefHeight;
        ZoneRect r = Ref(zone, canvasW / k);
        return new ZoneRect(r.X * k, r.Y * k, r.W * k, r.H * k);
    }

    public static float ColumnWidth(float refW) => Ref(HudZone.Comms, refW).W;
    public static bool Narrow(float refW) => refW < FullWidth - 0.5f;
    public static float CommsTop(float logBottom) => System.Math.Max(129f, logBottom + Gutter);
    public static float CueTop(float commsBottom) => System.Math.Max(299f, commsBottom + Gutter);
    public static float NoticeTop(float cueBottom) => System.Math.Max(411f, cueBottom + Gutter);

    public static bool NoticeFits(float noticeTop, bool routeShown)
    {
        Base(HudZone.Notice, out _, out _, out _, out _, out float h);
        Base(HudZone.Route, out _, out _, out float routeTop, out _, out _);
        return !routeShown || noticeTop + h + Gutter <= routeTop;
    }
}

internal static class HudText
{
    public static TextMeshProUGUI Make(Transform parent, string name, TMP_FontAsset font, Material material,
        TextAlignmentOptions alignment, float fontSize = 0f, TextOverflowModes overflow = TextOverflowModes.Overflow)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSharedMaterial = material;
        if (fontSize > 0f) text.fontSize = fontSize;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        if (overflow != TextOverflowModes.Overflow) text.overflowMode = overflow;
        text.raycastTarget = false;
        return text;
    }
}

internal static class FeedCorner
{
    public const float  Header = 18f, Strip = 16f;
    public const float ShelfText = 0f, StateInset = 0f;
    public const string CellHead = "<alpha=#CC>", CellTail = "<alpha=#FF> ";

    public static float PictureBottom(float bottom) => bottom + Strip;

    public static void Frame(AvQuadBuffer b, float left, float bottom, float right, float top, Rgba ink)
    {
        float picTop = top - Header;
        AvStrokes.Line(b, left, picTop, right, picTop, HudStroke.Hairline, ink.WithAlpha(HudInk.LineMid));
    }

    public static float StripPt(float width) => NativeType.Label;
}

internal static class LeftHudStack
{
    public const float Left = HudZones.Margin,  Inset = 12f, HeaderSize = NativeType.Label, BodySize = NativeType.Body;
    public static float LogBottom, CommsBottom;
    public static float NativeFeedBottomPx;
    public static float BootAlpha = 1f;
    public static float ShiftX, ShiftY;
    public static bool TearLeft;
    public static TMP_FontAsset Font;
    public static Material FontMaterial;

    public static float CommsTop => HudZones.CommsTop(LogBottom);
    public static float CueTop => HudZones.CueTop(Mathf.Max(LogBottom, CommsBottom));
}

internal static class TopCentre
{
    public const float Width = 312f, MaxWidth = 480f, Gap = 12f;
    public const float LineHeight = 52f, CardHeight = 66f, ChipHeight = 28f;
    // Between the top bar (ends y 94) and the heading tape, whose numbers start at y 197 since game 0.35: the 66 px ace card must fit too.
    public static float LineTop => HudLooks.Default ? 126f : 48f;
    public const float Pad = 14f, RowTop = 8f, RowHeight = 28f, WordGap = 12f, CallGap = 16f;
    public static float ExternalLift => HudLooks.Default ? 82f : 0f;
    public static float Lift;
    public static bool CardUp;
    public static bool LineUp;
    /// <summary>A warning (not a caution) holds the banner: comms dim and queue under it.</summary>
    public static bool WarningUp;

    public const float Stroke = HudStroke.Standard;
    public const float NamePt = NativeType.Emphasis, DetailPt = NativeType.Body, LabelPt = NativeType.Label, ValuePt = NativeType.Value, WarnPt = NativeType.Warning;
    public const float EnterS = 0.18f, ExitS = 0.12f, TypeS = 0.03f, OnsetS = 1f,  UrgentHz = 3f;

    public static bool Lit(float t, float hz) => t < 0f || t * hz % 1f < 0.62f;
    public static float BoxWidth(float contentW) => System.Math.Min(MaxWidth, contentW + Pad * 2f);
    public static float MiddleRoom(float boxW, float kindW, float callW) =>
        boxW - Pad * 2f - kindW - WordGap - (callW > 0f ? CallGap + callW : 0f);

    public static float LaneShift(float screenW, float screenH, float width, float top, float height, float boardLeft, float boardTop, float boardRight, float boardBottom)
    {
        if (!(screenH > 0f)) return 0f;
        float k = 1080f / screenH;
        return Shift(screenW * k, width, top, height, boardLeft * k, boardTop * k, boardRight * k, boardBottom * k);
    }

    public static float Shift(float screenW, float width, float top, float height, float boardLeft, float boardTop, float boardRight, float boardBottom)
    {
        float left = (screenW - width) * 0.5f, right = left + width;
        if (!(boardRight > boardLeft && boardBottom > boardTop)) return 0f;
        if (right <= boardLeft - Gap || left >= boardRight + Gap || top + height <= boardTop - Gap || top >= boardBottom + Gap) return 0f;
        float toLeft = boardLeft - Gap - right, toRight = boardRight + Gap - left;
        bool leftFits = left + toLeft >= 0f, rightFits = right + toRight <= screenW;
        if (leftFits && rightFits) return -toLeft < toRight ? toLeft : toRight;
        if (leftFits) return toLeft;
        if (rightFits) return toRight;
        return System.Math.Max(toLeft, -left);
    }
}
