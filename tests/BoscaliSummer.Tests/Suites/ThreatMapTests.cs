using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Tests.Suites;

/// <summary>The picture of known ground strength on the war map, and the outline of the ground SAMs cover.</summary>
internal static class ThreatMapTests
{
    private const float WorldM = 40000f;
    private const int Pixels = 200; // 200 m each

    public static void Run()
    {
        TestRunner.BeginSuite("Threat map and SAM outline");

        TestRunner.Run("the enemy is warm with rings around it, laid over what is there, and the rest stays as it was", () =>
        {
            foreach (bool satellite in new[] { false, true })
            {
                var map = new ThreatMap();
                map.Add(-10000f, 0f, 20f);
                var picture = new Color32[Pixels * Pixels];
                map.Paint(picture, Pixels, Pixels, WorldM, WorldM, 0.5f, satellite);
                Color32 At(float x, float z) => picture[(int)((z / WorldM + 0.5f) * Pixels) * Pixels + (int)((x / WorldM + 0.5f) * Pixels)];

                Color32 enemy = At(-10000f, 0f);
                TestRunner.Assert(enemy.a > 0 && enemy.r > enemy.b + 60, "red where the enemy stands");
                TestRunner.AssertEqual(0, At(10000f, 0f).a, "nothing on the other side");
                TestRunner.AssertEqual(0, At(-10000f, ThreatMap.ReachM + 300f).a, "nothing out of reach");
                TestRunner.Assert(Peaks(At, -10000f, 0f) >= 3, "a ring where each band of enemy strength begins");

                var blue = new Color32(40, 150, 255, 80);
                Array.Fill(picture, blue);
                map.Paint(picture, Pixels, Pixels, WorldM, WorldM, 0.5f, satellite);
                TestRunner.Assert(At(10000f, 0f).a == 80 && At(10000f, 0f).b == 255, "what is there stays");
                TestRunner.Assert(At(-10000f, 0f).a > enemy.a && At(-10000f, 0f).b > enemy.b, "and shines through the red");
            }
        });

        TestRunner.Run("the picture changes with who stands where, not with the order they are listed in", () =>
        {
            ulong Of(params (float X, float Z, float Power)[] marks)
            {
                var map = new ThreatMap();
                foreach ((float x, float z, float power) in marks) map.Add(x, z, power);
                return map.Hash;
            }
            ulong all = Of((0f, 0f, 1.2f), (3000f, 0f, 2.4f));
            TestRunner.AssertEqual(all, Of((3000f, 0f, 2.4f), (0f, 0f, 1.2f)), "order");
            TestRunner.AssertEqual(all, Of((90f, -90f, 1.2f), (3000f, 0f, 2.4f)), "a few metres do not count");
            TestRunner.Assert(all != Of((2000f, 0f, 1.2f), (3000f, 0f, 2.4f)), "a move does");
            TestRunner.Assert(all != Of((0f, 0f, 0.6f), (3000f, 0f, 2.4f)), "and so does the strength");
            TestRunner.AssertEqual(0UL, Of((float.NaN, 0f, 1f), (0f, 0f, 0f), (0f, 0f, float.NaN)), "nonsense is left out");
        });

        TestRunner.Run("a sighting counts in full for two minutes and is forgotten after ten, a building stays", () =>
        {
            TestRunner.AssertEqual(1f, ThreatMap.Memory(false, 119f), "just seen");
            TestRunner.AssertNear(0.5f, ThreatMap.Memory(false, 360f), 1e-3f, "six minutes ago");
            TestRunner.AssertEqual(0f, ThreatMap.Memory(false, 601f), "long gone");
            TestRunner.AssertEqual(1f, ThreatMap.Memory(true, 5000f), "it cannot drive away");
        });

        TestRunner.Run("the outline is the edge of the ground the SAMs cover together", () =>
        {
            TestRunner.AssertEqual("0:360", Outline(Sam(0f, 0f, 10000f)), "one site, one circle");
            TestRunner.AssertEqual("0:360 1:360", Outline(Sam(0f, 0f, 10000f), Sam(30000f, 0f, 10000f)), "two apart");
            // Two equal circles, one radius apart: each hides 120 degrees of the other.
            TestRunner.AssertEqual("0:240 1:240", Outline(Sam(0f, 0f, 10000f), Sam(10000f, 0f, 10000f)), "two that cross");
            TestRunner.AssertEqual("0:360", Outline(Sam(0f, 0f, 20000f), Sam(3000f, 0f, 10000f)), "one within the other");
            TestRunner.AssertEqual("0:360", Outline(Sam(0f, 0f, 10000f), Sam(0f, 0f, 10000f)), "two launchers at one site");
            TestRunner.AssertEqual("0:360", Outline(Sam(0f, 0f, 10000f), Sam(10000f, 0f, 10000f, AirDefenceKind.IrSam)), "another kind has its own outline");
            TestRunner.AssertEqual(string.Empty, Outline(Sam(0f, 0f, 0f), Sam(0f, 0f, float.NaN)), "a site without a reach");
        });

        TestRunner.EndSuite();
    }

    /// <summary>How many rings a line from here to the south crosses.</summary>
    private static int Peaks(Func<float, float, Color32> at, float x, float z)
    {
        int peaks = 0;
        for (float d = 400f; d < ThreatMap.ReachM; d += 200f)
        {
            int here = at(x, z - d).a, around = Math.Max(at(x, z - d + 400f).a, at(x, z - d - 400f).a);
            if (here > around + 8) peaks++;
        }
        return peaks;
    }

    private static AirDefenceRing Sam(float x, float z, float range, AirDefenceKind kind = AirDefenceKind.RadarSam) =>
        new(x, z, range, 0f, 20000f, kind, kind == AirDefenceKind.RadarSam, true, RingSource.Tracked, true, 0f, false, 1, 1, 1);

    /// <summary>The radar SAMs' share of the outline, in degrees for each ring that has one.</summary>
    private static string Outline(params AirDefenceRing[] rings)
    {
        var arcs = new List<RingArc>();
        RingGeometry.Outline(rings, rings.Length, ThreatPictureLimits.RadarConeMask, arcs);
        var degrees = new SortedDictionary<int, float>();
        foreach (RingArc arc in arcs)
            degrees[arc.Ring] = degrees.GetValueOrDefault(arc.Ring) + (arc.To - arc.From) * 180f / MathF.PI;
        var text = new List<string>();
        foreach (KeyValuePair<int, float> ring in degrees) text.Add(ring.Key + ":" + (int)MathF.Round(ring.Value));
        return string.Join(" ", text);
    }
}
