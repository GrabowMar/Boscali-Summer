using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal static class OrbitMath
    {
        public const double EarthRadius = 6371000.0;
        public const double GravitationalParameter = 3.986004418e14;
        public const double Deg = Math.PI / 180.0;

        public static double Radius(double altitude) => EarthRadius + Math.Max(0.0, altitude);

        public static double Velocity(double altitude) => Math.Sqrt(GravitationalParameter / Radius(altitude));
    }
}
