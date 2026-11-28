using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal readonly struct ForecastStep
    {
        public int OffsetMinutes { get; }
        public float Conditions { get; }
        public float CloudDeckMetres { get; }
        public float RainProbability { get; }
        public RegimeSnapshot Regime { get; }

        public ForecastStep(int offsetMinutes, float conditions, float cloudDeckMetres, float rainProbability,
            WeatherRegimeType? state = null)
        {
            OffsetMinutes = offsetMinutes;
            Conditions = Math.Max(0f, Math.Min(1f, conditions));
            CloudDeckMetres = cloudDeckMetres;
            RainProbability = Math.Max(0f, Math.Min(1f, rainProbability));
            Regime = state.HasValue ? RegimeSnapshot.FromType(state.Value) : RegimeSnapshot.FromConditions(Conditions);
        }
    }

    internal readonly struct SolarData
    {
        public float ElevationDegrees { get; }
        public float AzimuthDegrees { get; }
        public float SunriseHour { get; }
        public float SunsetHour { get; }
        public bool PolarDay { get; }
        public bool PolarNight { get; }
        public float TimeToNextEventMinutes { get; }
        public string NextEventName { get; }

        public SolarData(
            float elevation,
            float azimuth,
            float sunriseHour,
            float sunsetHour,
            bool polarDay,
            bool polarNight,
            float timeToNextEvent,
            string nextEventName)
        {
            ElevationDegrees = elevation;
            AzimuthDegrees = azimuth;
            SunriseHour = sunriseHour;
            SunsetHour = sunsetHour;
            PolarDay = polarDay;
            PolarNight = polarNight;
            TimeToNextEventMinutes = timeToNextEvent;
            NextEventName = nextEventName;
        }
    }

    internal readonly struct LunarData
    {
        public string PhaseName { get; }
        public float IlluminationFraction { get; }
        public float MoonlightIntensity { get; }
        public bool IsMoonless { get; }

        public LunarData(string phaseName, float illumination, float moonlightIntensity, bool isMoonless)
        {
            PhaseName = phaseName;
            IlluminationFraction = Math.Max(0f, Math.Min(1f, illumination));
            MoonlightIntensity = moonlightIntensity;
            IsMoonless = isMoonless;
        }
    }

    internal static class WeatherForecast
    {
        public const float Rad2Deg = (float)(180.0 / Math.PI);
        public const float Deg2Rad = (float)(Math.PI / 180.0);
        public static readonly int[] DefaultOffsetsMinutes = { 0, 5, 10, 15, 30, 60 };

        public const float RainThreshold = 0.60f;

        public static float RainIntensityFromConditions(float conditions)
        {
            if (conditions < RainThreshold) return 0f;
            return (float)Math.Max(0.0, Math.Min(1.0, (conditions - RainThreshold) / 0.35));
        }

        public static ForecastStep SampleForecast(
            float currentConditions,
            float baseCloudHeight,
            int seed,
            float elapsedSeconds,
            int offsetMinutes)
        {
            float futureElapsed = elapsedSeconds + (offsetMinutes * 60f);

            double wave1 = Math.Sin((futureElapsed / 1200.0) + (seed * 0.17));
            double wave2 = Math.Cos((futureElapsed / 2700.0) + (seed * 0.31));
            double wave3 = Math.Sin((futureElapsed / 5400.0) + (seed * 0.73));

            double delta = (wave1 * 0.15) + (wave2 * 0.10) + (wave3 * 0.05);
            float futureConditions = (float)Math.Max(0.0, Math.Min(1.0, currentConditions + delta));

            double deckRatio = 1.0 - Math.Pow(futureConditions, 1.5) * 0.65;
            float futureDeck = (float)Math.Max(800.0, baseCloudHeight * deckRatio);

            float rainProb = RainIntensityFromConditions(futureConditions);

            return new ForecastStep(offsetMinutes, futureConditions, futureDeck, rainProb);
        }

        public static SolarData ComputeSolarData(
            float sunDirX, float sunDirY, float sunDirZ,
            float axisX, float axisY, float axisZ,
            float timeOfDayHours)
        {
            float mag = (float)Math.Sqrt(sunDirX * sunDirX + sunDirY * sunDirY + sunDirZ * sunDirZ);
            if (mag < 0.001f)
            {
                sunDirX = 0f; sunDirY = 1f; sunDirZ = 0f; mag = 1f;
            }
            float sx = sunDirX / mag;
            float sy = sunDirY / mag;
            float sz = sunDirZ / mag;

            float elevation = (float)Math.Asin(Math.Max(-1.0, Math.Min(1.0, sy))) * Rad2Deg;

            float azimuth = (float)Math.Atan2(sx, sz) * Rad2Deg;
            if (azimuth < 0f) azimuth += 360f;

            float aMag = (float)Math.Sqrt(axisX * axisX + axisY * axisY + axisZ * axisZ);
            if (aMag < 0.001f)
            {
                axisX = 0f; axisY = 0f; axisZ = 1f; aMag = 1f;
            }
            float ax = axisX / aMag;
            float ay = axisY / aMag;
            float az = axisZ / aMag;

            float sunrise = -1f;
            float sunset = -1f;
            bool alwaysAbove = true;
            bool alwaysBelow = true;

            const int sampleCount = 144;
            float prevElev = 0f;
            bool hasPrev = false;

            for (int i = 0; i <= sampleCount; i++)
            {
                float tHours = (i * 24f) / sampleCount;
                float hourDelta = tHours - timeOfDayHours;
                float angleRad = hourDelta * 15f * Deg2Rad;

                float cosA = (float)Math.Cos(angleRad);
                float sinA = (float)Math.Sin(angleRad);

                float dot = ax * sx + ay * sy + az * sz;
                float crossY = az * sx - ax * sz;

                float rotY = sy * cosA + crossY * sinA + ay * dot * (1f - cosA);
                float elev = (float)Math.Asin(Math.Max(-1.0, Math.Min(1.0, rotY))) * Rad2Deg;

                if (elev > 0f) alwaysBelow = false;
                if (elev < 0f) alwaysAbove = false;

                if (hasPrev)
                {
                    if (prevElev <= 0f && elev > 0f && sunrise < 0f)
                    {
                        float frac = -prevElev / (elev - prevElev);
                        sunrise = ((i - 1 + frac) * 24f) / sampleCount;
                    }

                    else if (prevElev >= 0f && elev < 0f && sunset < 0f)
                    {
                        float frac = prevElev / (prevElev - elev);
                        sunset = ((i - 1 + frac) * 24f) / sampleCount;
                    }
                }

                prevElev = elev;
                hasPrev = true;
            }

            bool polarDay = alwaysAbove;
            bool polarNight = alwaysBelow;

            float nextEventMinutes = -1f;
            string nextEvent = "---";

            if (!polarDay && !polarNight && sunrise >= 0f && sunset >= 0f)
            {
                float hoursToSunrise = (sunrise - timeOfDayHours + 24f) % 24f;
                float hoursToSunset = (sunset - timeOfDayHours + 24f) % 24f;

                if (hoursToSunrise < hoursToSunset)
                {
                    nextEvent = "SUNRISE";
                    nextEventMinutes = hoursToSunrise * 60f;
                }
                else
                {
                    nextEvent = "SUNSET";
                    nextEventMinutes = hoursToSunset * 60f;
                }
            }

            return new SolarData(
                elevation,
                azimuth,
                sunrise,
                sunset,
                polarDay,
                polarNight,
                nextEventMinutes,
                nextEvent);
        }

        public static LunarData ComputeLunarData(float moonPhase, float baseMoonlight = 0.05f)
        {
            float phase = moonPhase % 1f;
            if (phase < 0f) phase += 1f;

            float illumination = (float)(0.5 * (1.0 - Math.Cos(phase * Math.PI * 2.0)));
            float moonlight = baseMoonlight * illumination;

            string name;
            if (phase < 0.03f || phase > 0.97f) name = "New Moon";
            else if (phase < 0.22f) name = "Waxing Crescent";
            else if (phase < 0.28f) name = "First Quarter";
            else if (phase < 0.47f) name = "Waxing Gibbous";
            else if (phase < 0.53f) name = "Full Moon";
            else if (phase < 0.72f) name = "Waning Gibbous";
            else if (phase < 0.78f) name = "Last Quarter";
            else name = "Waning Crescent";

            bool moonless = illumination < 0.02f;
            return new LunarData(name, illumination, moonlight, moonless);
        }

        public static void FormatWind(float vx, float vz, out float speedKts, out int towardsDeg, out int fromDeg)
        {
            float speedMs = (float)Math.Sqrt(vx * vx + vz * vz);
            speedKts = speedMs * 1.943844f;

            if (speedMs < 0.1f)
            {
                towardsDeg = 0;
                fromDeg = 0;
                return;
            }

            towardsDeg = (int)Math.Round(Math.Atan2(vx, vz) * Rad2Deg);
            if (towardsDeg < 0) towardsDeg += 360;
            towardsDeg %= 360;

            fromDeg = (towardsDeg + 180) % 360;
        }
    }
}
