using BoscaliSummer.Features.Radio.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class HeatMusicTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Heat Radio rules");

        TestRunner.Run("Heat picks the level, the hunt holds the top one", () =>
        {
            TestRunner.AssertEqual(0, HeatMusic.LevelFor(0f, false, 0), "calm");
            TestRunner.AssertEqual(0, HeatMusic.LevelFor(float.NaN, false, 3), "hunts off");
            TestRunner.AssertEqual(1, HeatMusic.LevelFor(0.05f, false, 0), "noticed");
            TestRunner.AssertEqual(3, HeatMusic.LevelFor(0.6f, false, 0), "marked");
            TestRunner.AssertEqual(4, HeatMusic.LevelFor(0.75f, false, 0), "locked at the mod's 75% warning");
            TestRunner.AssertEqual(5, HeatMusic.LevelFor(1f, false, 0), "full");
            TestRunner.AssertEqual(5, HeatMusic.LevelFor(0f, true, 4), "heat resets as the hunt starts");
            TestRunner.AssertEqual(0, HeatMusic.LevelFor(0f, false, 5), "hunt over");
        });

        TestRunner.Run("A level is kept until heat falls clearly below its threshold", () =>
        {
            TestRunner.AssertEqual(2, HeatMusic.LevelFor(0.23f, false, 2), "held");
            TestRunner.AssertEqual(1, HeatMusic.LevelFor(0.23f, false, 1), "not entered early");
            TestRunner.AssertEqual(1, HeatMusic.LevelFor(0.21f, false, 2), "released");
        });

        TestRunner.Run("Every loop is a whole number of samples per bar, and its last bar leads into the first", () =>
        {
            foreach (HeatMusic.Track track in HeatMusic.Tracks)
            {
                int bar = track.SamplesPerBar(48000);
                int bars = 0;
                while (track.BarAt(bars * bar, 0, 48000) == bars) bars++;
                TestRunner.Assert(bars == 12 || bars == 16, track.Id + " bars");
                TestRunner.AssertEqual(0, track.BarAt(bars * bar - 100, 2880, 48000), track.Id + " wraps");
                TestRunner.AssertEqual(1, track.BarAt(bar - 100, 2880, 48000), track.Id + " leads the bar line");
            }
        });
    }
}
