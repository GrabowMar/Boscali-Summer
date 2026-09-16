namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class WeatherHeartbeat
    {
        public const float PeriodSeconds = 8f;

        public static bool Due(bool server, bool fieldReady, bool hasKey, float unscaledNow, float lastBroadcast) =>
            server && fieldReady && hasKey && unscaledNow - lastBroadcast > PeriodSeconds;
    }
}
