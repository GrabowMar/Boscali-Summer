using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal static class DrawnPlan
    {
        public const float MinimumMetres = TheaterDrawLimits.MinimumMetres, MaximumMetres = TheaterDrawLimits.MaximumMetres,
            SnapMetres = TheaterDrawLimits.SnapMetres, OwnHold = 0.25f;

        public const float WorldLimit = 500000f;

        public static bool Valid(float sx, float sz, float ox, float oz)
        {
            if (!Inside(sx) || !Inside(sz) || !Inside(ox) || !Inside(oz)) return false;
            float dx = ox - sx, dz = oz - sz, d2 = dx * dx + dz * dz;
            return d2 >= MinimumMetres * MinimumMetres && d2 <= MaximumMetres * MaximumMetres;
        }

        public static TheaterOpKind KindAt(bool hasHold, float hold) =>
            hasHold && !float.IsNaN(hold) && hold >= OwnHold ? TheaterOpKind.Defend : TheaterOpKind.Assault;

        private static bool Inside(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) <= WorldLimit;
    }
}
