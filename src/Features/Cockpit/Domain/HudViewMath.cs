using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal readonly struct RectF
{
    public readonly float CenterX, CenterY, Width, Height;

    public RectF(float centerX, float centerY, float width, float height)
    {
        CenterX = centerX;
        CenterY = centerY;
        Width = Math.Max(0f, width);
        Height = Math.Max(0f, height);
    }

    public float Left => CenterX - Width * 0.5f;
    public float Right => CenterX + Width * 0.5f;
    public float Top => CenterY + Height * 0.5f;
    public float Bottom => CenterY - Height * 0.5f;

    public RectF WithCenter(float x, float y) => new RectF(x, y, Width, Height);
}

/// <summary>
/// Places the third-person speed, altitude and heading boxes clear of your aircraft and the Tac Board, and the target and
/// missile camera cards, which also show in cockpit view.
/// </summary>
internal static class ThirdPersonHudLayout
{
    public const float BoxWidth = 120f, BoxHeight = 56f;
    public const float HdgWidth = 100f, HdgHeight = 32f;
    public const float BarWidth = 6f, BarHeight = 56f, BarGap = 5f;

    public const float BoxOffsetXFraction = 0.17f;
    public const float HdgOffsetYFraction = 0.30f;

    public const float FrameWidthFraction = 0.32f;
    public const float FrameHeightFraction = 0.30f;

    public const float GuardMargin = 6f;
    public const float SafeMargin = 24f;

    public const float NativeTextSize = 40f, MinScale = 0.75f, MaxScale = 1.6f;

    public static float TextScale(float hudTextSize) =>
        float.IsNaN(hudTextSize) || hudTextSize <= 0f ? 1f : Math.Max(MinScale, Math.Min(MaxScale, hudTextSize / NativeTextSize));

    public const float TargetCardWidth = 264f;

    public const float CardGap = 16f;
    public const float TargetCardAspect = 16f / 9f;
    public const float TargetCardHeaderHeight = 18f;

    public static RectF AircraftFrame(float width, float height)
    {
        float h = FrameHeightFraction * height;
        float centerY = -height * 0.5f + h * 0.5f;
        return new RectF(0f, centerY, FrameWidthFraction * width, h);
    }

    private const float BarClear = BarGap + BarWidth;

    // The native nozzle sits just outside the central flight instruments. Cap the rail
    // relative to viewport height so a wide screen or large text can't push it underneath.
    private static float BoxOffset(float width, float height) =>
        Math.Min(BoxOffsetXFraction * width, Math.Max(BoxWidth, height / 3f - BoxWidth * 0.5f - BarClear));

    public static RectF SpeedBox(float width, float height, RectF board = default) => SideBox(-1f, width, height, board);

    public static RectF AltitudeBox(float width, float height, RectF board = default) => SideBox(1f, width, height, board);

    // The pair shares the lower of its two dodged heights, so the board pushing one box down never staggers SPD against ALT.
    private static RectF SideBox(float side, float width, float height, RectF board)
    {
        RectF own = Dodged(side, width, height, board), other = Dodged(-side, width, height, board);
        return own.WithCenter(own.CenterX, Math.Min(own.CenterY, other.CenterY));
    }

    private static RectF Dodged(float side, float width, float height, RectF board) =>
        KeepClear(KeepClearOf(new RectF(side * BoxOffset(width, height), 0f, BoxWidth, BoxHeight), board, GuardMargin + BarClear), AircraftFrame(width, height));

    public static RectF HeadingBox(float width, float height, RectF board = default) =>
        KeepClear(KeepClearOf(new RectF(0f, HdgOffsetYFraction * height, HdgWidth, HdgHeight), board, GuardMargin), AircraftFrame(width, height));

    public const float BarLabelDrop = 21f, BarLabelHalfWidth = 46f;

    public static RectF AltitudeBlock(float width, float height, RectF board = default)
    {
        RectF box = AltitudeBox(width, height, board);
        float right = SideBar(box, outwardIsLeft: false).CenterX + BarLabelHalfWidth, bottom = box.Bottom - BarLabelDrop;
        return new RectF((box.Left + right) * 0.5f, (box.Top + bottom) * 0.5f, right - box.Left, box.Top - bottom);
    }

    public static RectF SideBar(RectF box, bool outwardIsLeft)
    {
        float x = outwardIsLeft ? box.Left - BarGap - BarWidth * 0.5f : box.Right + BarGap + BarWidth * 0.5f;
        return new RectF(x, box.CenterY, BarWidth, BarHeight);
    }

    public const float CardHeight = TargetCardHeaderHeight + TargetCardWidth / TargetCardAspect;

    private static float RightColumnX(float width) => width * 0.5f - HudZones.Margin - TargetCardWidth * 0.5f;

    private static float FloorY(float height) => -height * 0.5f + SafeMargin;

    private static bool InRightColumn(RectF card, float rightCx) =>
        card.Height > 0f && Math.Abs(card.CenterX - rightCx) < TargetCardWidth * 0.5f;

    public static RectF TargetCard(float width, float height, bool visible, RectF uav = default, RectF board = default, RectF keepOff = default)
    {
        if (!visible) return new RectF(RightColumnX(width), FloorY(height), TargetCardWidth, 0f);
        return PlaceCornerCard(width, height, uav, default, board, keepOff);
    }

    public static RectF MissileCard(float width, float height, RectF uav = default, RectF board = default, RectF keepOff = default, RectF target = default) =>
        PlaceCornerCard(width, height, uav, target, board, keepOff);

    private static RectF PlaceCornerCard(float width, float height, RectF first, RectF second, RectF board, RectF keepOff)
    {
        float rightCx = RightColumnX(width), floor = FloorY(height);
        float minCx = -width * 0.5f + HudZones.Margin + TargetCardWidth * 0.5f;
        RectF paddedBoard = board.Width > 0f && board.Height > 0f
            ? new RectF(board.CenterX, board.CenterY, board.Width + 2f * GuardMargin, board.Height + 2f * GuardMargin)
            : default;

        bool firstRight = InRightColumn(first, rightCx), secondRight = InRightColumn(second, rightCx);
        int rightCount = (firstRight ? 1 : 0) + (secondRight ? 1 : 0);

        if (rightCount <= 1)
        {
            float bottom = rightCount == 0
                ? floor
                : Math.Max((firstRight ? first.Top : second.Top) + CardGap, floor);
            RectF primary = new RectF(rightCx, bottom + CardHeight * 0.5f, TargetCardWidth, CardHeight);
            if ((paddedBoard.Width <= 0f || !Overlaps(primary, paddedBoard)) &&
                (keepOff.Height <= 0f || !Overlaps(primary, keepOff)) &&
                (first.Height <= 0f || !Overlaps(primary, first)) &&
                (second.Height <= 0f || !Overlaps(primary, second)))
                return primary;
        }

        float cx = rightCx;
        if (firstRight) cx = Math.Min(cx, first.Left - CardGap - TargetCardWidth * 0.5f);
        if (secondRight) cx = Math.Min(cx, second.Left - CardGap - TargetCardWidth * 0.5f);
        float stepBottom = firstRight ? Math.Max(first.Bottom, floor) : secondRight ? Math.Max(second.Bottom, floor) : floor;

        RectF card = default;
        for (int step = 0; step < 4; step++)
        {
            cx = Math.Max(minCx, cx);
            card = new RectF(cx, stepBottom + CardHeight * 0.5f, TargetCardWidth, CardHeight);
            if (cx <= minCx + 0.01f) break;
            if (paddedBoard.Width > 0f && Overlaps(card, paddedBoard))
            {
                cx = Math.Min(cx - CardGap - TargetCardWidth, board.Left - CardGap - TargetCardWidth * 0.5f);
                continue;
            }
            if (first.Height > 0f && Overlaps(card, first))
            {
                cx = first.Left - CardGap - TargetCardWidth * 0.5f;
                continue;
            }
            if (second.Height > 0f && Overlaps(card, second))
            {
                cx = second.Left - CardGap - TargetCardWidth * 0.5f;
                continue;
            }
            break;
        }
        if (keepOff.Height > 0f && Overlaps(card, keepOff))
            card = card.WithCenter(card.CenterX, keepOff.Bottom - GuardMargin - CardHeight * 0.5f);
        return card;
    }

    internal static bool Overlaps(RectF a, RectF b) =>
        a.Left < b.Right && a.Right > b.Left && a.Bottom < b.Top && a.Top > b.Bottom;

    public static RectF KeepClear(RectF r, RectF frame)
    {
        if (!Overlaps(r, frame)) return r;
        float clearY = frame.Top + GuardMargin + r.Height * 0.5f;
        return r.WithCenter(r.CenterX, clearY);
    }

    public static RectF KeepClearOf(RectF r, RectF board, float margin)
    {
        if (board.Width <= 0f || board.Height <= 0f) return r;
        float left = board.Left - margin, right = board.Right + margin, top = board.Top + margin, bottom = board.Bottom - margin;
        if (!(r.Left < right && r.Right > left && r.Bottom < top && r.Top > bottom)) return r;
        float toLeft = r.Right - left, toRight = right - r.Left, down = r.Top - bottom, up = top - r.Bottom;
        float best = Math.Min(Math.Min(toLeft, toRight), Math.Min(down, up));
        if (best == down) return r.WithCenter(r.CenterX, r.CenterY - down);
        if (best == toLeft) return r.WithCenter(r.CenterX - toLeft, r.CenterY);
        if (best == toRight) return r.WithCenter(r.CenterX + toRight, r.CenterY);
        return r.WithCenter(r.CenterX, r.CenterY + up);
    }
}

internal enum TerrainCue { None, Low, PullUp }

internal static class HudCues
{
    public const float ShowRadarBelowM = 300f;

    public const float LowAglM = 150f;
    public const float LowSinkMps = 5f;

    public const float PullUpSeconds = 5f;

    public static TerrainCue Terrain(float radarAltM, float climbMps)
    {
        if (float.IsNaN(radarAltM) || float.IsNaN(climbMps) || radarAltM >= ShowRadarBelowM || climbMps >= 0f)
            return TerrainCue.None;
        if (radarAltM / -climbMps < PullUpSeconds) return TerrainCue.PullUp;
        return radarAltM < LowAglM && -climbMps > LowSinkMps ? TerrainCue.Low : TerrainCue.None;
    }

    public static string Cardinal(float headingDeg) => Scalar.Point8(headingDeg);

    public static void ClampBreakXCenter(float x, float y, float maxX, float maxY, out float cx, out float cy)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(maxX) || !float.IsFinite(maxY))
        {
            cx = 0f;
            cy = 0f;
            return;
        }
        float mx = Math.Max(0f, maxX);
        float my = Math.Max(0f, maxY);
        cx = x < -mx ? -mx : x > mx ? mx : x;
        cy = y < -my ? -my : y > my ? my : y;
    }
}

internal enum TapeTone : byte { Warning, Caution, Hi }

internal struct TapeFrame
{
    public float CentreX, TickY, PxPerDeg, HalfRangeDeg;
}

internal struct TapeMark
{
    public float Abs;
    public TapeTone Tone;
    public string Label;

    public float Urgency;

    public int Beyond;

    public float X, LabelDx, LabelW;
    public bool Low;
}

internal static class TapeBearings
{
    public static float Wrap180(float deg)
    {
        if (float.IsNaN(deg) || float.IsInfinity(deg)) return 0f;
        deg %= 360f;
        return deg > 180f ? deg - 360f : deg <= -180f ? deg + 360f : deg;
    }

    public static float CompassBearing(float dx, float dz) =>
        (float)((Math.Atan2(dx, dz) * 180.0 / Math.PI % 360.0 + 360.0) % 360.0);

    public static float X(float relDeg, in TapeFrame tape, out int beyond)
    {
        float rel = Wrap180(relDeg);
        beyond = rel > tape.HalfRangeDeg ? 1 : rel < -tape.HalfRangeDeg ? -1 : 0;
        float shown = beyond != 0 ? beyond * tape.HalfRangeDeg : rel;
        return tape.CentreX + shown * tape.PxPerDeg;
    }
}

internal static class TapeLayout
{
    public const int MaxMarks = 6;

    public const float TriGap = 3f, TriDepth = 7f, TriHalf = 4f, ChevronOut = 12f, ChevronSize = 7f;

    public const float LabelDrop = 19f, LowLabelDrop = 58f;

    public const float CentreClear = 48f;

    public const float CharW = 7.8f, LabelPad = 4f, LabelGap = 12f;

    public static float LabelWidth(int chars) => chars * CharW + LabelPad;
}

/// <summary>
/// Picks the most urgent bearing marks for the compass heading tape and shifts or drops labels that would overlap; marks
/// beyond the tape are pinned to its ends.
/// </summary>
internal sealed class TapeMarkSet
{
    private const int Capacity = 24;
    private readonly TapeMark[] candidates = new TapeMark[Capacity];
    private readonly TapeMark[] shown = new TapeMark[TapeLayout.MaxMarks];
    private int count;

    public int Count { get; private set; }
    public TapeMark this[int i] => shown[i];

    public void Clear() { count = 0; Count = 0; }

    public void Add(float compassDeg, TapeTone tone, string label, float urgency)
    {
        // An empty label is a glyph-only mark.
        if (count >= Capacity || label == null || float.IsNaN(compassDeg) || float.IsInfinity(compassDeg)) return;
        candidates[count++] = new TapeMark { Abs = compassDeg, Tone = tone, Label = label, Urgency = float.IsNaN(urgency) ? 1000f : urgency };
    }

    public void Resolve(float headingDeg, in TapeFrame tape)
    {
        for (int i = 1; i < count; i++)
        {
            TapeMark c = candidates[i];
            float rc = Math.Abs(TapeBearings.Wrap180(c.Abs - headingDeg));
            int j = i - 1;
            while (j >= 0 && (candidates[j].Urgency > c.Urgency || (candidates[j].Urgency == c.Urgency && Math.Abs(TapeBearings.Wrap180(candidates[j].Abs - headingDeg)) > rc))) { candidates[j + 1] = candidates[j]; j--; }
            candidates[j + 1] = c;
        }
        Count = 0;
        for (int i = 0; i < count && Count < TapeLayout.MaxMarks; i++)
        {
            TapeMark c = candidates[i];
            c.X = TapeBearings.X(c.Abs - headingDeg, tape, out c.Beyond);
            c.LabelW = c.Label.Length == 0 ? 0f : TapeLayout.LabelWidth(c.Label.Length);
            c.Low = Math.Abs(c.X - tape.CentreX) < TapeLayout.CentreClear;
            if (c.Beyond != 0 && PinnedTwin(c)) continue;
            if (!Place(ref c, tape)) continue;
            shown[Count++] = c;
        }
    }

    private bool PinnedTwin(in TapeMark c)
    {
        for (int k = 0; k < Count; k++)
            if (shown[k].Beyond == c.Beyond && (shown[k].Label == c.Label || c.LabelW <= 0f)) return true;
        return false;
    }

    private bool Place(ref TapeMark c, in TapeFrame tape)
    {
        float reach = tape.HalfRangeDeg * tape.PxPerDeg + 40f;
        if (c.LabelW <= 0f) return Math.Abs(c.X - tape.CentreX) <= reach;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            float dx = 0f;
            if (attempt > 0)
            {
                float shift = 0f;
                for (int k = 0; k < Count; k++)
                {
                    if (shown[k].Low != c.Low || shown[k].LabelW <= 0f) continue;
                    float need = (shown[k].LabelW + c.LabelW) * 0.5f + TapeLayout.LabelGap - Math.Abs(shown[k].X + shown[k].LabelDx - c.X);
                    if (need > 0f) { shift = need; break; }
                }
                dx = attempt == 1 ? shift : -shift;
                if (shift <= 0f) return false;
            }
            float centre = c.X + dx;
            if (Math.Abs(centre - tape.CentreX) > reach) continue;
            // A top-row label shifted into the centre would print over the heading readout ("16SPK").
            if (!c.Low && Math.Abs(centre - tape.CentreX) < TapeLayout.CentreClear) continue;
            bool clash = false;
            for (int k = 0; k < Count && !clash; k++)
                clash = shown[k].Low == c.Low && shown[k].LabelW > 0f && Math.Abs(shown[k].X + shown[k].LabelDx - centre) < (shown[k].LabelW + c.LabelW) * 0.5f + TapeLayout.LabelGap;
            if (clash) continue;
            c.LabelDx = dx;
            return true;
        }
        return false;
    }

    public int Signature()
    {
        int s = Count;
        for (int i = 0; i < Count; i++)
        {
            TapeMark c = shown[i];
            s = s * 31 + (int)c.Tone;
            s = s * 31 + c.Label.GetHashCode();
            s = s * 31 + c.Beyond;
            s = s * 31 + (c.Low ? 1 : 0);
            s = s * 31 + (int)Math.Round(c.LabelDx);
        }
        return s;
    }
}

internal static class FlightArcs
{
    public const int Segments = 22;
    public const float SpanDeg = 29f, HalfSpanDeg = SpanDeg * 0.5f;

    public const float FuelNativeHalfDeg = 14f, ThrottleNativeHalfDeg = 13f;

    public const float ThrottleNativeSweepDeg = 26f;

    public const float LitWidth = 1.85f, UnlitWidth = 1f, Feather = 0.65f, UnlitAlpha = 0.60f, StepDeg = 1f;

    public static float At(float fraction, bool reversed)
    {
        float f = fraction < 0f ? 0f : fraction > 1f ? 1f : fraction;
        float a = -HalfSpanDeg + SpanDeg * f;
        return reversed ? -a : a;
    }

    public static float RadiusFromRect(float distance, float nativeHalfDeg) =>
        distance / ((1f + (float)Math.Cos(nativeHalfDeg * Math.PI / 180.0)) * 0.5f);

    public static float DetentFraction(float pivotDeg)
    {
        float z = ((pivotDeg % 360f) + 540f) % 360f - 180f;
        float f = (z + ThrottleNativeSweepDeg * 0.5f) / ThrottleNativeSweepDeg;
        return f > 0.01f && f < 0.995f ? f : float.NaN;
    }

    public static int Quant(float fraction) => float.IsNaN(fraction) ? -1 : (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * Segments * 2f);

    public static int Percent(float fraction) => float.IsNaN(fraction) ? 0 : (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * 100f);

    // Named regions have aircraft-specific meanings and percentages. Use raw input only
    // while the native reading is empty, e.g. on the first frame after changing seats.
    public static ReadOnlySpan<char> ThrottleText(string reading, int percent, char[] scratch) =>
        string.IsNullOrWhiteSpace(reading) ? scratch.AsSpan(0, PercentText(scratch, 0, percent)) : reading.AsSpan();

    public static int PercentText(char[] to, int start, int percent)
    {
        int n = start;
        if (percent >= 100) { to[n++] = '1'; to[n++] = '0'; to[n++] = '0'; }
        else if (percent >= 10) { to[n++] = (char)('0' + percent / 10); to[n++] = (char)('0' + percent % 10); }
        else to[n++] = (char)('0' + Math.Max(0, percent));
        to[n++] = '%';
        return n;
    }
}

/// <summary>
/// Pure maths for the smoothed third-person chase camera: blends nose and flight path, leads turns, sets follow distance,
/// eases round terrain and recentres after a look around.
/// </summary>
internal static class WingviewMath
{
    public const float VelocityWeight = 0.6f;
    public const float PitchWeight = 0.5f;
    public const float MinSpeedForCourse = 1f;
    public const float FullCourseSpeed = 12f;

    public const float LookAheadGain = 0.35f;
    public const float LookAheadClampDeg = 12f;
    public const float YawRateSmoothingRate = 6f;

    public const float PositionSmoothingRate = 6f;
    public const float RotationSmoothingRate = 8f;
    public const float TerrainPullInRate = 18f;
    public const float TerrainPullOutRate = 4f;

    public const float JumpWarningMinMeters = 8f;
    public const float JumpWarningDistanceFraction = 0.25f;

    public const float RecentreIdleSeconds = 1.5f;
    public const float RecentreTau = 0.6f;

    public const float EyeUpFraction = 0.28f;
    public const float LookDistanceFraction = 3f;
    public const float LookUpFraction = 0.12f;

    public static float SmoothingAlpha(float rate, float dt)
    {
        if (rate <= 0f || dt <= 0f || float.IsNaN(rate) || float.IsNaN(dt)) return 0f;
        if (!float.IsFinite(rate) || !float.IsFinite(dt)) return 1f;
        return AvEase.DampFactor(rate, dt);
    }

    public static float ExpSmooth(float current, float target, float rate, float dt) =>
        current + (target - current) * SmoothingAlpha(rate, dt);

    public static Vec3 ExpSmooth(Vec3 current, Vec3 target, float rate, float dt) =>
        Vec3.Lerp(current, target, SmoothingAlpha(rate, dt));

    private static Vec3 Unit(Vec3 v, Vec3 fallback)
    {
        if (!(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z))) return fallback;
        float len = v.Length;
        return len < 1e-6f ? fallback : new Vec3(v.X / len, v.Y / len, v.Z / len);
    }

    public static float CourseBlendWeight(float speedMps)
    {
        if (!float.IsFinite(speedMps) || speedMps <= MinSpeedForCourse) return 0f;
        float span = FullCourseSpeed - MinSpeedForCourse;
        float u = span <= 0f ? 1f : Math.Min(1f, Math.Max(0f, (speedMps - MinSpeedForCourse) / span));
        return VelocityWeight * (u * u * (3f - 2f * u));
    }

    public static float SmoothTerrainFraction(float current, float target, float dt)
    {
        float cur = float.IsFinite(current) ? Math.Min(1f, Math.Max(0f, current)) : 1f;
        float tgt = float.IsFinite(target) ? Math.Min(1f, Math.Max(0f, target)) : 1f;
        float rate = tgt < cur ? TerrainPullInRate : TerrainPullOutRate;
        return ExpSmooth(cur, tgt, rate, dt);
    }

    public static float JumpWarningThreshold(float followDistance)
    {
        float d = float.IsFinite(followDistance) ? Math.Max(0f, followDistance) : 0f;
        return Math.Max(JumpWarningMinMeters, d * JumpWarningDistanceFraction);
    }

    public static Vec3 BlendDirection(Vec3 nose, Vec3 velocity, bool hasVelocity)
    {
        Vec3 noseDir = Unit(nose, Vec3.Forward);
        float weight = 0f;
        Vec3 courseDir = noseDir;
        if (hasVelocity && float.IsFinite(velocity.X) && float.IsFinite(velocity.Y) && float.IsFinite(velocity.Z))
        {
            weight = CourseBlendWeight(velocity.Length);
            if (weight > 0f)
            {
                courseDir = Unit(velocity, noseDir);
                float forwardDot = noseDir.X * courseDir.X + noseDir.Y * courseDir.Y + noseDir.Z * courseDir.Z;
                if (forwardDot <= 0f)
                {
                    weight = 0f;
                    courseDir = noseDir;
                }
                else if (forwardDot < 0.35f)
                {
                    float align = forwardDot / 0.35f;
                    weight *= align * align * (3f - 2f * align);
                }
            }
        }

        Vec3 blend = Unit(Vec3.Lerp(noseDir, courseDir, weight), noseDir);

        float horiz = (float)Math.Sqrt(blend.X * blend.X + blend.Z * blend.Z);
        float azimuth = horiz < 1e-6f ? 0f : (float)Math.Atan2(blend.X, blend.Z);

        float clampedY = Math.Min(1f, Math.Max(-1f, blend.Y));
        float pitch = (float)Math.Asin(clampedY) * PitchWeight;

        float cosPitch = (float)Math.Cos(pitch);
        float sinPitch = (float)Math.Sin(pitch);
        var result = new Vec3(
            (float)Math.Sin(azimuth) * cosPitch,
            sinPitch,
            (float)Math.Cos(azimuth) * cosPitch);
        return Unit(result, Vec3.Forward);
    }

    public static float LookAheadYaw(float smoothedYawRateDegPerSec)
    {
        if (!float.IsFinite(smoothedYawRateDegPerSec)) return 0f;
        float lead = smoothedYawRateDegPerSec * LookAheadGain;
        return Math.Min(LookAheadClampDeg, Math.Max(-LookAheadClampDeg, lead));
    }

    public static Vec3 ApplyYawOffset(Vec3 dir, float yawDeg)
    {
        double rad = yawDeg * Math.PI / 180.0;
        float cos = (float)Math.Cos(rad);
        float sin = (float)Math.Sin(rad);
        return new Vec3(dir.X * cos + dir.Z * sin, dir.Y, -dir.X * sin + dir.Z * cos);
    }

    public static Vec3 ApplyPitchOffset(Vec3 dir, float pitchDeg)
    {
        if (!float.IsFinite(pitchDeg)) return dir;
        Vec3 d = Unit(dir, Vec3.Forward);
        double horiz = Math.Sqrt(d.X * d.X + d.Z * d.Z);
        double pitch = Math.Atan2(d.Y, horiz) + pitchDeg * Math.PI / 180.0;
        double lim = 80.0 * Math.PI / 180.0;
        pitch = Math.Max(-lim, Math.Min(lim, pitch));
        double az = horiz < 1e-6 ? 0.0 : Math.Atan2(d.X, d.Z);
        return new Vec3((float)(Math.Sin(az) * Math.Cos(pitch)), (float)Math.Sin(pitch), (float)(Math.Cos(az) * Math.Cos(pitch)));
    }

    public static float FollowDistance(float followingMaxRadius, float viewDistAdjust) =>
        (1f + Math.Max(0f, followingMaxRadius) * (1f + viewDistAdjust)) * 2f;

    public readonly struct Pose
    {
        public readonly Vec3 Eye, LookTarget;
        public Pose(Vec3 eye, Vec3 lookTarget) { Eye = eye; LookTarget = lookTarget; }
    }

    public static Pose ComputePose(Vec3 aircraftPosition, Vec3 dir, Vec3 up, float distance)
    {
        float d = !float.IsFinite(distance) ? 0f : Math.Max(0f, distance);
        Vec3 eye = aircraftPosition - dir * d + up * (EyeUpFraction * d);
        Vec3 look = aircraftPosition + dir * (LookDistanceFraction * d) + up * (LookUpFraction * d);
        return new Pose(eye, look);
    }
}
