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

        TestRunner.Run("SpookProgress keeps Christmas out of the shared mask and loads it from the best round", () =>
        {
            var p = new SpookProgress();
            TestRunner.Assert(p.RecordDefeat(SpookBoss.Christmas) && !p.RecordDefeat(SpookBoss.Christmas), "Christmas records once");
            TestRunner.AssertEqual("v3;b=0", p.Save(), "Christmas kept out of shared v3 mask");
            SpookProgress loaded = SpookProgress.Load("v3;b=7", christmas: ChristmasRules.Contained(ChristmasRules.ContainRound));
            TestRunner.Assert(loaded.Beaten(SpookBoss.Christmas) && loaded.ChainLevel == 4, "Christmas loads beside the shared bosses");
            TestRunner.Assert(!SpookProgress.Load("", christmas: ChristmasRules.Contained(ChristmasRules.ContainRound - 1)).Beaten(SpookBoss.Christmas),
                "a best round short of containment loads unbeaten");
            loaded.RecordDefeat(SpookBoss.Gigafly);
            TestRunner.AssertEqual(5, loaded.ChainLevel, "all 5 anomalies beaten");
        });

        TestRunner.Run("ChristmasRules: old wins at round 5 stay won, a new round 5 is not a win", () =>
        {
            TestRunner.Assert(ChristmasRules.SavedWin(-1, 5) && ChristmasRules.SavedWin(-1, 12), "a best round of 5 or more, never worked out, is a win");
            TestRunner.Assert(!ChristmasRules.SavedWin(-1, 4) && !ChristmasRules.SavedWin(-1, 0), "short of round 5 it is not");
            TestRunner.Assert(!ChristmasRules.SavedWin(0, 5) && !ChristmasRules.SavedWin(0, ChristmasRules.ContainRound - 1),
                "once worked out as not won, holding round 5 to 7 does not win");
            TestRunner.Assert(ChristmasRules.SavedWin(1, 0), "a saved win stays whatever the best round says");
            TestRunner.Assert(!ChristmasRules.Contained(5) && ChristmasRules.Contained(8), "winning takes round 8 now");
        });

        TestRunner.Run("ChristmasRules: eight rounds that differ, Santa in 4 and 8, endless after", () =>
        {
            TestRunner.AssertEqual(8, ChristmasRules.ContainRound, "win after round 8");
            TestRunner.Assert(ChristmasRules.GiantInRound(4) && ChristmasRules.GiantInRound(ChristmasRules.ContainRound) && !ChristmasRules.GiantInRound(5),
                "Santa in round 4 and as the finale");
            TestRunner.Assert(ChristmasRules.BombersInRound(5) > ChristmasRules.ElvesInRound(5) / 3 && ChristmasRules.BrutesInRound(5) == 0, "round 5 is the bombers");
            TestRunner.Assert(ChristmasRules.BrutesInRound(6) >= 6 && ChristmasRules.BombersInRound(6) == 0, "round 6 is the brutes");
            for (int r = 1; r < 20; r++) TestRunner.Assert(ChristmasRules.Surrounded(r) == (r == 7), "only round 7 comes from all sides");
            int before = 0;
            for (int r = 1; r <= 5; r++) before += ChristmasRules.ElvesInRound(r);
            TestRunner.Assert(before <= 6 + 11 + 16 + 22 + 28, "rounds 1 to 5 send no more elves than they did before (" + before + ")");
            TestRunner.Assert(ChristmasRules.ElvesInRound(ChristmasRules.ContainRound + 1) == 35 && ChristmasRules.BombersInRound(9) == 2,
                "the endless rounds go on where the old finale left off");
        });

        TestRunner.Run("ChristmasRules: pickups answer what the mech is short of", () =>
        {
            TestRunner.AssertEqual(PickupKind.Health, ChristmasRules.Drop(true, .2f, .8f, false, false, .99).GetValueOrDefault(), "a brute leaves what is shorter");
            TestRunner.AssertEqual(PickupKind.Ammo, ChristmasRules.Drop(true, .9f, .4f, false, false, .99).GetValueOrDefault(), "a brute leaves ammo to a mech short of it");
            TestRunner.Assert(ChristmasRules.Drop(false, .9f, .9f, false, false, .99) == null, "a full mech gets nothing from an unlucky kill");
            TestRunner.Assert(ChristmasRules.Drop(false, .9f, .9f, false, false, .01) != null, "a lucky kill leaves something");
            TestRunner.AssertEqual(PickupKind.Ammo, ChristmasRules.Drop(false, .9f, .2f, false, false, .99).GetValueOrDefault(), "low ammo is answered without luck");
            TestRunner.Assert(ChristmasRules.Drop(false, .9f, .2f, false, true, .99) == null, "but not twice while one lies waiting");
            TestRunner.AssertEqual(PickupKind.Health, ChristmasRules.Drop(false, .1f, .2f, false, false, .99).GetValueOrDefault(), "both low: the shorter");
            TestRunner.AssertEqual(PickupKind.Ammo, ChristmasRules.Drop(false, .1f, .2f, true, false, .99).GetValueOrDefault(), "health waiting: the other");
            TestRunner.Assert(ChristmasRules.Drop(false, .1f, .9f, true, false, .99) == null, "a waiting health pickup is enough");
            TestRunner.AssertEqual(PickupKind.Ammo, ChristmasRules.Drop(true, .1f, .9f, true, false, .99).GetValueOrDefault(), "not even brutes leave one health after another");
            TestRunner.Assert(ChristmasRules.SecondReady(.5f, .2f) && !ChristmasRules.SecondReady(.2f, .95f), "the second ready pickup only when not nearly full");
            TestRunner.Assert(ChristmasRules.FreeRearm < 1f && ChristmasRules.RoundRepair < 15f && ChristmasRules.DryShare < ChristmasRules.LowShare,
                "the free supply is smaller, and the last-resort crate comes before the guns are empty");
        });

        TestRunner.Run("ChristmasRules: Santa always catches, the endless rounds only grow", () =>
        {
            foreach (float jet in new[] { 0f, 120f, 250f, 340f })
            {
                // Pilot flees straight away from a Santa starting at the chase distance; Santa must close within five minutes.
                float gap = ChristmasRules.ChaseStartDistance, t = 0f;
                const float dt = 0.1f;
                while (gap > ChristmasRules.LoomDistance && t < 300f)
                {
                    gap += (jet - ChristmasRules.SantaSpeed(t, jet)) * dt;
                    t += dt;
                }
                float loomed = t;
                while (gap > ChristmasRules.CatchRadius && t < 300f)
                {
                    float next = ChristmasRules.Loom(gap, dt);
                    TestRunner.Assert(gap - next < 100f * dt, "the loom never lunges (" + (gap - next) / dt + " m/s at " + gap + " m)");
                    gap = next;
                    t += dt;
                }
                TestRunner.Assert((t - loomed) * ChristmasRules.LoomTurn >= 180f, "the face is ahead of the nose before it takes the pilot");
                TestRunner.Assert(gap <= ChristmasRules.CatchRadius, "Santa catches a pilot fleeing at " + jet + " m/s (gap " + gap + " m after " + t + " s)");
                TestRunner.Assert(ChristmasRules.SantaSpeed(0f, jet) < Math.Max(jet, 90f), "Santa starts slower than the jet at " + jet + " m/s");
            }

            TestRunner.AssertEqual(ChristmasRules.StopDistance, ChristmasRules.Loom(ChristmasRules.CatchRadius, 60f), "the face stops short of the canopy");

            TestRunner.AssertEqual(0, ChristmasRules.ElvesInRound(0), "no elves before round 1");
            for (int r = 1; r < 60; r++)
            {
                TestRunner.Assert(r < ChristmasRules.ContainRound || ChristmasRules.ElvesInRound(r + 1) >= ChristmasRules.ElvesInRound(r),
                    "endless round " + (r + 1) + " has no fewer elves");
                TestRunner.Assert(ChristmasRules.ElfHits(r) >= 1 && ChristmasRules.ElfSpeed(r) <= 7.5f, "round " + r + " elves stay killable and catchable");
                TestRunner.Assert(ChristmasRules.BombersInRound(r) <= ChristmasRules.ElvesInRound(r), "round " + r + " bombers fit in the round");
                TestRunner.Assert(r >= 5 || ChristmasRules.BombersInRound(r) == 0, "no bombers before round 5");
            }
            TestRunner.Assert(!ChristmasRules.Contained(ChristmasRules.ContainRound - 1) && ChristmasRules.Contained(ChristmasRules.ContainRound),
                "Santa is contained at round " + ChristmasRules.ContainRound);
        });

        TestRunner.Run("ChristmasRules: elf kinds fit their round and Santa always dies to one gun load", () =>
        {
            for (int r = 1; r < 80; r++)
            {
                int kinds = ChristmasRules.BombersInRound(r) + ChristmasRules.ThrowersInRound(r) + ChristmasRules.BrutesInRound(r);
                TestRunner.Assert(kinds <= ChristmasRules.ElvesInRound(r), "round " + r + " kinds (" + kinds + ") fit in " + ChristmasRules.ElvesInRound(r));
                TestRunner.Assert(r >= 2 || ChristmasRules.ThrowersInRound(r) == 0, "no throwers in round 1");
                TestRunner.Assert(r >= 3 || ChristmasRules.BrutesInRound(r) == 0, "no brutes before round 3");
                TestRunner.Assert(ChristmasRules.BruteHits(r) > ChristmasRules.ElfHits(r), "round " + r + " brutes outlast elves");
                TestRunner.Assert(ChristmasRules.GiantInRound(r) == (r % ChristmasRules.GiantEvery == 0), "Santa comes every " + ChristmasRules.GiantEvery + " rounds");
            }
            TestRunner.Assert(ChristmasRules.ThrowersInRound(2) > 0 && ChristmasRules.BrutesInRound(3) > 0, "throwers from round 2, brutes from round 3");
            foreach (int gun in new[] { 0, 150, 400, 1200, 5000 })
            {
                int first = ChristmasRules.GiantHits(ChristmasRules.GiantEvery, gun);
                TestRunner.Assert(first >= 120 && first <= 500, "first Santa (" + first + " hits) stays in range for a " + gun + "-round gun");
                TestRunner.Assert(gun == 0 || first <= Math.Max(gun * 0.4f, 120f) + 0.5f, "a full " + gun + "-round load kills him");
                TestRunner.Assert(ChristmasRules.GiantHits(ChristmasRules.ContainRound, gun) > first, "the finale Santa is tougher");
            }
            TestRunner.AssertEqual(1f, ChristmasRules.HitWeight(35f, 0f, 1f), "a bullet counts one");
            TestRunner.AssertEqual(0f, ChristmasRules.HitWeight(0f, 0f, 1f), "nothing counts nothing");
            TestRunner.AssertEqual(0.25f, ChristmasRules.HitWeight(0f, 25000f, 0.017f), "a 30 mm splash counts a quarter");
            TestRunner.AssertEqual(10f, ChristmasRules.HitWeight(0f, 25000f, 1f), "a missile at the centre counts ten");
            TestRunner.Assert(ChristmasRules.HitWeight(0f, 25000f, 0.3f) > 1f && ChristmasRules.HitWeight(0f, 25000f, 0.3f) < 10f, "a near miss counts in between");
        });

        TestRunner.Run("ChristmasRules: the rail-flown sleigh goes down on hull, not only on a pilot kill", () =>
        {
            TestRunner.Assert(!ChristmasRules.SleighDown(ChristmasRules.Hull(800f, 800f)), "a fresh sleigh flies");
            TestRunner.Assert(!ChristmasRules.SleighDown(ChristmasRules.Hull(0f, 0f)), "an unknown spawn strength never downs it");
            TestRunner.Assert(!ChristmasRules.SleighDown(ChristmasRules.Hull(520f, 800f)), "35% damage still flies");
            TestRunner.Assert(ChristmasRules.SleighDown(ChristmasRules.Hull(480f, 800f)), "40% damage brings it down");
            TestRunner.Assert(ChristmasRules.SleighDown(ChristmasRules.Hull(-50f, 800f)), "shredded parts bring it down");
            TestRunner.AssertEqual(1f, ChristmasRules.Hull(900f, 800f), "hull never reads above full");
        });

        TestRunner.EndSuite();
    }
}
