using System;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AresRedesignTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("ARES redesign domain");

        TestRunner.Run("Enums expose expected contract indices", () =>
        {
            TestRunner.AssertEqual(0, (int)AresFormation.Line, "Line");
            TestRunner.AssertEqual(1, (int)AresFormation.Wedge, "Wedge");
            TestRunner.AssertEqual(2, (int)AresFormation.Column, "Column");
            TestRunner.AssertEqual(3, (int)AresFormation.Vee, "Vee");
            TestRunner.AssertEqual(4, (int)AresFormation.Circle, "Circle");
            TestRunner.AssertEqual(0, (int)AresIconMode.All, "All");
            TestRunner.AssertEqual(1, (int)AresIconMode.Tactical, "Tactical");
            TestRunner.AssertEqual(2, (int)AresIconMode.Minimal, "Minimal");
            TestRunner.AssertEqual(0, (int)AresUnitSort.Side, "Side");
            TestRunner.AssertEqual(1, (int)AresUnitSort.Distance, "Distance");
            TestRunner.AssertEqual(2, (int)AresUnitSort.Name, "Name");
        });

        TestRunner.Run("Kits include new tactical presets and keep NAVAL GROUP last", () =>
        {
            string[] required = { "ARTILLERY BATTERY", "LOGISTICS CONVOY", "SHORAD SCREEN", "AMPHIBIOUS ASSAULT" };
            TestRunner.AssertEqual("NAVAL GROUP", AresMath.Kits[AresMath.Kits.Length - 1].Name, "last kit must stay NAVAL GROUP");
            for (int r = 0; r < required.Length; r++)
            {
                bool found = false;
                for (int i = 0; i < AresMath.Kits.Length - 1; i++)
                    if (AresMath.Kits[i].Name == required[r]) found = true;
                TestRunner.Assert(found, "missing kit before NAVAL GROUP: " + required[r]);
            }
            for (int i = 0; i < AresMath.Kits.Length; i++)
            {
                AresKit kit = AresMath.Kits[i];
                TestRunner.Assert(!string.IsNullOrWhiteSpace(kit.Name), "kit name " + i);
                TestRunner.Assert(!string.IsNullOrWhiteSpace(kit.Blurb), "kit blurb " + kit.Name);
                TestRunner.Assert(kit.Members != null && kit.Members.Length > 0, "kit members " + kit.Name);
                for (int m = 0; m < kit.Members.Length; m++)
                {
                    TestRunner.Assert(!string.IsNullOrWhiteSpace(kit.Members[m].Key), kit.Name + " key " + m);
                    TestRunner.Assert(!string.IsNullOrWhiteSpace(kit.Members[m].Keyword), kit.Name + " keyword " + m);
                }
            }
        });

        TestRunner.Run("All 5 formations produce valid non-overlapping slots and 4-arg matches Line", () =>
        {
            const float spacing = 100f;
            for (int count = 1; count <= 12; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    AresMath.Slot(i, count, spacing, out float r4, out float f4);
                    AresMath.Slot(i, count, spacing, AresFormation.Line, out float r5, out float f5);
                    TestRunner.AssertNear(r4, r5, 1e-4f, "4-arg line right");
                    TestRunner.AssertNear(f4, f5, 1e-4f, "4-arg line forward");
                }
            }

            foreach (AresFormation formation in Enum.GetValues(typeof(AresFormation)))
            {
                const int n = 6;
                float[] rx = new float[n];
                float[] fz = new float[n];
                for (int i = 0; i < n; i++)
                    AresMath.Slot(i, n, spacing, formation, out rx[i], out fz[i]);
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        float dx = rx[i] - rx[j];
                        float dz = fz[i] - fz[j];
                        TestRunner.Assert(dx * dx + dz * dz >= 1f, formation + " overlap " + i + "," + j);
                    }
                }
            }

            // Column: single file trailing behind leader.
            AresMath.Slot(0, 4, spacing, AresFormation.Column, out float cr0, out float cf0);
            AresMath.Slot(3, 4, spacing, AresFormation.Column, out float cr3, out float cf3);
            TestRunner.AssertNear(0f, cr0, 1e-4f, "col 0 right");
            TestRunner.AssertNear(0f, cf0, 1e-4f, "col 0 forward");
            TestRunner.AssertNear(0f, cr3, 1e-4f, "col 3 right");
            TestRunner.AssertNear(-300f, cf3, 1e-4f, "col 3 forward");

            // Wedge: leader at origin, flanks step left/right and back.
            AresMath.Slot(0, 5, spacing, AresFormation.Wedge, out float wr0, out float wf0);
            AresMath.Slot(1, 5, spacing, AresFormation.Wedge, out float wr1, out float wf1);
            AresMath.Slot(2, 5, spacing, AresFormation.Wedge, out float wr2, out float wf2);
            TestRunner.AssertNear(0f, wr0, 1e-4f, "wedge 0 right");
            TestRunner.AssertNear(0f, wf0, 1e-4f, "wedge 0 forward");
            TestRunner.Assert(wr1 < 0f && wf1 < 0f, "wedge left rear");
            TestRunner.Assert(wr2 > 0f && wf2 < 0f, "wedge right rear");

            // Vee: leader at origin, flanks step left/right and forward.
            AresMath.Slot(0, 5, spacing, AresFormation.Vee, out float vr0, out float vf0);
            AresMath.Slot(1, 5, spacing, AresFormation.Vee, out float vr1, out float vf1);
            AresMath.Slot(2, 5, spacing, AresFormation.Vee, out float vr2, out float vf2);
            TestRunner.AssertNear(0f, vr0, 1e-4f, "vee 0 right");
            TestRunner.AssertNear(0f, vf0, 1e-4f, "vee 0 forward");
            TestRunner.Assert(vr1 < 0f && vf1 > 0f, "vee left front");
            TestRunner.Assert(vr2 > 0f && vf2 > 0f, "vee right front");

            // Circle: all points equidistant from centre with chord == spacing.
            const int cn = 4;
            float rExpected = spacing / MathF.Sqrt(2f);
            for (int i = 0; i < cn; i++)
            {
                AresMath.Slot(i, cn, spacing, AresFormation.Circle, out float cx, out float cz);
                TestRunner.AssertNear(rExpected, MathF.Sqrt(cx * cx + cz * cz), 1e-3f, "circle radius " + i);
            }
            AresMath.Slot(0, cn, spacing, AresFormation.Circle, out float x0, out float z0);
            AresMath.Slot(1, cn, spacing, AresFormation.Circle, out float x1, out float z1);
            TestRunner.AssertNear(spacing, MathF.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)), 1e-3f, "circle chord");
            AresMath.Slot(0, 1, spacing, AresFormation.Circle, out float c1x, out float c1z);
            TestRunner.AssertNear(0f, c1x, 1e-4f, "circle single x");
            TestRunner.AssertNear(0f, c1z, 1e-4f, "circle single z");
        });

        TestRunner.Run("SpacingScale maps Tight, Std, Wide and fallback", () =>
        {
            TestRunner.AssertNear(0.6f, AresMath.SpacingScale(0), 1e-5f, "tight");
            TestRunner.AssertNear(1f, AresMath.SpacingScale(1), 1e-5f, "std");
            TestRunner.AssertNear(1.8f, AresMath.SpacingScale(2), 1e-5f, "wide");
            TestRunner.AssertNear(1f, AresMath.SpacingScale(-1), 1e-5f, "below");
            TestRunner.AssertNear(1f, AresMath.SpacingScale(9), 1e-5f, "above");
        });

        TestRunner.Run("TimePresets, WeatherPresets and NearestPreset", () =>
        {
            TestRunner.AssertEqual(4, AresMath.TimePresets.Length, "time count");
            TestRunner.AssertNear(6f, AresMath.TimePresets[0], 1e-4f, "dawn");
            TestRunner.AssertNear(12f, AresMath.TimePresets[1], 1e-4f, "noon");
            TestRunner.AssertNear(18.5f, AresMath.TimePresets[2], 1e-4f, "dusk");
            TestRunner.AssertNear(23f, AresMath.TimePresets[3], 1e-4f, "night");

            TestRunner.AssertEqual(4, AresMath.WeatherPresets.Length, "weather count");
            TestRunner.AssertNear(0f, AresMath.WeatherPresets[0], 1e-4f, "clear");
            TestRunner.AssertNear(0.35f, AresMath.WeatherPresets[1], 1e-4f, "scattered");
            TestRunner.AssertNear(0.68f, AresMath.WeatherPresets[2], 1e-4f, "overcast");
            TestRunner.AssertNear(1f, AresMath.WeatherPresets[3], 1e-4f, "storm");

            TestRunner.AssertEqual(0, AresMath.NearestPreset(5.5f, AresMath.TimePresets), "near dawn");
            TestRunner.AssertEqual(1, AresMath.NearestPreset(13f, AresMath.TimePresets), "near noon");
            TestRunner.AssertEqual(2, AresMath.NearestPreset(18.2f, AresMath.TimePresets), "near dusk");
            TestRunner.AssertEqual(3, AresMath.NearestPreset(23.8f, AresMath.TimePresets), "near night");
            TestRunner.AssertEqual(2, AresMath.NearestPreset(0.7f, AresMath.WeatherPresets), "near overcast");
            TestRunner.AssertEqual(0, AresMath.NearestPreset(float.NaN, AresMath.WeatherPresets), "NaN");
            TestRunner.AssertEqual(0, AresMath.NearestPreset(0.5f, Array.Empty<float>()), "empty");
            TestRunner.AssertEqual(0, AresMath.NearestPreset(0.5f, null), "null");
        });

        TestRunner.Run("CameraSpeed supports 2-arg, 3-arg multiplier and clamps", () =>
        {
            TestRunner.AssertNear(100f, AresMath.CameraSpeed(100f, false), 1e-4f, "2-arg normal");
            TestRunner.AssertNear(400f, AresMath.CameraSpeed(100f, true), 1e-4f, "2-arg fast");
            TestRunner.AssertNear(20f, AresMath.CameraSpeed(1f, false), 1e-4f, "min height");
            TestRunner.AssertNear(3000f, AresMath.CameraSpeed(9000f, false), 1e-4f, "max height");
            TestRunner.AssertNear(35f, AresMath.CameraSpeed(100f, false, 0.35f), 1e-4f, "slow mult");
            TestRunner.AssertNear(1000f, AresMath.CameraSpeed(100f, true, 2.5f), 1e-4f, "fast mult");
            TestRunner.AssertNear(100f, AresMath.CameraSpeed(100f, false, 0f), 1e-4f, "zero mult fallback");
            TestRunner.AssertNear(100f, AresMath.CameraSpeed(100f, false, -2f), 1e-4f, "neg mult fallback");
            TestRunner.AssertNear(100f, AresMath.CameraSpeed(100f, false, float.NaN), 1e-4f, "NaN mult fallback");
        });

        TestRunner.Run("CompassText wraps and formats headings with cardinals", () =>
        {
            TestRunner.AssertEqual("000° N", AresMath.CompassText(0f), "0");
            TestRunner.AssertEqual("045° NE", AresMath.CompassText(45f), "45");
            TestRunner.AssertEqual("090° E", AresMath.CompassText(90f), "90");
            TestRunner.AssertEqual("135° SE", AresMath.CompassText(135f), "135");
            TestRunner.AssertEqual("180° S", AresMath.CompassText(180f), "180");
            TestRunner.AssertEqual("225° SW", AresMath.CompassText(225f), "225");
            TestRunner.AssertEqual("270° W", AresMath.CompassText(270f), "270");
            TestRunner.AssertEqual("315° NW", AresMath.CompassText(315f), "315");
            TestRunner.AssertEqual("000° N", AresMath.CompassText(359.6f), "wrap 360");
            TestRunner.AssertEqual("270° W", AresMath.CompassText(-90f), "negative");
            TestRunner.AssertEqual("000° N", AresMath.CompassText(float.NaN), "NaN");
        });

        TestRunner.Run("AresRoute cycling wraps, preserves single-leg behavior and resets on replace", () =>
        {
            var route = new AresRoute<string>();
            route.Add("A", queue: false, loop: true);
            TestRunner.Assert(!route.Cycles, "single leg does not cycle");
            TestRunner.Assert(!route.Advance(), "single leg ends");
            TestRunner.Assert(route.Done, "single leg done");

            route.Add("B", queue: true, loop: false);
            TestRunner.Assert(!route.Done, "queueing revives finished route");
            TestRunner.AssertEqual("B", route.Current, "starts on appended leg");
            TestRunner.Assert(route.Cycles, "two legs with loop cycle");
            TestRunner.Assert(route.Advance(), "wraps B -> A");
            TestRunner.AssertEqual("A", route.Current, "back at A");
            TestRunner.Assert(route.Advance(), "advances A -> B");
            TestRunner.AssertEqual("B", route.Current, "at B");

            route.Add("C", queue: false, loop: false);
            TestRunner.Assert(!route.Cycles, "replace clears cycle");
            TestRunner.AssertEqual(1, route.Count, "replace clears old legs");
            TestRunner.AssertEqual("C", route.Current, "current is C");
            TestRunner.Assert(!route.Advance(), "non-cycling ends");
        });
    }
}
