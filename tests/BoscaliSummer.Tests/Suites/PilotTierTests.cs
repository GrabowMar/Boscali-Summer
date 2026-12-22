using System;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Tests.Suites;

public static class PilotTierTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("AI pilot tiers");

        TestRunner.Run("A better tier is never worse at anything", () =>
        {
            for (int i = 1; i < PilotTiers.Count; i++)
            {
                TierProfile worse = PilotTiers.Profile(PilotTiers.Of(i - 1)), better = PilotTiers.Profile(PilotTiers.Of(i));
                TestRunner.Assert(better.Reaction < worse.Reaction && better.Beam >= worse.Beam && better.NotchSeconds > worse.NotchSeconds &&
                    better.BreakSeconds > worse.BreakSeconds && better.ShotShare <= worse.ShotShare && better.GuidanceMiss >= worse.GuidanceMiss &&
                    better.Low < worse.Low && better.Pull > worse.Pull,
                    PilotTiers.Name(PilotTiers.Of(i)) + " beats " + PilotTiers.Name(PilotTiers.Of(i - 1)));
            }
            TestRunner.AssertEqual(PilotTier.Novice, PilotTiers.Of(-3), "below the first tier");
            TestRunner.AssertEqual(PilotTier.Legend, PilotTiers.Of(99), "above the last tier");
        });

        TestRunner.Run("An ordinary pilot's tier is stable, spread out, and better for leaders", () =>
        {
            var leaders = new int[PilotTiers.Count];
            var wingmen = new int[PilotTiers.Count];
            for (uint id = 1; id <= 20000; id++)
            {
                leaders[(int)PilotTiers.Roll(id, true)]++;
                wingmen[(int)PilotTiers.Roll(id, false)]++;
                if (PilotTiers.Roll(id, true) != PilotTiers.Roll(id, true)) throw new Exception("tier of " + id + " changes between calls");
            }
            TestRunner.AssertEqual(0, leaders[0], "no novice leads a flight");
            TestRunner.AssertNear(0.05f, leaders[4] / 20000f, 0.02f, "one leader in twenty is a legend");
            TestRunner.AssertNear(0.35f, wingmen[0] / 20000f, 0.03f, "a third of the wingmen are novices");
            TestRunner.AssertEqual(0, wingmen[4], "a legend always leads");
            for (uint id = 1; id <= 200; id++)
                TestRunner.Assert(PilotTiers.Roll(id, false, 0.3f) <= PilotTiers.Roll(id, false) && PilotTiers.Roll(id, false, 2f) >= PilotTiers.Roll(id, false),
                    "mission skill moves tier of " + id);
        });

        TestRunner.Run("Heat seekers are beamed at idle with flares; better pilots turn further", () =>
        {
            EvadeInput ir = Behind(WingMissileSeeker.Infrared, 3000f);
            EvadeOrder legend = Plan(PilotTier.Legend, ir), novice = Plan(PilotTier.Novice, ir);
            TestRunner.AssertNear(0f, Vec3.Dot(legend.Dir, ir.FromMissile.Normalized), 1e-3f, "square to the missile's path");
            TestRunner.Assert(legend.Idle && legend.Countermeasures && !legend.Low && !legend.Break, "engine back, flares out");
            TestRunner.Assert(legend.Weight > novice.Weight && novice.Weight > 0f, "a novice only half turns");
        });

        TestRunner.Run("Radar missiles are notched against the radar that guides them", () =>
        {
            EvadeInput sarh = Behind(WingMissileSeeker.Radar, 6000f);
            sarh.FromEye = new Vec3(20000f, 0f, 0f);
            EvadeOrder o = Plan(PilotTier.Legend, sarh);
            TestRunner.AssertNear(0f, Vec3.Dot(o.Dir, Vec3.Right), 1e-3f, "square to the radar, not to the missile");
            TestRunner.Assert(o.Low && !o.Idle && o.Weight == 1f, "low, at full power");
            TestRunner.Assert(Plan(PilotTier.Novice, sarh).Weight < 1f, "a novice waits too long");

            sarh.FromMissile = new Vec3(0f, 0f, 600f);
            TestRunner.Assert(!Plan(PilotTier.Legend, sarh).Break && Plan(PilotTier.Legend, sarh).Low, "stays in the ground clutter while it is not seen");
            sarh.Locked = true;
            TestRunner.Assert(Plan(PilotTier.Legend, sarh).Break, "a last break when it is about to hit");
            TestRunner.Assert(Plan(PilotTier.Legend, sarh).Dir.Y > 0.5f && !Plan(PilotTier.Legend, sarh).Low, "which climbs");
        });

        TestRunner.Run("In a dive the course is turned until the radar sees no closing speed at all", () =>
        {
            EvadeInput arh = Behind(WingMissileSeeker.Radar, 7000f);
            arh.FromEye = new Vec3(0f, -2500f, 7000f);   // the missile is above and behind us
            for (float climb = -120f; climb <= 60f; climb += 30f)
            {
                arh.OwnVel = new Vec3(0f, climb, 250f);
                EvadeOrder o = Plan(PilotTier.Legend, arh);
                Vec3 flown = o.Dir * 250f + Vec3.Up * climb;
                TestRunner.AssertNear(0f, Vec3.Dot(flown, arh.FromEye.Normalized), 0.5f, $"closing speed while climbing at {climb} m/s");
                TestRunner.AssertNear(1f, o.Dir.Length, 1e-3f, "a direction");
            }
        });

        TestRunner.Run("A radar missile is jammed from its first look when it is near, otherwise once we fly across", () =>
        {
            EvadeInput near = Behind(WingMissileSeeker.Radar, 4000f), far = Behind(WingMissileSeeker.Radar, 9000f);
            TestRunner.Assert(Plan(PilotTier.Legend, near).Countermeasures, "at once inside its first look");
            TestRunner.Assert(!Plan(PilotTier.Legend, far).Countermeasures, "saved while it is far away");
            near.Locked = true;
            TestRunner.Assert(!Plan(PilotTier.Legend, near).Countermeasures, "useless against a lock before we are across");
            near.OwnVel = new Vec3(250f, 0f, 0f);
            TestRunner.Assert(Plan(PilotTier.Legend, near).Countermeasures, "breaks the lock when we are");
        });

        TestRunner.Run("The dive to cover is steep and ends gently", () =>
        {
            TestRunner.AssertEqual(30f, MissileEvasion.DiveDrop(30f, 300f, 3.5f, 1800f), "close to the ground: straight for it");
            float last = 30f;
            for (float above = 50f; above <= 4000f; above += 50f)
            {
                float drop = MissileEvasion.DiveDrop(above, 300f, 3.5f, 1800f);
                TestRunner.Assert(drop >= last && drop <= 1800f, $"{above} m up: aims {drop} m down");
                last = drop;
            }
            TestRunner.Assert(MissileEvasion.DiveDrop(1000f, 300f, 3.5f, 1800f) > 1.3f * MissileEvasion.DiveDrop(1000f, 300f, 0.8f, 1800f), "a novice dives less steeply");
        });

        TestRunner.Run("Every tier pulls out of its dive in time, looking down only twice a second", () =>
        {
            for (int tier = 0; tier < PilotTiers.Count; tier++)
                foreach (float speed in new[] { 180f, 250f, 330f })
                    foreach (float from in new[] { 400f, 1000f, 2500f })
                    {
                        float pull = PilotTiers.Profile((PilotTier)tier).Pull, ahead = speed * 6f, h = from, angle = 0f, wanted = 0f, least = from;
                        for (int step = 0; step < 3000; step++)
                        {
                            const float dt = 0.02f;
                            if (step % 25 == 0) wanted = MathF.Atan2(h <= 0f ? 0f : MissileEvasion.DiveDrop(h, speed, pull, ahead), ahead);
                            float most = pull * 9.81f / speed * dt;
                            angle += Math.Clamp(wanted - angle, -most, most);
                            h -= speed * MathF.Sin(angle) * dt;
                            least = Math.Min(least, h);
                        }
                        // Zero is the lowest height the tier flies at, not the ground.
                        TestRunner.Assert(least > -15f, $"tier {tier} from {from} m at {speed} m/s went {-least:0} m too low");
                    }
        });

        TestRunner.Run("The chosen side is kept while the missile closes; no countermeasure against other seekers", () =>
        {
            EvadeInput ir = Behind(WingMissileSeeker.Infrared, 3000f);
            int side = Plan(PilotTier.Ace, ir).Side;
            ir.OwnVel = -ir.OwnVel;
            ir.Home = -ir.Home;
            TestRunner.AssertEqual(side, MissileEvasion.Plan(PilotTiers.Profile(PilotTier.Ace), ir, side).Side, "side does not flip");
            TestRunner.Assert(!Plan(PilotTier.Legend, Behind(WingMissileSeeker.Other, 2000f)).Countermeasures, "nothing to fool an optical seeker");
            TestRunner.AssertEqual(WingMissileSeeker.Radar, MissileEvasion.SeekerOf("SARH"), "SARH is radar");
            TestRunner.AssertEqual(WingMissileSeeker.Other, MissileEvasion.SeekerOf("Laser"), "laser is other");
        });

        TestRunner.Run("A helicopter turns gently near the ground and as hard as it likes higher up", () =>
        {
            TestRunner.Assert(MissileEvasion.HeloTurnDeg(20f) < 10f && MissileEvasion.HeloTurnDeg(200f) > 40f, "the lower, the gentler");
        });

        TestRunner.Run("Guns: someone on our six is seen, and broken into", () =>
        {
            var behind = new Vec3(100f, 0f, -900f);
            TestRunner.Assert(MissileEvasion.OnOurSix(behind, Vec3.Forward, Vec3.Forward), "close behind, nose on us");
            TestRunner.Assert(!MissileEvasion.OnOurSix(behind, Vec3.Forward, Vec3.Right), "close behind, looking elsewhere");
            TestRunner.Assert(!MissileEvasion.OnOurSix(new Vec3(0f, 0f, 900f), Vec3.Forward, -Vec3.Forward), "ahead of us");
            TestRunner.Assert(!MissileEvasion.OnOurSix(new Vec3(0f, 0f, -5000f), Vec3.Forward, Vec3.Forward), "too far for guns");
            Vec3 turn = MissileEvasion.GunBreak(behind, new Vec3(0f, 0f, 200f), 0.4f);
            TestRunner.Assert(turn.X > 0.8f && turn.Y > 0f, "toward the side he is on, out of his plane");
        });
    }

    private static EvadeOrder Plan(PilotTier tier, in EvadeInput i) => MissileEvasion.Plan(PilotTiers.Profile(tier), i, 0);

    private static EvadeInput Behind(WingMissileSeeker seeker, float metres) => new EvadeInput
    {
        Seeker = seeker, FromMissile = new Vec3(0f, 0f, metres), FromEye = new Vec3(0f, 0f, metres),
        OwnVel = new Vec3(0f, 0f, 250f), MissileVel = new Vec3(0f, 0f, 800f), Home = new Vec3(3000f, 0f, 9000f),
    };
}
