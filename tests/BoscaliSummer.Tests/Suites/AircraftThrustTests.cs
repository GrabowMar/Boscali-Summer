using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AircraftThrustTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Aircraft Thrust Profile & Domain");

        TestRunner.Run("All 8 presets construct valid positive dimensions and intensities", () =>
        {
            AircraftThrustPreset[] presets =
            {
                AircraftThrustPreset.HeavyTurbofan,
                AircraftThrustPreset.StealthSupersonic,
                AircraftThrustPreset.OrbitalBooster,
                AircraftThrustPreset.ElectricTiltDuct,
                AircraftThrustPreset.StealthProprotor,
                AircraftThrustPreset.StovlReheatVector,
                AircraftThrustPreset.SuperHeavyPlume,
                AircraftThrustPreset.HybridElectricTiltrotor,
            };

            foreach (AircraftThrustPreset p in presets)
            {
                AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(p);
                TestRunner.AssertEqual(p, profile.Preset, $"preset mismatch for {p}");
                TestRunner.Assert(profile.DryLength > 0f && profile.AbLength >= profile.DryLength,
                    $"{p}: invalid lengths ({profile.DryLength}, {profile.AbLength})");
                TestRunner.Assert(profile.Radius > 0f && profile.WashRadius > 0f,
                    $"{p}: invalid radii");
                TestRunner.Assert(profile.SlotAspectX > 0f && profile.SlotAspectY > 0f,
                    $"{p}: invalid slot aspect");
                TestRunner.Assert(profile.AbThreshold >= 0f && profile.AbThreshold < 1f,
                    $"{p}: invalid ab threshold");
                TestRunner.Assert(profile.UseCorePlume || profile.UseWashRing || profile.UseNozzleGlow,
                    $"{p}: must enable core plume, wash ring, or nozzle glow");
            }
        });

        TestRunner.Run("Afterburning jet presets hide flame plumes and glow below maximum thrust", () =>
        {
            AircraftThrustPreset[] jetPresets =
            {
                AircraftThrustPreset.StealthSupersonic,
                AircraftThrustPreset.StovlReheatVector,
                AircraftThrustPreset.SuperHeavyPlume,
            };

            foreach (AircraftThrustPreset preset in jetPresets)
            {
                AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(preset);
                AircraftThrustState state = default;
                AircraftThrustOutput dryOut = default;

                // Idle, cruise, and dry military thrust (at or below AbThreshold) must stay zero-plume.
                float[] dryThrottles = { 0f, 0.35f, 0.65f, profile.AbThreshold };
                foreach (float t in dryThrottles)
                {
                    AircraftThrustInput dryIn = AircraftThrustInput.FromThrottle(t, MathF.Max(0.35f, t), profile.AbThreshold);
                    for (int i = 0; i < 40; i++)
                        state.Step(profile, dryIn, 0.05f, 1f + i * 0.05f, 0.1f, out dryOut);

                    TestRunner.Assert(!dryOut.CoreVisible && dryOut.CoreAlpha == 0f,
                        $"{preset} at dry throttle {t}: core plume must be hidden (vis={dryOut.CoreVisible}, alpha={dryOut.CoreAlpha})");
                    TestRunner.Assert(!dryOut.OuterVisible && dryOut.OuterAlpha == 0f,
                        $"{preset} at dry throttle {t}: outer plume must be hidden (vis={dryOut.OuterVisible}, alpha={dryOut.OuterAlpha})");
                    TestRunner.Assert(!dryOut.GlowVisible,
                        $"{preset} at dry throttle {t}: afterburner nozzle glow must be hidden (level={dryOut.NozzleGlowLevel})");
                    TestRunner.Assert(!dryOut.ShimmerVisible,
                        $"{preset} at dry throttle {t}: shimmer must stay hidden below max thrust");
                }

                // Maximum thrust (full afterburner) lights plumes and flameholder glow cleanly.
                AircraftThrustInput maxIn = AircraftThrustInput.FromThrottle(1.0f, 1.0f, profile.AbThreshold);
                AircraftThrustOutput maxOut = default;
                for (int i = 0; i < 40; i++)
                    state.Step(profile, maxIn, 0.05f, 4f + i * 0.05f, 0.1f, out maxOut);

                TestRunner.Assert(maxOut.CoreVisible && maxOut.CoreAlpha > 0.5f,
                    $"{preset} at max thrust: core plume must be visible (vis={maxOut.CoreVisible}, alpha={maxOut.CoreAlpha})");
                TestRunner.Assert(maxOut.OuterVisible && maxOut.OuterAlpha > 0.4f,
                    $"{preset} at max thrust: outer plume must be visible (vis={maxOut.OuterVisible}, alpha={maxOut.OuterAlpha})");
                TestRunner.Assert(maxOut.GlowVisible && maxOut.NozzleGlowLevel > 0.5f,
                    $"{preset} at max thrust: nozzle glow must be visible");
            }
        });

        TestRunner.Run("Non-afterburning turbofan and tiltrotor presets never emit flame plumes even at full thrust", () =>
        {
            AircraftThrustPreset[] dryOnlyPresets =
            {
                AircraftThrustPreset.HeavyTurbofan,
                AircraftThrustPreset.StealthProprotor,
                AircraftThrustPreset.ElectricTiltDuct,
                AircraftThrustPreset.HybridElectricTiltrotor,
            };

            foreach (AircraftThrustPreset preset in dryOnlyPresets)
            {
                AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(preset);
                TestRunner.Assert(!profile.UseCorePlume && !profile.UseOuterPlume,
                    $"{preset} must not enable core or outer flame plumes");

                AircraftThrustState state = default;
                AircraftThrustOutput fullOut = default;
                var fullIn = new AircraftThrustInput(throttle: 1f, afterburner: 1f, rpmRatio: 1f);
                for (int i = 0; i < 40; i++)
                    state.Step(profile, fullIn, 0.05f, 2f + i * 0.05f, 0.2f, out fullOut);

                TestRunner.Assert(!fullOut.CoreVisible && !fullOut.OuterVisible,
                    $"{preset} at full thrust must never render flame plumes");
            }
        });

        TestRunner.Run("Non-plume exhaust vent (ElectricTiltDuct) keeps recessed thermal glow on dry throttle without plumes", () =>
        {
            AircraftThrustProfile vent = AircraftThrustProfile.ForPreset(AircraftThrustPreset.ElectricTiltDuct)
                .WithWashRing(false);
            AircraftThrustState state = default;
            AircraftThrustOutput o = default;
            var dry = new AircraftThrustInput(throttle: 0.7f, afterburner: 0f, rpmRatio: 0.8f);
            for (int i = 0; i < 40; i++)
                state.Step(vent, dry, 0.05f, 1f + i * 0.05f, 0f, out o);

            TestRunner.Assert(!o.CoreVisible && !o.OuterVisible, "vent must not emit flame plumes");
            TestRunner.Assert(o.GlowVisible && o.NozzleGlowLevel > 0.1f, "recessed turbogenerator vent glow must respond to dry thrust");
        });

        TestRunner.Run("ISA air density curve decreases monotonically with altitude", () =>
        {
            float sl = AircraftThrustDomain.ComputeIsaAirDensity(0f);
            float alt11 = AircraftThrustDomain.ComputeIsaAirDensity(11000f);
            float alt25 = AircraftThrustDomain.ComputeIsaAirDensity(25000f);
            float alt45 = AircraftThrustDomain.ComputeIsaAirDensity(45000f);
            float alt80 = AircraftThrustDomain.ComputeIsaAirDensity(80000f);

            TestRunner.Assert(MathF.Abs(sl - 1f) < 0.001f, $"sea level density={sl}");
            TestRunner.Assert(alt11 < sl && alt11 > 0.25f && alt11 < 0.35f, $"11km density={alt11}");
            TestRunner.Assert(alt25 < alt11 && alt25 > 0.02f && alt25 < 0.05f, $"25km density={alt25}");
            TestRunner.Assert(alt45 < alt25, $"45km density={alt45} >= 25km {alt25}");
            TestRunner.Assert(alt80 >= 0.0005f && alt80 < alt45, $"80km density={alt80}");
        });

        TestRunner.Run("Ignition burst triggers on afterburner rising edge and decays cleanly", () =>
        {
            AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StealthSupersonic);
            AircraftThrustState state = default;

            AircraftThrustInput idle = AircraftThrustInput.FromThrottle(0.4f, 0.7f, profile.AbThreshold);
            state.Step(profile, idle, 0.05f, 1.0f, 0.1f, out AircraftThrustOutput outIdle);
            TestRunner.AssertEqual(0f, outIdle.IgnitionBurst, "idle should have zero ignition burst");

            AircraftThrustInput ab = AircraftThrustInput.FromThrottle(1.0f, 1.0f, profile.AbThreshold);
            state.Step(profile, ab, 0.05f, 1.05f, 0.1f, out AircraftThrustOutput outIgnite);
            TestRunner.AssertEqual(1f, outIgnite.IgnitionBurst, "rising edge must trigger full burst");

            for (int i = 0; i < 40; i++)
                state.Step(profile, ab, 0.05f, 1.1f + i * 0.05f, 0.1f, out outIgnite);
            TestRunner.Assert(outIgnite.IgnitionBurst < 0.02f, $"burst should decay, got {outIgnite.IgnitionBurst}");
        });

        TestRunner.Run("OrbitalBooster triggers ignition burst on dry throttle lighting", () =>
        {
            AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.OrbitalBooster);
            AircraftThrustState state = default;
            var ignite = new AircraftThrustInput(throttle: 0.6f, afterburner: 0f, rpmRatio: 0.6f);
            state.Step(profile, ignite, 0.02f, 2.0f, 0.0f, out AircraftThrustOutput outIgnite);
            TestRunner.AssertEqual(1f, outIgnite.IgnitionBurst, "rocket dry burn crossing must burst");
        });

        TestRunner.Run("High altitude expands OrbitalBooster plume dramatically vs sea level", () =>
        {
            AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.OrbitalBooster);
            AircraftThrustState slState = default;
            AircraftThrustState exoState = default;
            var slIn = new AircraftThrustInput(1f, 1f, 1f, airDensity: AircraftThrustDomain.ComputeIsaAirDensity(0f));
            var exoIn = new AircraftThrustInput(1f, 1f, 1f, airDensity: AircraftThrustDomain.ComputeIsaAirDensity(45000f));

            AircraftThrustOutput slOut = default, exoOut = default;
            for (int i = 0; i < 80; i++)
            {
                slState.Step(profile, slIn, 0.05f, 10f + i * 0.05f, 0f, out slOut);
                exoState.Step(profile, exoIn, 0.05f, 10f + i * 0.05f, 0f, out exoOut);
            }

            TestRunner.Assert(exoOut.OuterRadiusX > slOut.OuterRadiusX * 2.5f,
                $"expected >2.5x outer radius expansion at 45km (sl={slOut.OuterRadiusX}, exo={exoOut.OuterRadiusX})");
            TestRunner.Assert(exoOut.CoreLength > slOut.CoreLength * 1.5f,
                $"expected >1.5x length expansion at 45km (sl={slOut.CoreLength}, exo={exoOut.CoreLength})");
        });

        TestRunner.Run("Suppression dims IR/cloak plume while honoring LowIrFloor and zero floor", () =>
        {
            AircraftThrustProfile stealth = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StealthSupersonic);
            AircraftThrustState brightState = default;
            AircraftThrustState dimState = default;
            AircraftThrustOutput brightOut = default, dimOut = default;

            var full = new AircraftThrustInput(1f, 1f, 1f, suppression: 1f);
            var cloaked = new AircraftThrustInput(1f, 1f, 1f, suppression: 0f);
            for (int i = 0; i < 60; i++)
            {
                brightState.Step(stealth, full, 0.05f, 5f + i * 0.05f, 0.2f, out brightOut);
                dimState.Step(stealth, cloaked, 0.05f, 5f + i * 0.05f, 0.2f, out dimOut);
            }
            TestRunner.Assert(dimOut.CoreColor.R < brightOut.CoreColor.R * 0.10f,
                $"cloaked intensity should drop sharply (bright={brightOut.CoreColor.R}, dim={dimOut.CoreColor.R})");
            TestRunner.Assert(dimOut.CoreColor.R > 0.001f, "StealthSupersonic keeps subtle LowIrFloor shimmer");

            AircraftThrustProfile zeroFloor = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StealthSupersonic).WithLowIrFloor(0f);
            AircraftThrustState zState = default;
            AircraftThrustOutput zOut = default;
            for (int i = 0; i < 60; i++)
                zState.Step(zeroFloor, cloaked, 0.05f, 5f + i * 0.05f, 0.2f, out zOut);
            TestRunner.Assert(!zOut.CoreVisible, "zero LowIrFloor with suppression=0 must hide core");
        });

        TestRunner.Run("Shutdown fades smoothly to zero visibility without snapping on frame 1", () =>
        {
            AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StovlReheatVector);
            AircraftThrustState state = default;
            var on = new AircraftThrustInput(1f, 1f, 1f);
            AircraftThrustOutput running = default;
            for (int i = 0; i < 60; i++)
                state.Step(profile, on, 0.05f, 3f + i * 0.05f, 0.3f, out running);
            TestRunner.Assert(running.CoreVisible && running.SmoothAb > 0.9f, "should be at full AB before shutdown");

            var off = new AircraftThrustInput(0f, 0f, 0f, isShutDown: true);
            state.Step(profile, off, 0.05f, 6.05f, 0.3f, out AircraftThrustOutput firstOff);
            TestRunner.Assert(firstOff.SmoothAb > 0.2f && firstOff.CoreVisible, "shutdown must fade smoothly, not snap on tick 1");

            AircraftThrustOutput finalOff = firstOff;
            for (int i = 0; i < 80; i++)
                state.Step(profile, off, 0.05f, 6.1f + i * 0.05f, 0.3f, out finalOff);
            TestRunner.Assert(!finalOff.CoreVisible && !finalOff.OuterVisible && !finalOff.GlowVisible,
                "shutdown must reach fully hidden after fade window");
        });

        TestRunner.Run("WithMonochrome desaturates all palette colors cleanly", () =>
        {
            AircraftThrustProfile mono = AircraftThrustProfile.ForPreset(AircraftThrustPreset.SuperHeavyPlume).WithMonochrome();
            TestRunner.Assert(mono.Monochrome, "Monochrome flag set");
            AssertGrey(mono.CoreColorAb, "CoreColorAb");
            AssertGrey(mono.PlumeColorAb, "PlumeColorAb");
            AssertGrey(mono.NozzleGlowColor, "NozzleGlowColor");
            AssertGrey(mono.WashColor, "WashColor");
        });

        TestRunner.Run("ScrollOffset advances monotonically under changing throttle", () =>
        {
            AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.HeavyTurbofan);
            AircraftThrustState state = default;
            float prev = -1f;
            for (int i = 0; i < 30; i++)
            {
                float t = i < 15 ? 0.3f : 1.0f;
                state.Step(profile, new AircraftThrustInput(t, i < 15 ? 0f : 1f, 0.9f), 0.05f, i * 0.05f, 0f, out AircraftThrustOutput o);
                TestRunner.Assert(o.ScrollOffset > prev, $"scroll must advance monotonically ({prev} -> {o.ScrollOffset})");
                prev = o.ScrollOffset;
            }
        });

        TestRunner.EndSuite();
    }

    private static void AssertGrey(AircraftThrustColor c, string label)
    {
        TestRunner.Assert(MathF.Abs(c.R - c.G) < 0.0001f && MathF.Abs(c.G - c.B) < 0.0001f,
            $"{label} is not monochrome: ({c.R}, {c.G}, {c.B})");
    }
}
