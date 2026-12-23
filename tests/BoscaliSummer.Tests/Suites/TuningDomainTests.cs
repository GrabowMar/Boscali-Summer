using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TuningDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("13. Aircraft tuning parts & AOA limiter aerodynamics (TuningCatalog, TuningRules, AoaLimiterDomain)");

        TestRunner.Run("Catalog parts are well formed, preserve legacy indices 0..5, and stay safe to persist", () =>
        {
            TestRunner.AssertEqual(8, TuningCatalog.Budget, "budget");
            TestRunner.AssertEqual(11, TuningCatalog.Parts.Length, "part count");
            TestRunner.AssertEqual(11, TuningCatalog.ChannelCount, "channel count");

            string[] legacyOrder = { "HPT", "RHI", "LFS", "GLM", "RRU", "CFC" };
            for (int i = 0; i < legacyOrder.Length; i++)
                TestRunner.AssertEqual(legacyOrder[i], TuningCatalog.Parts[i].Id, $"legacy index {i}");
            TestRunner.AssertNear(1.15f, TuningCatalog.Find("GLM").Factor(TuningChannel.GLimit), 1e-6f, "GLM factor");
            TestRunner.AssertNear(1.20f, TuningCatalog.Find("RRU").Factor(TuningChannel.RollRate), 1e-6f, "RRU factor");

            var seen = new HashSet<string>();
            foreach (TuningPart p in TuningCatalog.Parts)
            {
                TestRunner.Assert(seen.Add(p.Id), $"duplicate part id {p.Id}");
                TestRunner.Assert(p.Id.IndexOfAny(new[] { '=', ';', '+' }) < 0, $"{p.Id} breaks the setup format");
                TestRunner.Assert(!string.IsNullOrWhiteSpace(p.Name), $"{p.Id} name");
                TestRunner.Assert(!string.IsNullOrWhiteSpace(p.Description), $"{p.Id} description");
                TestRunner.Assert(p.Cost >= 1 && p.Cost <= TuningCatalog.Budget, $"{p.Id} cost {p.Cost}");
                TestRunner.Assert(p.Channels.Length >= 1, $"{p.Id} channels");
                TestRunner.AssertEqual(p.Channels.Length, p.Factors.Length, $"{p.Id} channels/factors");
                foreach (float f in p.Factors) TestRunner.Assert(f > 0f && f != 1f, $"{p.Id} factor {f}");
                TestRunner.Assert(TuningPart.IsPositive(p.Channels[0], p.Factors[0]), $"{p.Id} first channel must be a positive benefit");
                TestRunner.Assert(TuningCatalog.Find(p.Id) == p, $"Find({p.Id})");
            }
            TestRunner.Assert(TuningCatalog.Find("XXX") == null && TuningCatalog.Find(null) == null, "unknown id found");
            TestRunner.Assert(TuningCatalog.Find("AOA") != null && TuningCatalog.Find("SPG") != null
                && TuningCatalog.Find("CGS") != null && TuningCatalog.Find("RAM") != null
                && TuningCatalog.Find("CAP") != null, "new realistic parts present");
        });

        TestRunner.Run("IsPositive and IsTradeoff distinguish gains from penalties including lower-is-better channels", () =>
        {
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.Thrust, 1.08f), "thrust +8% positive");
            TestRunner.Assert(TuningPart.IsTradeoff(TuningChannel.Thrust, 0.97f), "thrust -3% tradeoff");
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.FuelBurn, 0.85f), "burn -15% positive");
            TestRunner.Assert(TuningPart.IsTradeoff(TuningChannel.FuelBurn, 1.12f), "burn +12% tradeoff");
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.Rcs, 0.70f), "rcs -30% positive");
            TestRunner.Assert(TuningPart.IsTradeoff(TuningChannel.Rcs, 1.15f), "rcs +15% tradeoff");
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.AoaLimiter, 1.24f), "aoa +24% positive");
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.SpoolRate, 1.35f), "spool +35% positive");
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.GTolerance, 1.20f), "g-tol +20% positive");
            TestRunner.Assert(TuningPart.IsPositive(TuningChannel.PowerCap, 1.35f), "cap +35% positive");
            TestRunner.Assert(!TuningPart.IsPositive(TuningChannel.Thrust, 1f) && !TuningPart.IsTradeoff(TuningChannel.Thrust, 1f), "neutral 1.0");
        });

        TestRunner.Run("Sanitize drops unknown, repeated and over-budget parts, keeping order", () =>
        {
            // GLM(2) + HPT(3) = 5; RHI(2) = 7; AOA(3) would make 10 (dropped); LFS(1) = 8; CFC(2) would make 10 (dropped).
            List<string> kept = TuningRules.Sanitize(new[] { " GLM", "XXX", "HPT", "GLM", "RHI", "AOA", null, "LFS", "CFC" });
            TestRunner.AssertEqual("GLM+HPT+RHI+LFS", string.Join("+", kept), "kept");
            TestRunner.AssertEqual(8, TuningRules.Cost(kept), "cost");
            // Explicit legacy budget=6 override still trims cleanly.
            List<string> legacy = TuningRules.Sanitize(new[] { " GLM", "XXX", "HPT", "GLM", "RHI", null, "LFS", "CFC" }, budget: 6);
            TestRunner.AssertEqual("GLM+HPT+LFS", string.Join("+", legacy), "legacy budget 6");
            TestRunner.AssertEqual(0, TuningRules.Sanitize(null).Count, "null");
        });

        TestRunner.Run("CanEquip respects the 8-point budget and lets fitted parts be removed", () =>
        {
            var ids = new List<string> { "HPT", "AOA", "CGS" }; // 3 + 3 + 1 = 7 of 8 points
            TestRunner.Assert(TuningRules.CanEquip(ids, "LFS"), "LFS fits the last point");
            TestRunner.Assert(!TuningRules.CanEquip(ids, "GLM"), "GLM would overspend (9 > 8)");
            TestRunner.Assert(TuningRules.CanEquip(ids, "AOA"), "fitted part stays toggleable");
            TestRunner.Assert(!TuningRules.CanEquip(ids, "XXX"), "unknown part");
            TestRunner.Assert(TuningRules.CanEquip(null, "HPT"), "empty setup");
            TestRunner.Assert(TuningRules.Contains(ids, "AOA") && !TuningRules.Contains(ids, "aoa"), "Contains is ordinal");
            TestRunner.Assert(TuningRules.HasAoaLimiter(ids) && !TuningRules.HasAoaLimiter(new[] { "HPT", "GLM" }), "HasAoaLimiter");
        });

        TestRunner.Run("Multipliers stack per channel across legacy and new parts and default to stock", () =>
        {
            var ids = new List<string> { "HPT", "LFS", "SPG", "CGS" }; // 3 + 1 + 2 + 1 = 7 pts
            TestRunner.AssertNear(1.08f * 0.97f, TuningRules.Multiplier(ids, TuningChannel.Thrust), 1e-5f, "thrust");
            TestRunner.AssertNear(1.12f * 0.85f * 1.04f, TuningRules.Multiplier(ids, TuningChannel.FuelBurn), 1e-5f, "burn");
            TestRunner.AssertNear(1.35f, TuningRules.Multiplier(ids, TuningChannel.SpoolRate), 1e-5f, "spool");
            TestRunner.AssertNear(1.20f, TuningRules.Multiplier(ids, TuningChannel.GTolerance), 1e-5f, "g-tol");
            TestRunner.AssertNear(1f, TuningRules.Multiplier(ids, TuningChannel.GLimit), 0f, "untouched channel");
            TestRunner.AssertNear(1f, TuningRules.Multiplier(null, TuningChannel.Thrust), 0f, "no parts");

            var stealthEw = new List<string> { "RAM", "CAP", "AOA" }; // 3 + 2 + 3 = 8 pts
            TestRunner.AssertNear(0.70f, TuningRules.Multiplier(stealthEw, TuningChannel.Rcs), 1e-5f, "rcs");
            TestRunner.AssertNear(1.35f, TuningRules.Multiplier(stealthEw, TuningChannel.PowerCap), 1e-5f, "power cap");
            TestRunner.AssertNear(1.24f, TuningRules.Multiplier(stealthEw, TuningChannel.AoaLimiter), 1e-5f, "aoa");
            TestRunner.Assert(TuningRules.ForPilot(stealthEw, true) == stealthEw, "the host keeps the coating");
            TestRunner.AssertEqual("CAP+AOA", string.Join("+", TuningRules.ForPilot(stealthEw, false)), "a joined pilot flies without it");
        });

        TestRunner.Run("Setups round-trip legacy 6-pt and new 8-pt config strings and reject bad entries", () =>
        {
            Dictionary<string, List<string>> map =
                TuningRules.Parse("f18=HPT+GLM; cricket = CFC;legacyEng=HPT+RHI+LFS;legacyAir=GLM+RRU+CFC;bad;=HPT;junk=XXX;heavy=HPT+AOA+RAM");
            TestRunner.AssertEqual(5, map.Count, "entries");
            TestRunner.AssertEqual("CFC", string.Join("+", map["cricket"]), "trimmed key");
            TestRunner.AssertEqual("HPT+RHI+LFS", string.Join("+", map["legacyEng"]), "legacy 6pt engine setup preserved");
            TestRunner.AssertEqual("GLM+RRU+CFC", string.Join("+", map["legacyAir"]), "legacy 6pt airframe setup preserved");
            TestRunner.AssertEqual("HPT+AOA", string.Join("+", map["heavy"]), "over 8pt budget trimmed (3+3+3=9 -> 3+3=6)");
            string text = TuningRules.Format(map);
            TestRunner.AssertEqual(text, TuningRules.Format(TuningRules.Parse(text)), "round trip");
            map["a=b"] = new List<string> { "LFS" };
            map["empty"] = new List<string>();
            TestRunner.AssertEqual(text, TuningRules.Format(map), "unsafe and empty keys skipped");
            TestRunner.AssertEqual(0, TuningRules.Parse(null).Count, "null");
            TestRunner.AssertEqual("", TuningRules.Format(null), "null map");
        });

        TestRunner.Run("Trade-offs read as signed text", () =>
        {
            TestRunner.AssertEqual("+8%", TuningCatalog.Percent(1.08f), "+8");
            TestRunner.AssertEqual("-15%", TuningCatalog.Percent(0.85f), "-15");
            TestRunner.AssertEqual("+15%", TuningCatalog.Percent(1.15f), "+15");
            TestRunner.AssertEqual("-3%", TuningCatalog.Percent(0.97f), "-3");
            TestRunner.AssertEqual("+0%", TuningCatalog.Percent(1f), "0");
            TestRunner.AssertEqual("THRUST +8% · FUEL BURN +12%", TuningCatalog.Find("HPT").Summary(), "HPT summary");
            TestRunner.AssertEqual("RCS -30% · FUEL BURN +5%", TuningCatalog.Find("RAM").Summary(), "RAM summary");
        });

        TestRunner.Run("AoaLimiterDomain carefree envelope, sign conventions, and dynamic pressure", () =>
        {
            TestRunner.AssertNear(31f, AoaLimiterDomain.CarefreeLimiterDeg(25f), 1e-4f, "25 -> 31 deg");
            TestRunner.AssertNear(22f, AoaLimiterDomain.CarefreeLimiterDeg(12f), 1e-4f, "clamped low");
            TestRunner.AssertNear(35f, AoaLimiterDomain.CarefreeLimiterDeg(40f), 1e-4f, "clamped high");
            TestRunner.AssertNear(31f, AoaLimiterDomain.CarefreeLimiterDeg(0f), 1e-4f, "default fallback");

            // Nuclear Option body velocity: nose-up AoA means flow hits belly => bodyVelY < 0, bodyVelZ > 0 => positive alpha.
            float noseUp = AoaLimiterDomain.SignedAlphaDeg(-50f, 50f);
            TestRunner.AssertNear(45f, noseUp, 1e-3f, "45 deg nose-up alpha");
            float noseDown = AoaLimiterDomain.SignedAlphaDeg(50f, 50f);
            TestRunner.AssertNear(-45f, noseDown, 1e-3f, "-45 deg nose-down alpha");
            TestRunner.AssertNear(0f, AoaLimiterDomain.SignedAlphaDeg(-0.5f, 0.5f), 1e-5f, "stationary alpha zero");

            float q = AoaLimiterDomain.DynamicPressure(AoaLimiterDomain.SeaLevelDensity, 170f);
            TestRunner.AssertNear(17701.25f, q, 2f, "q at 170 m/s SL");
            TestRunner.AssertNear(1f, AoaLimiterDomain.DynamicPressureRatio(AoaLimiterDomain.SeaLevelDensity, 170f, 170f), 1e-5f, "qRatio=1 at corner speed");

            // Carefree mode attenuates further pull above LimiterDeg (31 deg) while allowing nose-down push (+pitch).
            var pullPastLimit = new AoaFlightInput
            {
                AlphaDeg = 35f,
                SpeedMps = 180f,
                AirDensityKgM3 = AoaLimiterDomain.SeaLevelDensity,
                CornerSpeedMps = 170f,
                StockAlphaLimiterDeg = 25f,
                PitchInput = -1f, // pulling harder nose up
                Airborne = true,
                OverrideRequested = false,
                Dt = 0.02f,
            };
            AoaControlSolution sol = AoaLimiterDomain.Evaluate(in pullPastLimit, false);
            TestRunner.Assert(!sol.OverrideActive && !sol.Recovering, "carefree mode");
            TestRunner.AssertNear(31f, sol.EffectiveAlphaLimiterDeg, 1e-4f, "carefree limiter");
            TestRunner.AssertNear(AoaLimiterDomain.CarefreePitchAuthority, sol.PitchAuthorityMultiplier, 1e-4f, "carefree pitch gain");
            TestRunner.Assert(sol.ShapedPitchInput > -0.7f && sol.ShapedPitchInput < 0f, $"further pull attenuated, got {sol.ShapedPitchInput}");

            var pushDown = pullPastLimit;
            pushDown.PitchInput = 0.8f; // pushing nose down to recover
            AoaControlSolution pushSol = AoaLimiterDomain.Evaluate(in pushDown, false);
            TestRunner.AssertNear(0.8f, pushSol.ShapedPitchInput, 1e-5f, "nose-down recovery never blocked");
        });

        TestRunner.Run("AoaLimiterDomain Paddle Override lifts ceiling, guards ground/high-q, and applies soft post-stall wall", () =>
        {
            var ovrd = new AoaFlightInput
            {
                AlphaDeg = 48f,
                SpeedMps = 150f,
                AirDensityKgM3 = AoaLimiterDomain.SeaLevelDensity,
                CornerSpeedMps = 170f,
                StockAlphaLimiterDeg = 25f,
                PitchInput = -0.9f,
                Airborne = true,
                OverrideRequested = true,
                Dt = 0.02f,
            };
            AoaControlSolution sol = AoaLimiterDomain.Evaluate(in ovrd, false);
            TestRunner.Assert(sol.OverrideActive && sol.InPostStall, "override active in post-stall");
            TestRunner.AssertNear(AoaLimiterDomain.OverrideCeilingDeg, sol.EffectiveAlphaLimiterDeg, 1e-4f, "75 deg override ceiling");
            TestRunner.AssertNear(0f, sol.OverrideLimitFloor, 1e-5f, "full authority at normal q");
            TestRunner.AssertNear(AoaLimiterDomain.OverridePitchAuthority, sol.PitchAuthorityMultiplier, 1e-4f, "1.30x pitch authority");
            TestRunner.AssertNear(-0.9f, sol.ShapedPitchInput, 1e-5f, "unrestricted pull below 75 deg");

            // High dynamic pressure (> 1.45x corner q) tapers override safely.
            var highQ = ovrd;
            highQ.SpeedMps = 260f; // qRatio ~ 2.34 > 2.10
            AoaControlSolution highQSol = AoaLimiterDomain.Evaluate(in highQ, true);
            TestRunner.Assert(highQSol.OverrideLimitFloor >= 0.8f, $"high-q floor clamped, got {highQSol.OverrideLimitFloor}");
            TestRunner.Assert(highQSol.PitchAuthorityMultiplier < AoaLimiterDomain.OverridePitchAuthority, "high-q pitch authority tapered");

            // Soft post-stall wall above 75..85 deg prevents tumbling past 85 deg.
            var deepAlpha = ovrd;
            deepAlpha.AlphaDeg = 85f;
            AoaControlSolution wallSol = AoaLimiterDomain.Evaluate(in deepAlpha, true);
            TestRunner.Assert(wallSol.ShapedPitchInput > 0f, $"85 deg soft wall applies nose-down restoring pitch, got {wallSol.ShapedPitchInput}");

            // Grounded aircraft cannot engage override.
            var grounded = ovrd;
            grounded.Airborne = false;
            AoaControlSolution gndSol = AoaLimiterDomain.Evaluate(in grounded, false);
            TestRunner.Assert(!gndSol.OverrideActive && !gndSol.InPostStall, "override blocked on ground");
            TestRunner.AssertNear(0f, gndSol.InducedDragDecelMps2, 1e-5f, "no drag bleed on ground");
            TestRunner.AssertNear(0f, gndSol.Buffet01, 1e-5f, "no buffet on ground");
        });

        TestRunner.Run("AoaLimiterDomain post-stall induced drag monotonically increases past alpha_crit and scales with q", () =>
        {
            float qRef = AoaLimiterDomain.QRefPa;
            float d20 = AoaLimiterDomain.InducedDragDecel(20f, 170f, qRef, true, out float b20);
            float d22 = AoaLimiterDomain.InducedDragDecel(22f, 170f, qRef, true, out float b22);
            float d30 = AoaLimiterDomain.InducedDragDecel(30f, 170f, qRef, true, out float b30);
            float d45 = AoaLimiterDomain.InducedDragDecel(45f, 170f, qRef, true, out float b45);
            float d65 = AoaLimiterDomain.InducedDragDecel(65f, 170f, qRef, true, out float b65);
            float d75 = AoaLimiterDomain.InducedDragDecel(75f, 170f, qRef, true, out float b75);

            TestRunner.AssertNear(0f, d20, 1e-6f, "zero below alpha_crit");
            TestRunner.AssertNear(0f, d22, 1e-6f, "zero at alpha_crit");
            TestRunner.AssertNear(0f, b20 + b22, 1e-6f, "zero bleed <= alpha_crit");
            TestRunner.Assert(d30 > 0f && d45 > d30 && d65 > d45 && d75 > d65,
                $"drag strictly increasing: {d30:F2} < {d45:F2} < {d65:F2} < {d75:F2}");
            TestRunner.Assert(b30 > 0f && b45 > b30 && b65 > b45 && b75 <= 1f && b75 >= 0.99f,
                $"energy bleed monotonic to 1.0: {b30:F2}..{b75:F2}");

            float lowQ = AoaLimiterDomain.InducedDragDecel(50f, 170f, qRef * 0.5f, true, out _);
            float hiQ = AoaLimiterDomain.InducedDragDecel(50f, 170f, qRef * 1.5f, true, out _);
            TestRunner.Assert(hiQ > lowQ, "induced drag scales with dynamic pressure");

            float capped = AoaLimiterDomain.InducedDragDecel(80f, 400f, qRef * 6f, true, out _);
            TestRunner.Assert(capped <= AoaLimiterDomain.MaxInducedDragDecelMps2 + 1e-4f, "induced drag capped");
        });

        TestRunner.Run("AoaLimiterDomain buffet, TVC boost, vapor surge, and auto-recovery blend behave realistically", () =>
        {
            float qHi = AoaLimiterDomain.BuffetQScalePa;
            float qHalf = qHi * 0.5f;
            TestRunner.AssertNear(0f, AoaLimiterDomain.BuffetIntensity(30f, 35f, qHi, true), 1e-5f, "zero buffet below 40 m/s");
            TestRunner.AssertNear(0f, AoaLimiterDomain.BuffetIntensity(15f, 150f, qHi, true), 1e-5f, "zero buffet below 16 deg");
            float b21 = AoaLimiterDomain.BuffetIntensity(21f, 150f, qHi, true);
            float b34 = AoaLimiterDomain.BuffetIntensity(34f, 150f, qHi, true);
            float b60 = AoaLimiterDomain.BuffetIntensity(60f, 150f, qHi, true);
            float b34LowQ = AoaLimiterDomain.BuffetIntensity(34f, 150f, qHalf, true);
            TestRunner.Assert(b21 > 0.3f && b21 < 0.7f, $"onset ramp {b21:F2}");
            TestRunner.AssertNear(1f, b34, 1e-4f, "trans-stall plateau peak 1.0");
            TestRunner.Assert(b60 < b34 && b60 >= 0.65f, $"deep stall taper {b60:F2}");
            TestRunner.AssertNear(0.5f, b34LowQ, 1e-3f, "buffet scales linearly with q");

            // TVC boost and vapor surge.
            TestRunner.AssertNear(1f, AoaLimiterDomain.TvcGainFactor(18f, true), 1e-5f, "TVC stock below 20 deg");
            TestRunner.AssertNear(1.35f, AoaLimiterDomain.TvcGainFactor(45f, true), 1e-5f, "TVC 1.35x at >= 40 deg");
            TestRunner.AssertNear(1f, AoaLimiterDomain.TvcGainFactor(45f, false), 1e-5f, "TVC stock on ground");
            float vap = AoaLimiterDomain.VaporSurge(45f, 165f, AoaLimiterDomain.SeaLevelDensity, true);
            TestRunner.AssertNear(1f, vap, 1e-4f, "full vapor surge at 45 deg 165 m/s SL");
            TestRunner.AssertNear(2.2f, AoaLimiterDomain.VaporFrequencyFactor(vap), 1e-4f, "2.2x vapor frequency");

            // Auto-recovery blend after paddle release above limiter ceiling.
            var release = new AoaFlightInput
            {
                AlphaDeg = 50f,
                SpeedMps = 130f,
                AirDensityKgM3 = AoaLimiterDomain.SeaLevelDensity,
                CornerSpeedMps = 170f,
                StockAlphaLimiterDeg = 25f,
                PitchInput = 0f,
                PitchAngularVelRadS = -0.6f, // still pitching nose-up
                Airborne = true,
                OverrideRequested = false,
                RecoveryTimer = 0f,
                Dt = 0.02f,
            };
            AoaControlSolution rec = AoaLimiterDomain.Evaluate(in release, wasOverrideActive: true);
            TestRunner.Assert(rec.Recovering && !rec.OverrideActive, "enters recovery on release");
            TestRunner.AssertNear(AoaLimiterDomain.RecoveryDurationSeconds, rec.NextRecoveryTimer, 1e-4f, "0.9s recovery timer");
            TestRunner.Assert(rec.ShapedPitchInput > 0.25f, $"positive nose-down restoring pitch during recovery, got {rec.ShapedPitchInput}");

            // Exits recovery early once alpha drops below LimiterDeg - 2 deg (29 deg).
            var settled = release;
            settled.AlphaDeg = 28f;
            settled.RecoveryTimer = rec.NextRecoveryTimer;
            AoaControlSolution doneRec = AoaLimiterDomain.Evaluate(in settled, wasOverrideActive: false);
            TestRunner.Assert(!doneRec.Recovering && doneRec.NextRecoveryTimer == 0f, "exits recovery cleanly below margin");

            // Telemetry snapshot stays finite even with bad NaN inputs.
            var nanIn = new AoaFlightInput { AlphaDeg = float.NaN, BetaDeg = float.PositiveInfinity, SpeedMps = float.NaN, Airborne = true };
            AoaControlSolution nanSol = AoaLimiterDomain.Evaluate(in nanIn, false);
            AoaTelemetry snap = AoaLimiterDomain.BuildTelemetry(true, true, false, in nanIn, in nanSol);
            TestRunner.Assert(!float.IsNaN(snap.AlphaDeg) && !float.IsNaN(snap.BetaDeg) && !float.IsNaN(snap.Buffet01)
                && !float.IsNaN(snap.EnergyBleed01) && snap.LimiterDeg > 0f, "NaN inputs guarded cleanly");
        });

        TestRunner.EndSuite();
    }
}
