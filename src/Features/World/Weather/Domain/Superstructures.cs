using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal enum SuperstructureKind : byte
    {
        ShelfLine = 0,

        Supercell = 1,

        StormEye = 2,

        Lenticulars = 3,
    }

    internal struct Superstructure
    {
        public SuperstructureKind Kind;

        public byte Set;
        public float X, Z;

        public float Heading;

        public float Size;
        public float Top;

        public float Strength;

        public float Extent;
    }

    internal static class Superstructures
    {
        public const int MaxCount = 5;

        public const byte SquallLineSet = 1, SupercellSet = 2, DistantCellSet = 4, StormEyeSet = 8,
            LenticularSet = 16, FogBankSet = 32;
        public const byte AllSets = SquallLineSet | SupercellSet | DistantCellSet | StormEyeSet | LenticularSet | FogBankSet;

        public static int Fill(Superstructure[] into, uint layout, SkyParams convection,
            float halfX, float halfZ, float prevailingHeading, byte forced = 0,
            bool hasAnchor = false, float anchorX = 0f, float anchorZ = 0f)
        {
            float half = Math.Max(halfX, halfZ);
            int count = 0;
            float conv = Scalar.Clamp01(convection.Convective);

            float shelf = Forced(forced, SquallLineSet, WeatherMath.Smoothstep(0.45f, 0.9f, conv));
            if (shelf > 0.001f && count < into.Length)
            {
                float bearing = (prevailingHeading + 180f + WeatherMath.HashRange(layout, 1, 90, 0, -40f, 40f)) * Deg;
                float distance = half + WeatherMath.HashRange(layout, 1, 91, 0, 35000f, 70000f);
                into[count++] = new Superstructure
                {
                    Kind = SuperstructureKind.ShelfLine,
                    Set = SquallLineSet,
                    X = (float)Math.Sin(bearing) * distance,
                    Z = (float)Math.Cos(bearing) * distance,

                    Heading = -bearing,
                    Size = WeatherMath.HashRange(layout, 1, 92, 0, 45000f, 70000f),
                    Top = WeatherMath.HashRange(layout, 1, 93, 0, 10500f, 13000f),
                    Extent = WeatherMath.HashRange(layout, 1, 94, 0, 18000f, 30000f),
                    Strength = shelf,
                };
            }

            float cell = Forced(forced, SupercellSet, WeatherMath.Smoothstep(0.55f, 1f, conv));
            if (cell > 0.001f && count < into.Length)
                into[count++] = Tower(layout, 2, SupercellSet, half, 30000f, 75000f, 12500f, 15000f, 5000f, 7000f,
                    14000f, 22000f, prevailingHeading, cell);

            float distant = Forced(forced, DistantCellSet, WeatherMath.Smoothstep(0.12f, 0.3f, conv));
            if (distant > 0.001f && count < into.Length)
                into[count++] = Tower(layout, 3, DistantCellSet, half, 70000f, 120000f, 9000f, 12000f, 3000f, 5000f,
                    9000f, 14000f, prevailingHeading, distant);

            if ((forced & StormEyeSet) != 0 && count < into.Length)
            {
                float bearing = WeatherMath.HashRange(layout, 4, 80, 0, 0f, 360f) * Deg;
                into[count++] = new Superstructure
                {
                    Kind = SuperstructureKind.StormEye,
                    Set = StormEyeSet,
                    X = hasAnchor ? anchorX : (float)Math.Sin(bearing) * half * 0.5f,
                    Z = hasAnchor ? anchorZ : (float)Math.Cos(bearing) * half * 0.5f,
                    Heading = 0f,
                    Size = WeatherMath.HashRange(layout, 4, 81, 0, 9000f, 13000f),
                    Top = WeatherMath.HashRange(layout, 4, 82, 0, 13500f, 15500f),
                    Extent = WeatherMath.HashRange(layout, 4, 83, 0, 11000f, 15000f),
                    Strength = 1f,
                };
            }
            if ((forced & LenticularSet) != 0 && count < into.Length)
            {
                float windAngle = (90f - prevailingHeading) * Deg;
                float x = hasAnchor ? anchorX : WeatherMath.HashRange(layout, 6, 84, 0, -0.4f, 0.4f) * half;
                float z = hasAnchor ? anchorZ : WeatherMath.HashRange(layout, 6, 85, 0, -0.4f, 0.4f) * half;
                if (hasAnchor && (forced & StormEyeSet) != 0)
                {
                    x += (float)Math.Cos(windAngle + Math.PI * 0.5) * 30000f;
                    z += (float)Math.Sin(windAngle + Math.PI * 0.5) * 30000f;
                }
                into[count++] = new Superstructure
                {
                    Kind = SuperstructureKind.Lenticulars,
                    Set = LenticularSet,
                    X = x,
                    Z = z,
                    Heading = windAngle,
                    Size = WeatherMath.HashRange(layout, 6, 86, 0, 5000f, 8000f),
                    Top = WeatherMath.HashRange(layout, 6, 87, 0, 4200f, 5500f),
                    Extent = WeatherMath.HashRange(layout, 6, 88, 0, 10000f, 15000f),
                    Strength = 1f,
                };
            }
            return count;
        }

        private static float Forced(byte forced, byte bit, float strength) => (forced & bit) != 0 ? 1f : strength;

        private static Superstructure Tower(uint layout, int id, byte set, float half, float minOut, float maxOut,
            float minTop, float maxTop, float minRadius, float maxRadius, float minAnvil, float maxAnvil,
            float prevailingHeading, float strength)
        {
            float bearing = WeatherMath.HashRange(layout, id, 95, 0, 0f, 360f) * Deg;
            float distance = half + WeatherMath.HashRange(layout, id, 96, 0, minOut, maxOut);
            return new Superstructure
            {
                Kind = SuperstructureKind.Supercell,
                Set = set,
                X = (float)Math.Sin(bearing) * distance,
                Z = (float)Math.Cos(bearing) * distance,

                Heading = (90f - prevailingHeading) * Deg,
                Size = WeatherMath.HashRange(layout, id, 97, 0, minRadius, maxRadius),
                Top = WeatherMath.HashRange(layout, id, 98, 0, minTop, maxTop),
                Extent = WeatherMath.HashRange(layout, id, 99, 0, minAnvil, maxAnvil),
                Strength = strength,
            };
        }

        private const float Deg = (float)(Math.PI / 180.0);
    }
}
