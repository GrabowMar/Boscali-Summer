using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class TapeReconcile
    {
        public static bool Needed(WeatherKey key, bool wantDynamic, float wantSpeed) =>
            key.Dynamic != wantDynamic || (Scalar.IsFinite(wantSpeed) && Math.Abs(key.SystemSpeed - wantSpeed) > 1e-4f);
    }
}
