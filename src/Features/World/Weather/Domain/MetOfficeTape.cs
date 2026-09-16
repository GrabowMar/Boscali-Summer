namespace BoscaliSummer.Features.Weather.Domain
{
    internal readonly struct TapeSwitchPlan
    {
        public readonly WeatherKey Key;
        public readonly bool TapeMoves, ConsoleAuto, ManualOverride;

        public TapeSwitchPlan(WeatherKey key, bool tapeMoves, bool consoleAuto, bool manualOverride)
        { Key = key; TapeMoves = tapeMoves; ConsoleAuto = consoleAuto; ManualOverride = manualOverride; }
    }

    internal static class TapeSwitch
    {
        public static TapeSwitchPlan Plan(WeatherKey key, bool moves, float now, float speedMps)
        {
            WeatherKey next = key.Rebased(now, moves, speedMps);
            bool pinned = key.SkyPin < SkyLibrary.Count;
            return new TapeSwitchPlan(next, moves, moves, !moves || pinned);
        }

        public static WeatherKey Pace(WeatherKey key, float now, float speedMps) => key.Rebased(now, key.Dynamic, speedMps);

        public static WeatherKey Held(WeatherKey before, WeatherKey after) => after.WithOffset(before.Offset);

        public static int Step(int pace, int direction) =>
            pace + direction < TapePace.MinPace ? TapePace.MinPace : pace + direction > TapePace.MaxPace ? TapePace.MaxPace : pace + direction;
    }
}
