using System;
using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Tests.Suites;

internal static class ContrailTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Contrails (formation, persistence, wake, slots, light)");

        TestRunner.Run("Schmidt-Appleman tangent point matches the published fit and the mixing-line slope", () =>
        {
            float g = ContrailMath.MixingSlope(25000f);
            TestRunner.AssertNear(1.668f, g, 0.01f, "mixing slope at 250 hPa (Pa/K)");
            float tangent = ContrailMath.TangentTemperature(g);
            TestRunner.AssertNear(-41.8f, tangent - 273.15f, 0.3f, "tangent temperature at 250 hPa (deg C)");
            float slope = (ContrailMath.SaturationWater(tangent + 0.01f) - ContrailMath.SaturationWater(tangent - 0.01f)) / 0.02f;
            TestRunner.AssertNear(g, slope, 0.01f, "saturation curve touches the mixing line there");
            TestRunner.Assert(ContrailMath.TangentTemperature(0f) < 200f, "no slope guarded");
            TestRunner.AssertNear(101325f, ContrailMath.AirPressure(0f), 1f, "sea-level pressure");
            TestRunner.AssertNear(22632f, ContrailMath.AirPressure(11000f), 60f, "tropopause pressure");
            TestRunner.AssertNear(216.65f + ContrailMath.IsaOffsetK, ContrailMath.AirTemperature(15000f), 1e-3f, "isothermal stratosphere");
        });

        TestRunner.Run("Trails form high and cold: saturated air from ~7.5 km, dry air by ~9.5 km, never below the floor", () =>
        {
            float Form(float altitude, float rh) => ContrailMath.Formation01(ContrailMath.FormationMargin(altitude, rh));
            TestRunner.AssertEqual(0f, Form(ContrailMath.MinAltitude, 1f), "saturated air at the floor");
            TestRunner.AssertEqual(0f, Form(6000f, 1f), "warm saturated air stays clear");
            TestRunner.AssertEqual(0f, Form(3000f, 1f), "low level stays clear");
            TestRunner.AssertEqual(0f, Form(8000f, 0.2f), "dry air at 8 km stays clear");
            TestRunner.Assert(Form(8000f, 1f) > 0.3f, "saturated air at 8 km forms");
            TestRunner.AssertNear(1f, Form(9500f, 0.05f), 1e-3f, "even very dry air forms at 9.5 km");
            TestRunner.AssertNear(1f, Form(12500f, 0.05f), 1e-3f, "stratosphere still forms");
            TestRunner.AssertEqual(0f, Form(float.NaN, 0.5f), "NaN altitude treated as sea level");
            TestRunner.AssertFinite(ContrailMath.FormationMargin(9000f, float.NaN), "NaN humidity guarded");
            for (float h = 6000f; h < 11000f; h += 250f)
            {
                TestRunner.Assert(ContrailMath.FormationMargin(h + 250f, 0.4f) >= ContrailMath.FormationMargin(h, 0.4f) - 1e-3f, $"margin rises with altitude at {h} m");
                TestRunner.Assert(ContrailMath.FormationMargin(h, 0.9f) >= ContrailMath.FormationMargin(h, 0.3f) - 1e-3f, $"margin rises with humidity at {h} m");
            }
        });

        TestRunner.Run("Lifetime: short in dry air, persistent once ice-saturated, continuous and capped", () =>
        {
            TestRunner.AssertNear(8f, ContrailMath.Lifetime(0f), 1e-4f, "bone dry");
            TestRunner.Assert(ContrailMath.Lifetime(0.35f) < 12f, "clear sky trails are short");
            TestRunner.AssertNear(ContrailMath.Lifetime(1f), ContrailMath.Lifetime(0.9999f), 0.05f, "continuous at ice saturation");
            TestRunner.AssertNear(ContrailMath.MaxLifetime, ContrailMath.Lifetime(1.3f), 1e-4f, "supersaturated reaches the cap");
            TestRunner.AssertNear(ContrailMath.MaxLifetime, ContrailMath.Lifetime(9f), 1e-4f, "clamped");
            TestRunner.AssertNear(8f, ContrailMath.Lifetime(float.NaN), 1e-4f, "NaN guarded");
            float previous = 0f;
            for (int i = 0; i <= 20; i++)
            {
                float life = ContrailMath.Lifetime(i * 0.1f);
                TestRunner.Assert(life >= previous, $"monotonic at RHi {i * 0.1f}");
                previous = life;
            }
            TestRunner.Assert(ContrailMath.IceSaturation(10000f, 0.6f) > 0.6f, "air at -50 C is closer to ice than water saturation");
        });

        TestRunner.Run("Cruise humidity follows the weather below and dries out in the stratosphere", () =>
        {
            float clear = ContrailMath.CruiseHumidity(0f, 0f, 10000f);
            float overcast = ContrailMath.CruiseHumidity(1f, 0f, 10000f);
            float storm = ContrailMath.CruiseHumidity(1f, 1f, 10000f);
            TestRunner.Assert(clear < 0.3f && overcast > clear && storm >= overcast, "cover and rain raise humidity");
            TestRunner.Assert(storm <= 1f && ContrailMath.CruiseHumidity(-5f, -5f, 10000f) >= 0.05f, "range clamped");
            TestRunner.Assert(ContrailMath.CruiseHumidity(1f, 0f, 16000f) < 0.5f * overcast, "stratosphere is dry");
            TestRunner.Assert(ContrailMath.Lifetime(ContrailMath.IceSaturation(10000f, overcast)) > 90f, "overcast cruise level gives persistent trails");
            TestRunner.Assert(ContrailMath.Lifetime(ContrailMath.IceSaturation(10000f, clear)) < 15f, "clear cruise level gives short trails");
            TestRunner.AssertFinite(ContrailMath.CruiseHumidity(float.NaN, float.NaN, float.NaN), "NaN guarded");
        });

        TestRunner.Run("Wake: elliptic vortex spacing and a sink rate that grows with weight", () =>
        {
            TestRunner.AssertNear(MathF.PI / 4f * 40f, ContrailMath.VortexSpacing(40f), 1e-3f, "b0 = pi/4 span");
            TestRunner.AssertNear(MathF.PI / 4f * 14f, ContrailMath.VortexSpacing(float.NaN), 1e-3f, "invalid span falls back");
            float heavy = ContrailMath.SinkRate(250000f, 0.41f, 240f, 60f);
            float fighter = ContrailMath.SinkRate(15000f, 0.41f, 250f, 10f);
            float light = ContrailMath.SinkRate(5000f, 0.41f, 250f, 14f);
            TestRunner.AssertNear(1.8f, heavy, 0.2f, "heavy jet sinks ~1.8 m/s");
            TestRunner.Assert(fighter > light, "heavier airframe for its span sinks faster");
            TestRunner.Assert(ContrailMath.SinkRate(1e9f, 0.41f, 25f, 6f) <= 4f, "capped");
            TestRunner.Assert(ContrailMath.SinkRate(1f, 1f, 300f, 75f) >= 0.15f, "floored");
            TestRunner.AssertNear(0.6f, ContrailMath.SinkRate(0f, 0.41f, 240f, 30f), 1e-4f, "unknown mass default");
            TestRunner.AssertNear(0.6f, ContrailMath.SinkRate(9000f, float.NaN, 240f, 30f), 1e-4f, "NaN density default");
        });

        TestRunner.Run("Slot layout: rings outlive every trail, indices fit 16 bits, budgets fit the slots", () =>
        {
            TestRunner.Assert(ContrailMath.SegmentsPerSlot * ContrailMath.FastestInterval > ContrailMath.MaxLifetime, "a live quad is never overwritten");
            TestRunner.Assert(ContrailMath.MaxVertices <= 65535, "UInt16 indices");
            TestRunner.AssertEqual(ContrailMath.MaxSlots * ContrailMath.SegmentsPerSlot * 4, ContrailMath.HeadBase, "four corners per ring segment");
            TestRunner.AssertEqual(ContrailMath.HeadBase + ContrailMath.MaxSlots * 4, ContrailMath.MaxVertices, "one live head quad per slot after the rings");
            TestRunner.AssertNear(ContrailMath.FastestInterval, ContrailMath.EmitInterval(1f), 1e-5f, "full quality emits fastest");
            TestRunner.AssertNear(ContrailMath.SlowestInterval, ContrailMath.EmitInterval(0.5f), 1e-5f, "half quality emits slowest");
            TestRunner.AssertNear(ContrailMath.SlowestInterval, ContrailMath.EmitInterval(float.NaN), 1e-5f, "NaN quality guarded");
            TestRunner.Assert(ContrailMath.SlotBudget(0.5f) < ContrailMath.SlotBudget(1f), "quality raises the budget");
            TestRunner.Assert(ContrailMath.SlotBudget(5f) <= ContrailMath.MaxSlots, "budget fits the slots");
        });

        TestRunner.Run("Breaks: normal steps join, pauses and teleports start a new run", () =>
        {
            const float interval = 0.25f;
            TestRunner.Assert(!ContrailMath.IsBreak(interval, 250f * interval, 250f, interval), "normal step joins");
            TestRunner.Assert(!ContrailMath.IsBreak(0.6f, 150f, 250f, interval), "a late frame still joins");
            TestRunner.Assert(ContrailMath.IsBreak(3f, 750f, 250f, interval), "a long pause breaks");
            TestRunner.Assert(ContrailMath.IsBreak(interval, 5000f, 250f, interval), "a teleport breaks");
            TestRunner.Assert(ContrailMath.IsBreak(-0.1f, 10f, 250f, interval), "time going backwards breaks");
            TestRunner.Assert(ContrailMath.IsBreak(float.NaN, 10f, 250f, interval), "NaN gap breaks");
            TestRunner.Assert(ContrailMath.IsBreak(interval, float.NaN, 250f, interval), "NaN distance breaks");
        });

        TestRunner.Run("Slot scores favour the player's own trail, strength and nearness", () =>
        {
            TestRunner.Assert(ContrailMath.SlotScore(0.5f, 5000f, true) > ContrailMath.SlotScore(1f, 5000f, false), "own trail wins");
            TestRunner.Assert(ContrailMath.SlotScore(1f, 1000f, false) > ContrailMath.SlotScore(1f, 20000f, false), "near beats far");
            TestRunner.Assert(ContrailMath.SlotScore(1f, 1000f, false) > ContrailMath.SlotScore(0.3f, 1000f, false), "strong beats weak");
            TestRunner.AssertEqual(0f, ContrailMath.SlotScore(0f, 10f, true), "no strength, no claim");
            TestRunner.AssertFinite(ContrailMath.SlotScore(1f, float.NaN, false), "NaN distance guarded");
        });

        TestRunner.Run("Shared helpers: span fallback, near fade and FIFO RingPush", () =>
        {
            TestRunner.AssertNear(24f, ContrailMath.NormalizeSpan(24f, 5f), 1e-4f, "uses definition width");
            TestRunner.AssertNear(20f, ContrailMath.NormalizeSpan(0f, 10f), 1e-4f, "falls back to diameter");
            TestRunner.AssertNear(6f, ContrailMath.NormalizeSpan(0.5f, 1f), 1e-4f, "tiny span clamped");
            TestRunner.AssertNear(75f, ContrailMath.NormalizeSpan(180f, 60f), 1e-4f, "oversize clamped");
            TestRunner.AssertNear(14f, ContrailMath.NormalizeSpan(float.NaN, float.NaN), 1e-4f, "invalid fallback");
            TestRunner.AssertEqual(0f, ContrailMath.NearFade(1f), "inside near fade");
            TestRunner.AssertEqual(1f, ContrailMath.NearFade(100f), "past near fade");

            const int cap = 8;
            int[] ring = new int[cap];
            int start = 0, count = 0;
            for (int v = 0; v < 25; v++)
            {
                ContrailMath.RingPush(ref start, ref count, 5, cap, out int slot);
                ring[slot] = v;
                TestRunner.Assert(count <= 5, "count capped at maxCount");
            }
            TestRunner.AssertEqual(5, count, "final count");
            for (int i = 0; i < count; i++)
                TestRunner.AssertEqual(20 + i, ring[(start + i) % cap], $"FIFO wrapped value {i}");
        });

        TestRunner.Run("Sunset ramp, horizon dip, twilight lift and dusk silhouette", () =>
        {
            TestRunner.AssertNear(0f, ContrailMath.HorizonDipDeg(0f), 1e-4f, "sea level dip");
            TestRunner.Assert(ContrailMath.HorizonDipDeg(10000f) > 3.0f && ContrailMath.HorizonDipDeg(10000f) < 3.4f, "10 km dip ~3.2 deg");
            ContrailMath.SunColorAtContrail(15f, out float wr, out float wg, out float wb);
            TestRunner.AssertNear(3f, wr + wg + wb, 1e-3f, "daylight white");
            ContrailMath.SunColorAtContrail(5f, out float cr, out float cg, out float cb);
            TestRunner.Assert(cr > cg && cg > cb, "cream/gold warm shift at +5 deg");
            ContrailMath.SunColorAtContrail(1.5f, out float or, out float og, out float ob);
            TestRunner.Assert(or > 0.9f && og < cg && ob < cb, "orange deepens at +1.5 deg");
            ContrailMath.SunColorAtContrail(-0.75f, out float pr, out float pg, out float pb);
            TestRunner.Assert(pr > pg && pb > pg, "pink/rose at -0.75 deg");
            ContrailMath.SunColorAtContrail(-2.25f, out float dr, out float dg, out float db);
            TestRunner.Assert(dr > dg && dg > db && dr < pr, "deep orange/red at -2.25 deg");
            ContrailMath.SunColorAtContrail(-4f, out float sr, out float sg, out float sb);
            TestRunner.Assert(sb > sg && sg > sr && sb < 0.5f, "blue-grey silhouette below -3 deg");
            ContrailMath.SunColorAtContrail(float.NaN, out float nr, out float ng, out float nb);
            TestRunner.AssertNear(3f, nr + ng + nb, 1e-3f, "NaN elevation defaults white");
            TestRunner.AssertEqual(0f, ContrailMath.TwilightLift(-4f), "no twilight lift below contrail horizon");
            TestRunner.Assert(ContrailMath.TwilightLift(0f) > 0.2f, "contrail lit after ground sunset");
            TestRunner.AssertEqual(0f, ContrailMath.TwilightLift(12f), "no extra lift in full day");
            TestRunner.AssertEqual(0f, ContrailMath.SilhouetteMix(0f), "no silhouette in lit sky");
            TestRunner.AssertNear(1f, ContrailMath.SilhouetteMix(-4f), 1e-4f, "dusk contrail silhouette active");
            TestRunner.AssertEqual(0f, ContrailMath.SilhouetteMix(-9f), "silhouette fades out by deep night");
            TestRunner.AssertEqual(0f, ContrailMath.SilhouetteMix(float.NaN), "NaN silhouette guarded");
        });

        TestRunner.Run("Contrails stay one GPU-aged mesh: append-only writes, no particles or trail renderers", () =>
        {
            string source = System.IO.File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "Contrails.cs"));
            TestRunner.Assert(source.Contains("SetVertexBufferData(quad"), "writes one quad per segment");
            TestRunner.Assert(source.Contains("SetFloatArray(EpochId"), "stolen slots retire their old quads on the GPU");
            TestRunner.Assert(source.Contains("\"Boscali/Contrail\""), "uses the bundled contrail shader");
            TestRunner.Assert(source.Contains("CloudDeckPolicy.IsBehindDeck"), "sorts behind the cloud deck from below");
            TestRunner.Assert(!source.Contains("Shader.Find"), "no Shader.Find (stripped shaders)");
            TestRunner.Assert(!source.Contains("ParticleSystem") && !source.Contains("TrailRenderer") && !source.Contains("LineRenderer"), "no per-trail renderers");
            TestRunner.Assert(!source.Replace("GetWind()", "").Contains("GetWind("), "uniform wind only, no per-node turbulence");

            TestRunner.Assert(source.Contains("plane.nozzles is { Length: > 0 }"), "nozzles come from the aircraft's own list (the player's jet un-parents its parts)");
        });

        TestRunner.EndSuite();
    }
}
