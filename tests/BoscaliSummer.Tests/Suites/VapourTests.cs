using System;
using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Tests.Suites;

internal static class VapourTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Aerodynamic vapour (condensation, cone, wing ribbons)");

        TestRunner.Run("CondensationGate rises with humidity, thickens low, and guards bad input", () =>
        {
            TestRunner.AssertEqual(0f, VapourMath.CondensationGate(0.1f, 3000f), "dry air condenses nothing");
            TestRunner.AssertEqual(0f, VapourMath.CondensationGate(float.NaN, 3000f), "NaN humidity guarded");
            float damp = VapourMath.CondensationGate(0.5f, 3000f);
            float wet = VapourMath.CondensationGate(0.9f, 3000f);
            float high = VapourMath.CondensationGate(0.5f, 11000f);
            TestRunner.Assert(wet > damp && damp > 0f, "wetter air condenses more");
            TestRunner.Assert(damp > high && high > 0f, "thin high air condenses less");
            TestRunner.Assert(VapourMath.CondensationGate(5f, 1000f) <= 1f, "gate stays normalized");
        });

        TestRunner.Run("ConeStrength peaks just below Mach 1 and fades supersonic", () =>
        {
            TestRunner.AssertEqual(0f, VapourMath.ConeStrength(0.80f), "subcritical no cone");
            TestRunner.AssertEqual(0f, VapourMath.ConeStrength(1.18f), "supersonic settled no cone");
            TestRunner.AssertEqual(0f, VapourMath.ConeStrength(float.NaN), "NaN mach guarded");
            TestRunner.Assert(VapourMath.ConeStrength(0.90f) > 0.1f, "onset above critical Mach");
            float peak = VapourMath.ConeStrength(0.99f);
            TestRunner.AssertNear(1f, peak, 1e-4f, "peak near Mach 0.99");
            TestRunner.Assert(VapourMath.ConeStrength(0.99f) > VapourMath.ConeStrength(1.06f), "fades after peak");
            TestRunner.Assert(VapourMath.ConeStrength(1.06f) > 0f, "still visible just over Mach 1");
            TestRunner.Assert(VapourMath.ConeStrength(1.12f) > 0f, "short post-shock tail");
        });

        TestRunner.Run("Wing-tip and sheet strength need load, speed, and alpha for sheets", () =>
        {
            TestRunner.AssertEqual(0f, VapourMath.TipStrength(1.0f, 200f), "low g makes no tips");
            TestRunner.Assert(VapourMath.TipStrength(1.6f, 200f) > 0f, "manoeuvre load shows faint tip vapour");
            TestRunner.AssertEqual(0f, VapourMath.TipStrength(7f, 30f), "slow speed makes no tips");
            float medium = VapourMath.TipStrength(3.2f, 90f);
            float hard = VapourMath.TipStrength(5f, 150f);
            TestRunner.Assert(hard > medium && medium > 0f, "harder/faster pull makes stronger tips");
            TestRunner.AssertFinite(VapourMath.TipStrength(float.NaN, float.NaN), "NaN tip inputs guarded");
            TestRunner.AssertEqual(0f, VapourMath.SheetStrength(2f, 5f, 200f), "no sheet at low g and alpha");
            float byG = VapourMath.SheetStrength(6f, 4f, 180f);
            float byAlpha = VapourMath.SheetStrength(2.2f, 22f, 180f);
            TestRunner.Assert(byG > 0.7f, "high-g sheet strong");
            TestRunner.Assert(byAlpha > 0.2f, "high-alpha sheet visible");
            TestRunner.AssertFinite(VapourMath.SheetStrength(float.NaN, float.NaN, float.NaN), "NaN sheet inputs guarded");
        });

        TestRunner.Run("Onset smooths attack and release without overshoot", () =>
        {
            TestRunner.AssertEqual(0.2f, VapourMath.Onset(0.2f, 1f, 0f, 0.1f, 0.2f), "zero dt holds");
            TestRunner.AssertNear(1f, VapourMath.Onset(float.NaN, 1f, 1f, 0.1f, 0.2f), 1e-3f, "NaN current recovers");
            float nanTarget = VapourMath.Onset(0.5f, float.NaN, 0.1f, 0.1f, 0.2f);
            TestRunner.Assert(nanTarget > 0f && nanTarget < 0.5f, "NaN target releases smoothly");
            float up = VapourMath.Onset(0f, 1f, 0.05f, 0.1f, 0.2f);
            TestRunner.Assert(up > 0f && up < 1f, "attack moves smoothly");
            float down = VapourMath.Onset(1f, 0f, 0.05f, 0.1f, 0.4f);
            TestRunner.Assert(down > up && down < 1f, "release is slower than attack for same dt");
            float prior = 0f;
            for (int i = 0; i < 100; i++)
            {
                float next = VapourMath.Onset(prior, 1f, 0.02f, 0.1f, 0.2f);
                TestRunner.Assert(next >= prior && next <= 1f, "attack monotonic and bounded");
                prior = next;
            }
            TestRunner.Assert(prior > 0.95f, "attack converges");
        });

        TestRunner.Run("SmoothLoad damps spikes without freezing steady load", () =>
        {
            TestRunner.AssertEqual(1f, VapourMath.SmoothLoad(1f, 8f, 0f), "zero dt holds");
            TestRunner.AssertEqual(0f, VapourMath.SmoothLoad(float.NaN, 1f, 0f), "NaN current zeroed at zero dt");
            float step = VapourMath.SmoothLoad(1f, 9f, 0.016f);
            TestRunner.Assert(step > 1f && step < 9f, "load spike is damped");
            float held = VapourMath.SmoothLoad(9f, float.NaN, 0.016f);
            TestRunner.AssertNear(9f, held, 1e-4f, "NaN target holds last load");
            TestRunner.Assert(VapourMath.SmoothLoad(float.NaN, 4f, 0.016f) > 0f, "NaN current recovers toward target");
        });

        TestRunner.Run("Budgets, lifetimes, and spacing scale with quality and size", () =>
        {
            TestRunner.AssertEqual(6, VapourMath.TrackedBudget(0.5f), "low budget");
            TestRunner.AssertEqual(9, VapourMath.TrackedBudget(0.75f), "medium budget");
            TestRunner.AssertEqual(12, VapourMath.TrackedBudget(1f), "high budget");
            TestRunner.AssertEqual(48, VapourMath.NodeCapacity(0.5f), "low nodes");
            TestRunner.AssertEqual(96, VapourMath.NodeCapacity(1f), "high nodes");
            TestRunner.Assert(VapourMath.TipLifetime(60f) > VapourMath.TipLifetime(12f), "heavy wing wakes persist longer");
            TestRunner.Assert(VapourMath.TipLifetime(12f) >= 1.4f && VapourMath.TipLifetime(75f) <= 2.2f, "tip lifetime bounded");
            float near = VapourMath.NodeSpacing(24f, 500f, 1f);
            float far = VapourMath.NodeSpacing(24f, 3500f, 1f);
            float low = VapourMath.NodeSpacing(24f, 500f, 0.5f);
            TestRunner.Assert(near >= 5.5f, "minimum spacing");
            TestRunner.Assert(far > near && low > near, "far and low quality use fewer nodes");
            TestRunner.Assert(VapourMath.NodeSpacing(60f, 500f, 1f) > near, "larger span uses longer segments");
            TestRunner.AssertFinite(VapourMath.NodeSpacing(float.NaN, float.NaN, float.NaN), "bad spacing guarded");
        });

        TestRunner.Run("Ribbon widths grow, densities fade, and both ends reach zero", () =>
        {
            foreach (int kind in new[] { 0, 1 })
            {
                float priorCore = 0f;
                float priorVeil = 0f;
                for (int i = 0; i <= 100; i++)
                {
                    float u = i / 100f;
                    float core = kind == 0 ? VapourMath.TipCoreWidth(24f, u) : VapourMath.SheetCoreWidth(u);
                    float veil = kind == 0 ? VapourMath.TipVeilWidth(24f, u) : VapourMath.SheetVeilWidth(u);
                    TestRunner.AssertFinite(core, "core width finite");
                    TestRunner.AssertFinite(veil, "veil width finite");
                    TestRunner.Assert(core >= priorCore - 1e-4f, "core width never shrinks");
                    TestRunner.Assert(veil >= priorVeil - 1e-4f, "veil width never shrinks");
                    TestRunner.Assert(veil > core, "veil wider than core");
                    priorCore = core;
                    priorVeil = veil;
                }
            }
            TestRunner.Assert(VapourMath.TipVeilWidth(60f, 0.5f) > VapourMath.TipVeilWidth(12f, 0.5f), "larger span wider tip veil");
            foreach (int kind in new[] { 0, 1 })
            {
                Func<float, float> density = kind == 0 ? VapourMath.TipDensity : VapourMath.SheetDensity;
                TestRunner.AssertEqual(0f, density(0f), "zero density at birth");
                TestRunner.AssertEqual(0f, density(1f), "zero density at end");
                TestRunner.AssertEqual(0f, density(float.NaN), "NaN density guarded");
                float prior = 2f;
                for (int i = 20; i < 100; i++)
                {
                    float d = density(i / 100f);
                    TestRunner.Assert(d >= 0f && d <= 1f && d <= prior + 1e-5f, "density decays in range");
                    prior = d;
                }
            }
            TestRunner.Assert(VapourMath.SheetVeilWidth(0.7f) > VapourMath.TipVeilWidth(3f, 0.7f), "sheets billow wider than tip veins");
        });

        TestRunner.Run("Fades, selection, and minimum width behave like the contrail field", () =>
        {
            TestRunner.AssertEqual(1f, VapourMath.HeadFade(true, 5f), "emitting never fades head");
            TestRunner.AssertEqual(1f, VapourMath.HeadFade(false, 0.1f), "short gap keeps head");
            TestRunner.AssertEqual(0f, VapourMath.HeadFade(false, 1.5f), "stopped trail fades head");
            TestRunner.AssertEqual(0f, VapourMath.TailFade(0, 10), "oldest tail transparent");
            TestRunner.AssertEqual(1f, VapourMath.TailFade(3, 10), "tail opaque after ramp");
            TestRunner.AssertEqual(1f, VapourMath.TailFade(0, 2), "tiny strip opaque");
            TestRunner.AssertEqual(1f, VapourMath.HeadTipFade(9, 10, 1f), "emitting head stays opaque");
            TestRunner.AssertEqual(0f, VapourMath.HeadTipFade(9, 10, 0f), "stopped head tip tapers to zero");
            TestRunner.AssertNear(0.5f, VapourMath.HeadTipFade(8, 10, 0f), 1e-4f, "node behind stopped head half-tapers");
            TestRunner.AssertEqual(1f, VapourMath.HeadTipFade(7, 10, 0f), "body of stopped vapour trail persists naturally");
            TestRunner.AssertEqual(1f, VapourMath.FarFade(1000f), "near full alpha");
            TestRunner.AssertEqual(0f, VapourMath.FarFade(5000f), "beyond reach invisible");
            TestRunner.Assert(VapourMath.SelectionScore(1f, 300f, true) > VapourMath.SelectionScore(1f, 300f, false), "active bonus");
            TestRunner.Assert(VapourMath.SelectionScore(1f, 300f, false) > VapourMath.SelectionScore(1f, 3000f, false), "closer scores higher");
            float thin = VapourMath.MinWidth(0.5f, 10f, 1.2f, out float scale);
            TestRunner.AssertNear(12f, thin, 1e-4f, "thin vein widened to pixel floor");
            TestRunner.Assert(scale > 0f && scale < 1f, "thin vein alpha reduced");
        });

        TestRunner.Run("Cone size, vortex sink, and wobble stay bounded and coherent", () =>
        {
            TestRunner.Assert(VapourMath.ConeBaseRadius(60f, 55f) > VapourMath.ConeBaseRadius(12f, 16f), "larger aircraft wider cone");
            TestRunner.Assert(VapourMath.ConeBaseRadius(float.NaN, float.NaN) >= 2.2f, "cone radius guarded");
            TestRunner.AssertEqual(0f, VapourMath.VortexSink(0f, 24f), "no sink at birth");
            TestRunner.Assert(VapourMath.VortexSink(3f, 60f) > VapourMath.VortexSink(3f, 12f), "heavy wake sinks more");
            TestRunner.Assert(VapourMath.VortexSink(100f, 75f) <= 4f, "sink capped");
            VapourMath.Wobble(100f, 0f, 1.1f, 24f, out float x0, out float y0, out float z0);
            TestRunner.AssertEqual(0f, x0 + y0 + z0, "no wobble at birth");
            VapourMath.Wobble(100f, 1.2f, 1.1f, 24f, out float xa, out float ya, out float za);
            VapourMath.Wobble(100f, 1.2f, 1.1f, 24f, out float xb, out float yb, out float zb);
            TestRunner.AssertEqual(xa, xb, "deterministic x");
            TestRunner.AssertEqual(za, zb, "deterministic z");
            VapourMath.Wobble(100.04f, 1.2f, 1.1f, 24f, out float xc, out float yc, out float zc);
            float step = MathF.Sqrt((xa - xc) * (xa - xc) + (ya - yc) * (ya - yc) + (za - zc) * (za - zc));
            TestRunner.Assert(step < 0.25f, $"neighbouring emissions stay coherent ({step})");
            VapourMath.Wobble(100f, 2f, 1.1f, 24f, out float xd, out float yd, out float zd);
            TestRunner.Assert(xd * xd + yd * yd + zd * zd > xa * xa + ya * ya + za * za, "older vortex wriggles more");
        });

        TestRunner.Run("Vapour buffer limits fit UInt16 indices and ring push wraps cleanly", () =>
        {
            TestRunner.Assert(VapourMath.MaxVertices <= 65535, "vapour vertices fit 16-bit indices");
            TestRunner.Assert(VapourMath.MaxVertices == VapourMath.MaxPackedTrails * VapourMath.NodeRingCapacity * VapourMath.VertsPerNode +
                VapourMath.MaxConeCrafts * VapourMath.ConeVerts, "vertex budget matches ribbons plus cones");
            TestRunner.Assert(VapourMath.FitsBuffer(0, VapourMath.MaxVertices, 0, VapourMath.MaxIndices), "exact fit accepted");
            TestRunner.Assert(!VapourMath.FitsBuffer(VapourMath.MaxVertices - VapourMath.ConeVerts + 1, VapourMath.ConeVerts, 0, 0), "cone vertex overflow rejected");
            TestRunner.Assert(!VapourMath.FitsBuffer(0, 0, VapourMath.MaxIndices - VapourMath.ConeIndices + 1, VapourMath.ConeIndices), "cone index overflow rejected");

            int start = 0, count = 0;
            int[] ring = new int[VapourMath.NodeRingCapacity];
            for (int v = 0; v < VapourMath.NodeRingCapacity + 12; v++)
            {
                ContrailMath.RingPush(ref start, ref count, VapourMath.NodeRingCapacity, VapourMath.NodeRingCapacity, out int slot);
                ring[slot] = v;
            }
            TestRunner.AssertEqual(VapourMath.NodeRingCapacity, count, "count holds at ring capacity");
            TestRunner.AssertEqual(12, ring[start], "oldest wrapped node preserved");
        });

        TestRunner.Run("Vapour implementation uses one streamed mesh, caps detached trails, and cleans up on teardown", () =>
        {
            string source = System.IO.File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "Vapour.cs"));
            TestRunner.Assert(source.Contains("SetVertexBufferData"), "uses fixed vertex buffer streaming");
            TestRunner.Assert(source.Contains("SetIndexBufferData"), "uses fixed index buffer streaming");
            TestRunner.Assert(source.Contains("SetSubMesh"), "updates one submesh with manual bounds");
            TestRunner.Assert(source.Contains("detached.Count >= MaxDetachedTrails"), "caps detached vapour ribbons");
            TestRunner.Assert(source.Contains("VapourMath.FitsBuffer"), "guards vertex and index buffer limits");
            TestRunner.Assert(source.Contains("detached.Clear()") && source.Contains("crafts.Clear()") && source.Contains("loadStates.Clear()") && source.Contains("trailPool.Clear()"), "clears pools and caches on teardown");
            TestRunner.Assert(!source.Contains("ParticleSystem"), "no particle systems in the vapour field");
        });

        TestRunner.EndSuite();
    }
}
