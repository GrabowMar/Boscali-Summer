using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class NightjarDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("XF-72 Nightjar domain: skins, pack version, beacons");

        TestRunner.Run("the livery's name decides, then the side, else BDF", () =>
        {
            TestRunner.AssertEqual(NightjarSkinKind.Pala, NightjarSkins.Resolve("Boscali", "PALA"), "name before side");
            TestRunner.AssertEqual(NightjarSkinKind.Bdf, NightjarSkins.Resolve("Primeva", "BDF"), "name before side, other way");
            TestRunner.AssertEqual(NightjarSkinKind.Pala, NightjarSkins.Resolve("Primeva", null), "side alone");
            TestRunner.AssertEqual(NightjarSkinKind.Pala, NightjarSkins.Resolve("PALA", ""), "side by its short name");
            TestRunner.AssertEqual(NightjarSkinKind.Bdf, NightjarSkins.Resolve(null, null), "nothing known");
            TestRunner.AssertEqual(NightjarSkinKind.Bdf, NightjarSkins.Resolve("Boscali", "Midnight ceramic"), "name of an old save");
            TestRunner.AssertEqual(NightjarSkinKind.Pala, NightjarSkins.Resolve("Primeva", "Midnight ceramic"), "old save, other side");
        });

        TestRunner.Run("both liveries lead to a skin of their own and to sheets of their own", () =>
        {
            TestRunner.AssertEqual(2, NightjarSkins.LiveryNames.Length, "two skins, no more");
            TestRunner.AssertEqual(NightjarSkinKind.Bdf, NightjarSkins.Resolve(null, NightjarSkins.LiveryNames[0]), "BDF first");
            TestRunner.AssertEqual(NightjarSkinKind.Pala, NightjarSkins.Resolve(null, NightjarSkins.LiveryNames[1]), "PALA second");
            TestRunner.Assert(NightjarSkins.HullSheet(NightjarSkinKind.Bdf) != NightjarSkins.HullSheet(NightjarSkinKind.Pala), "hull sheets differ");
            TestRunner.Assert(NightjarSkins.FinSheet(NightjarSkinKind.Bdf) != NightjarSkins.FinSheet(NightjarSkinKind.Pala), "fin sheets differ");
        });

        TestRunner.Run("an older pack is refused in one line that names both formats", () =>
        {
            TestRunner.AssertEqual("", NightjarSkins.MeshProblem(BitConverter.ToUInt32(new[] { (byte)'N', (byte)'J', (byte)'R', (byte)'6' }, 0)), "NJR6 fits");
            string old = NightjarSkins.MeshProblem(0x35524A4E);
            TestRunner.Assert(old.Contains("NJR5") && old.Contains("NJR6") && !old.Contains("\n"), old);
            TestRunner.Assert(NightjarSkins.MeshProblem(0).Contains("????"), "junk is named as such");
        });

        TestRunner.Run("the beacons flash twice in 1.35 s and are dark most of the time", () =>
        {
            int lit = 0, edges = 0;
            bool last = NightjarSkins.BeaconLit(1349f / 1000f);
            for (int ms = 0; ms < 1350; ms++)
            {
                bool on = NightjarSkins.BeaconLit(ms / 1000f);
                if (on) lit++;
                if (on && !last) edges++;
                last = on;
            }
            TestRunner.AssertEqual(2, edges, "flashes");
            TestRunner.Assert(lit > 80 && lit < 140, $"lit {lit} ms");
        });
    }
}
