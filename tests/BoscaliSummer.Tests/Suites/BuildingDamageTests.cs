using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Tests.Suites;

internal static class BuildingDamageTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("18. Building Damage & Collapse Policies");

        TestRunner.Run("CollapseKinematics classifies tall towers, wide low halls, and midrises", () =>
        {
            TestRunner.AssertEqual(CollapseArchetype.ToppleShear, CollapseKinematics.Classify(42f, 20f), "42m tall x 20m wide tower topples");
            TestRunner.AssertEqual(CollapseArchetype.RoofCaveIn, CollapseKinematics.Classify(8f, 28f), "8m tall x 28m wide warehouse caves in");
            TestRunner.AssertEqual(CollapseArchetype.Pancake, CollapseKinematics.Classify(18f, 22f), "18m tall x 22m wide midrise pancakes");
            TestRunner.AssertEqual(CollapseArchetype.Pancake, CollapseKinematics.Classify(12f, 12f), "12m cube pancakes");
        });

        TestRunner.Run("CollapseKinematics hold shudder transitions cleanly into bounded collapse motion", () =>
        {
            foreach (CollapseArchetype arch in new[] { CollapseArchetype.Pancake, CollapseArchetype.ToppleShear, CollapseArchetype.RoofCaveIn })
            {
                float h = arch == CollapseArchetype.ToppleShear ? 45f : arch == CollapseArchetype.RoofCaveIn ? 8f : 20f;
                float w = arch == CollapseArchetype.RoofCaveIn ? 26f : 16f;
                float hold = HitEscalation.CollapseHold(h);
                float fall = HitEscalation.CollapseFall(h);
                float maxLean = CollapseKinematics.MaxLeanDegrees(arch, h, w, 0x1234u);

                CollapsePose early = CollapseKinematics.Evaluate(arch, h, w, hold * 0.5f, hold, fall, maxLean);
                TestRunner.AssertEqual(0f, early.ProgressU, $"{arch} hold progress is 0");
                TestRunner.AssertEqual(1f, early.SquashY, $"{arch} hold squash is 1");
                TestRunner.Assert(early.ShakeAmp > 0.1f, $"{arch} hold shakes");

                CollapsePose mid = CollapseKinematics.Evaluate(arch, h, w, hold + fall * 0.5f, hold, fall, maxLean);
                CollapsePose end = CollapseKinematics.Evaluate(arch, h, w, hold + fall, hold, fall, maxLean);

                TestRunner.Assert(mid.Sink > 0f && end.Sink >= mid.Sink, $"{arch} sinks progressively");
                TestRunner.Assert(end.SquashY > 0.2f && end.SquashY < 1f, $"{arch} squash stays positive & compressed");
                TestRunner.Assert(end.RoofY >= 0f && end.RoofY < early.RoofY, $"{arch} roof drops cleanly");
                TestRunner.Assert(Scalar.IsFinite(end.Sink) && Scalar.IsFinite(end.TiltDeg) && Scalar.IsFinite(end.LateralShift), $"{arch} outputs finite");
            }

            float leanTopple = CollapseKinematics.MaxLeanDegrees(CollapseArchetype.ToppleShear, 50f, 18f, 99u);
            float leanPancake = CollapseKinematics.MaxLeanDegrees(CollapseArchetype.Pancake, 20f, 20f, 99u);
            TestRunner.Assert(leanTopple > leanPancake + 8f, "tall towers topple dramatically further than midrise pancakes");

            CollapsePose toppleEnd = CollapseKinematics.Evaluate(CollapseArchetype.ToppleShear, 50f, 18f, 6f, 0.5f, 3.5f, leanTopple);
            TestRunner.Assert(toppleEnd.LateralShift > 5f, "topple shear shifts laterally off its base");
        });

        TestRunner.Run("FloorPulse milestones stay strictly increasing inside (0, 1)", () =>
        {
            int pulses = CollapseKinematics.FloorPulseCount(CollapseArchetype.Pancake, 36f);
            TestRunner.Assert(pulses >= 3 && pulses <= 5, "tall pancake has 3-5 floor blowout pulses");
            float prev = 0f;
            for (int i = 0; i < pulses; i++)
            {
                float p = CollapseKinematics.FloorPulseProgress(i, pulses);
                TestRunner.Assert(p > prev && p < 1f, $"pulse {i} strictly increasing inside (0,1)");
                prev = p;
            }
        });

        TestRunner.Run("BuildingFxBudget scales monotonically across Low, Medium, and High quality", () =>
        {
            BuildingFxBudget low = BuildingFxBudget.For(0.5f);
            BuildingFxBudget med = BuildingFxBudget.For(0.75f);
            BuildingFxBudget high = BuildingFxBudget.For(1.0f);

            TestRunner.Assert(low.CollapseSlots < med.CollapseSlots && med.CollapseSlots < high.CollapseSlots, "collapse slots grow with quality");
            TestRunner.Assert(low.WallDecals < med.WallDecals && med.WallDecals < high.WallDecals, "wall decals grow with quality");
            TestRunner.Assert(low.GroundDecals < med.GroundDecals && med.GroundDecals < high.GroundDecals, "ground decals grow with quality");
            TestRunner.Assert(low.RubblePieces < med.RubblePieces && med.RubblePieces < high.RubblePieces, "rubble cap grows with quality");
            TestRunner.Assert(low.Debris3D < med.Debris3D && med.Debris3D < high.Debris3D, "3D debris cap grows with quality");
            TestRunner.Assert(low.PointLights == 0 && med.PointLights >= 1 && high.PointLights >= med.PointLights, "low disables dynamic lights, med/high enable bounded pool");
            TestRunner.Assert(low.SkylineColumns < med.SkylineColumns && med.SkylineColumns < high.SkylineColumns, "skyline smoke pillars scale with quality");
            TestRunner.Assert(low.MaxLiveParticles < med.MaxLiveParticles && med.MaxLiveParticles < high.MaxLiveParticles, "live particle cap scales with quality");
            TestRunner.Assert(low.FlameEmittersPerTick < med.FlameEmittersPerTick && med.FlameEmittersPerTick < high.FlameEmittersPerTick, "flame emitter cap scales with quality");

            TestRunner.Assert(BuildingFxBudget.SkylineSpacingMetres(10) < BuildingFxBudget.SkylineSpacingMetres(80) &&
                BuildingFxBudget.SkylineSpacingMetres(80) < BuildingFxBudget.SkylineSpacingMetres(200), "skyline spacing widens for nuked cities");
            TestRunner.Assert(BuildingFxBudget.RuinDedupeSq(10) < BuildingFxBudget.RuinDedupeSq(80) &&
                BuildingFxBudget.RuinDedupeSq(80) < BuildingFxBudget.RuinDedupeSq(200), "ruin dedupe radius widens under mass destruction");

            TestRunner.AssertEqual(1f, BuildingFxBudget.ParticleLoadScale(200, 900), "load below 65% keeps full emission");
            float throttled = BuildingFxBudget.ParticleLoadScale(760, 900);
            TestRunner.Assert(throttled > 0f && throttled < 1f, "load between 65% and 100% smoothly throttles");
            TestRunner.AssertEqual(0f, BuildingFxBudget.ParticleLoadScale(900, 900), "load at cap pauses background smoke");
            TestRunner.AssertEqual(RuinSmokeKind.SmolderingAsh, BuildingFxBudget.SmokeKindFor(700f, 30f, 42u), "old ruins cool to smoldering ash");

            int black = 0, grey = 0, ash = 0;
            for (uint i = 0; i < 256; i++)
            {
                RuinSmokeKind k = BuildingFxBudget.SmokeKindFor(20f, 28f, Deterministic.Hash((int)i, 3, 9));
                if (k == RuinSmokeKind.OilyBlack) black++;
                else if (k == RuinSmokeKind.CharredGrey) grey++;
                else ash++;
            }
            TestRunner.Assert(black > grey && grey > 0 && ash > 0, "fresh hot city ruins show oily black dominance with grey/ash variety");
        });

        TestRunner.Run("RubbleLayoutPolicy generates grounded mounds, tilted slabs, and girders deterministically", () =>
        {
            int count = RubbleLayoutPolicy.PieceCount(14f, 12f, 30f);
            TestRunner.Assert(count >= 6 && count <= 10, "large building produces 6-10 rubble pieces");

            int mounds = 0, slabs = 0, girders = 0;
            for (int i = 0; i < count; i++)
            {
                RubbleSpec a = RubbleLayoutPolicy.BuildPiece(i, count, 14f, 12f, 30f, 0x5150u);
                RubbleSpec b = RubbleLayoutPolicy.BuildPiece(i, count, 14f, 12f, 30f, 0x5150u);
                TestRunner.AssertEqual(a.Kind, b.Kind, "rubble kind is deterministic");
                TestRunner.AssertEqual(a.OffsetX, b.OffsetX, "rubble offset is deterministic");
                TestRunner.Assert(a.ScaleX > 0f && a.ScaleY > 0f && a.ScaleZ > 0f, "rubble scales positive");
                TestRunner.Assert(a.Shade > 0f && a.Shade <= 1f, "rubble shade valid");
                if (a.Kind == RubbleKind.Mound)
                {
                    mounds++;
                    TestRunner.Assert(a.OffsetY < 0f, "mound embeds slightly into terrain to avoid floating");
                }
                else if (a.Kind == RubbleKind.Slab) slabs++;
                else girders++;
            }
            TestRunner.Assert(mounds >= 1 && slabs >= 2 && girders >= 1, "rubble mix includes mounds, slabs, and girders");
        });

        TestRunner.Run("SecondaryBlastPolicy, RuinEmberIntensity, and SkylineSmokeScore stay bounded", () =>
        {
            int triggeredBurning = 0, triggeredCold = 0;
            for (uint i = 0; i < 512; i++)
            {
                uint seed = Deterministic.Hash((int)i, (int)i * 13, 7, 0x99);
                if (SecondaryBlastPolicy.ShouldTrigger(32f, 26f, 3, seed, out float d, out float s))
                {
                    triggeredBurning++;
                    TestRunner.Assert(d >= 0.45f && d <= 1.85f, "secondary blast delay bounded");
                    TestRunner.Assert(s >= 0.75f && s <= 1.85f, "secondary blast scale bounded");
                }
                if (SecondaryBlastPolicy.ShouldTrigger(8f, 10f, 0, seed, out _, out _))
                    triggeredCold++;
            }
            TestRunner.Assert(triggeredBurning > triggeredCold, "large burning collapses trigger secondary blasts more often");

            float dayHot = HitEscalation.RuinEmberIntensity(15f, 0f);
            float nightHot = HitEscalation.RuinEmberIntensity(15f, 1f);
            float cold = HitEscalation.RuinEmberIntensity(400f, 1f);
            TestRunner.Assert(nightHot > dayHot * 1.8f, "ember glow boosts strongly at night");
            TestRunner.AssertEqual(0f, cold, "old ruins extinguish embers");

            float hotNear = HitEscalation.SkylineSmokeScore(20f, 30f, 500f, 6000f);
            float warmFar = HitEscalation.SkylineSmokeScore(300f, 15f, 4000f, 6000f);
            float expired = HitEscalation.SkylineSmokeScore(1500f, 30f, 200f, 6000f);
            TestRunner.Assert(hotNear > warmFar && warmFar > 0f && expired == 0f, "skyline smoke favors hot, large, near ruins");
        });

        TestRunner.EndSuite();
    }
}
