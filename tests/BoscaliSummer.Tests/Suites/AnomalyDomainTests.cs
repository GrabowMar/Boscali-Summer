using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AnomalyDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("14. Spooktober & Kaiju Domain Rules");

        TestRunner.Run("HellRules.PickFarCorner stays inside map bounds and avoids airbases & gate across map sizes", () =>
        {
            var sizes = new[] { (163000f, 81000f), (81000f, 81000f), (60000f, 60000f) };
            for (int i = 0; i < sizes.Length; i++)
            {
                (float mapW, float mapH) = sizes[i];
                float halfX = mapW * 0.5f;
                float halfZ = mapH * 0.5f;
                var airbases = new List<(float x, float z)>
                {
                    (-halfX * 0.65f, -halfZ * 0.65f),
                    ( halfX * 0.65f, -halfZ * 0.65f),
                    (-halfX * 0.65f,  halfZ * 0.65f),
                };

                HellRules.PickFarCorner(mapW, mapH, -halfX * 0.5f, -halfZ * 0.5f, airbases, HellRules.DimensionRadius, out float cx, out float cz);

                TestRunner.Assert(MathF.Abs(cx) + HellRules.DimensionRadius <= halfX + 1f,
                    $"map {mapW}x{mapH}: caldera cx={cx} + radius inside halfX={halfX}");
                TestRunner.Assert(MathF.Abs(cz) + HellRules.DimensionRadius <= halfZ + 1f,
                    $"map {mapW}x{mapH}: caldera cz={cz} + radius inside halfZ={halfZ}");
                TestRunner.Assert(cx > 0f && cz > 0f,
                    $"map {mapW}x{mapH}: picked the clear NE corner ({cx}, {cz}) away from SW/SE/NW airbases");
            }
        });

        TestRunner.Run("HellRules.EnteredRift & HellControl.Advance respect cylinder bounds and zero-vs-zero hold", () =>
        {
            float r = HellRules.PortalRadius;
            TestRunner.Assert(HellRules.EnteredRift(60f, 20f, r), "low pass inside rift enters");
            TestRunner.Assert(HellRules.EnteredRift(HellRules.EntryFloor, 0f, r), "entry floor boundary enters");
            TestRunner.Assert(HellRules.EnteredRift(HellRules.EntryHeight, r * HellRules.EntryRadiusFactor - 0.1f, r), "upper rim boundary enters");
            TestRunner.Assert(!HellRules.EnteredRift(HellRules.EntryHeight + 1f, 0f, r), "above ceiling misses");
            TestRunner.Assert(!HellRules.EnteredRift(HellRules.EntryFloor - 1f, 0f, r), "below floor misses");
            TestRunner.Assert(!HellRules.EnteredRift(50f, r * HellRules.EntryRadiusFactor + 1f, r), "outside radius misses");
            TestRunner.Assert(!HellRules.EnteredRift(float.NaN, 0f, r), "NaN height rejected");

            TestRunner.AssertNear(0.5f, HellControl.Advance(0.5f, 0, 0, 1f), 1e-6f, "zero vs zero holds progress");
            TestRunner.AssertNear(0.4f, HellControl.Advance(0.4f, 3, 3, 1f), 1e-6f, "equal forces hold progress");
            TestRunner.Assert(HellControl.Advance(0.4f, 3, 1, 1f) > 0.4f, "attacker superiority advances");
            TestRunner.Assert(HellControl.Advance(0.4f, 1, 3, 1f) < 0.4f, "defender superiority reclaims");
        });

        TestRunner.Run("KaijuRules honors startTime grace window and Raging cooldown scaling", () =>
        {
            var d = new KaijuDamage { Throat = true, WristL = true, WristR = true, Eyes = 2, Sacs = 6, Knees = 2, Broken = 0, Total = 21 };
            var rules = new KaijuRules(startTime: 300f);

            TestRunner.AssertEqual(KaijuAction.SwipeR, rules.Choose(300f, new KaijuSense { Distance = 400f, Bearing = 10f }, d),
                "swipe available immediately at startTime");
            TestRunner.AssertEqual(KaijuAction.Walk, rules.Choose(303f, new KaijuSense { Distance = 5000f, Bearing = 0f }, d),
                "laser (308) and spike (304) wait out startTime grace");
            TestRunner.AssertEqual(KaijuAction.Spike, rules.Choose(304f, new KaijuSense { Distance = 5000f, Bearing = 0f }, d),
                "spike ready at startTime + 4 s");
            TestRunner.AssertEqual(KaijuAction.LaserCharge, rules.Choose(308f, new KaijuSense { Distance = 5000f, Bearing = 0f }, d),
                "laser ready at startTime + 8 s");

            var raging = d;
            raging.Broken = 11;
            TestRunner.Assert(raging.Raging, "11/21 broken weakspots triggers Raging");

            var rageRules = new KaijuRules(startTime: 400f);
            rageRules.Commit(KaijuAction.LaserCharge, 400f, raging);
            rageRules.Commit(KaijuAction.Spike, 400f, raging);
            TestRunner.AssertEqual(KaijuAction.Walk, rageRules.Choose(409f, new KaijuSense { Distance = 5000f, Bearing = 0f }, raging),
                "raging spike on 9.1 s cooldown (14 * 0.65) still cooling at 409 s");
            TestRunner.AssertEqual(KaijuAction.Spike, rageRules.Choose(409.2f, new KaijuSense { Distance = 5000f, Bearing = 0f }, raging),
                "raging spike ready after 9.1 s");
            TestRunner.AssertEqual(KaijuAction.Spike, rageRules.Choose(415.5f, new KaijuSense { Distance = 5000f, Bearing = 0f }, raging),
                "raging laser (24 * 0.65 = 15.6 s) still cooling at 415.5 s");
            TestRunner.AssertEqual(KaijuAction.LaserCharge, rageRules.Choose(415.7f, new KaijuSense { Distance = 5000f, Bearing = 0f }, raging),
                "raging laser ready after 15.6 s");
        });

        TestRunner.Run("AceRules supports uncorrelated dual-roll Tick, Phase scaling, TryConsumeBlink and custom Lives", () =>
        {
            var dual = new AceRules(AceTuning.Default);
            dual.Tick(new AceSense { Now = 0f, HasTarget = true, TargetDistance = 3000f }, choiceRoll01: 0.9f, durationRoll01: 0f);
            TestRunner.AssertEqual(AceMood.Hunt, dual.Mood, "starts in Hunt");
            TestRunner.AssertEqual(AceMood.Stalk,
                dual.Tick(new AceSense { Now = 10f, HasTarget = true, TargetDistance = 3000f }, choiceRoll01: 0.9f, durationRoll01: 0f),
                "durationRoll 0 ends Hunt at 10 s while choiceRoll 0.9 picks Stalk");
            TestRunner.AssertEqual(AceMood.Stalk,
                dual.Tick(new AceSense { Now = 17.9f, HasTarget = true, TargetDistance = 3000f }, choiceRoll01: 0.9f, durationRoll01: 0f),
                "Stalk with durationRoll 0 lasts StalkMin (8 s)");
            TestRunner.AssertEqual(AceMood.Hunt,
                dual.Tick(new AceSense { Now = 18.1f, HasTarget = true, TargetDistance = 3000f }, choiceRoll01: 0.1f, durationRoll01: 0f),
                "Stalk ends right after 8 s");

            var custom = AceTuning.Default;
            custom.Lives = 5;
            var phases = new AceRules(custom);
            TestRunner.AssertEqual(0, phases.Phase, "5/5 -> Phase 0");
            TestRunner.AssertNear(20f, phases.EffectiveBlinkCooldown, 1e-4f, "Phase 0 blink cooldown 1.0x");
            TestRunner.AssertNear(1f, phases.MoodDurationScale, 1e-4f, "Phase 0 mood scale 1.0x");
            TestRunner.Assert(phases.AbsorbLethal() && phases.Phase == 1, "4/5 -> Phase 1");
            TestRunner.AssertNear(17f, phases.EffectiveBlinkCooldown, 1e-4f, "Phase 1 blink cooldown 0.85x");
            TestRunner.AssertNear(0.80f, phases.MoodDurationScale, 1e-4f, "Phase 1 mood scale 0.80x");
            TestRunner.Assert(phases.AbsorbLethal() && phases.Phase == 2, "3/5 -> Phase 2");
            TestRunner.Assert(phases.AbsorbLethal() && phases.Phase == 2, "2/5 -> Phase 2");
            TestRunner.Assert(phases.AbsorbLethal() && !phases.AbsorbLethal() && phases.Lives == 1 && phases.Phase == 2,
                "1/5 is final life in Phase 2");
            TestRunner.AssertNear(14.4f, phases.EffectiveBlinkCooldown, 1e-4f, "Phase 2 blink cooldown 0.72x");
            TestRunner.AssertNear(0.68f, phases.MoodDurationScale, 1e-4f, "Phase 2 mood scale 0.68x");

            var blink = new AceRules(AceTuning.Default);
            TestRunner.Assert(blink.TryConsumeBlink(100f), "first Feint/blink consumes cooldown");
            TestRunner.Assert(!blink.WantsBlink(new AceSense { Now = 110f, HullLostInWindow = 0.5f }), "damage blink shares cooldown");
            TestRunner.Assert(!blink.TryConsumeBlink(119f), "cooldown holds until 120 s");
            TestRunner.Assert(blink.TryConsumeBlink(120f), "cooldown clears at 120 s");
        });

        TestRunner.Run("SpookProgress handles v1/v2/v3, GigaflyBeaten and Reset()", () =>
        {
            TestRunner.AssertEqual(2, SpookProgress.Load("v1;x;d=2;y").ChainLevel, "v1 chain depth");
            TestRunner.AssertEqual(2, SpookProgress.Load("v2;x;b=5;y").ChainLevel, "v2 mask");
            TestRunner.AssertEqual(3, SpookProgress.Load("v3;b=7").ChainLevel, "v3 mask");
            TestRunner.AssertEqual(0, SpookProgress.Load("v3;b=16").ChainLevel, "unknown v3 bit rejected");

            var p = new SpookProgress();
            TestRunner.Assert(p.RecordDefeat(SpookBoss.Gigafly) && !p.RecordDefeat(SpookBoss.Gigafly), "Gigafly records once");
            TestRunner.AssertEqual("v3;b=0", p.Save(), "Gigafly kept out of shared v3 mask");
            SpookProgress roundTrip = SpookProgress.Load(p.Save(), gigafly: p.Beaten(SpookBoss.Gigafly));
            TestRunner.Assert(roundTrip.Beaten(SpookBoss.Gigafly) && roundTrip.ChainLevel == 1, "Gigafly round-trips");

            roundTrip.RecordDefeat(SpookBoss.Kaiju);
            roundTrip.RecordDefeat(SpookBoss.FallenAce);
            roundTrip.RecordDefeat(SpookBoss.HellsArmy);
            TestRunner.AssertEqual(4, roundTrip.ChainLevel, "all 4 bosses beaten");
            TestRunner.AssertEqual("v3;b=7", roundTrip.Save(), "v3 save stays b=7");

            roundTrip.Reset();
            TestRunner.AssertEqual(0, roundTrip.ChainLevel, "Reset clears ChainLevel");
            TestRunner.Assert(!roundTrip.Beaten(SpookBoss.Gigafly) && !roundTrip.Beaten(SpookBoss.Kaiju), "Reset clears all flags");
            TestRunner.AssertEqual("v3;b=0", roundTrip.Save(), "Reset saves as v3;b=0");
        });

        TestRunner.EndSuite();
    }
}
