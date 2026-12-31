using System;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class SkySystemTests
{
    private static Vector3 Pole(float latitude) =>
        new Vector3(0f, Mathf.Sin(latitude * Mathf.Deg2Rad), Mathf.Cos(latitude * Mathf.Deg2Rad));

    private static void Same(Vector3 want, Vector3 got, string what) =>
        TestRunner.Assert((want - got).magnitude < 0.002f, $"{what}: {got.x:F4}, {got.y:F4}, {got.z:F4}");

    public static void Run()
    {
        TestRunner.BeginSuite("Savra's sky: ring, moon, second sun and yard");

        // The numbers come from the kit's tools/sky/preview.py, whose pictures the look was judged by.
        TestRunner.Run("Places match the preview tool", () =>
        {
            SkySystem s = SkySystem.At(Pole(45f), 18.5f, 18.5f, null);
            Same(new Vector3(0.5426f, 0.7399f, -0.3977f), s.Amber, "45 north, amber");
            Same(new Vector3(0.7837f, 0.3590f, -0.5069f), s.Vela, "45 north, moon");
            Same(new Vector3(0.0824f, 0.7487f, 0.6577f), s.VelaUp, "45 north, moon up");
            Same(new Vector3(0.5041f, 0.3239f, -0.8006f), s.Yard, "45 north, yard");
            Same(new Vector3(-0.1726f, 0.9461f, 0.2741f), s.YardUp, "45 north, yard up");
            s = SkySystem.At(Pole(8f), 7f, 8f, null);
            Same(new Vector3(-0.7323f, 0.6640f, 0.1510f), s.Amber, "8 north, amber");
            Same(new Vector3(-0.9169f, 0.3977f, 0.0330f), s.Vela, "8 north, moon");
            Same(new Vector3(-0.6050f, 0.7735f, -0.1891f), s.Yard, "8 north, yard");
            s = SkySystem.At(Pole(-24f), 23f, 1f, null);
            Same(new Vector3(0.0677f, 0.9826f, 0.1727f), s.Amber, "24 south, amber");
            Same(new Vector3(0.3730f, 0.8054f, 0.4607f), s.Vela, "24 south, moon");
            Same(new Vector3(0.5718f, 0.6326f, 0.5224f), s.Yard, "24 south, yard");
        });

        TestRunner.Run("Every map has moon, second sun and yard above the horizon for the first hour, whenever the flight starts", () =>
        {
            foreach (float latitude in new[] { 72f, 46f, 24f, 15f, 8f, 0f, -24f, -46f })
                for (float start = 0f; start < 24f; start += 0.5f)
                    for (float on = 0f; on <= 1f; on += 0.5f)
                    {
                        SkySystem s = SkySystem.At(Pole(latitude), start, (start + on) % 24f, null);
                        string at = $" at {latitude} from {start}, {on} h on";
                        TestRunner.Assert(s.Vela.y > 0.08f, "moon" + at + ": " + s.Vela.y);
                        TestRunner.Assert(s.Amber.y > 0.15f, "second sun" + at + ": " + s.Amber.y);
                        TestRunner.Assert(s.Yard.y > 0.25f, "yard" + at + ": " + s.Yard.y);
                        TestRunner.Assert(Vector3.Angle(s.Vela, s.Yard) > SkySystem.VelaRadius + SkySystem.YardRadius, "moon behind the yard" + at);
                        TestRunner.Assert(Vector3.Angle(s.Vela, s.Amber) > 4f, "moon over the second sun" + at);
                        TestRunner.AssertNear(0f, Vector3.Dot(s.VelaUp, s.Vela), 1e-3f, "moon's up" + at);
                        TestRunner.AssertNear(1f, s.YardUp.magnitude, 1e-3f, "yard's up" + at);
                    }
        });

        TestRunner.Run("By day the moon keeps away from the sun", () =>
        {
            for (float start = 6f; start <= 18f; start += 0.5f)
            {
                float sun = (start - 12f) * 15f * Mathf.Deg2Rad;
                Vector3 toSun = new Vector3(-Mathf.Sin(sun), Mathf.Cos(sun) * Mathf.Cos(0.6f), -Mathf.Cos(sun) * Mathf.Sin(0.6f));
                float apart = Vector3.Angle(toSun, SkySystem.At(Pole(0.6f * Mathf.Rad2Deg), start, start, null).Vela);
                TestRunner.Assert(apart > 55f, $"from {start}: {apart}");
            }
        });

        TestRunner.Run("A moon that the mission sets stays where the game has it, and the second sun makes room", () =>
        {
            var moon = new Vector3(0.5426f, 0.7399f, -0.3977f);
            SkySystem s = SkySystem.At(Pole(45f), 18.5f, 18.5f, moon);
            Same(moon, s.Vela, "moon");
            TestRunner.Assert(Vector3.Angle(s.Amber, moon) > 10f, "second sun behind the moon");
        });

        TestRunner.Run("A pole straight up still gives a sky", () =>
        {
            SkySystem s = SkySystem.At(Vector3.up, 12f, 12f, null);
            TestRunner.AssertNear(1f, s.Yard.magnitude, 1e-3f, "yard");
            TestRunner.Assert(!float.IsNaN(s.Vela.x + s.VelaUp.x + s.YardUp.x + s.Amber.x), "no holes");
        });

        TestRunner.Run("The two skies above the air match the preview tool and what the maps are built for", () =>
        {
            SkySystem s = SkySystem.Above(SkySystem.AtCrown, 15f);
            Same(new Vector3(0f, 0f, 6.61f), s.Eye, "crown, Savra due south and level");
            Same(new Vector3(0.6490f, 0.2907f, 0.7031f), s.Sun, "crown, 15 h, sun");
            Same(new Vector3(0.2425f, 0.0296f, -0.9697f), s.Yard, "crown, yard");
            Same(new Vector3(0.0299f, 0.9988f, 0.0380f), s.YardUp, "crown, yard up");
            Same(new Vector3(0.4067f, 0.1429f, -0.9023f), s.East, "crown, longitude 0");
            Same(new Vector3(0f, 0.5358f, -0.8443f), SkySystem.Above(SkySystem.AtCrown, 0f).Sun, "crown, 0 h, sun over Savra");
            for (float hour = 0f; hour < 24f; hour += 1f)
                TestRunner.Assert(SkySystem.Above(SkySystem.AtCrown, hour).Sun.y > 0.2f, "crown, sun always over the decks");
            s = SkySystem.Above(SkySystem.OnVela, 9f);
            Same(new Vector3(-0.3621f, -1.4884f, -5.1782f), s.Eye, "moon, Savra over bearing 4, 16 up");
            Same(new Vector3(-0.9695f, 0.1564f, 0.1885f), s.Sun, "moon, sun");
            Same(new Vector3(0.2967f, -0.9499f, 0.0982f), s.Pole, "moon, Savra upside down");
            Same(new Vector3(-0.6544f, -0.1274f, 0.7453f), s.East, "moon, 9 h, longitude 0");
            Same(s.Sun, SkySystem.Above(SkySystem.OnVela, 21f).Sun, "moon, the sun stands still");
            TestRunner.Assert(s.Globe && s.VelaSize == 0f && s.YardSize == 0f && !SkySystem.At(Pole(45f), 12f, 12f, null).Globe, "what is in which sky");
        });

        TestRunner.Run("The air's light grows without a jump as the sun sinks, and lasts longer for a high camera", () =>
        {
            float before = SkyLight.Sun(60f, 0f);
            for (float up = 59.9f; up > -40f; up -= 0.1f)
            {
                float now = SkyLight.Sun(up, 0f);
                TestRunner.Assert(now >= before && now < before * 1.08f, $"sun {up:F1}: {before} to {now}");
                TestRunner.Assert(SkyLight.Sun(up, 26000f) <= now * 1.601f, $"sun {up:F1}: the eye opens later at 26 km");
                before = now;
            }
            TestRunner.Assert(Mathf.Abs(SkyLight.Dip(26000f) - 5.17f) < 0.02f && SkyLight.Dip(0f) == 0f, "dip of the horizon");
            TestRunner.Assert(SkyLight.Night(45f) == 0f && SkyLight.Night(-30f) == 1f, "night is 0 by day and 1 at midnight");
            TestRunner.Assert(SkyLight.Apparent(9000f) == 9000f && Mathf.Abs(SkyLight.Apparent(26000f) - 65000f) < 1f, "the planet looks smaller only from high up");
        });

        TestRunner.Run("Every map lies on the globe where the lore has it", () =>
        {
            Same(new Vector3(-0.6185f, 0.5370f, 0.5736f), SavraPlace.Of("heartland").Up, "Heartland, 35 N 139 E");
            Same(new Vector3(0f, 0f, 0f) + SavraPlace.Of("heartland").Up, SavraPlace.Of("someone's map").Up, "a map the lore does not know");
            foreach (string id in new[] { "heartland", "ignus", "marisol", "ashkara", "hollin", "hvitsund", "kaizen", "tassara", "suhul", "kairun", "clausenine" })
            {
                SavraPlace at = SavraPlace.Of(id);
                TestRunner.Assert(at.Shrink == 1f == (at.OpenSea == 0f) && at.OpenSea / at.Shrink < 100f, id + ": open sea only round maps that end in it");
                TestRunner.Assert(at.Alone(true).Shrink > 1f && at.Alone(false).OpenSea > 1e5f, id + ": without its picture");
            }
        });

        TestRunner.Run("Fog for the real air hides the ground as the air itself does, less per metre from higher up", () =>
        {
            float before = SkyLight.Density(100f, 1f);
            for (float height = 200f; height <= 50000f; height += 100f)
            {
                float now = SkyLight.Density(height, 1f);
                TestRunner.Assert(now < before && now * height > before * (height - 100f), $"{height} m: {now}");
                before = now;
            }
            // Straight down from space a tenth of the green light is lost in clean air (0.112 + 0.0053 in the exponent).
            TestRunner.AssertNear(0.117f, SkyLight.Density(100000f, 1f) * 100000f, 0.001f, "whole depth of the air");
            TestRunner.Assert(SkyLight.Density(500f, 5.8f) > 2f * SkyLight.Density(500f, 0.8f), "mist is thicker");
        });

        TestRunner.EndSuite();
    }
}
