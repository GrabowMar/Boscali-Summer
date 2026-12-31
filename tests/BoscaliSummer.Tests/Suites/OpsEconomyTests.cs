using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class OpsEconomyTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("11d. Support OPS Economy (Two-Resource Money & OP)");

        TestRunner.Run("FOB Money costs: all 24 modules positive, strictly increasing per line, fixed base costs, AI $50M reserve & FormatMoney", () =>
        {
            TestRunner.AssertNear(15f, OpsEconomy.FoundCost, 1e-5f, "FoundCost == $15M");
            TestRunner.AssertNear(5f, OpsEconomy.RelocateCost, 1e-5f, "RelocateCost == $5M");
            TestRunner.AssertNear(5f, OpsEconomy.ReinforceCost, 1e-5f, "ReinforceCost == $5M");
            TestRunner.AssertNear(0.5f, OpsEconomy.RebuildFactor, 1e-5f, "RebuildFactor == 0.5x");
            TestRunner.AssertNear(50f, OpsEconomy.AiTreasuryReserveM, 1e-5f, "AiTreasuryReserveM == $50M");

            // Exact costs per line & strict L1 < L2 < L3 monotonicity across all 8 lines.
            byte[] allLines =
            {
                OpsDoctrine.CoreBranch,
                OpsDoctrine.FortifyBranch,
                OpsDoctrine.SecurityBranch,
                (byte)WarOpsFamily.Fires,
                (byte)WarOpsFamily.Space,
                (byte)WarOpsFamily.Cyber,
                (byte)WarOpsFamily.Sof,
                OpsDoctrine.SkillBranch,
            };
            for (int i = 0; i < allLines.Length; i++)
            {
                byte line = allLines[i];
                float c1 = OpsEconomy.ModuleCostM(line, 1);
                float c2 = OpsEconomy.ModuleCostM(line, 2);
                float c3 = OpsEconomy.ModuleCostM(line, 3);
                TestRunner.Assert(c1 > 0f && c1 < c2 && c2 < c3,
                    $"line {line} costs strictly increase by tier ({c1} < {c2} < {c3})");
                TestRunner.AssertNear(0f, OpsEconomy.ModuleCostM(line, 0), 1e-5f, $"line {line} level 0 costs 0");
                TestRunner.AssertNear(0f, OpsEconomy.ModuleCostM(line, 4), 1e-5f, $"line {line} level 4 costs 0");
            }
            TestRunner.AssertNear(0f, OpsEconomy.ModuleCostM(99, 1), 1e-5f, "invalid branch costs 0");
            TestRunner.AssertNear(0f, OpsEconomy.ModuleCostM((OpsModule)99), 1e-5f, "invalid module costs 0");

            TestRunner.AssertNear(15f, OpsEconomy.ModuleCostM(OpsModule.CommandPost), 1e-5f, "CommandPost $15M");
            TestRunner.AssertNear(25f, OpsEconomy.ModuleCostM(OpsModule.LogisticsHub), 1e-5f, "LogisticsHub $25M");
            TestRunner.AssertNear(40f, OpsEconomy.ModuleCostM(OpsModule.FortifiedFob), 1e-5f, "FortifiedFob $40M");
            TestRunner.AssertNear(8f, OpsEconomy.ModuleCostM(OpsModule.PerimeterWire), 1e-5f, "PerimeterWire $8M");
            TestRunner.AssertNear(16f, OpsEconomy.ModuleCostM(OpsModule.HescoWalls), 1e-5f, "HescoWalls $16M");
            TestRunner.AssertNear(28f, OpsEconomy.ModuleCostM(OpsModule.HardenedBastion), 1e-5f, "HardenedBastion $28M");
            TestRunner.AssertNear(12f, OpsEconomy.ModuleCostM(OpsModule.ShoradPost), 1e-5f, "ShoradPost $12M");
            TestRunner.AssertNear(22f, OpsEconomy.ModuleCostM(OpsModule.SamRadarScreen), 1e-5f, "SamRadarScreen $22M");
            TestRunner.AssertNear(36f, OpsEconomy.ModuleCostM(OpsModule.CramAirShield), 1e-5f, "CramAirShield $36M");
            TestRunner.AssertNear(10f, OpsEconomy.ModuleCostM(OpsModule.Battery), 1e-5f, "Slotted L1 $10M");
            TestRunner.AssertNear(20f, OpsEconomy.ModuleCostM(OpsModule.FireDirection), 1e-5f, "Slotted L2 $20M");
            TestRunner.AssertNear(35f, OpsEconomy.ModuleCostM(OpsModule.PrecisionCell), 1e-5f, "Slotted L3 $35M");

            // Every one of the 24 modules is positive and RebuildCostM == 0.5x.
            for (int m = 0; m < OpsDoctrine.ModuleCount; m++)
            {
                var mod = (OpsModule)m;
                float cost = OpsEconomy.ModuleCostM(mod);
                TestRunner.Assert(cost > 0f, $"{mod} has positive $M cost");
                TestRunner.AssertNear(OpsDoctrine.Def(mod).Cost, cost, 1e-5f, $"{mod} matches OpsDoctrine.Def.Cost");
                TestRunner.AssertNear(cost * 0.5f, OpsEconomy.RebuildCostM(mod), 1e-5f, $"{mod} RebuildCostM is 0.5x");
            }

            // AI $50M reserve gate.
            TestRunner.Assert(OpsEconomy.CanAiSpendFunds(65f, 15f), "AI spends $15M from $65M leaving exact $50M reserve");
            TestRunner.Assert(!OpsEconomy.CanAiSpendFunds(64.99f, 15f), "AI blocked when spend dips below $50M reserve");
            TestRunner.Assert(OpsEconomy.CanAiSpendFunds(50f, 0f), "zero cost allowed at $50M reserve");
            TestRunner.Assert(!OpsEconomy.CanAiSpendFunds(49.9f, 0f), "below reserve cannot even spend 0");
            TestRunner.Assert(!OpsEconomy.CanAiSpendFunds(100f, -1f), "negative cost rejected");
            TestRunner.Assert(!OpsEconomy.CanAiSpendFunds(float.NaN, 10f), "NaN funds rejected");
            TestRunner.Assert(!OpsEconomy.CanAiSpendFunds(100f, float.PositiveInfinity), "infinite cost rejected");

            // FormatMoney & OP formatting helpers.
            TestRunner.AssertEqual("$0", OpsEconomy.FormatMoney(0f), "FormatMoney(0)");
            TestRunner.AssertEqual("$0", OpsEconomy.FormatMoney(-3f), "FormatMoney(negative)");
            TestRunner.AssertEqual("$0", OpsEconomy.FormatMoney(float.NaN), "FormatMoney(NaN)");
            TestRunner.AssertEqual("$500k", OpsEconomy.FormatMoney(0.5f), "FormatMoney(0.5)");
            TestRunner.AssertEqual("$250k", OpsEconomy.FormatMoney(0.25f), "FormatMoney(0.25)");
            TestRunner.AssertEqual("$1M", OpsEconomy.FormatMoney(0.9999f), "FormatMoney(0.9999 rounds to $1M)");
            TestRunner.AssertEqual("$7.5M", OpsEconomy.FormatMoney(7.5f), "FormatMoney(7.5)");
            TestRunner.AssertEqual("$15M", OpsEconomy.FormatMoney(15f), "FormatMoney(15)");
            TestRunner.AssertEqual("$9.99B", OpsEconomy.FormatMoney(9994.3f), "FormatMoney(9994.3 reads in billions)");
            TestRunner.AssertEqual("20 OP", OpsEconomy.FormatOp(20f), "FormatOp(20)");
            TestRunner.AssertEqual("8 OP", OpsEconomy.FormatOpShort(8f), "FormatOpShort(8)");
            TestRunner.AssertEqual("+15.5/m", OpsEconomy.FormatOpRate(15.5f), "FormatOpRate(15.5)");
            TestRunner.AssertEqual("+15/m", OpsEconomy.FormatOpRate(15f), "FormatOpRate(15)");
            TestRunner.AssertEqual("+0/m", OpsEconomy.FormatOpRate(0f), "FormatOpRate(0)");
        });

        TestRunner.Run("OP passive income: Rank 0..5 clamped, all 24 modules positive, Command > others, Tier 3 jump & span/state parity", () =>
        {
            float[] expectedRanks = { 2.0f, 4.0f, 6.5f, 9.5f, 13.0f, 17.0f };
            for (int r = 0; r <= 5; r++)
                TestRunner.AssertNear(expectedRanks[r], OpsEconomy.RankOpPerMin(r), 1e-5f, $"Rank {r} OP/m");
            TestRunner.AssertNear(2.0f, OpsEconomy.RankOpPerMin(-1), 1e-5f, "Rank <0 clamps to Rank 0");
            TestRunner.AssertNear(2.0f, OpsEconomy.RankOpPerMin(-50), 1e-5f, "Rank -50 clamps to Rank 0");
            TestRunner.AssertNear(17.0f, OpsEconomy.RankOpPerMin(6), 1e-5f, "Rank >5 clamps to Rank 5");
            TestRunner.AssertNear(17.0f, OpsEconomy.RankOpPerMin(99), 1e-5f, "Rank 99 clamps to Rank 5");

            // All 24 modules grant positive OP/m; Command (4/6/10) beats every other line (1/2/4.5) at every tier.
            for (int m = 0; m < OpsDoctrine.ModuleCount; m++)
            {
                var mod = (OpsModule)m;
                float rate = OpsEconomy.ModuleOpPerMin(mod);
                TestRunner.Assert(rate > 0f, $"{mod} grants positive OP/m ({rate})");
                OpsModuleDef def = OpsDoctrine.Def(mod);
                TestRunner.AssertNear(OpsEconomy.ModuleOpPerMin(def.Branch, def.Level), rate, 1e-5f, $"{mod} overloads agree");
            }
            TestRunner.AssertNear(0f, OpsEconomy.ModuleOpPerMin((OpsModule)99), 1e-5f, "invalid module yields 0 OP/m");
            TestRunner.AssertNear(0f, OpsEconomy.ModuleOpPerMin(99, 1), 1e-5f, "invalid branch yields 0 OP/m");

            float[] cmdRates = { 4.0f, 6.0f, 10.0f };
            float[] stdRates = { 1.0f, 2.0f, 4.5f };
            for (byte lvl = 1; lvl <= 3; lvl++)
                TestRunner.AssertNear(cmdRates[lvl - 1], OpsEconomy.ModuleOpPerMin(OpsDoctrine.CoreBranch, lvl), 1e-5f, $"Command L{lvl} OP/m");
            TestRunner.Assert(cmdRates[2] - cmdRates[1] > cmdRates[1] - cmdRates[0], "Command Tier 3 jumps strongly over T1/T2");

            for (byte branch = 0; branch < OpsDoctrine.BranchCount; branch++)
            {
                for (byte lvl = 1; lvl <= 3; lvl++)
                {
                    float r = OpsEconomy.ModuleOpPerMin(branch, lvl);
                    TestRunner.AssertNear(stdRates[lvl - 1], r, 1e-5f, $"branch {branch} L{lvl} OP/m");
                    TestRunner.Assert(OpsEconomy.ModuleOpPerMin(OpsDoctrine.CoreBranch, lvl) > r,
                        $"Command L{lvl} strictly > branch {branch} L{lvl}");
                }
                float r1 = OpsEconomy.ModuleOpPerMin(branch, 1);
                float r2 = OpsEconomy.ModuleOpPerMin(branch, 2);
                float r3 = OpsEconomy.ModuleOpPerMin(branch, 3);
                TestRunner.Assert(r3 > r2 * 2f && r3 - r2 > r2 - r1, $"branch {branch} Tier 3 ({r3}) jumps strongly over T1 ({r1}) and T2 ({r2})");
            }

            // FobOpPerMin(OpsDoctrineState) and FobOpPerMin(ReadOnlySpan<OpsModule>) agree and sum accurately.
            var empty = new OpsDoctrineState(0, 0, 0, 0, 0, 0);
            TestRunner.AssertNear(0f, OpsEconomy.FobOpPerMin(in empty), 1e-5f, "empty FOB yields 0 OP/m");
            TestRunner.AssertNear(0f, OpsEconomy.FobOpPerMin(ReadOnlySpan<OpsModule>.Empty), 1e-5f, "empty span yields 0 OP/m");

            var mid = new OpsDoctrineState(core: 2, fires: 2, space: 1, cyber: 3, sof: 0, built: 6, skill: 1, fortify: 2, security: 1);
            OpsModule[] midModules =
            {
                OpsModule.CommandPost, OpsModule.LogisticsHub,
                OpsModule.Battery, OpsModule.FireDirection,
                OpsModule.GroundStation,
                OpsModule.EwDetachment, OpsModule.NetworkCell, OpsModule.DataCenter,
                OpsModule.AidStation,
                OpsModule.PerimeterWire, OpsModule.HescoWalls,
                OpsModule.ShoradPost,
            };
            // Core L2 (4+6=10) + Fires L2 (1+2=3) + Space L1 (1) + Cyber L3 (1+2+4.5=7.5) + Skill L1 (1) + Fortify L2 (3) + Security L1 (1) = 26.5 OP/m
            float expectedMid = 10f + 3f + 1f + 7.5f + 1f + 3f + 1f;
            TestRunner.AssertNear(expectedMid, OpsEconomy.FobOpPerMin(in mid), 1e-5f, "FobOpPerMin(state) sums accurately");
            TestRunner.AssertNear(expectedMid, OpsEconomy.FobOpPerMin(midModules), 1e-5f, "FobOpPerMin(span) agrees with state");

            // Partial/damaged modules excluded when omitted from span; duplicates deduplicated.
            OpsModule[] partial = { OpsModule.CommandPost, OpsModule.PrecisionCell, OpsModule.CommandPost, (OpsModule)99 };
            TestRunner.AssertNear(8.5f, OpsEconomy.FobOpPerMin(partial), 1e-5f,
                "omitted/damaged intermediate modules excluded & duplicates/invalid ignored (4.0 + 4.5 = 8.5)");

            // TotalOpPerMin ignores negative/NaN fobPerMin.
            TestRunner.AssertNear(OpsEconomy.RankOpPerMin(2), OpsEconomy.TotalOpPerMin(2, -10f), 1e-5f, "negative FOB rate clamped to 0");
            TestRunner.AssertNear(OpsEconomy.RankOpPerMin(2), OpsEconomy.TotalOpPerMin(2, float.NaN), 1e-5f, "NaN FOB rate clamped to 0");
        });

        TestRunner.Run("OP cap, tick, grants & AiRankForMatch: clamping and exact deltas", () =>
        {
            TestRunner.AssertNear(25f, OpsEconomy.StartingOp, 1e-5f, "StartingOp == 25");

            TestRunner.AssertNear(100f, OpsEconomy.OpCap((byte)0), 1e-5f, "OpCap(0) == 100");
            TestRunner.AssertNear(140f, OpsEconomy.OpCap((byte)1), 1e-5f, "OpCap(1) == 140");
            TestRunner.AssertNear(180f, OpsEconomy.OpCap((byte)2), 1e-5f, "OpCap(2) == 180");
            TestRunner.AssertNear(240f, OpsEconomy.OpCap((byte)3), 1e-5f, "OpCap(3) == 240");
            TestRunner.AssertNear(240f, OpsEconomy.OpCap((byte)9), 1e-5f, "OpCap(>3) clamps to 240");
            TestRunner.AssertNear(100f, OpsEconomy.OpCap(-2), 1e-5f, "OpCap(int <0) == 100");
            TestRunner.AssertNear(240f, OpsEconomy.OpCap(500), 1e-5f, "OpCap(int >3) == 240");

            // AdvanceOp
            TestRunner.AssertNear(31f, OpsEconomy.AdvanceOp(25f, 140f, 12f, 30f), 1e-5f, "30s at 12/m adds +6 OP");
            TestRunner.AssertNear(140f, OpsEconomy.AdvanceOp(138f, 140f, 12f, 60f), 1e-5f, "AdvanceOp clamps at cap");
            TestRunner.AssertNear(0f, OpsEconomy.AdvanceOp(-5f, 100f, 0f, 10f), 1e-5f, "AdvanceOp clamps negative current to 0");
            TestRunner.AssertNear(40f, OpsEconomy.AdvanceOp(40f, 100f, 10f, 0f), 1e-5f, "AdvanceOp dt=0 keeps current");
            TestRunner.AssertNear(40f, OpsEconomy.AdvanceOp(40f, 100f, 10f, -5f), 1e-5f, "AdvanceOp dt<0 keeps current");
            TestRunner.AssertNear(40f, OpsEconomy.AdvanceOp(40f, 100f, -10f, 30f), 1e-5f, "AdvanceOp negative rate keeps current");

            // Both ends read a balance as the last snapshot plus the time since, so one long step has to equal many short ones.
            foreach (float cap in new[] { 1000f, 60f })
            {
                float ticked = 25f;
                for (int i = 0; i < 240; i++) ticked = OpsEconomy.AdvanceOp(ticked, cap, 13f, 1f);
                TestRunner.AssertNear(ticked, OpsEconomy.AdvanceOp(25f, cap, 13f, 240f), 1e-2f, $"240 s at once equals 240 ticks, cap {cap}");
            }

            // GrantOp
            float next = OpsEconomy.GrantOp(25f, 140f, 20f, out float granted);
            TestRunner.AssertNear(45f, next, 1e-5f, "GrantOp adds full amount below cap");
            TestRunner.AssertNear(20f, granted, 1e-5f, "GrantOp reports exact granted delta");

            next = OpsEconomy.GrantOp(130f, 140f, 25f, out granted);
            TestRunner.AssertNear(140f, next, 1e-5f, "GrantOp clamps balance at cap");
            TestRunner.AssertNear(10f, granted, 1e-5f, "GrantOp reports partial delta up to cap");

            next = OpsEconomy.GrantOp(140f, 140f, 25f, out granted);
            TestRunner.AssertNear(140f, next, 1e-5f, "GrantOp at cap stays at cap");
            TestRunner.AssertNear(0f, granted, 1e-5f, "GrantOp at cap reports 0 granted");

            // The command centre is lost and the cap falls below what is in the bank.
            next = OpsEconomy.GrantOp(200f, 140f, 25f, out granted);
            TestRunner.AssertNear(200f, next, 1e-5f, "GrantOp leaves a balance above the cap alone");
            TestRunner.AssertNear(0f, granted, 1e-5f, "GrantOp above the cap reports 0 granted");
            TestRunner.AssertNear(200f, OpsEconomy.AdvanceOp(200f, 140f, 12f, 60f), 1e-5f, "AdvanceOp keeps the bank and stops the income");

            next = OpsEconomy.GrantOp(50f, 100f, -10f, out granted);
            TestRunner.AssertNear(50f, next, 1e-5f, "GrantOp ignores negative amount");
            TestRunner.AssertNear(0f, granted, 1e-5f, "GrantOp negative amount grants 0");

            // AiRankForMatch clamps 1..4
            TestRunner.AssertEqual(1, OpsEconomy.AiRankForMatch(-2), "AiRank(-2) == 1");
            TestRunner.AssertEqual(1, OpsEconomy.AiRankForMatch(0), "AiRank(0) == 1");
            TestRunner.AssertEqual(1, OpsEconomy.AiRankForMatch(1), "AiRank(1) == 1");
            TestRunner.AssertEqual(2, OpsEconomy.AiRankForMatch(2), "AiRank(2) == 2");
            TestRunner.AssertEqual(3, OpsEconomy.AiRankForMatch(3), "AiRank(3) == 3");
            TestRunner.AssertEqual(4, OpsEconomy.AiRankForMatch(4), "AiRank(4) == 4");
            TestRunner.AssertEqual(4, OpsEconomy.AiRankForMatch(5), "AiRank(5) == 4");
            TestRunner.AssertEqual(4, OpsEconomy.AiRankForMatch(10), "AiRank(10) == 4");
        });

        TestRunner.Run("Mission OP rewards: every WarContractKind, Assist/Fallback floors & every OpsObjectiveKind", () =>
        {
            TestRunner.AssertNear(15f, OpsEconomy.ContractOpReward(WarContractKind.ConvoyEscort), 1e-5f, "ConvoyEscort == 15 OP");
            TestRunner.AssertNear(20f, OpsEconomy.ContractOpReward(WarContractKind.Sead), 1e-5f, "Sead == 20 OP");
            TestRunner.AssertNear(20f, OpsEconomy.ContractOpReward(WarContractKind.ConvoyInterdict), 1e-5f, "ConvoyInterdict == 20 OP");
            TestRunner.AssertNear(20f, OpsEconomy.ContractOpReward(WarContractKind.Cas), 1e-5f, "Cas == 20 OP");
            TestRunner.AssertNear(25f, OpsEconomy.ContractOpReward(WarContractKind.HuntOps), 1e-5f, "HuntOps == 25 OP");
            TestRunner.AssertNear(25f, OpsEconomy.ContractOpReward(WarContractKind.InterceptAsatSof), 1e-5f, "InterceptAsatSof == 25 OP");
            TestRunner.AssertNear(25f, OpsEconomy.ContractOpReward(WarContractKind.SiegeSupport), 1e-5f, "SiegeSupport == 25 OP");
            TestRunner.AssertNear(35f, OpsEconomy.ContractOpReward(WarContractKind.VipStrike), 1e-5f, "VipStrike == 35 OP");
            TestRunner.AssertNear(35f, OpsEconomy.ContractOpReward(WarContractKind.StrikeHq), 1e-5f, "StrikeHq == 35 OP");
            TestRunner.AssertNear(20f, OpsEconomy.ContractOpReward((WarContractKind)99), 1e-5f, "unknown contract defaults to 20 OP");

            // ContractAssistReward (>= 5, 30%) & ContractSideFallbackReward (>= 10, 50%)
            TestRunner.AssertNear(5f, OpsEconomy.ContractAssistReward(0f), 1e-5f, "Assist floor is 5 OP");
            TestRunner.AssertNear(5f, OpsEconomy.ContractAssistReward(15f), 1e-5f, "Assist(15) -> 5 OP floor");
            TestRunner.AssertNear(6f, OpsEconomy.ContractAssistReward(20f), 1e-5f, "Assist(20) -> 6 OP (30%)");
            TestRunner.AssertNear(8f, OpsEconomy.ContractAssistReward(25f), 1e-5f, "Assist(25) -> 8 OP (30% rounded)");
            TestRunner.AssertNear(10f, OpsEconomy.ContractAssistReward(35f), 1e-5f, "Assist(35) -> 10 OP (30% rounded)");
            TestRunner.AssertNear(30f, OpsEconomy.ContractAssistReward(100f), 1e-5f, "Assist(100) -> 30 OP (30%)");

            TestRunner.AssertNear(10f, OpsEconomy.ContractSideFallbackReward(0f), 1e-5f, "Fallback floor is 10 OP");
            TestRunner.AssertNear(10f, OpsEconomy.ContractSideFallbackReward(15f), 1e-5f, "Fallback(15) -> 10 OP floor");
            TestRunner.AssertNear(10f, OpsEconomy.ContractSideFallbackReward(20f), 1e-5f, "Fallback(20) -> 10 OP (50%)");
            TestRunner.AssertNear(12f, OpsEconomy.ContractSideFallbackReward(25f), 1e-5f, "Fallback(25) -> 12 OP (50% rounded)");
            TestRunner.AssertNear(18f, OpsEconomy.ContractSideFallbackReward(35f), 1e-5f, "Fallback(35) -> 18 OP (50% rounded)");
            TestRunner.AssertNear(50f, OpsEconomy.ContractSideFallbackReward(100f), 1e-5f, "Fallback(100) -> 50 OP (50%)");

            // ObjectiveOpReward across every OpsObjectiveKind (int, enum, string overloads must agree).
            var expectedObjectives = new Dictionary<OpsObjectiveKind, float>
            {
                [OpsObjectiveKind.None] = 0f,
                [OpsObjectiveKind.DestroyUnits] = 20f,
                [OpsObjectiveKind.ReachUnits] = 15f,
                [OpsObjectiveKind.ReachWaypoints] = 15f,
                [OpsObjectiveKind.WaitSeconds] = 0f,
                [OpsObjectiveKind.CaptureAirbase] = 25f,
                [OpsObjectiveKind.DialogueBox] = 0f,
                [OpsObjectiveKind.CompleteOtherObjective] = 0f,
                [OpsObjectiveKind.SpotUnit] = 15f,
                [OpsObjectiveKind.CrashAircraft] = 0f,
                [OpsObjectiveKind.SuccessfulSortie] = 15f,
                [OpsObjectiveKind.FactionScore] = 20f,
            };
            Array kinds = Enum.GetValues(typeof(OpsObjectiveKind));
            TestRunner.AssertEqual(expectedObjectives.Count, kinds.Length, "all 12 OpsObjectiveKind ordinals accounted for");
            foreach (OpsObjectiveKind kind in kinds)
            {
                float want = expectedObjectives[kind];
                TestRunner.AssertNear(want, OpsEconomy.ObjectiveOpReward(kind), 1e-5f, $"ObjectiveOpReward({kind})");
                TestRunner.AssertNear(want, OpsEconomy.ObjectiveOpReward((int)kind), 1e-5f, $"ObjectiveOpReward(int {(int)kind})");
                TestRunner.AssertNear(want, OpsEconomy.ObjectiveOpReward(kind.ToString()), 1e-5f, $"ObjectiveOpReward(\"{kind}\")");
            }
            TestRunner.AssertNear(0f, OpsEconomy.ObjectiveOpReward(-1), 1e-5f, "negative objective ordinal -> 0");
            TestRunner.AssertNear(0f, OpsEconomy.ObjectiveOpReward(99), 1e-5f, "unknown objective ordinal -> 0");
            TestRunner.AssertNear(0f, OpsEconomy.ObjectiveOpReward("UnknownObjective"), 1e-5f, "unknown objective name -> 0");
            TestRunner.AssertNear(0f, OpsEconomy.ObjectiveOpReward((string)null), 1e-5f, "null objective name -> 0");
        });

        TestRunner.Run("Ability OP costs, M1 overrides, Sat Reposition, EffectiveOpCost bounds & early/mid/late pacing", () =>
        {
            var expectedBase = new Dictionary<WarOpsActionId, float>
            {
                [WarOpsActionId.Barrage] = 20f,
                [WarOpsActionId.SmokeEmp] = 16f,
                [WarOpsActionId.PrecisionStrike] = 32f,
                [WarOpsActionId.ReconPass] = 15f,
                [WarOpsActionId.MoverTracking] = 22f,
                [WarOpsActionId.AsatLaunch] = 40f,
                [WarOpsActionId.TungstenRod] = 85f,
                [WarOpsActionId.DropPod] = 90f,
                [WarOpsActionId.JamRadar] = 18f,
                [WarOpsActionId.CommsBlackout] = 26f,
                [WarOpsActionId.AdNetDown] = 38f,
                [WarOpsActionId.WatchPost] = 12f,
                [WarOpsActionId.Lase] = 16f,
                [WarOpsActionId.Sabotage] = 32f,
            };
            var expectedM1 = new Dictionary<WarOpsActionId, float>
            {
                [WarOpsActionId.Barrage] = 12f,
                [WarOpsActionId.SmokeEmp] = 20f,
                [WarOpsActionId.PrecisionStrike] = 28f,
                [WarOpsActionId.ReconPass] = 10f,
                [WarOpsActionId.MoverTracking] = 26f,
                [WarOpsActionId.TungstenRod] = 65f,
                [WarOpsActionId.JamRadar] = 12f,
                [WarOpsActionId.CommsBlackout] = 34f,
                [WarOpsActionId.AdNetDown] = 48f,
                [WarOpsActionId.WatchPost] = 15f,
                [WarOpsActionId.Lase] = 16f,
                [WarOpsActionId.Sabotage] = 24f,
            };

            IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
            TestRunner.AssertEqual(14, all.Count, "all 14 OPS abilities present");
            for (int i = 0; i < all.Count; i++)
            {
                OpsActionDef def = all[i];
                TestRunner.Assert(def.Cost >= 1f && def.Cost == MathF.Floor(def.Cost), $"{def.ActionId} has positive integer OP cost ({def.Cost})");
                TestRunner.AssertNear(expectedBase[def.ActionId], def.Cost, 1e-5f, $"{def.ActionId} base OP cost");
                if (def.ActionId is WarOpsActionId.AsatLaunch or WarOpsActionId.DropPod)
                {
                    TestRunner.Assert(!OpsOrders.Valid(def.ActionId, 1), $"{def.ActionId} has no M1 override");
                }
                else
                {
                    TestRunner.Assert(OpsOrders.Valid(def.ActionId, 1), $"{def.ActionId} has M1 override");
                    OpsActionDef m1 = OpsOrders.Configure(def, 1);
                    TestRunner.Assert(m1.Cost >= 1f && m1.Cost == MathF.Floor(m1.Cost), $"{def.ActionId} M1 has positive integer OP cost ({m1.Cost})");
                    TestRunner.AssertNear(expectedM1[def.ActionId], m1.Cost, 1e-5f, $"{def.ActionId} M1 OP cost");
                }
            }

            // Sat Reposition & TungstenRod cap reachability.
            TestRunner.AssertNear(8f, OpsOrbit.RepositionCost, 1e-5f, "Sat Reposition is 8 OP");
            TestRunner.Assert(OpsOrbit.RepositionCost == MathF.Floor(OpsOrbit.RepositionCost), "Sat Reposition is integer OP");
            TestRunner.AssertNear(8f, OpsOrbit.EffectiveRepositionCost(), 1e-5f, "default EffectiveRepositionCost is 8 OP");
            TestRunner.AssertNear(6f, OpsOrbit.EffectiveRepositionCost(1f, 0.70f), 1e-5f, "Shadow War Sat Reposition rounds 5.6 -> 6 OP");
            TestRunner.AssertNear(4f, OpsOrbit.EffectiveRepositionCost(0.50f, 0.50f), 1e-5f, "Sat Reposition respects 0.50x floor (4 OP)");

            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.TungstenRod, out OpsActionDef rod), "TungstenRod defined");
            TestRunner.Assert(rod.Cost < OpsEconomy.OpCap((byte)0), $"TungstenRod ({rod.Cost}) fits under base OpCap(0) ({OpsEconomy.OpCap((byte)0)})");
            TestRunner.Assert(rod.Cost < OpsEconomy.OpCap((byte)1), $"TungstenRod ({rod.Cost}) fits under Core L1 OpCap(1) ({OpsEconomy.OpCap((byte)1)})");

            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.DropPod, out OpsActionDef pod) && pod.Cost < OpsEconomy.OpCap((byte)0), "a pod fits under the base OpCap(0)");

            // EffectiveOpCost floors at 0.50x, caps at 3.0x, rounds to integer >= 1.
            TestRunner.AssertNear(0.50f, OpsEconomy.MinCostFactor, 1e-5f, "MinCostFactor == 0.50");
            TestRunner.AssertNear(3.0f, OpsEconomy.MaxCostFactor, 1e-5f, "MaxCostFactor == 3.0");
            TestRunner.AssertNear(10f, OpsEconomy.EffectiveOpCost(20f, 0.10f), 1e-5f, "0.10x floors to 0.50x (10 OP)");
            TestRunner.AssertNear(19f, OpsEconomy.EffectiveOpCost(38f, 0.75f, 0.50f), 1e-5f, "combined 0.375x floors to 0.50x (19 OP)");
            TestRunner.AssertNear(60f, OpsEconomy.EffectiveOpCost(20f, 5.0f), 1e-5f, "5.0x caps at 3.0x (60 OP)");
            TestRunner.AssertNear(36f, OpsEconomy.EffectiveOpCost(12f, 2.0f, 2.5f), 1e-5f, "combined 5.0x caps at 3.0x (36 OP)");
            TestRunner.AssertNear(1f, OpsEconomy.EffectiveOpCost(1f, 0.50f), 1e-5f, "tiny cost clamps >= 1 OP");
            TestRunner.AssertNear(1f, OpsEconomy.EffectiveOpCost(0f, 1f), 1e-5f, "zero base cost clamps >= 1 OP");
            TestRunner.AssertNear(1f, OpsEconomy.EffectiveOpCost(-5f, 1f), 1e-5f, "negative base cost clamps >= 1 OP");
            TestRunner.AssertNear(20f, OpsEconomy.EffectiveOpCost(20f, float.NaN), 1e-5f, "NaN factor falls back to 1.0x");

            // Early / mid / late pacing sanity checks.
            // Early: Rank 1 (4/m) + starter FOB (Core L1 4/m + Battery 1/m = 5/m) = 9 OP/m.
            var starterFob = new OpsDoctrineState(core: 1, fires: 1, space: 0, cyber: 0, sof: 0, built: 1);
            float earlyRate = OpsEconomy.TotalOpPerMin(1, OpsEconomy.FobOpPerMin(in starterFob));
            TestRunner.AssertNear(9f, earlyRate, 1e-5f, "early pacing: starter FOB + Rank 1 yields 9 OP/m");
            TestRunner.Assert(OpsEconomy.StartingOp >= expectedBase[WarOpsActionId.Barrage], "StartingOp affords an opening Barrage");

            // Mid: Rank 3 (9.5/m) + Core L2 (10/m) + 3 branches at L1/L2 + defenses -> ~25-35 OP/m.
            var midFob = new OpsDoctrineState(core: 2, fires: 2, space: 1, cyber: 2, sof: 0, built: 5, skill: 0, fortify: 1, security: 1);
            float midRate = OpsEconomy.TotalOpPerMin(3, OpsEconomy.FobOpPerMin(in midFob));
            TestRunner.AssertNear(28.5f, midRate, 1e-5f, "mid pacing: Core L2 + 5 slots + defenses + Rank 3 yields 28.5 OP/m");
            TestRunner.Assert(midRate > earlyRate * 2.5f, "mid-game OP income scales strongly over early game");

            // Late: Rank 5 (17/m) + maxed legal 7-slot FOB (Core L3 [20] + Fortify L3 [7.5] + Security L3 [7.5] + 2x L3 [15] + 1x L1 [1] = 51/m) = 68 OP/m.
            var maxFob = new OpsDoctrineState(core: 3, fires: 3, space: 3, cyber: 1, sof: 0, built: 7, skill: 0, fortify: 3, security: 3);
            float lateRate = OpsEconomy.TotalOpPerMin(5, OpsEconomy.FobOpPerMin(in maxFob));
            TestRunner.AssertNear(68f, lateRate, 1e-5f, "late pacing: maxed 7-slot FOB + Rank 5 yields 68 OP/m");
            TestRunner.Assert(rod.Cost / lateRate < 2.0f, "late pacing earns a TungstenRod in under 2 minutes");
        });

        TestRunner.Run("WarState cross-feature OP bindings: BindOpsPoints, BindContractCompleted, ResetForScene persistence & UnbindOps cleanup", () =>
        {
            try
            {
                WarState.ClearBindings();

                // Unbound behavior: TryGetOpsPoints returns false, NotifyContractCompleted is a safe no-op.
                TestRunner.Assert(!WarState.TryGetOpsPoints(1, 42UL, out WarOpsOpView emptyView), "unbound TryGetOpsPoints returns false");
                TestRunner.AssertNear(0f, emptyView.Balance, 1e-5f, "unbound view is default");
                WarState.NotifyContractCompleted(1, 42UL, WarContractKind.Sead);

                byte lastReaderSide = 0;
                ulong lastReaderPlayer = 0UL;
                WarState.BindOpsPoints((side, playerId) =>
                {
                    lastReaderSide = side;
                    lastReaderPlayer = playerId;
                    return new WarOpsOpView(balance: 62.5f, cap: 180f, rankPerMin: 9.5f, fobPerMin: 18f, totalPerMin: 27.5f, rank: 3, hasBase: true);
                });

                byte completedSide = 0;
                ulong completedPlayer = 0UL;
                WarContractKind completedKind = default;
                int completedCalls = 0;
                WarState.BindContractCompleted((side, playerId, kind) =>
                {
                    completedSide = side;
                    completedPlayer = playerId;
                    completedKind = kind;
                    completedCalls++;
                });

                // Side 0 is guarded and does not invoke callbacks.
                TestRunner.Assert(!WarState.TryGetOpsPoints(0, 42UL, out _), "side 0 returns false");
                TestRunner.AssertEqual((byte)0, lastReaderSide, "side 0 does not call reader");
                WarState.NotifyContractCompleted(0, 42UL, WarContractKind.VipStrike);
                TestRunner.AssertEqual(0, completedCalls, "side 0 does not call contract handler");

                // Valid side reads WarOpsOpView accurately and delivers contract completion.
                TestRunner.Assert(WarState.TryGetOpsPoints(2, 777UL, out WarOpsOpView view), "bound TryGetOpsPoints returns true");
                TestRunner.AssertEqual((byte)2, lastReaderSide, "reader received side");
                TestRunner.AssertEqual(777UL, lastReaderPlayer, "reader received playerId");
                TestRunner.AssertNear(62.5f, view.Balance, 1e-5f, "view.Balance");
                TestRunner.AssertNear(180f, view.Cap, 1e-5f, "view.Cap");
                TestRunner.AssertNear(9.5f, view.RankPerMin, 1e-5f, "view.RankPerMin");
                TestRunner.AssertNear(18f, view.FobPerMin, 1e-5f, "view.FobPerMin");
                TestRunner.AssertNear(27.5f, view.TotalPerMin, 1e-5f, "view.TotalPerMin");
                TestRunner.AssertEqual(3, view.Rank, "view.Rank");
                TestRunner.Assert(view.HasBase, "view.HasBase");

                WarState.NotifyContractCompleted(1, 9001UL, WarContractKind.VipStrike);
                TestRunner.AssertEqual(1, completedCalls, "contract callback fired once");
                TestRunner.AssertEqual((byte)1, completedSide, "contract callback side");
                TestRunner.AssertEqual(9001UL, completedPlayer, "contract callback playerId");
                TestRunner.AssertEqual(WarContractKind.VipStrike, completedKind, "contract callback kind");

                // Scene reset keeps module-level OP bindings alive.
                WarState.ResetForScene();
                TestRunner.Assert(WarState.TryGetOpsPoints(1, 1UL, out _), "ResetForScene preserves BindOpsPoints");
                WarState.NotifyContractCompleted(1, 1UL, WarContractKind.StrikeHq);
                TestRunner.AssertEqual(2, completedCalls, "ResetForScene preserves BindContractCompleted");

                // UnbindOps cleans both delegates cleanly.
                WarState.UnbindOps();
                TestRunner.Assert(!WarState.TryGetOpsPoints(1, 777UL, out _), "UnbindOps clears BindOpsPoints");
                WarState.NotifyContractCompleted(1, 9001UL, WarContractKind.Cas);
                TestRunner.AssertEqual(2, completedCalls, "UnbindOps clears BindContractCompleted");
            }
            finally
            {
                WarState.ClearBindings();
            }
        });

        TestRunner.Run("A kill pays OP by the victim's value, the pilot's share and OPS cover, up to a cap", () =>
        {
            float tank = OpsEconomy.KillOpReward(12.25f, 1f, false);
            TestRunner.AssertNear(7f, tank, 1e-4f, "a $12M tank");
            TestRunner.AssertNear(tank * 1.5f, OpsEconomy.KillOpReward(12.25f, 1f, true), 1e-4f, "half as much again under OPS");
            TestRunner.AssertNear(tank * 0.25f, OpsEconomy.KillOpReward(12.25f, 0.25f, false), 1e-4f, "a quarter of the damage, a quarter of the pay");
            TestRunner.AssertNear(tank, OpsEconomy.KillOpReward(12.25f, 3f, false), 1e-4f, "never more than the whole kill");
            TestRunner.AssertNear(OpsEconomy.MaxKillOp, OpsEconomy.KillOpReward(390f, 1f, false), 1e-4f, "a bomber stops at the cap");
            foreach (float bad in new[] { 0f, -5f, float.NaN, float.PositiveInfinity })
            {
                TestRunner.AssertNear(0f, OpsEconomy.KillOpReward(bad, 1f, true), 1e-6f, $"value {bad} pays nothing");
                TestRunner.AssertNear(0f, OpsEconomy.KillOpReward(10f, bad, true), 1e-6f, $"share {bad} pays nothing");
            }
            // The loop this is for: a good pass over a ground column buys the next barrage.
            OpsDefinitions.TryGetAction(WarOpsActionId.Barrage, out OpsActionDef barrage);
            float pass = 3f * OpsEconomy.KillOpReward(12f, 1f, false);
            TestRunner.Assert(pass >= barrage.Cost && pass < 2f * barrage.Cost, $"three tanks ({pass:0} OP) pay for one barrage ({barrage.Cost:0} OP), not two");
        });

        TestRunner.EndSuite();
    }
}
