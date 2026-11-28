using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal readonly struct NativeBaseline
    {
        public readonly float WindX, WindY, WindZ, Turbulence;
        public readonly float MinConditions, MaxConditions, WindVariability, TurbulenceMultiplier;

        public NativeBaseline(float windX, float windY, float windZ, float turbulence,
            float minConditions, float maxConditions, float windVariability, float turbulenceMultiplier)
        {
            WindX = windX; WindY = windY; WindZ = windZ; Turbulence = turbulence;
            MinConditions = minConditions; MaxConditions = maxConditions;
            WindVariability = windVariability; TurbulenceMultiplier = turbulenceMultiplier;
        }
    }

    internal struct NativeValues
    {
        public float Conditions, CloudHeight, WindX, WindY, WindZ, Turbulence;
    }

    internal static class NativeWeather
    {
        public const float ConditionsCap = 0.6f;

        public const float ConditionsRate = 0.04f, CloudHeightRate = 50f, WindRate = 4f, TurbulenceRate = 0.1f;

        public const float MeanRadiusMetres = 10000f;

        public const float ConvectiveFog = 0.55f, MinWindRatio = 0.25f, MaxWindRatio = 3f;

        public static float Conditions(float meanSkyCover, float convective, in NativeBaseline b)
        {
            float lo = Math.Min(b.MinConditions, b.MaxConditions), hi = Math.Max(b.MinConditions, b.MaxConditions);
            float cover = Scalar.Clamp(Scalar.IsFinite(meanSkyCover) ? meanSkyCover : 0f, lo, hi);
            return Math.Min(ConditionsCap, Scalar.Clamp01(cover * (1f - ConvectiveFog * Scalar.Clamp01(convective))));
        }

        public static void Wind(in WeatherPoint at, in NativeBaseline b, out float x, out float y, out float z)
        {
            float factor = WindFactor(at, b.WindVariability);
            x = b.WindX * factor; y = b.WindY; z = b.WindZ * factor;
        }

        public static float WindFactor(in WeatherPoint at, float windVariability) =>
            Scalar.Lerp(1f, Scalar.Clamp(at.WindSpeed / WeatherField.BaseWindSpeed, MinWindRatio, MaxWindRatio), Scalar.Clamp01(windVariability));

        public static NativeBaseline MissionFromTargets(in WeatherPoint regional, in NativeBaseline captured, float targetWindX, float targetWindZ, float targetTurbulence)
        {
            float factor = WindFactor(regional, captured.WindVariability);
            bool wind = factor > 1e-3f && Scalar.IsFinite(targetWindX) && Scalar.IsFinite(targetWindZ);
            bool turbulence = captured.TurbulenceMultiplier > 1e-3f && Scalar.IsFinite(targetTurbulence);
            return new NativeBaseline(wind ? targetWindX / factor : captured.WindX, captured.WindY, wind ? targetWindZ / factor : captured.WindZ,
                turbulence ? Math.Min(captured.Turbulence, targetTurbulence / captured.TurbulenceMultiplier) : captured.Turbulence,
                captured.MinConditions, captured.MaxConditions, captured.WindVariability, captured.TurbulenceMultiplier);
        }

        public static float Turbulence(in WeatherPoint at, in NativeBaseline b) =>
            Math.Max(b.Turbulence, at.Turbulence) * Math.Max(0f, b.TurbulenceMultiplier);

        public static NativeValues Server(WeatherField field, in NativeBaseline b)
        {
            WeatherPoint centre = field.Regional();
            return Build(field.MeanCover(3), centre, centre, b);
        }

        public static NativeValues Client(WeatherField field, float cameraX, float cameraZ, float aircraftX, float aircraftZ, in NativeBaseline b)
        {
            WeatherPoint camera = field.Sample(cameraX, cameraZ);
            return Build(MeanSkyCover(field, cameraX, cameraZ, MeanRadiusMetres), camera, field.Sample(aircraftX, aircraftZ), b);
        }

        public static float MeanSkyCover(WeatherField field, float x, float z, float radius)
        {
            float sum = 0f;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                    sum += field.Sample(x + i * radius, z + j * radius).SkyCover;
            return sum / 9f;
        }

        private static NativeValues Build(float meanSkyCover, in WeatherPoint sky, in WeatherPoint air, in NativeBaseline b)
        {
            var v = new NativeValues
            {
                Conditions = Conditions(meanSkyCover, sky.Convective, b),
                CloudHeight = sky.NativeDeck,
                Turbulence = Turbulence(air, b),
            };
            Wind(air, b, out v.WindX, out v.WindY, out v.WindZ);
            return v;
        }

        public static NativeValues Ease(in NativeValues current, in NativeValues target, float dt)
        {
            dt = Math.Max(0f, dt);
            var next = new NativeValues
            {
                Conditions = Toward(current.Conditions, target.Conditions, ConditionsRate * dt),
                CloudHeight = Toward(current.CloudHeight, target.CloudHeight, CloudHeightRate * dt),
                Turbulence = Toward(current.Turbulence, target.Turbulence, TurbulenceRate * dt),
            };
            float dx = target.WindX - current.WindX, dy = target.WindY - current.WindY, dz = target.WindZ - current.WindZ;
            float length = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz), reach = WindRate * dt;
            float k = length <= reach || length < 1e-6f ? 1f : reach / length;
            next.WindX = current.WindX + dx * k; next.WindY = current.WindY + dy * k; next.WindZ = current.WindZ + dz * k;
            return next;
        }

        private static float Toward(float from, float to, float maxDelta) =>
            float.IsNaN(to) ? from : Math.Abs(to - from) <= maxDelta ? to : from + (to > from ? maxDelta : -maxDelta);
    }
}
