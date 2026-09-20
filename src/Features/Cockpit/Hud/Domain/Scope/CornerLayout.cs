using System;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal struct CornerFurniture
    {
        public float X0, Y0, X1, Y1, Arm, ShelfX, ShelfY, ShelfW;
        public bool Both;

        public readonly bool Present => Arm >= 2f && Y1 > Y0;
    }

    internal static class CornerLayout
    {
        public const float MapInsetX = 4f, MapInsetTop = 6f, MapInsetBottom = 12f, MapArm = 18f, MapShelfInset = 6f, MapShelfRise = 14f, MapShelfW = 104f;

        public const float NorthTick = 8f, NorthGap = 3f, NorthClear = 8f;

        private const float ShelfLine = 6f;

        public static CornerFurniture Map(float l, float t, float r, float b, float screenBottom, float k)
        {
            var f = new CornerFurniture
            {
                X0 = (l + MapInsetX) * k, Y0 = (t + MapInsetTop) * k, X1 = (r - MapInsetX) * k, Y1 = (Math.Min(b, screenBottom) - MapInsetBottom) * k, Arm = MathF.Round(MapArm * k), Both = true,
            };
            f.ShelfX = f.X0 + MapShelfInset;
            f.ShelfW = MapShelfW;
            f.ShelfY = f.Y1 - MapShelfRise - ShelfLine;
            return f;
        }

        public struct MapNorth
        {
            public bool Present;

            public int Side;

            public float X, Y, InX, InY, LabelX, LabelY;
        }

        public static MapNorth North(in CornerFurniture f, float turnedCcwDeg)
        {
            var n = default(MapNorth);
            if (!float.IsFinite(turnedCcwDeg) || !f.Present || !f.Both) return n;
            float a = turnedCcwDeg * (MathF.PI / 180f), dx = -MathF.Sin(a), dy = -MathF.Cos(a);
            float cx = (f.X0 + f.X1) * 0.5f, cy = (f.Y0 + f.Y1) * 0.5f;
            float tx = dx > 1e-4f ? (f.X1 - cx) / dx : dx < -1e-4f ? (f.X0 - cx) / dx : float.MaxValue;
            float ty = dy > 1e-4f ? (f.Y1 - cy) / dy : dy < -1e-4f ? (f.Y0 - cy) / dy : float.MaxValue;
            float arm = f.Arm + NorthClear;
            n.Present = true;
            if (tx < ty)
            {
                n.Side = dx > 0f ? 1 : 3;
                n.X = n.Side == 1 ? f.X1 : f.X0;
                n.Y = Math.Min(Math.Max(cy + dy * tx, f.Y0 + arm), f.Y1 - arm);
                float inward = n.Side == 1 ? -1f : 1f;
                n.InX = n.X + inward * NorthTick; n.InY = n.Y;
                n.LabelX = n.X + inward * (NorthTick + NorthGap + 4f); n.LabelY = n.Y;
            }
            else
            {
                n.Side = dy > 0f ? 2 : 0;
                n.Y = n.Side == 2 ? f.Y1 : f.Y0;
                float lo = f.X0 + arm, hi = f.X1 - arm;
                if (n.Side == 2) lo = Math.Max(lo, f.ShelfX + f.ShelfW + NorthClear + 8f);
                n.X = Math.Min(Math.Max(cx + dx * ty, lo), Math.Max(lo, hi));
                float inward = n.Side == 2 ? -1f : 1f;
                n.InX = n.X; n.InY = n.Y + inward * NorthTick;
                n.LabelX = n.X; n.LabelY = n.Y + inward * (NorthTick + NorthGap + 6f);
            }
            return n;
        }
    }
}
