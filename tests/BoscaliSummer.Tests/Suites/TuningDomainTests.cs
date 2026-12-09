using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TuningDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("13. Aircraft tuning parts (TuningCatalog, TuningRules)");

        TestRunner.Run("Catalog parts are well formed and safe to persist", () =>
        {
            var seen = new HashSet<string>();
            foreach (TuningPart p in TuningCatalog.Parts)
            {
                TestRunner.Assert(seen.Add(p.Id), $"duplicate part id {p.Id}");
                TestRunner.Assert(p.Id.IndexOfAny(new[] { '=', ';', '+' }) < 0, $"{p.Id} breaks the setup format");
                TestRunner.Assert(p.Cost >= 1 && p.Cost <= TuningCatalog.Budget, $"{p.Id} cost {p.Cost}");
                TestRunner.AssertEqual(p.Channels.Length, p.Factors.Length, $"{p.Id} channels/factors");
                foreach (float f in p.Factors) TestRunner.Assert(f > 0f && f != 1f, $"{p.Id} factor {f}");
                TestRunner.Assert(TuningCatalog.Find(p.Id) == p, $"Find({p.Id})");
            }
            TestRunner.Assert(TuningCatalog.Find("XXX") == null && TuningCatalog.Find(null) == null, "unknown id found");
        });

        TestRunner.Run("Sanitize drops unknown, repeated and over-budget parts, keeping order", () =>
        {
            // GLM 2 + HPT 3 = 5; RHI would make 7; LFS fits at 6; CFC would make 8.
            List<string> kept = TuningRules.Sanitize(new[] { " GLM", "XXX", "HPT", "GLM", "RHI", null, "LFS", "CFC" });
            TestRunner.AssertEqual("GLM+HPT+LFS", string.Join("+", kept), "kept");
            TestRunner.AssertEqual(6, TuningRules.Cost(kept), "cost");
            TestRunner.AssertEqual(0, TuningRules.Sanitize(null).Count, "null");
        });

        TestRunner.Run("CanEquip respects the budget and lets fitted parts be removed", () =>
        {
            var ids = new List<string> { "HPT", "RHI" }; // 5 of 6 points
            TestRunner.Assert(TuningRules.CanEquip(ids, "LFS"), "LFS fits the last point");
            TestRunner.Assert(!TuningRules.CanEquip(ids, "GLM"), "GLM would overspend");
            TestRunner.Assert(TuningRules.CanEquip(ids, "HPT"), "fitted part stays toggleable");
            TestRunner.Assert(!TuningRules.CanEquip(ids, "XXX"), "unknown part");
            TestRunner.Assert(TuningRules.CanEquip(null, "HPT"), "empty setup");
            TestRunner.Assert(TuningRules.Contains(ids, "RHI") && !TuningRules.Contains(ids, "rhi"), "Contains is ordinal");
        });

        TestRunner.Run("Multipliers stack per channel and default to stock", () =>
        {
            var ids = new List<string> { "HPT", "LFS" };
            TestRunner.AssertNear(1.08f * 0.97f, TuningRules.Multiplier(ids, TuningChannel.Thrust), 1e-5f, "thrust");
            TestRunner.AssertNear(1.12f * 0.85f, TuningRules.Multiplier(ids, TuningChannel.FuelBurn), 1e-5f, "burn");
            TestRunner.AssertNear(1f, TuningRules.Multiplier(ids, TuningChannel.GLimit), 0f, "untouched channel");
            TestRunner.AssertNear(1f, TuningRules.Multiplier(null, TuningChannel.Thrust), 0f, "no parts");
        });

        TestRunner.Run("Setups round-trip through the config string and reject bad entries", () =>
        {
            Dictionary<string, List<string>> map =
                TuningRules.Parse("f18=HPT+GLM; cricket = CFC;bad;=HPT;junk=XXX;heavy=HPT+RHI+GLM");
            TestRunner.AssertEqual(3, map.Count, "entries");
            TestRunner.AssertEqual("CFC", string.Join("+", map["cricket"]), "trimmed key");
            TestRunner.AssertEqual("HPT+RHI", string.Join("+", map["heavy"]), "over budget trimmed");
            string text = TuningRules.Format(map);
            TestRunner.AssertEqual("cricket=CFC;f18=HPT+GLM;heavy=HPT+RHI", text, "format");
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
        });

        TestRunner.EndSuite();
    }
}
