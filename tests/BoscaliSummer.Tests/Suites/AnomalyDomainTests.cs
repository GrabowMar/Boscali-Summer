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

        TestRunner.Run("KaijuBeast runs a claw through its stages and chains the third blow into a slam", () =>
        {
            var b = new KaijuBeast();
            for (int blow = 0; blow < 4; blow++)
            {
                TestRunner.Assert(b.TryStart(KaijuMove.Claw), "claw " + blow + " starts");
                TestRunner.AssertEqual(blow % 3, b.Combo, "combo " + blow);
                TestRunner.Assert(!b.TryStart(KaijuMove.Roar), "one move at a time");
                Run(b, 0.75f);
                TestRunner.AssertEqual(KaijuStage.Active, b.Stage, "the blow falls after the windup");
                Run(b, 1.1f);
                TestRunner.AssertEqual(KaijuMove.None, b.Move, "and is over");
            }
            Run(b, 2f);
            b.TryStart(KaijuMove.Claw);
            TestRunner.AssertEqual(0, b.Combo, "a pause starts the row again");
        });

        TestRunner.Run("KaijuBeast heat: rests at 55, chokes at 100, is quenched by water", () =>
        {
            var b = new KaijuBeast();
            b.Feed(45f);
            Run(b, 0.1f);
            TestRunner.AssertEqual(KaijuMove.Vent, b.Move, "100 heat vents");
            Run(b, 5.8f);
            TestRunner.AssertEqual(KaijuMove.None, b.Move, "five seconds later it moves again");
            TestRunner.Assert(b.Heat > 39f && b.Heat < 43f, "cooled to about 40, was " + b.Heat);
            Run(b, 30f);
            TestRunner.AssertNear(KaijuBeast.RestHeat, b.Heat, 0.1f, "warms back to rest and no further");
            for (int i = 0; i < 60; i++) b.Tick(0.1f, true, false);
            TestRunner.AssertEqual(KaijuBand.Cold, KaijuBeast.BandOf(b.Heat), "six seconds of water make it cold");

            var lance = new KaijuBeast();
            lance.TryStart(KaijuMove.Lance);
            for (int i = 0; i < 150 && lance.Move == KaijuMove.Lance; i++) lance.Tick(0.05f, false, true);
            TestRunner.AssertEqual(KaijuMove.Vent, lance.Move, "a lance held from rest burns itself out");
            var brief = new KaijuBeast();
            brief.TryStart(KaijuMove.Lance);
            Run(brief, 2f);
            TestRunner.AssertEqual(KaijuStage.Recover, brief.Stage, "letting go ends the lance");
        });

        TestRunner.Run("KaijuBeast broken zones take moves away and open the core", () =>
        {
            var b = new KaijuBeast();
            b.Break(KaijuZone.Throat); b.Break(KaijuZone.TailRoot); b.Break(KaijuZone.ChimneyAft);
            TestRunner.Assert(!b.TryStart(KaijuMove.Lance) && !b.TryStart(KaijuMove.Tail), "no throat, no lance; no tail root, no sweep");
            TestRunner.AssertEqual(KaijuBeast.ShellsPerChimney, b.Shells, "half a barrage from one chimney");
            b.Break(KaijuZone.ChimneyFore);
            TestRunner.AssertEqual(-1f, b.Wait(KaijuMove.Barrage), "none from none");
            b.Break(KaijuZone.ElbowL);
            TestRunner.Assert(!b.CanGallop && b.Wait(KaijuMove.Pounce) == 0f, "one leg: no gallop");
            b.Break(KaijuZone.KneeR);
            TestRunner.AssertEqual(-1f, b.Wait(KaijuMove.Pounce), "two legs: no pounce");
            TestRunner.AssertEqual(6, b.BrokenCount, "six zones broken");

            TestRunner.AssertEqual(0f, KaijuBeast.Taken(KaijuZone.Core, 10f, 0u), "shut ribs cover the core");
            TestRunner.AssertEqual(1f, KaijuBeast.Taken(KaijuZone.Core, 10f, 1u << (int)KaijuZone.RibsR), "a side shot away leaves it open");
            TestRunner.AssertEqual(2f, KaijuBeast.Taken(KaijuZone.Core, 90f, 0u), "molten: twice the damage");
        });

        TestRunner.Run("KaijuBeast.Choose picks by range and bearing; pounce waits for the key", () =>
        {
            var b = new KaijuBeast();
            TestRunner.AssertEqual(KaijuMove.Claw, b.Choose(new KaijuSense { Distance = 60f }), "claw in reach");
            TestRunner.AssertEqual(KaijuMove.Tail, b.Choose(new KaijuSense { Distance = 60f, Bearing = 170f }), "tail behind");
            TestRunner.AssertEqual(KaijuMove.Pounce, b.Choose(new KaijuSense { Distance = 250f }), "pounce on the ground ahead");
            TestRunner.AssertEqual(KaijuMove.Lance, b.Choose(new KaijuSense { Distance = 3000f, Air = true }), "lance at a far aircraft");
            TestRunner.AssertEqual(KaijuMove.Roar, b.Choose(new KaijuSense { Distance = 3000f, Air = true, Missiles = 4 }), "roar at a salvo");
            TestRunner.AssertEqual(KaijuMove.None, b.Choose(new KaijuSense { Distance = 9000f }), "walk on when far");
            b.TryStart(KaijuMove.Pounce);
            for (int i = 0; i < 40; i++) b.Tick(0.05f, false, true);
            TestRunner.AssertEqual(KaijuStage.Windup, b.Stage, "still crouched while the key is down");
            b.Tick(0.05f, false, false);
            TestRunner.AssertEqual(KaijuStage.Active, b.Stage, "leaps when it is let go");
        });

        TestRunner.Run("KaijuGait keeps two feet down until it gallops, and no step is longer than its legs", () =>
        {
            for (float speed = 6f; speed <= 56f; speed += 2f)
            {
                bool gallops = KaijuGait.Gallops(speed, false);
                KaijuGait gait = KaijuGait.At(speed, gallops ? 1f : 0f);
                float share = 0f;
                for (int i = 0; i < 200; i++)
                {
                    int down = 0;
                    for (int f = 0; f < KaijuGait.Feet; f++) if (gait.Swing(f, i / 200f + 3.0001f) < 0f) down++;
                    TestRunner.Assert(gallops || down >= 2, "feet down at " + speed + ": " + down);
                    share += down / 800f;
                }
                TestRunner.AssertNear(gait.Duty, share, 0.02f, "duty");
                TestRunner.Assert(speed / gait.Rate * gait.Duty < 78f, "way under a standing foot at " + speed + ": " + speed / gait.Rate * gait.Duty);
            }
        });

        TestRunner.Run("KaijuGait walks each hind foot before the fore foot of its side", () =>
        {
            KaijuGait walk = KaijuGait.At(KaijuGait.Walk, 0f);
            float Down(int f) { for (int i = 0; ; i++) if (walk.Swing(f, i / 100f) >= 0f && walk.Swing(f, (i + 1) / 100f) < 0f) return (i + 1) % 100 / 100f; }
            float hindLeft = Down(2);
            TestRunner.AssertNear(0.25f, (Down(0) - hindLeft + 1f) % 1f, 0.02f, "fore left");
            TestRunner.AssertNear(0.5f, (Down(3) - hindLeft + 1f) % 1f, 0.02f, "hind right");
            TestRunner.AssertNear(0.75f, (Down(1) - hindLeft + 1f) % 1f, 0.02f, "fore right");
        });

        TestRunner.Run("KaijuGait changes without a jump, and its steps begin and end on the ground", () =>
        {
            KaijuGait last = KaijuGait.At(0f, 0f);
            for (float speed = 0.1f; speed < 50f; speed += 0.1f)
            {
                KaijuGait gait = KaijuGait.At(speed, 0f);
                TestRunner.Assert(Math.Abs(gait.Duty - last.Duty) < 0.01f && Math.Abs(gait.Rate - last.Rate) < 0.02f && Math.Abs(gait.Lift - last.Lift) < 0.1f, "jump at " + speed);
                last = gait;
            }
            for (int i = 0; i < 100; i++)
            {
                TestRunner.Assert(Math.Abs(KaijuGait.Path((i + 1) / 100f) - KaijuGait.Path(i / 100f)) < 0.03f, "way at " + i);
                TestRunner.Assert(Math.Abs(KaijuGait.PeelSwinging((i + 1) / 100f) - KaijuGait.PeelSwinging(i / 100f)) < 3f, "heel at " + i);
            }
            TestRunner.AssertNear(KaijuGait.PeelStanding(1f), KaijuGait.PeelSwinging(0f), 0.01f, "the heel leaves as it stood");
            TestRunner.AssertNear(0f, KaijuGait.PeelSwinging(1f), 0.01f, "the foot lands flat");
            TestRunner.AssertNear(1f, KaijuGait.Path(1f), 0.001f, "a step arrives");
            TestRunner.AssertEqual(0f, KaijuGait.Arc(0f), "steps begin on the ground");
            TestRunner.AssertEqual(0f, KaijuGait.Arc(1f), "and end there");
            TestRunner.Assert(KaijuGait.Gallops(36f, true) && !KaijuGait.Gallops(36f, false), "it does not flicker between gaits");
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

    private static void Run(KaijuBeast beast, float seconds)
    {
        for (float t = 0f; t < seconds; t += 0.05f) beast.Tick(0.05f, false, false);
    }
}
