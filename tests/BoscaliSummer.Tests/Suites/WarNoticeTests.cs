using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Theater.Domain.UrbanCombat;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

internal static class WarNoticeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("War notices");

        TestRunner.Run("Only a base that was ours is lost, and it is lost once", () =>
        {
            const byte us = 1, them = 2;
            string Text(byte before, byte owner) => WarNotices.Capture(7, "Alpha", before, owner, us).Text;

            TestRunner.AssertEqual("Alpha: ENEMY DRIVEN OUT", Text(them, 0), "we are taking their base");
            TestRunner.AssertEqual("Alpha SECURED!", Text(0, us), "and now we hold it");
            TestRunner.AssertEqual("Alpha LOST!", Text(us, 0), "they are taking ours");
            TestRunner.AssertEqual("ENEMY HOLDS Alpha", Text(0, them), "a neutral base falls to them without a second loss");
            TestRunner.AssertEqual("Alpha LOST!", Text(us, them), "a base taken in one step is still lost");
        });

        TestRunner.Run("Our attack that fails or is struck off says so; the enemy's and a remounted one do not", () =>
        {
            const byte us = 1, them = 2;
            var news = new OffensiveNews();
            var lines = new List<WarNotice>();
            string Look(params WarOffensiveView[] attacks)
            {
                lines.Clear();
                news.Look(Snapshot(attacks), us, lines);
                return string.Join("|", lines.ConvertAll(n => n.Text));
            }

            Look(Attack(1, us, WarOffensivePhase.Attack), Attack(2, them, WarOffensivePhase.Attack));
            TestRunner.AssertEqual("OUR ATTACK ON Bravo FAILED",
                Look(Attack(1, us, WarOffensivePhase.Exhausted), Attack(2, them, WarOffensivePhase.Exhausted)), "only our failure is ours to report");
            TestRunner.AssertEqual("", Look(), "and it is reported once");

            TestRunner.AssertEqual("OUR BUILDUP: Bravo", Look(Attack(3, us, WarOffensivePhase.BuildUp)), "a new build-up");
            TestRunner.AssertEqual("OUR BUILDUP: Bravo", Look(Attack(4, us, WarOffensivePhase.BuildUp)), "mounted anew on the same town");
            TestRunner.AssertEqual("OUR ATTACK ON Bravo CALLED OFF", Look(), "struck off before it went in");
        });

        TestRunner.Run("A base alarm comes back only after three quiet minutes, base by base", () =>
        {
            var alarms = new BaseAlarmMemory();
            TestRunner.Assert(alarms.Threatened("ALPHA", 0f), "first threat");
            TestRunner.Assert(alarms.Threatened("BRAVO", 0f), "a second base is its own news");
            TestRunner.Assert(!alarms.Threatened("ALPHA", 100f), "the threat crosses the ring again");
            TestRunner.Assert(!alarms.Threatened("ALPHA", 100f + BaseAlarmMemory.QuietSeconds - 1f), "still not quiet for long enough");
            TestRunner.Assert(alarms.Threatened("BRAVO", 200f), "a quiet base is news again");
            alarms.Reset();
            TestRunner.Assert(alarms.Threatened("ALPHA", 101f), "a new scene starts clean");
        });

        TestRunner.Run("The news wire raises the alert when it goes up, not while it holds", () =>
        {
            var feed = new MfdNewsFeed();
            bool Alert(float now, int defcon) => feed.UpdateTheaterStatus(now, defcon, 0.5f, float.NaN, 0, 0) != null;

            TestRunner.Assert(Alert(100f, 2), "the alert goes up");
            TestRunner.Assert(!Alert(200f, 2) && !Alert(300f, 1), "and holds without news");
            TestRunner.Assert(!Alert(400f, 4), "standing down is not an alert");
            TestRunner.Assert(Alert(500f, 2), "the next rise is news again");
            feed.Clear();
            TestRunner.Assert(Alert(100f, 2), "a new mission starts clean");
        });

        TestRunner.EndSuite();
    }

    private static WarOffensiveView Attack(int id, byte side, WarOffensivePhase phase) =>
        new WarOffensiveView(id, side, 1, phase, 0f, 0f, false, new[] { 2 });

    private static WarSnapshotView Snapshot(WarOffensiveView[] attacks) => new WarSnapshotView(1, 0f,
        new[] { new WarZoneView(2, "Bravo", WarZoneKind.Town, 0f, 0f, 100f, 0, 0, 1f, 1f, 0f) },
        Array.Empty<WarLinkView>(), Array.Empty<WarFrontLineView>(), Array.Empty<WarFrontView>(), Array.Empty<WarRegimentView>(),
        attacks, Array.Empty<WarEffectView>());
}
