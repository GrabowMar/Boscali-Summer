namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class TapeCuts
    {
        public static WeatherKey Place(WeatherKey key) =>
            key.WithOffset(TapeOpening.Solve(WeatherTape.For(key), key, false).Offset);

        public static WeatherKey Story(WeatherKey key, float now, byte story) =>
            Place(key.Rebased(now).WithStory(story));

        public static WeatherKey Reroll(WeatherKey key, float now) =>
            Place(key.Rebased(now).WithLayoutSalt(unchecked((byte)(key.LayoutSalt + 1))));
    }
}
