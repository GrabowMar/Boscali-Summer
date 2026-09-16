using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal enum WeatherScenario { HurricaneEye, SquallAssault, MountainWave, SeaFog, FrontalPassage, ResetAll }

    internal static class WeatherScenarios
    {
        public static WeatherKey Apply(WeatherScenario scenario, WeatherKey basis, bool hasCamera,
            float x, float z, float forwardX, float forwardZ)
        {
            byte story = WeatherKey.None, pin = WeatherKey.None, sets = 0;
            float ahead = -1f;
            switch (scenario)
            {
                case WeatherScenario.HurricaneEye: pin = 43; sets = Superstructures.StormEyeSet; ahead = 0f; break;
                case WeatherScenario.SquallAssault: story = (byte)StoryKind.ColdFront; sets = Superstructures.SquallLineSet | Superstructures.SupercellSet; break;
                case WeatherScenario.MountainWave: pin = 7; sets = Superstructures.LenticularSet; ahead = 25000f; break;
                case WeatherScenario.SeaFog: pin = 0; sets = Superstructures.FogBankSet; break;
                case WeatherScenario.FrontalPassage: story = (byte)StoryKind.FrontalSystem; break;
                case WeatherScenario.ResetAll: break;
                default: throw new ArgumentOutOfRangeException(nameof(scenario));
            }
            float length = (float)Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            if (length < 0.001f) { forwardX = 0f; forwardZ = 1f; length = 1f; }
            bool anchor = hasCamera && ahead >= 0f;

            WeatherKey keyed = basis.With(story, pin, sets);
            keyed = anchor
                ? keyed.WithAnchor(x + forwardX / length * ahead, z + forwardZ / length * ahead)
                : keyed.WithoutAnchor();
            return keyed.Rebased(basis.Epoch, scenario == WeatherScenario.ResetAll);
        }
    }
}
