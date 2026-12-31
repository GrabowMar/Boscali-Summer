using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class MissionPerfStabilityTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Mission Performance & Stability (Gamemode, Hell, Kaiju, Ares, Ace)");

        TestRunner.Run("GamemodeRules.HeavyweightDestinationIndex guards NaN, Inf, out-of-range remaining time, and zero count", () =>
        {
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(GamemodeRules.HeavyweightLegSeconds, 2), "leg start uses slot 0");
            TestRunner.AssertEqual(1, GamemodeRules.HeavyweightDestinationIndex(GamemodeRules.HeavyweightLegSeconds - 300.0, 2), "after 5 min switches to slot 1");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(GamemodeRules.HeavyweightLegSeconds - 600.0, 2), "after 10 min wraps to slot 0");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(GamemodeRules.HeavyweightLegSeconds + 500.0, 2), "excess remaining clamps to slot 0 instead of negative index");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(-100.0, 2), "negative remaining clamps to elapsed=legSeconds -> slot 0");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(double.NaN, 2), "NaN falls back to slot 0");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(double.PositiveInfinity, 2), "Inf falls back to slot 0");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(double.NegativeInfinity, 2), "-Inf falls back to slot 0");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(600.0, 0), "zero destinations returns 0");
            TestRunner.AssertEqual(0, GamemodeRules.HeavyweightDestinationIndex(600.0, -3), "negative destinations returns 0");
        });

        TestRunner.Run("GamemodeMatch ignores NaN/negative/backward clock ticks and clears cargo on intermission and finish", () =>
        {
            var match = new GamemodeMatch(GameModeKind.Heavyweight, 10.0);
            TestRunner.Assert(!match.Tick(double.NaN), "NaN tick rejected");
            TestRunner.Assert(!match.Tick(double.PositiveInfinity), "Inf tick rejected");
            TestRunner.Assert(!match.Tick(5.0), "backward tick rejected");
            TestRunner.Assert(match.TryLoadCargo(10.0, "m1", 0, "A", "B", 1), "leg 1 load accepted");
            TestRunner.Assert(!match.TryLoadCargo(10.0, "m1", 0, "A", "B", 1), "duplicate manifest rejected");
            TestRunner.Assert(match.TryDeliverCargo(20.0, "m1", "r1", 0, "B", 1), "delivery scored once");
            TestRunner.Assert(!match.TryDeliverCargo(20.0, "m1", "r1", 0, "B", 1), "duplicate receipt rejected");
            TestRunner.AssertEqual(1, match.Score(0), "team 0 score is 1");

            TestRunner.Assert(match.TryLoadCargo(30.0, "m2", 0, "A", "B", 1), "second crate loaded");
            TestRunner.Assert(match.Tick(10.0 + GamemodeRules.HeavyweightLegSeconds), "advances to intermission");
            TestRunner.AssertEqual(GamemodePhase.Intermission, match.Phase, "intermission entered");
            TestRunner.Assert(!match.TryDeliverCargo(10.0 + GamemodeRules.HeavyweightLegSeconds, "m2", "r2", 0, "B", 1), "cargo cleared at intermission");

            TestRunner.Assert(!match.Resume(0.0, null), "null save rejected");
            TestRunner.Assert(!match.Resume(0.0, new[] { 1.0 }), "short save rejected");
            TestRunner.Assert(!match.Resume(0.0, new[] { (double)GameModeKind.Fuzzball, 0, 0, 0, 1, 100 }), "wrong mode save rejected");
            TestRunner.Assert(!match.Resume(0.0, new[] { (double)GameModeKind.Heavyweight, 0, 0, 0, 1, double.NaN }), "NaN remaining rejected");
        });

        TestRunner.Run("HellControl and HellRules guard NaN, Inf, zero radius, and rim folding", () =>
        {
            TestRunner.AssertNear(0.5f, HellControl.Advance(0.5f, 2, 0, float.NaN), 1e-6f, "NaN seconds leaves progress unchanged");
            TestRunner.AssertNear(0.5f, HellControl.Advance(0.5f, 2, 0, -1f), 1e-6f, "negative seconds leaves progress unchanged");
            TestRunner.AssertNear(0.5f, HellControl.Advance(0.5f, 2, 2, 1f), 1e-6f, "equal forces hold progress");
            TestRunner.Assert(HellControl.Lost(true, 0, 0, HellControl.AbandonSeconds, 1f), "abandoned zone lost");

            TestRunner.Assert(!HellRules.EnteredRift(float.NaN, 0f, 100f), "NaN height rejected");
            TestRunner.Assert(!HellRules.EnteredRift(0f, 0f, 0f), "zero radius rejected");
            TestRunner.Assert(HellRules.EnteredRift(0f, 50f, 100f), "valid entry accepted");

            TestRunner.Assert(!HellRules.TryFold(float.NaN, 100f, 0f, out _), "NaN position not folded");
            TestRunner.Assert(HellRules.TryFold(HellRules.DimensionRadius + 100f, 2000f, 0f, out var folded), "rim crossing folds back");
            TestRunner.Assert(folded.X < 0f, "horizontal rim folds to opposite side");

            TestRunner.AssertNear(0f, HellRules.CorruptionWeight(float.NaN, 0f, 1000f), 1e-6f, "NaN distance -> 0 corruption");
            TestRunner.AssertNear(0f, HellRules.CorruptionWeight(0f, 0f, 0f), 1e-6f, "zero radius -> 0 corruption");

            HellRules.PickFarCorner(float.NaN, -5f, float.PositiveInfinity, float.NaN, null, -1f, out float cx, out float cz);
            TestRunner.Assert(float.IsFinite(cx) && float.IsFinite(cz), "PickFarCorner always outputs finite coords");
        });

        TestRunner.Run("KaijuBeast keeps core protected while cold and disables moves when corresponding zones break", () =>
        {
            var beast = new KaijuBeast();
            TestRunner.AssertEqual(KaijuBeast.ShellsPerChimney * 2, beast.Shells, "both chimneys intact");
            TestRunner.Assert(beast.CanGallop, "can gallop with intact legs");
            TestRunner.AssertNear(0f, KaijuBeast.Taken(KaijuZone.Core, 15f, 0u), 1e-6f, "cold shut ribs block core damage");

            beast.Break(KaijuZone.RibsL);
            TestRunner.AssertNear(1f, KaijuBeast.Taken(KaijuZone.Core, 15f, beast.Broken), 1e-6f, "broken rib exposes core even cold");
            TestRunner.AssertNear(2f, KaijuBeast.Taken(KaijuZone.Core, 90f, beast.Broken), 1e-6f, "molten core takes double damage");

            beast.Break(KaijuZone.Throat);
            TestRunner.Assert(beast.Wait(KaijuMove.Lance) < 0f, "broken throat disables lance");
            beast.Break(KaijuZone.ChimneyFore);
            beast.Break(KaijuZone.ChimneyAft);
            TestRunner.AssertEqual(0, beast.Shells, "both chimneys broken -> 0 shells");
            TestRunner.Assert(beast.Wait(KaijuMove.Barrage) < 0f, "0 shells disables barrage");
            beast.Break(KaijuZone.ElbowL);
            TestRunner.Assert(!beast.CanGallop, "broken leg disables gallop");
            TestRunner.Assert(!beast.TryStart(KaijuMove.Lance), "disabled move cannot start");
        });

        TestRunner.Run("AresMath.StrikeDropProfile handles NaN/Inf fuses and AceRules escalates phases safely", () =>
        {
            AresDropProfile bomb = AresMath.StrikeDropProfile(true, float.NaN, 500f, false, 0f, false);
            TestRunner.Assert(float.IsFinite(bomb.SpawnHeightM) && bomb.SpawnHeightM >= 1800f && !bomb.PreArm, "NaN arm delay handled safely");
            AresDropProfile ballistic = AresMath.StrikeDropProfile(false, 0f, 0f, true, float.PositiveInfinity, false);
            TestRunner.AssertNear(1500f, ballistic.SpawnHeightM, 1e-3f, "Inf ballistic fuse falls back safely");
            TestRunner.AssertNear(45f, AresMath.HeadingFromDrag(1f, 1f, 45f), 1e-5f, "short drag keeps fallback heading");

            var ace = new AceRules(new AceTuning { Lives = 0, BlinkCooldown = 20f, RepairPerSecond = 0.02f, RepairDelay = 5f });
            TestRunner.AssertEqual(1, ace.Lives, "zero lives clamped to 1");
            TestRunner.Assert(!ace.AbsorbLethal(), "last life cannot be absorbed");
            TestRunner.AssertNear(0f, ace.RepairNow(new AceSense { SinceHit = 4f }, 1f), 1e-6f, "no repair before delay");
            TestRunner.AssertNear(0.02f, ace.RepairNow(new AceSense { SinceHit = 6f }, 1f), 1e-6f, "repairs after delay");
        });

        TestRunner.EndSuite();
    }
}
