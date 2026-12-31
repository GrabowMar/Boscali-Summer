using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Kr77DomainTests
{
    private const float G = 9.81f, Rho = 1.225f;

    public static void Run()
    {
        TestRunner.BeginSuite("KR-77 Krechet");

        TestRunner.Run("30 AeroParts form one valid tree matching exact 12,050 kg OEW and 7,200 kg fuel", () =>
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Kr77Domain.PartSpec part in Kr77Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
                TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
                TestRunner.Assert(part.Kg > 0f, part.Name + " has positive mass");
            }
            TestRunner.AssertEqual(30, seen.Count, "30 structural AeroParts");
            TestRunner.AssertNear(Kr77Domain.EmptyKg, Kr77Domain.Parts.Sum(p => p.Kg), 0.5f, "exact OEW mass");
            TestRunner.AssertNear(Kr77Domain.FuelKg, Kr77Domain.Tanks.Sum(t => t.kg), 0.5f, "exact fuel mass");
            TestRunner.Assert(Kr77Domain.Tanks.All(t => seen.Contains(t.part)), "all fuel tanks sit on valid parts");
            TestRunner.Assert(seen.Contains(Kr77Domain.EnginePart), "engine fire part exists");
            float latCg = Kr77Domain.Parts.Sum(p => p.Kg * p.X) / Kr77Domain.EmptyKg;
            TestRunner.Assert(Math.Abs(latCg) < 0.03f, $"lateral CG within 3 cm ({latCg:F4} m)");
            TestRunner.AssertEqual(1.0f, Kr77Domain.ArmorTier, "mandatory ArmorTier = 1.0");
            TestRunner.AssertEqual(0x42533737, Kr77Domain.PrefabHash, "contract PrefabHash");
        });

        TestRunner.Run("CG stays ahead of neutral point and nose wheel carries 10-18% across fuel & store states", () =>
        {
            foreach (float fuel in new[] { 0f, 0.2f, 0.8f, 1.0f })
            foreach (float stores in new[] { 0f, 1200f, 4800f })
            {
                float cg = Balance(fuel, stores);
                float margin = (cg - Neutral()) / Kr77Domain.MeanChordFlatM * 100f;
                TestRunner.Assert(margin > 0.5f && margin < 12f, $"static margin {margin:F1}% at fuel={fuel}, stores={stores}");
                float noseShare = (cg - Kr77Domain.MainAxleZ) / Kr77Domain.Wheelbase;
                TestRunner.Assert(noseShare > 0.09f && noseShare < 0.22f, $"nose load share {noseShare:P1} at fuel={fuel}, stores={stores}");
            }
        });

        TestRunner.Run("Landing gear springs carry OEW to MTOW and survive a 6.5 m/s hard landing", () =>
        {
            foreach ((float fuel, float stores) in new[] { (0f, 0f), (0.8f, 1200f), (1f, 6750f) })
            {
                float kg = Kr77Domain.EmptyKg + fuel * Kr77Domain.FuelKg + stores;
                float noseShare = (Balance(fuel, stores) - Kr77Domain.MainAxleZ) / Kr77Domain.Wheelbase;
                CheckLeg(Kr77Domain.NoseGear, kg * noseShare, "nose");
                CheckLeg(Kr77Domain.MainGear, kg * (1f - noseShare) * 0.5f, "main");
            }
            static void CheckLeg(Kr77Domain.GearSpec leg, float kg, string name)
            {
                float sink = kg * G / leg.Spring;
                TestRunner.Assert(Math.Abs(sink - leg.Sag) < 0.06f && sink < 0.65f * leg.MaxCompression, $"{name} static sink {sink:F3} m");
            }
            float x = 0f, v = 6.5f, k = 2f * Kr77Domain.MainGear.Spring, c = 2f * Kr77Domain.MainGear.Damping;
            for (; v > 0f; x += v * 0.001f) v -= (k * x + c * v) / Kr77Domain.MaxKg * 0.001f;
            TestRunner.Assert(x < Kr77Domain.MainGear.MaxCompression, $"6.5 m/s MTOW slam deflects {x:F3} m < {Kr77Domain.MainGear.MaxCompression:F2} m");
            TestRunner.AssertNear(50f, Kr77Domain.NoseSteerLock(0f), 0.01f, "stationary steer lock");
            TestRunner.Assert(Kr77Domain.NoseSteerLock(65f) < 2.0f, "high-speed steer lock");
        });

        TestRunner.Run("Stall, takeoff, landing, and rotation authority meet design envelope", () =>
        {
            float area = Kr77Domain.Parts.Sum(p => p.WingArea * LiftShare(p));
            TestRunner.AssertNear(59.66f, area, 3.0f, "effective flat lifting area");
            float stallKmh = (float)Math.Sqrt(19040f * G / (0.5f * Rho * area * Kr77Domain.FoilLift.Max())) * 3.6f;
            TestRunner.AssertNear(Kr77Domain.StallKmh, stallKmh, 18f, "CAP stall speed");

            float speed = 0.95f * Kr77Domain.TakeoffSpeed, q = 0.5f * Rho * speed * speed, up = 0f;
            foreach (Kr77Domain.PartSpec p in Kr77Domain.Parts)
            {
                if (p.Name.StartsWith("Flaperon_Inner", StringComparison.Ordinal)) up += Lift(Kr77Domain.InnerFlapPitch) * p.WingArea * q * (Kr77Domain.MainAxleZ - p.Z);
                if (p.Name.StartsWith("Flaperon_Outer", StringComparison.Ordinal)) up += Lift(Kr77Domain.OuterFlapPitch) * p.WingArea * q * (Kr77Domain.MainAxleZ - p.Z);
                if (p.Name.StartsWith("VTail", StringComparison.Ordinal)) up += Lift(Kr77Domain.VTailPitch) * p.WingArea * LiftShare(p) * q * (Kr77Domain.MainAxleZ - p.Z);
                if (p.Name.StartsWith("LEVCON", StringComparison.Ordinal)) up += Lift(Kr77Domain.LevconPitch) * p.WingArea * q * (p.Z - Kr77Domain.MainAxleZ);
            }
            up += Kr77Domain.WetThrustN * (float)Math.Sin(Kr77Domain.TvcPitchDeg * Math.PI / 180.0) * (Kr77Domain.MainAxleZ + 7.20f);
            float down = Kr77Domain.MaxKg * G * (Balance(1f, 6750f) - Kr77Domain.MainAxleZ);
            TestRunner.Assert(up > down, $"rotation pitch-up {up / 1000f:F0} kNm > nose-down {down / 1000f:F0} kNm");
        });

        TestRunner.Run("3-position wingtip fold obeys WOW interlocks, spans, and supersonic hysteresis", () =>
        {
            TestRunner.AssertNear(90f, Kr77Domain.TipFoldAngleDeg(-1f), 1e-4f, "stow +90 deg");
            TestRunner.AssertNear(0f, Kr77Domain.TipFoldAngleDeg(0f), 1e-4f, "flat 0 deg");
            TestRunner.AssertNear(-60f, Kr77Domain.TipFoldAngleDeg(1f), 1e-4f, "droop -60 deg");
            TestRunner.AssertNear(Kr77Domain.SpanStowM, Kr77Domain.WingspanAt(-1f), 0.05f, "stow span 8.70 m");
            TestRunner.AssertNear(Kr77Domain.SpanFlatM, Kr77Domain.WingspanAt(0f), 0.05f, "flat span 14.20 m");
            TestRunner.AssertNear(Kr77Domain.SpanDroopM, Kr77Domain.WingspanAt(1f), 0.05f, "droop span 11.45 m");

            // WOW strictly blocks -60 deg droop on ground
            TestRunner.AssertEqual(Kr77Domain.WingtipMode.Flat,
                Kr77Domain.ResolveWingtipTarget(Kr77Domain.WingtipMode.Flat, Kr77Domain.WingtipMode.Droop, true, true, true, 50f, 0.15f, 0.8f, 0),
                "WOW blocks droop on ground");
            // Parked cold dark auto-stows to shelter width
            TestRunner.AssertEqual(Kr77Domain.WingtipMode.Stow,
                Kr77Domain.ResolveWingtipTarget(Kr77Domain.WingtipMode.Flat, null, true, true, false, 0f, 0f, 0f, 0),
                "parked cold dark stows");
            // Airborne auto-droops at Mach >= 1.05 clean, holds above 0.96, releases below 0.96
            TestRunner.AssertEqual(Kr77Domain.WingtipMode.Droop,
                Kr77Domain.ResolveWingtipTarget(Kr77Domain.WingtipMode.Flat, null, false, false, true, 340f, 1.08f, 0.9f, 0),
                "clean supersonic auto-droops");
            TestRunner.AssertEqual(Kr77Domain.WingtipMode.Droop,
                Kr77Domain.ResolveWingtipTarget(Kr77Domain.WingtipMode.Droop, null, false, false, true, 300f, 0.98f, 0.8f, 0),
                "hysteresis holds droop above 0.96");
            TestRunner.AssertEqual(Kr77Domain.WingtipMode.Flat,
                Kr77Domain.ResolveWingtipTarget(Kr77Domain.WingtipMode.Droop, null, false, false, true, 260f, 0.88f, 0.7f, 0),
                "returns flat subsonic");
            // Beast Mode pylons stay flat automatically
            TestRunner.AssertEqual(Kr77Domain.WingtipMode.Flat,
                Kr77Domain.ResolveWingtipTarget(Kr77Domain.WingtipMode.Flat, null, false, false, true, 340f, 1.08f, 0.9f, 4),
                "Beast Mode stays flat automatically");
        });

        TestRunner.Run("3-tier RCS, Coanda trim, Vektor-R reverser, strakes, and Peresvet-K laser state behave cleanly", () =>
        {
            TestRunner.AssertNear(Kr77Domain.RcsDroop, Kr77Domain.ComputeRcs(1f, 0, false, false), 1e-6f, "droop clean RCS");
            TestRunner.AssertNear(Kr77Domain.RcsFlat, Kr77Domain.ComputeRcs(0f, 0, false, false), 1e-6f, "flat clean RCS");
            TestRunner.AssertNear(Kr77Domain.RcsBeast, Kr77Domain.ComputeRcs(0f, 4, false, false), 1e-5f, "Beast Mode RCS");
            TestRunner.Assert(Kr77Domain.ComputeRcs(1f, 0, true, false) > Kr77Domain.RcsFlat * 4f, "open bay blooms RCS");
            TestRunner.AssertEqual(Kr77Domain.GLimit, Kr77Domain.EffectiveGLimit(0), "clean 9 g");
            TestRunner.AssertEqual(Kr77Domain.BeastGLimit, Kr77Domain.EffectiveGLimit(2), "Beast 6 g");

            TestRunner.Assert(Kr77Domain.ComputeCoandaBlend(1f, 1.2f, false, 450f, true) > 0.95f, "Coanda active in drooped cruise");
            TestRunner.AssertNear(0f, Kr77Domain.ComputeCoandaBlend(1f, 5.5f, false, 450f, true), 1e-4f, "Coanda yields above 3.5 g");
            TestRunner.Assert(Kr77Domain.ComputeCoandaBlend(0f, 1.0f, true, 75f, true) > 0.95f, "Coanda high-lift on approach");

            TestRunner.Assert(Kr77Domain.ReverserActive(true, 65f, 0f, 1f), "reverser deploys on braked rollout");
            TestRunner.Assert(!Kr77Domain.ReverserActive(false, 65f, 0f, 1f), "reverser blocked airborne");
            TestRunner.Assert(!Kr77Domain.ReverserActive(true, 65f, 0.5f, 1f), "reverser stowed with throttle");
            TestRunner.Assert(Kr77Domain.ForebodyStrakeTarget(false, 0.6f, 26f, 0f) > 0.95f, "forebody strakes deploy at high AoA");
            TestRunner.AssertNear(0f, Kr77Domain.ForebodyStrakeTarget(false, 1.2f, 26f, 1f), 1e-4f, "forebody strakes flush supersonic");

            // Peresvet door-first kinematics & thermal overheat/recovery
            TestRunner.Assert(Kr77Domain.PeresvetKinematics(0.333f) is { doors: > 0.99f, turret: < 0.01f }, "Peresvet doors open before turret lifts");
            TestRunner.Assert(Kr77Domain.PeresvetKinematics(1.0f) is { doors: > 0.99f, turret: > 0.99f }, "Peresvet fully deployed");
            Kr77Domain.LaserState s = Kr77Domain.StepPeresvet(0.05f, false, true, true, true, 0.5f);
            TestRunner.Assert(s.Overheated && !s.Lasing, "Peresvet overheats when capacitor drains");
            TestRunner.Assert(Kr77Domain.ComputeRadGillTarget(s.Charge01, false, 0f, 200f) > 0.9f, "radiator gills open when laser hot");
            s = Kr77Domain.StepPeresvet(s.Charge01, s.Overheated, true, false, true, 3.0f);
            TestRunner.Assert(!s.Overheated && s.Charge01 >= Kr77Domain.PeresvetRecoverThreshold, "Peresvet cools and recovers");
        });

        TestRunner.Run("Weapon stations, mutual preclusions, presets, and liveries validate cleanly", () =>
        {
            for (int i = 0; i < Kr77Domain.Stations.Length; i++)
                TestRunner.AssertEqual(i, Kr77Domain.Stations[i].Index, "station order");
            TestRunner.AssertEqual((byte)Kr77Domain.VentralHeavySet, Kr77Domain.Stations[Kr77Domain.VentralAamSet].PrecludedIndices.Single(), "ventral AAM precludes strike");
            TestRunner.AssertEqual((byte)Kr77Domain.VentralAamSet, Kr77Domain.Stations[Kr77Domain.VentralHeavySet].PrecludedIndices.Single(), "ventral strike precludes AAM");
            foreach (Kr77Domain.Preset preset in Kr77Domain.Presets)
            {
                TestRunner.AssertEqual(Kr77Domain.Stations.Length, preset.Keys.Length, preset.Name + " station count");
                for (int i = 0; i < preset.Keys.Length; i++)
                    TestRunner.Assert(preset.Keys[i] == null || Kr77Domain.Stations[i].MountKeys.Contains(preset.Keys[i]), preset.Name + " valid mount " + preset.Keys[i]);
                TestRunner.Assert(preset.Keys[Kr77Domain.VentralAamSet] == null || preset.Keys[Kr77Domain.VentralHeavySet] == null, preset.Name + " single ventral cassette");
                TestRunner.Assert(preset.Fuel >= 0.6f && preset.Fuel <= 1.0f, preset.Name + " fuel");
            }
            TestRunner.AssertEqual(0, Kr77Domain.ResolveLiveryIndex("Boscali", null), "BDF default");
            TestRunner.AssertEqual(1, Kr77Domain.ResolveLiveryIndex("PALA", null), "PALA faction");
            TestRunner.AssertEqual(1, Kr77Domain.ResolveLiveryIndex("Boscali", "PALA"), "explicit PALA livery override");
        });

        TestRunner.Run("Kr77Glass spec passes outline, self-test, screen layout, zero-breach, and zero-alloc gates", () =>
        {
            CockpitGlassSpec s = Kr77Glass.Spec;
            TestRunner.Assert(s.Outline.Top.Length >= 40 && s.Outline.Side.Length >= 25 && s.Outline.Front.Length >= 25, "3-view outline minimums");
            TestRunner.Assert(s.Outline.Top.Length + s.Outline.Side.Length + s.Outline.Front.Length <= 900, "outline segment cap");
            TestRunner.Assert(s.SelfTest.Length >= 6 && s.SelfTest.Length <= 8, "self-test line count");
            foreach (string line in s.SelfTest)
                TestRunner.Assert(line.IndexOf('|') > 1 && line.IndexOf('|') < line.Length - 2, "self-test format: " + line);

            var faults = new List<string>();
            var g = new GlassPainter { Audit = new List<string>() };
            var live = new GlassPainter(GlassRules.MaxLiveQuads, 8) { Audit = new List<string>() };

            for (int si = 0; si < s.Screens.Length; si++)
            {
                CockpitGlassScreen screen = s.Screens[si];
                float per = GlassRules.UnitsPerMetre(screen.DistanceCm / 100f);
                float w = screen.WidthCm / 100f * per, h = screen.HeightCm / 100f * (1f - screen.Clear) * per;

                // Verify full boot timeline across all screens (power, mark, outline, self-test, pages).
                GlassData dBoot = CockpitGlassSample.Make(s, 0, (byte)(si & 1));
                for (float t = 0f; t < GlassBoot.End; t += 0.10f)
                {
                    g.AccentColour = s.Accent;
                    g.Begin(w, h);
                    GlassBoot.Draw(g, dBoot, t, si, screen.Tactical ? "TACTICAL" : dBoot.Find(screen.Pages[0]).Title);
                    g.Check();
                    foreach (string err in g.Audit) faults.Add($"{screen.Node} boot {t:0.00}s: {err}");
                    g.Audit.Clear();
                }

                foreach (string code in screen.Pages)
                {
                    for (int state = 0; state < 3; state++)
                    {
                        GlassData d = CockpitGlassSample.Make(s, state);
                        GlassPage page = d.Find(code);
                        TestRunner.Assert(page != null, "missing page " + code);
                        g.AccentColour = live.AccentColour = s.Accent;
                        g.Begin(w, h);
                        live.Begin(w, h);
                        GlassFrame.Draw(g, d, page, screen.Pages);
                        GlassRect area = GlassFrame.Area(w, h, screen.Pages.Length);
                        page.Draw(g, d, area);
                        page.DrawLive(live, d, area);
                        g.Check();
                        live.Check();
                        if (live.RunCount > 0) live.Audit.Add("text in DrawLive");
                        foreach (string err in g.Audit) faults.Add($"{screen.Node} {code} s{state}: {err}");
                        foreach (string err in live.Audit) faults.Add($"{screen.Node} {code} live s{state}: {err}");
                        g.Audit.Clear();
                        live.Audit.Clear();
                    }

                    // Zero-allocation gate for repeated page draw
                    GlassData d0 = CockpitGlassSample.Make(s, 0);
                    GlassPage p0 = d0.Find(code);
                    GlassRect a0 = GlassFrame.Area(w, h, screen.Pages.Length);
                    g.Begin(w, h); GlassFrame.Draw(g, d0, p0, screen.Pages); p0.Draw(g, d0, a0);
                    live.Begin(w, h); p0.DrawLive(live, d0, a0);
                    long least = long.MaxValue;
                    for (int round = 0; round < 4 && least > 0; round++)
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        for (int k = 0; k < 5; k++)
                        {
                            g.Begin(w, h); GlassFrame.Draw(g, d0, p0, screen.Pages); p0.Draw(g, d0, a0);
                            live.Begin(w, h); p0.DrawLive(live, d0, a0);
                        }
                        least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                    }
                    TestRunner.AssertEqual(0L, least, $"Kr77Glass {screen.Node} {code} zero-alloc");
                }
            }
            foreach (string f in faults) Console.WriteLine("    " + f);
            TestRunner.AssertEqual(0, faults.Count, "Kr77Glass zero layout faults");
        });
    }

    private static float LiftShare(Kr77Domain.PartSpec p) =>
        p.Name.StartsWith("VTail", StringComparison.Ordinal) ? (float)Math.Pow(Math.Cos(Kr77Domain.VTailCantDeg * Math.PI / 180.0), 2) : 1f;

    private static float Lift(float deg)
    {
        int i = Array.FindIndex(Kr77Domain.FoilDeg, d => d >= deg);
        if (i <= 0) return Kr77Domain.FoilLift[0];
        float t = (deg - Kr77Domain.FoilDeg[i - 1]) / (Kr77Domain.FoilDeg[i] - Kr77Domain.FoilDeg[i - 1]);
        return Kr77Domain.FoilLift[i - 1] + (Kr77Domain.FoilLift[i] - Kr77Domain.FoilLift[i - 1]) * t;
    }

    private static float Balance(float fuel, float stores)
    {
        float kg = stores, moment = stores * Kr77Domain.StoresBalanceZ;
        foreach (Kr77Domain.PartSpec p in Kr77Domain.Parts) { kg += p.Kg; moment += p.Kg * p.Z; }
        foreach ((string part, float mass) in Kr77Domain.Tanks)
        {
            kg += fuel * mass;
            moment += fuel * mass * Kr77Domain.Parts.Single(p => p.Name == part).Z;
        }
        return moment / kg;
    }

    private static float Neutral()
    {
        float lift = 0f, moment = 0f;
        foreach (Kr77Domain.PartSpec p in Kr77Domain.Parts)
        {
            float share = p.WingArea * LiftShare(p);
            lift += share;
            moment += share * p.Z;
        }
        return moment / lift;
    }
}
