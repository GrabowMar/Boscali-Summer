using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal static class SpaceSky
    {
        private const float NativeDeckDepth = 600f;

        public static bool TrySample(GlobalPosition point, out WeatherViewSample sample)
        {
            if (ModuleServices.TryGet(out IWeatherView view) && !(view is Object unity && unity == null) &&
                view.TrySample(point.x, point.z, out sample) && Valid(sample)) return true;
            return TryNative(out sample);
        }

        public static bool TryNative(out WeatherViewSample sample)
        {
            sample = default;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level == null || float.IsNaN(level.conditions) || float.IsNaN(level.cloudHeight) || float.IsNaN(level.timeOfDay)) return false;
            sample = new WeatherViewSample(Mathf.Clamp01(level.conditions), level.cloudHeight, level.cloudHeight + NativeDeckDepth, 0f,
                WeatherViewSample.IsNightHour(level.timeOfDay));
            return true;
        }

        private static bool Valid(in WeatherViewSample s) =>
            !float.IsNaN(s.Cover) && !float.IsNaN(s.Rain01) && !float.IsInfinity(s.Cover) && !float.IsInfinity(s.Rain01);
    }
}
