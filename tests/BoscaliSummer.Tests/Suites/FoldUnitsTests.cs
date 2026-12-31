using System.Collections.Generic;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FoldUnitsTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Fold units (rocks, pull, steps)");
        TestRunner.Run("Rocks come off with damage, each one once, none before the first hit", () =>
        {
            foreach (int rocks in new[] { 10, 13 })
            {
                TestRunner.Assert(FoldUnits.RocksLost(1f, rocks) == 0, "whole when unhurt");
                TestRunner.Assert(FoldUnits.RocksLost(0.9f, rocks) >= 1, "a hit tears one off");
                TestRunner.Assert(FoldUnits.RocksLost(0.1f, rocks) == rocks, "bare before death");
                var gone = new HashSet<int>();
                for (int i = 0; i < rocks; i++) gone.Add(FoldUnits.RockToLose(i, rocks, 12345));
                TestRunner.Assert(gone.Count == rocks, "every rock once");
            }
        });
        TestRunner.Run("The pull starts slowly and ends closed; feet step one at a time at a walk", () =>
        {
            TestRunner.Assert(FoldUnits.Pull(0f) == 0f && FoldUnits.Pull(FoldUnits.PullSeconds * 0.5f) < 0.2f && FoldUnits.Pull(9f) == 1f, "pull");
            TestRunner.Assert(!FoldUnits.MayStep(0.5f, 0f, 0) && FoldUnits.MayStep(4f, 5f, 0) && !FoldUnits.MayStep(4f, 5f, 1) && FoldUnits.MayStep(4f, 12f, 1), "steps");
        });
        TestRunner.EndSuite();
    }
}
