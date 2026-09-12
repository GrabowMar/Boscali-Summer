using System;

namespace BoscaliSummer.Ui.Pure
{
    public readonly struct AvRect
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;

        public AvRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public float Bottom => Y - Height;

        public float Right => X + Width;

        public override string ToString() =>
            "(" + X.ToString("0.##") + ", " + Y.ToString("0.##") + ", " +
            Width.ToString("0.##") + " x " + Height.ToString("0.##") + ")";
    }

    public struct AvGridSpec
    {
        public float Module;

        public float Margin;

        public float Gutter;

        public float TopReserve;

        public float BottomReserve;

        public static AvGridSpec Default => new AvGridSpec
        {
            Module = 8f,
            Margin = 8f,
            Gutter = 8f,
            TopReserve = 0f,
            BottomReserve = 0f,
        };
    }

    public struct AvRegions
    {
        public AvRect Panel;
        public AvRect Map;
        public AvRect Rail;
        public AvRect Content;
    }

    public static class AvGrid
    {
        public static float Snap(float v, float module)
        {
            if (module <= 0f) return v;
            return (float)(Math.Round((double)v / module, MidpointRounding.AwayFromZero) * module);
        }

        public static AvRect SnapRect(AvRect r, float module)
        {
            if (module <= 0f) return r;
            float left = Snap(r.X, module);
            float right = Snap(r.Right, module);
            float top = Snap(r.Y, module);
            float bottom = Snap(r.Bottom, module);

            float width = Math.Max(0f, right - left);
            float height = Math.Max(0f, top - bottom);
            return new AvRect(left, top, width, height);
        }

        public static AvRegions Resolve(float canvasW, float canvasH, float panelWidth, float railWidth, AvGridSpec spec)
        {
            float mod = spec.Module > 0f ? spec.Module : 8f;
            float halfW = canvasW * 0.5f;
            float halfH = canvasH * 0.5f;

            float leftBound = Snap(-halfW + spec.Margin, mod);
            float rightBound = Snap(halfW - spec.Margin, mod);
            float topBound = Snap(halfH - spec.Margin - spec.TopReserve, mod);
            float bottomBound = Snap(-halfH + spec.Margin + spec.BottomReserve, mod);

            float totalW = Math.Max(0f, rightBound - leftBound);
            float totalH = Math.Max(0f, topBound - bottomBound);
            var content = new AvRect(leftBound, topBound, totalW, totalH);

            float snappedPanelW = Snap(panelWidth, mod);
            float panelRight = Math.Min(rightBound, leftBound + snappedPanelW);
            panelRight = Snap(panelRight, mod);
            float actualPanelW = Math.Max(0f, panelRight - leftBound);
            var panel = new AvRect(leftBound, topBound, actualPanelW, totalH);

            float snappedRailW = Snap(railWidth, mod);
            float railLeft = Math.Max(panelRight, rightBound - snappedRailW);
            railLeft = Snap(railLeft, mod);
            float actualRailW = Math.Max(0f, rightBound - railLeft);
            var rail = new AvRect(railLeft, topBound, actualRailW, totalH);

            float gutter = Snap(spec.Gutter, mod);
            float mapLeft = Snap(panelRight + gutter, mod);
            float mapRight = Snap(railLeft - gutter, mod);

            float mapW = Math.Max(0f, mapRight - mapLeft);
            var map = new AvRect(mapLeft, topBound, mapW, totalH);

            return new AvRegions
            {
                Panel = SnapRect(panel, mod),
                Map = SnapRect(map, mod),
                Rail = SnapRect(rail, mod),
                Content = SnapRect(content, mod),
            };
        }
    }
}
