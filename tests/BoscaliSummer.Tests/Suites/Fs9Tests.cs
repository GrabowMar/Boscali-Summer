using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Fs9Tests
{
    // Loaded mass of the mounts, kg, from the game's encyclopedia.
    private static readonly Dictionary<string, float> MountKg = new()
    {
        [Fs9Domain.Gun] = 200f, [Fs9Domain.Missile] = 20f, [Fs9Domain.Rockets] = 127f, [Fs9Domain.Bomb] = 250f,
    };

    public static void Run()
    {
        TestRunner.BeginSuite("FS-9B Lawin");
        TestRunner.Run("Parts form one tree with the design mass and a stable balance", () =>
        {
            var at = new Dictionary<string, float>();
            float kg = 0f, moment = 0f, side = 0f, area = 0f, lift = 0f;
            foreach (Fs9Domain.PartSpec p in Fs9Domain.Parts)
            {
                TestRunner.Assert(p.Parent == null ? at.Count == 0 : at.ContainsKey(p.Parent), p.Name + " comes before its parent");
                at.Add(p.Name, p.Z);
                kg += p.Kg; moment += p.Kg * p.Z; side += p.Kg * p.X;
                if (Fs9Domain.Upright(p.Name)) continue;
                area += p.WingArea; lift += p.WingArea * p.Z;
            }
            TestRunner.AssertNear(Fs9Domain.EmptyKg, kg, .5f, "empty mass");
            TestRunner.AssertNear(0f, side / kg, 1e-4f, "sideways balance");
            TestRunner.AssertNear(.30f, moment / kg, .06f, "empty balance");
            TestRunner.AssertNear(-.04f, lift / area, .15f, "centre of lift");
            TestRunner.AssertNear(Fs9Domain.FuelKg, Fs9Domain.Tanks.Sum(t => t.kg), .5f, "fuel");
            foreach (float level in new[] { 0f, .5f, 1f })
            {
                float balance = (moment + level * Fs9Domain.Tanks.Sum(t => t.kg * at[t.part])) / (kg + level * Fs9Domain.FuelKg);
                TestRunner.Assert(balance > lift / area + .15f, $"tail-heavy with {level:P0} fuel: {balance:F2}");
            }
        });
        TestRunner.Run("Thrust and wave drag give the design speeds", () =>
        {
            // Highest Mach number at which full thrust still beats zero-lift drag plus the drag of holding the weight up.
            float Top(float height, float rho, float sound, Func<float, float, float> thrust)
            {
                float best = 0f;
                for (float mach = .5f; mach < 2.6f; mach += .01f)
                {
                    float q = .5f * rho * mach * mach * sound * sound, lift = 8500f * 9.81f / (q * Fs9Domain.WingArea);
                    float drag = q * (.02f * Fs9Domain.WingArea + Fs9Domain.WaveDragArea(mach) + .2f * lift * lift * Fs9Domain.WingArea);
                    if (thrust(mach, height) > drag) best = mach;
                }
                return best;
            }
            TestRunner.AssertNear(Fs9Domain.DryN, Fs9Domain.DryThrust(0f, 0f), 1f, "static dry thrust");
            TestRunner.AssertNear(Fs9Domain.ReheatN, Fs9Domain.FullThrust(0f, 0f), 1f, "static reheat thrust");
            TestRunner.AssertNear(2.06f, Top(11000f, .3639f, 295.1f, Fs9Domain.FullThrust), .15f, "top speed at 11 km");
            TestRunner.AssertNear(.98f, Top(11000f, .3639f, 295.1f, Fs9Domain.DryThrust), .06f, "top speed without reheat");
            TestRunner.AssertNear(1.07f, Top(0f, 1.225f, 340.3f, Fs9Domain.FullThrust), .1f, "top speed at sea level");
        });
        TestRunner.Run("Presets stay inside the weight limit and the store lists", () =>
        {
            foreach (Fs9Domain.Preset preset in Fs9Domain.Presets)
            {
                TestRunner.AssertEqual(Fs9Domain.StoreSets.Length, preset.Mounts.Length, preset.Name + " sets");
                float kg = Fs9Domain.EmptyKg + preset.Fuel * Fs9Domain.FuelKg;
                for (int i = 0; i < preset.Mounts.Length; i++)
                {
                    if (preset.Mounts[i] == null) continue;
                    TestRunner.Assert(Array.IndexOf(Fs9Domain.StoreSets[i].Mounts, preset.Mounts[i]) >= 0, preset.Name + " cannot carry " + preset.Mounts[i]);
                    kg += Fs9Domain.StoreSets[i].Anchors.Length * MountKg[preset.Mounts[i]];
                }
                TestRunner.Assert(kg <= Fs9Domain.MaxKg, $"{preset.Name} weighs {kg:F0} kg");
            }
        });
        TestRunner.Run("The brake chute only opens on the ground after a landing", () =>
        {
            TestRunner.Assert(!Fs9Domain.ChuteWanted(false, false, true, 0f, 60f), "opens on the take-off run");
            TestRunner.Assert(!Fs9Domain.ChuteWanted(false, true, true, 0f, 95f), "opens too fast");
            TestRunner.Assert(Fs9Domain.ChuteWanted(false, true, true, 0f, 75f), "stays shut after touchdown");
            TestRunner.Assert(!Fs9Domain.ChuteWanted(true, true, true, .6f, 60f), "holds back a go-around");
            TestRunner.Assert(!Fs9Domain.ChuteWanted(true, true, true, 0f, 10f), "is dragged along while taxiing");
        });
    }
}
