using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class ForceWeatherMap
    {
        public const float MaxAgeSeconds = 14400f;

        public static byte FirstSky(WeatherRegimeType cls)
        {
            for (int i = 0; i < SkyLibrary.Count; i++)
                if (SkyLibrary.ClassOf(i) == cls) return (byte)i;
            return 0;
        }

        public static WeatherRegimeType ClassFor(WeatherRegimeType? regime, float? conditions, WeatherKey basis)
        {
            if (regime.HasValue) return regime.Value;
            if (conditions.HasValue && Scalar.IsFinite(conditions.Value)) return RegimeSnapshot.FromConditions(Scalar.Clamp01(conditions.Value)).Type;
            return basis != null && basis.MissionClass < WeatherKey.ClassCount ? (WeatherRegimeType)basis.MissionClass : WeatherRegimeType.Fair;
        }

        public static WeatherKey Key(WeatherKey basis, float now, WeatherRegimeType? regime, float? conditions, float? cloudHeight, uint? seed, float? modelAgeSeconds)
        {
            if (basis == null) throw new ArgumentNullException(nameof(basis));
            WeatherRegimeType cls = ClassFor(regime, conditions, basis);
            float opening = cloudHeight.HasValue ? WeatherKey.QuantiseOpeningBase(cloudHeight.Value) : basis.OpeningBase;
            float offset = modelAgeSeconds.HasValue ? basis.SystemSpeed * Scalar.Clamp(Scalar.IsFinite(modelAgeSeconds.Value) ? modelAgeSeconds.Value : 0f, 0f, MaxAgeSeconds) : basis.Offset;
            return new WeatherKey(seed ?? basis.Seed, now, false, (byte)cls, basis.Sets, basis.LayoutSalt, basis.HasAnchor, basis.AnchorX, basis.AnchorZ,
                WeatherKey.None, FirstSky(cls), opening, basis.HeadingDeg, offset, basis.SystemSpeed,
                basis.SetOriginSquall, basis.SetOriginSupercell, basis.SetOriginCell, basis.Climate);
        }
    }
}
