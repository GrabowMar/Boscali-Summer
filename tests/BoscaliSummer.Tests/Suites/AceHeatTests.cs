using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AceHeatTests
{
    private const float Bar = 24f, Ready = AceCareer.GraceSeconds;

    // Ticks once a second, as the host does; returns the time reached.
    private static float Fly(AceCareer career, float from, int seconds, bool seen, float size = 1f)
    {
        for (int i = 0; i < seconds; i++)
        {
            float now = from + i;
            if (seen) career.Spotted(now, Bar, size);
            career.Cool(now, Bar);
        }
        return from + seconds;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Enemy heat rules");

        TestRunner.Run("Being seen alone raises heat, faster and further for a bigger aircraft, but never calls aces", () =>
        {
            var fighter = new AceCareer();
            var giant = new AceCareer();
            Fly(fighter, 0f, 30, true);
            Fly(giant, 0f, 30, true, 2f);
            TestRunner.Assert(fighter.Heat > 0f && giant.Heat > fighter.Heat * 1.5f, "size speeds it up");
            Fly(fighter, 30f, 2000, true);
            Fly(giant, 30f, 2000, true, 2f);
            TestRunner.AssertEqual(2, HeatLevels.LevelFor(fighter.Heat / Bar, 0), "fighter level");
            TestRunner.AssertEqual(3, HeatLevels.LevelFor(giant.Heat / Bar, 0), "giant level");
            TestRunner.AssertEqual(0, giant.WingDue(5000f, Bar), "no aces for being seen");
        });

        TestRunner.Run("Heat holds while the enemy sees you and cools once you hide", () =>
        {
            var career = new AceCareer();
            career.AddHeat(9f, 0f, Bar);
            career.AddHeat(9f, 0f, Bar);
            float now = Fly(career, 0f, 300, true);
            TestRunner.AssertEqual(18f, career.Heat, "held");
            Fly(career, now, (int)(AceCareer.CoolDelay + AceCareer.CoolSeconds) + 2, false);
            TestRunner.AssertEqual(0f, career.Heat, "cold again");
        });

        TestRunner.Run("Heat 4 sends a pair, heat 5 adds the full wing, each once", () =>
        {
            var career = new AceCareer();
            career.AddHeat(9f, 0f, Bar);
            career.AddHeat(9f, 0f, Bar);
            TestRunner.AssertEqual(0, career.WingDue(Ready - 1f, Bar), "opening grace");
            TestRunner.AssertEqual(4, career.WingDue(Ready, Bar), "the pair");
            career.Begin(4);
            TestRunner.AssertEqual(0, career.WingDue(Ready + 1f, Bar), "only one pair");
            career.AddHeat(9f, Ready + 2f, Bar);
            TestRunner.AssertEqual(5, career.WingDue(Ready + 2f, Bar), "the full wing joins");
            career.Begin(5);
            TestRunner.AssertEqual(0, career.WingDue(Ready + 3f, Bar), "only one full wing");
            career.Finish(Ready + 10f, 180f, true);
            TestRunner.AssertEqual(2, HeatLevels.LevelFor(career.Heat / Bar, 0), "a survived hunt takes the pressure off");
            TestRunner.AssertEqual(1, career.Defeats, "credited");
            career.AddHeat(9f, Ready + 11f, Bar);
            career.AddHeat(9f, Ready + 11f, Bar);
            TestRunner.AssertEqual(0, career.WingDue(Ready + 11f, Bar), "quiet period");
            TestRunner.Assert(career.WingDue(Ready + 190f, Bar) > 0, "and again after it");
        });

        TestRunner.Run("Death clears heat, one kill never fills the bar, bad numbers do nothing", () =>
        {
            var career = new AceCareer();
            career.AddHeat(1000f, 0f, Bar, 2f);
            TestRunner.AssertEqual(Bar * AceCareer.MaxShare, career.Heat, "per-kill limit");
            career.PilotDied(false);
            TestRunner.AssertEqual(0f, career.Heat, "death");
            career.AddHeat(float.NaN, 0f, Bar);
            career.Spotted(float.NaN, Bar, 1f);
            career.Spotted(1f, 0f, 1f);
            TestRunner.AssertEqual(0f, career.Heat, "bad numbers");
            TestRunner.AssertEqual(1f, AceCareer.SizeFactor(0f), "unknown mass");
            TestRunner.AssertEqual(2f, AceCareer.SizeFactor(500000f), "size limit");
        });

        TestRunner.Run("Each level makes enemies want you more, and an ace wing never passes four", () =>
        {
            for (int level = 2; level <= HeatLevels.Count; level++)
                TestRunner.Assert(HeatLevels.Focus(level) > HeatLevels.Focus(level - 1), "level " + level);
            TestRunner.AssertEqual(1f, HeatLevels.Focus(1), "no focus at level 1");
            for (int tier = 1; tier <= 5; tier++)
                TestRunner.Assert(AceCareer.WingSize(tier, 4) == 2 && AceCareer.WingSize(tier, 5) is > 2 and <= 4, "tier " + tier);
        });
    }
}
