namespace BoscaliSummer.Core.Contracts
{
    internal readonly struct WeatherViewSample
    {
        public readonly float Cover, CloudBase, CloudTop, Rain01;
        public readonly bool Night;

        public WeatherViewSample(float cover, float cloudBase, float cloudTop, float rain01, bool night)
        {
            Cover = cover; CloudBase = cloudBase; CloudTop = cloudTop; Rain01 = rain01; Night = night;
        }

        public static bool IsNightHour(float timeOfDayHours) => timeOfDayHours >= 18.5f || timeOfDayHours <= 5.5f;
    }

    internal interface IWeatherView
    {
        bool TrySample(float globalX, float globalZ, out WeatherViewSample sample);
    }
}
