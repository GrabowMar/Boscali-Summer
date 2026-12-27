using System;
using BoscaliSummer.Features.Airframes;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Tests.Suites;

internal static class AircraftUiBootTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Aircraft UI, Animation & Boot Sequence Tests");

        TestRunner.Run("All 8 shipped aircraft profiles with 6-row POST and 8..12 LEDs", () =>
        {
            AircraftId[] ids = (AircraftId[])Enum.GetValues(typeof(AircraftId));
            TestRunner.AssertEqual(8, ids.Length, "all 8 shipped aircraft boot profiles should exist in AircraftId");

            string[] expectedCodes = { "BUS INIT", "FCS/FBW", "PROPULSION", "SENSORS/RADAR", "SMS/WEAPONS", "DATALINK" };
            foreach (AircraftId id in ids)
            {
                BootProfile p = BootProfile.For(id);
                TestRunner.Assert(p != null && p.Id == id, $"profile matches {id}");
                TestRunner.Assert(p.TotalBootDuration > 1.2f && p.TotalBootDuration < 5.0f, $"{id} total boot duration in [1.2, 5.0]s");
                TestRunner.Assert(p.ShutdownDuration > 0.2f && p.ShutdownDuration < 2.0f, $"{id} shutdown duration reasonable");
                TestRunner.Assert(p.LedCount >= 8 && p.LedCount <= 12, $"{id} LED count in 8..12");
                TestRunner.AssertEqual(BootProfile.PostCount, p.PostItems.Length, $"{id} has 6 POST items");
                for (int i = 0; i < expectedCodes.Length; i++)
                {
                    TestRunner.AssertEqual(expectedCodes[i], p.PostItems[i].Code, $"{id} POST[{i}] code");
                    TestRunner.Assert(!string.IsNullOrWhiteSpace(p.PostItems[i].Detail), $"{id} POST[{i}] detail populated");
                }
            }
        });

        TestRunner.Run("All 6 aircraft wireframes are populated, finite, and normalized in [-1..1]", () =>
        {
            foreach (AircraftId id in (AircraftId[])Enum.GetValues(typeof(AircraftId)))
            {
                AircraftWireframeSpec wf = AircraftWireframeCatalog.For(id);
                TestRunner.Assert(wf != null && wf.Id == id, $"wireframe matches {id}");
                TestRunner.Assert(wf.TopSegments.Length >= 40, $"{id} top wireframe has >= 40 segments (got {wf.TopSegments.Length})");
                TestRunner.Assert(wf.SideSegments.Length >= 8, $"{id} side wireframe populated");
                TestRunner.Assert(wf.FrontSegments.Length >= 8, $"{id} front wireframe populated");
                TestRunner.Assert(wf.Callouts.Length >= 4, $"{id} callouts populated");

                CheckBounds(wf.TopSegments, id + ".Top");
                CheckBounds(wf.SideSegments, id + ".Side");
                CheckBounds(wf.FrontSegments, id + ".Front");

                foreach (WireframeCallout co in wf.Callouts)
                {
                    TestRunner.Assert(IsFinite(co.X) && IsFinite(co.Y), $"{id} callout {co.Tag} finite");
                    TestRunner.Assert(Math.Abs(co.X) <= 1.0f && Math.Abs(co.Y) <= 1.0f, $"{id} callout {co.Tag} in [-1..1]");
                }
            }
        });

        TestRunner.Run("BootTimeline transitions ColdDark -> PowerSurge -> SilhouetteScan -> SubsystemPost -> IrisReveal -> Operational -> Shutdown", () =>
        {
            var tl = new BootTimeline(AircraftId.Kr37, 0x12345678u);
            var telOn = new BootTelemetry(powered: true);
            var telOff = new BootTelemetry(powered: false);

            TestRunner.AssertEqual(BootPhase.ColdDark, tl.Phase, "starts ColdDark");
            TestRunner.Assert(tl.Current.IsDark, "ColdDark IsDark");

            tl.TriggerBoot();
            bool sawSurge = false, sawScan = false, sawPost = false, sawIris = false, sawCompleteCue = false;
            for (int step = 0; step < 300; step++)
            {
                BootSoundCue cue = tl.Step(0.02f, telOn);
                if (cue == BootSoundCue.BootComplete) sawCompleteCue = true;
                switch (tl.Phase)
                {
                    case BootPhase.PowerSurge: sawSurge = true; break;
                    case BootPhase.SilhouetteScan: sawScan = true; break;
                    case BootPhase.SubsystemPost: sawPost = true; break;
                    case BootPhase.IrisReveal: sawIris = true; break;
                }
                if (tl.IsOperational) break;
            }

            TestRunner.Assert(sawSurge && sawScan && sawPost && sawIris, "visited every boot phase");
            TestRunner.Assert(tl.IsOperational, "reached Operational");
            TestRunner.Assert(sawCompleteCue, "emitted BootComplete sound cue");
            TestRunner.AssertEqual(PostItemState.Pass, tl.Current.GetPostState(5), "POST row 5 passed");

            tl.TriggerFault(0.8f);
            tl.Step(0.05f, telOn);
            TestRunner.AssertEqual(BootPhase.Faulted, tl.Phase, "Faulted active");
            TestRunner.Assert(tl.Current.ChromaticSplitPx > 0.5f, "Faulted drives chromatic split");
            tl.ClearFault();
            TestRunner.AssertEqual(BootPhase.Operational, tl.Phase, "ClearFault returns Operational");

            tl.TriggerShutdown();
            for (int step = 0; step < 120; step++)
            {
                tl.Step(0.02f, telOff);
                if (tl.Phase == BootPhase.ColdDark) break;
            }
            TestRunner.AssertEqual(BootPhase.ColdDark, tl.Phase, "Shutdown returns to ColdDark");
            TestRunner.Assert(tl.Current.IsDark, "Shutdown ends dark");

            tl.TriggerBoot();
            BootSoundCue rmCue = tl.Step(0.02f, new BootTelemetry(powered: true, reducedMotion: true));
            TestRunner.Assert(tl.IsOperational && rmCue == BootSoundCue.BootComplete, "ReducedMotion jumps cleanly to Operational");
        });

        TestRunner.Run("AircraftUiEase endpoints, SpringDamper hitch stability, and GaugeMotionState peak hold", () =>
        {
            TestRunner.Assert(MathF.Abs(AircraftUiEase.EaseOutExpo(0f)) < 1e-4f, "EaseOutExpo(0)=0");
            TestRunner.Assert(MathF.Abs(AircraftUiEase.EaseOutExpo(1f) - 1f) < 1e-4f, "EaseOutExpo(1)=1");
            TestRunner.Assert(MathF.Abs(AircraftUiEase.EaseInExpo(0f)) < 1e-4f, "EaseInExpo(0)=0");
            TestRunner.Assert(MathF.Abs(AircraftUiEase.EaseInExpo(1f) - 1f) < 1e-4f, "EaseInExpo(1)=1");
            TestRunner.Assert(MathF.Abs(AircraftUiEase.EaseInOutCubic(0.5f) - 0.5f) < 1e-4f, "EaseInOutCubic(0.5)=0.5");

            var spring = new SpringDamper(0f);
            for (int i = 0; i < 60; i++) spring.Step(1f, 0.25f, 16f, 0.85f);
            TestRunner.Assert(IsFinite(spring.Value) && MathF.Abs(spring.Value - 1f) < 0.01f, "SpringDamper converges on 0.25s hitches");

            var gauge = new GaugeMotionState(0f, peakHoldSeconds: 0.5f, peakDecayPerSecond: 0.5f);
            for (int i = 0; i < 60; i++) gauge.Step(0.9f, 0.016f, 20f, 0.9f);
            TestRunner.Assert(gauge.Peak01 >= 0.85f, "peak captures high value");
            gauge.Step(0.2f, 0.2f, 20f, 0.9f);
            TestRunner.Assert(gauge.Peak01 > gauge.Value01 + 0.1f, "peak holds during hold timer");
            for (int i = 0; i < 40; i++) gauge.Step(0.2f, 0.05f, 20f, 0.9f);
            TestRunner.Assert(MathF.Abs(gauge.Peak01 - gauge.Value01) < 0.08f, "peak decays toward current value");
        });

        TestRunner.Run("SweepRing, PageTransition, AlertPulse, EmiGlitch & CockpitCanvasLayout invariants", () =>
        {
            var sweep = new SweepRingState(0.5f, 0f);
            sweep.Step(0.5f);
            TestRunner.Assert(MathF.Abs(sweep.Phase01 - 0.25f) < 1e-4f, "SweepRing phase advances");
            TestRunner.Assert(sweep.TrailAlpha(0.24f) > sweep.TrailAlpha(0.10f), "TrailAlpha falls behind beam");
            TestRunner.Assert(sweep.EchoAlpha(0.23f) > sweep.EchoAlpha(0.05f), "EchoAlpha decays behind beam");

            var trans = new PageTransitionState();
            trans.Trigger(PageTransitionKind.HorizontalIris, 0, 1, 0.2f);
            TestRunner.Assert(trans.Active && trans.Step(0.1f), "PageTransition active mid-flight");
            TestRunner.Assert(!trans.Step(0.2f) && !trans.Active, "PageTransition completes cleanly");

            var alert = new AlertPulseState();
            alert.SetSeverity(AlertSeverity.Danger);
            float unacked = alert.GlowAlpha;
            alert.Acknowledge();
            TestRunner.Assert(alert.Acknowledged && alert.FrequencyHz < 2.0f, "ACK lowers alert pulse frequency");
            TestRunner.Assert(unacked >= alert.GlowAlpha, "ACK calms alert glow");

            var glitch = new EmiGlitchState();
            glitch.Trigger(0.9f, 0.3f, 42u);
            glitch.SampleBandOffset(0, 8, out float y01, out float h01, out float xShift, out float br);
            TestRunner.Assert(y01 >= 0f && y01 <= 1f && h01 > 0f && br > 0f && MathF.Abs(xShift) <= 0.1f, "EMI sample bounds valid");
            glitch.Step(0.5f);
            TestRunner.Assert(!glitch.Active && glitch.Envelope == 0f, "EMI decays to zero");

            string[] sheets = { "amber", "nightops", "glass", "phosphor", "ace", "steel", "nightops" };
            CockpitThemePreset[] presets = (CockpitThemePreset[])Enum.GetValues(typeof(CockpitThemePreset));
            TestRunner.AssertEqual(7, presets.Length, "7 theme presets");
            for (int i = 0; i < presets.Length; i++)
            {
                CockpitThemeSpec spec = CockpitThemeCatalog.Get(presets[i]);
                TestRunner.AssertEqual(sheets[i], spec.StyleSheetKey, $"preset {presets[i]} sheet");

                CockpitCanvasLayout sq = CockpitCanvasLayout.Compute(512f, 512f, in spec);
                TestRunner.Assert(sq.HasRail && sq.Header.H >= 22f && sq.Footer.H >= 22f, "square MFD has rail and readable bars");

                CockpitCanvasLayout wide = CockpitCanvasLayout.Compute(1024f, 512f, in spec);
                TestRunner.Assert(wide.HasRail && wide.Content.W > wide.Rail.W, "wide LAD splits content and rail");

                CockpitCanvasLayout tall = CockpitCanvasLayout.Compute(320f, 512f, in spec);
                TestRunner.Assert(!tall.HasRail && tall.Content.W > 250f, "portrait layout avoids cramped rail");

                CockpitCanvasLayout strip = CockpitCanvasLayout.Compute(512f, 160f, in spec);
                TestRunner.Assert(strip.Header.H >= 22f && strip.Footer.H >= 22f, "strip enforces bar height floor");
            }
        });

        TestRunner.EndSuite();

        CockpitGlassTests.Run();
    }

    private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    private static void CheckBounds(WireframeSegment[] segments, string label)
    {
        for (int i = 0; i < segments.Length; i++)
        {
            WireframeSegment s = segments[i];
            TestRunner.Assert(IsFinite(s.X0) && IsFinite(s.Y0) && IsFinite(s.X1) && IsFinite(s.Y1), $"{label}[{i}] finite");
            TestRunner.Assert(Math.Abs(s.X0) <= 1.02f && Math.Abs(s.Y0) <= 1.02f && Math.Abs(s.X1) <= 1.02f && Math.Abs(s.Y1) <= 1.02f,
                $"{label}[{i}] coords within [-1.02..1.02]");
        }
    }
}
