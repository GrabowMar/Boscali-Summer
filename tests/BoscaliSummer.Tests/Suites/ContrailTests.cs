using System;
using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Tests.Suites;

internal static class ContrailTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Contrails (curves, budgets, drift, fades)");

        TestRunner.Run("AltitudeStrength ramps in above 7.5 km and fades out before 16 km", () =>
        {
            TestRunner.AssertEqual(0f, ContrailMath.AltitudeStrength(7000f), "below floor");
            TestRunner.AssertEqual(0f, ContrailMath.AltitudeStrength(7500f), "at floor");
            TestRunner.AssertNear(0.5f, ContrailMath.AltitudeStrength(8250f), 1e-4f, "mid ramp");
            TestRunner.AssertEqual(1f, ContrailMath.AltitudeStrength(9000f), "full strength");
            TestRunner.AssertEqual(1f, ContrailMath.AltitudeStrength(14000f), "holds above full altitude");
            TestRunner.Assert(ContrailMath.AltitudeStrength(15500f) > 0f && ContrailMath.AltitudeStrength(15500f) < 1f, "eases out near ceiling");
            TestRunner.AssertEqual(0f, ContrailMath.AltitudeStrength(16000f), "ceiling");
            TestRunner.AssertEqual(0f, ContrailMath.AltitudeStrength(float.NaN), "NaN guarded");
        });

        TestRunner.Run("NormalizeSpan prefers wingspan, falls back to radius, and clamps extreme airframes", () =>
        {
            TestRunner.AssertNear(24f, ContrailMath.NormalizeSpan(24f, 5f), 1e-4f, "uses definition width");
            TestRunner.AssertNear(20f, ContrailMath.NormalizeSpan(0f, 10f), 1e-4f, "falls back to diameter");
            TestRunner.AssertNear(6f, ContrailMath.NormalizeSpan(0.5f, 1f), 1e-4f, "tiny span clamped");
            TestRunner.AssertNear(75f, ContrailMath.NormalizeSpan(180f, 60f), 1e-4f, "oversize clamped");
            TestRunner.AssertNear(14f, ContrailMath.NormalizeSpan(float.NaN, float.NaN), 1e-4f, "invalid fallback");
        });

        TestRunner.Run("Lifetime lengthens with humidity and clamps bad inputs", () =>
        {
            float dry = ContrailMath.Lifetime(0.15f);
            float damp = ContrailMath.Lifetime(0.45f);
            float wet = ContrailMath.Lifetime(1f);
            TestRunner.AssertNear(72f, dry, 1e-4f, "dry lifetime");
            TestRunner.Assert(damp > dry && damp < wet, "damp sits between dry and wet");
            TestRunner.AssertNear(108f, wet, 1e-4f, "humid lifetime");
            TestRunner.AssertEqual(wet, ContrailMath.Lifetime(5f), "humid clamp");
            TestRunner.AssertEqual(dry, ContrailMath.Lifetime(-1f), "negative humidity clamp");
            TestRunner.AssertEqual(dry, ContrailMath.Lifetime(float.NaN), "NaN humidity guarded");
        });

        TestRunner.Run("Density fades in then out and reaches zero at both ends", () =>
        {
            TestRunner.AssertEqual(0f, ContrailMath.DensityCore(0f), "core birth");
            TestRunner.AssertEqual(0f, ContrailMath.DensityCore(1f), "core end");
            TestRunner.AssertEqual(0f, ContrailMath.DensityCore(-0.2f), "core negative");
            TestRunner.AssertEqual(0f, ContrailMath.DensityVeil(0f), "veil birth");
            TestRunner.AssertEqual(0f, ContrailMath.DensityVeil(1f), "veil end");
            TestRunner.AssertEqual(0f, ContrailMath.DensityVeil(float.NaN), "veil NaN guarded");
            float previousCore = 2f;
            float previousVeil = 2f;
            for (int i = 8; i < 100; i++)
            {
                float u = i / 100f;
                float core = ContrailMath.DensityCore(u);
                float veil = ContrailMath.DensityVeil(u);
                TestRunner.Assert(core >= 0f && core <= 1f, $"core density in range at {u}");
                TestRunner.Assert(veil >= 0f && veil <= 1f, $"veil density in range at {u}");
                TestRunner.Assert(core <= previousCore + 1e-5f, $"core density decays at {u}");
                TestRunner.Assert(veil <= previousVeil + 1e-5f, $"veil density decays at {u}");
                previousCore = core;
                previousVeil = veil;
            }
            TestRunner.Assert(ContrailMath.DensityCore(0.05f) > ContrailMath.DensityCore(0.5f), "young core denser than old");
            TestRunner.Assert(ContrailMath.DensityCore(0.02f) > ContrailMath.DensityVeil(0.02f), "fresh core dominates");
        });

        TestRunner.Run("Width grows with age, scales with aircraft span, and stays finite", () =>
        {
            foreach (bool veil in new[] { false, true })
            {
                float previous = -1f;
                for (int i = 0; i <= 100; i++)
                {
                    float width = ContrailMath.Width(24f, veil, i / 100f);
                    TestRunner.AssertFinite(width, "width finite");
                    TestRunner.Assert(width >= previous - 1e-4f, "width never shrinks");
                    previous = width;
                }
                TestRunner.Assert(ContrailMath.Width(60f, veil, 0.1f) > ContrailMath.Width(12f, veil, 0.1f), "larger aircraft wider plume");
            }
            TestRunner.Assert(ContrailMath.Width(24f, true, 0.5f) > ContrailMath.Width(24f, false, 0.5f), "veil wider than core");
            TestRunner.AssertNear(28f, ContrailMath.Width(75f, true, 1f), 1e-4f, "veil capped at old end");
            TestRunner.AssertNear(9.5f, ContrailMath.Width(75f, false, 1f), 1e-4f, "core capped at old end");
        });

        TestRunner.Run("Quality scales emitter budget and node capacity, spacing coarsens with distance", () =>
        {
            TestRunner.AssertEqual(12, ContrailMath.EmitterBudget(0.5f), "low emitters");
            TestRunner.AssertEqual(18, ContrailMath.EmitterBudget(0.75f), "medium emitters");
            TestRunner.AssertEqual(24, ContrailMath.EmitterBudget(1f), "high emitters");
            TestRunner.AssertEqual(24, ContrailMath.EmitterBudget(4f), "budget clamp");
            TestRunner.AssertEqual(128, ContrailMath.NodeCapacity(0.5f), "low nodes");
            TestRunner.AssertEqual(192, ContrailMath.NodeCapacity(0.75f), "medium nodes");
            TestRunner.AssertEqual(256, ContrailMath.NodeCapacity(1f), "high nodes");
            float nearHigh = ContrailMath.Spacing(24f, 800f, 1f);
            float farHigh = ContrailMath.Spacing(24f, 20000f, 1f);
            float nearLow = ContrailMath.Spacing(24f, 800f, 0.5f);
            TestRunner.Assert(farHigh > nearHigh, "far trails use fewer nodes");
            TestRunner.Assert(nearLow > nearHigh, "low quality uses fewer nodes");
            TestRunner.Assert(ContrailMath.Spacing(60f, 800f, 1f) > ContrailMath.Spacing(12f, 800f, 1f), "larger aircraft can use longer segments");
            TestRunner.Assert(ContrailMath.Spacing(24f, 800f, 1f) >= 40f, "spacing floor");
            TestRunner.AssertFinite(ContrailMath.Spacing(24f, float.NaN, float.NaN), "bad spacing guarded");
            TestRunner.Assert(ContrailMath.NodeCapacity(1f) <= 256, "capacity fits the fixed ring buffer");
            TestRunner.Assert(40 * 256 * 6 <= 65535, "packed vertex budget fits 16-bit indices");
        });

        TestRunner.Run("Fades and LOD trimming are bounded and continuous", () =>
        {
            TestRunner.AssertEqual(1f, ContrailMath.TailKeep(5000f), "near trail keeps all nodes");
            TestRunner.Assert(ContrailMath.TailKeep(40000f) > 0.5f && ContrailMath.TailKeep(40000f) < 1f, "far trail trims tail");
            TestRunner.Assert(ContrailMath.TailKeep(40000f) <= ContrailMath.TailKeep(20000f), "monotonic trim");
            TestRunner.AssertEqual(1f, ContrailMath.HeadFade(true, 30f), "live emitter never head-fades");
            TestRunner.AssertEqual(1f, ContrailMath.HeadFade(false, 0.2f), "short gap keeps head");
            TestRunner.AssertEqual(0f, ContrailMath.HeadFade(false, 2.5f), "stopped trail fades out");
            float prior = 2f;
            for (int i = 0; i <= 50; i++)
            {
                float fade = ContrailMath.HeadFade(false, 0.5f + i * 0.04f);
                TestRunner.Assert(fade <= prior + 1e-4f, "head fade never rises");
                prior = fade;
            }
            TestRunner.AssertEqual(1f, ContrailMath.FarFade(10000f), "near distance visible");
            TestRunner.AssertEqual(0f, ContrailMath.FarFade(40000f), "reach fully faded");
            TestRunner.AssertEqual(0f, ContrailMath.NearFade(0f), "camera inside plume fades");
            TestRunner.AssertEqual(1f, ContrailMath.NearFade(30f), "clear of camera fades fully in");
            TestRunner.AssertEqual(0f, ContrailMath.TailFade(0, 10), "oldest packed node transparent");
            TestRunner.AssertEqual(1f, ContrailMath.TailFade(3, 10), "tail ramps to opaque");
            TestRunner.AssertEqual(1f, ContrailMath.TailFade(0, 2), "tiny strip stays opaque");
        });

        TestRunner.Run("Minimum pixel width expands thin geometry and conserves some alpha", () =>
        {
            float wide = ContrailMath.MinWidth(20f, 10f, 1.35f, out float wideAlpha);
            TestRunner.AssertNear(20f, wide, 1e-4f, "wide ribbon unchanged");
            TestRunner.AssertNear(1f, wideAlpha, 1e-4f, "wide ribbon full alpha");
            float thin = ContrailMath.MinWidth(2f, 10f, 1.35f, out float thinAlpha);
            TestRunner.AssertNear(13.5f, thin, 1e-4f, "thin ribbon widened to pixel floor");
            TestRunner.Assert(thinAlpha < 1f && thinAlpha > 0f, "thin ribbon alpha reduced");
            TestRunner.AssertNear((float)Math.Sqrt(2f / 13.5f), thinAlpha, 1e-4f, "alpha scales with area ratio");
            TestRunner.AssertEqual(0f, ContrailMath.MinWidth(0f, 10f, 1.35f, out float zeroAlpha), "zero width");
            TestRunner.AssertEqual(0f, zeroAlpha, "zero width alpha");
        });

        TestRunner.Run("Selection prefers closer and stronger emitters and retains active trails", () =>
        {
            float close = ContrailMath.SelectionScore(1f, 500f, false);
            float far = ContrailMath.SelectionScore(1f, 15000f, false);
            float active = ContrailMath.SelectionScore(1f, 500f, true);
            TestRunner.Assert(close > far, "closer emitters rank higher");
            TestRunner.Assert(active > close, "continuing emitters get a small bonus");
            TestRunner.Assert(ContrailMath.SelectionScore(0.4f, 500f, false) < close, "stronger emitters rank higher");
            TestRunner.AssertEqual(0f, ContrailMath.SelectionScore(0f, 0f, true), "zero strength never selected");
            TestRunner.AssertFinite(ContrailMath.SelectionScore(1f, float.NaN, false), "NaN distance guarded");
        });

        TestRunner.Run("Turbulence is deterministic, smooth between nearby births, and grows with age", () =>
        {
            ContrailMath.Turbulence(1000f, 0f, 1.2f, 24f, out float x0, out float y0, out float z0);
            TestRunner.AssertEqual(0f, x0, "no drift at birth x");
            TestRunner.AssertEqual(0f, y0, "no drift at birth y");
            TestRunner.AssertEqual(0f, z0, "no drift at birth z");
            ContrailMath.Turbulence(1000f, 40f, 1.2f, 24f, out float xa, out float ya, out float za);
            ContrailMath.Turbulence(1000f, 40f, 1.2f, 24f, out float xb, out float yb, out float zb);
            TestRunner.AssertEqual(xa, xb, "deterministic x");
            TestRunner.AssertEqual(ya, yb, "deterministic y");
            TestRunner.AssertEqual(za, zb, "deterministic z");
            TestRunner.AssertFinite(xa, "turbulence finite x");
            ContrailMath.Turbulence(1000.4f, 40f, 1.2f, 24f, out float xc, out float yc, out float zc);
            float step = MathF.Sqrt((xa - xc) * (xa - xc) + (ya - yc) * (ya - yc) + (za - zc) * (za - zc));
            TestRunner.Assert(step < 4f, $"nearby nodes stay coherent ({step})");
            ContrailMath.Turbulence(1000f, 80f, 1.2f, 24f, out float xd, out float yd, out float zd);
            float oldAmp = MathF.Sqrt(xd * xd + yd * yd + zd * zd);
            float youngAmp = MathF.Sqrt(xa * xa + ya * ya + za * za);
            TestRunner.Assert(oldAmp > youngAmp, "older nodes drift further");
            TestRunner.Assert(ContrailMath.Sink(0f, 24f) == 0f, "no sink at birth");
            TestRunner.Assert(ContrailMath.Sink(60f, 60f) > ContrailMath.Sink(60f, 12f), "larger aircraft wake sinks more");
            TestRunner.Assert(ContrailMath.Sink(500f, 75f) <= 130f, "sink capped");
        });

        TestRunner.Run("Contrails implementation avoids per-emitter particle systems and allocates one renderer", () =>
        {
            string source = System.IO.File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "Contrails.cs"));
            TestRunner.Assert(source.Contains("SetVertexBufferData"), "uses fixed vertex buffer streaming");
            TestRunner.Assert(source.Contains("SetIndexBufferData"), "uses fixed index buffer streaming");
            TestRunner.Assert(source.Contains("SetSubMesh"), "updates one submesh with manual bounds");
            TestRunner.Assert(source.Contains("SetVertexBufferParams"), "configures compact vertex layout");
            TestRunner.Assert(!source.Contains("ParticleSystem"), "no particle systems in the batched field");
            TestRunner.Assert(!source.Contains("AddComponent<ParticleSystem>"), "does not spawn per-emitter simulation");
        });

        TestRunner.EndSuite();
    }
}
