using System;
using System.Linq;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CitadelTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Citadel");
        TestRunner.Run("Her hull parts make up the whole ship, balance and hang together", () =>
        {
            var parts = CitadelLayout.Parts;
            TestRunner.Assert(Math.Abs(parts.Sum(p => p.Share) - 1f) < 1e-4f, "the shares do not add up");
            TestRunner.Assert(Math.Abs(parts.Sum(p => p.Share * p.Z) - CitadelLayout.CentreOfMassZ) < 0.1f, "she would float nose up or down");
            for (int i = 0; i < parts.Length; i++)
            {
                TestRunner.Assert(i == 0 ? parts[i].On.Length == 0 : parts.Take(i).Any(p => p.Name == parts[i].On), parts[i].Name + " is placed before what it hangs on");
                foreach (string beside in parts[i].Beside.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    TestRunner.Assert(parts.Single(p => p.Name == beside).Beside.Split(' ').Contains(parts[i].Name), parts[i].Name + " and " + beside);
            }
            foreach (var mount in CitadelLayout.Mounts) TestRunner.Assert(parts.Any(p => p.Name == mount.On), mount.Name + " stands on nothing");
        });
        TestRunner.Run("Every cell is used once and stays inside its block", () =>
        {
            var air = CitadelLayout.Cells(0, CitadelLayout.AirDefencePairs).ToArray();
            var cruise = CitadelLayout.Cells(CitadelLayout.AirDefencePairs, CitadelLayout.Pairs).ToArray();
            TestRunner.AssertEqual(CitadelLayout.AirDefencePairs * CitadelLayout.CellsInPair, air.Length);
            TestRunner.AssertEqual(CitadelLayout.Pairs * CitadelLayout.CellsInPair, air.Concat(cruise).Distinct().Count());
            foreach (var cell in air.Concat(cruise))
                TestRunner.Assert(Math.Abs(cell.X) > 1.4f && Math.Abs(cell.X) < 8.1f && cell.Z < 38.2f && cell.Z > -30.3f, "a cell at " + cell);
        });
    }
}
