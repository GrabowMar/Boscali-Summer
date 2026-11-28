using System;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Hud.Domain
{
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

        public const float CardGap = 10f;
        public const float TargetCardAspect = 16f / 9f;
        public const float TargetCardHeaderHeight = 18f;

        public static RectF AircraftFrame(float width, float height)
        {
            float h = FrameHeightFraction * height;
            float centerY = -height * 0.5f + h * 0.5f;
            return new RectF(0f, centerY, FrameWidthFraction * width, h);
        }

        private const float BarClear = BarGap + BarWidth;

        public static RectF SpeedBox(float width, float height, RectF board = default) =>
            KeepClear(KeepClearOf(new RectF(-BoxOffsetXFraction * width, 0f, BoxWidth, BoxHeight), board, GuardMargin + BarClear), AircraftFrame(width, height));

        public static RectF AltitudeBox(float width, float height, RectF board = default) =>
            KeepClear(KeepClearOf(new RectF(BoxOffsetXFraction * width, 0f, BoxWidth, BoxHeight), board, GuardMargin + BarClear), AircraftFrame(width, height));

        public static RectF HeadingBox(float width, float height, RectF board = default) =>
            KeepClear(KeepClearOf(new RectF(0f, HdgOffsetYFraction * height, HdgWidth, HdgHeight), board, GuardMargin), AircraftFrame(width, height));

        public const float BarLabelDrop = 18f, BarLabelHalfWidth = 35f;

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

        public const float TargetCardMinScale = 0.5f;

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

        private static readonly string[] Points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        public static string Cardinal(float headingDeg)
        {
            float h = ((headingDeg % 360f) + 360f) % 360f;
            return Points[(int)((h + 22.5f) / 45f) % 8];
        }
    }
}
