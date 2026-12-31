using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Aurena's sky and the aloft plant file. Run by <see cref="MapCodecTests"/>.</summary>
internal static class AurenaSkyTests
{
    private const float Latitude = 20f, SparkHour = 20.5f, MoonHour = 16.5f;

    private static AurenaSky At(float hour) =>
        new AurenaSky(AurenaSky.SunAt(hour, Latitude), AurenaSky.Pole(Latitude), hour, SparkHour, MoonHour, new Vec3(1f, .8f, .55f));

    public static void Run()
    {
        TestRunner.Run("AurenaSky: matches aurena.js (node, latitude 20, spark 20.5, moon 16.5)", () =>
        {
            // Sun colour rgb, day, spark xyz, white, key xyz, key is the sun, key colour rgb, moon xyz, stars xyzw, night glow.
            (float Hour, float[] Values)[] reference =
            {
            (5.6f, new[] { 0.000000f, 0.000000f, 0.000000f, 0.031279f, -0.669347f, -0.582989f, 0.460541f, 0.000000f, -0.669347f, -0.582989f, 0.460541f, 0.000000f, 0.000000f, 0.000000f, 0.000000f, 0.281992f, -0.935328f, 0.213640f, 0.000000f, 0.254170f, 0.698328f, 0.669131f, 0.977467f }),
            (7f, new[] { 3.255460f, 2.094308f, 0.915604f, 1.000000f, -0.372117f, -0.764372f, 0.526559f, 0.000000f, 0.965926f, 0.243210f, -0.088521f, 1.000000f, 3.255460f, 2.094308f, 0.915604f, 0.604425f, -0.780948f, 0.157450f, 0.000000f, 0.208209f, 0.572049f, 0.793353f, 0.000000f }),
            (12f, new[] { 3.493045f, 2.617667f, 1.571247f, 1.000000f, 0.771447f, -0.476435f, 0.421758f, 0.000000f, 0.000000f, 0.939693f, -0.342020f, 1.000000f, 3.493045f, 2.617667f, 1.571247f, 0.917299f, 0.316293f, -0.241913f, 0.000000f, 0.000000f, 0.000000f, 1.000000f, 0.000000f }),
            (17.75f, new[] { 2.782451f, 1.273860f, 0.274762f, 0.702016f, 0.641139f, 0.766808f, -0.030745f, 1.000000f, -0.997859f, 0.061459f, -0.022369f, 1.000000f, 2.782451f, 1.273860f, 0.274762f, -0.319150f, 0.842735f, -0.433522f, 0.000000f, -0.233802f, -0.642367f, 0.729864f, 0.000000f }),
            (18.5f, new[] { 0.000000f, 0.000000f, 0.000000f, 0.001769f, 0.486194f, 0.871145f, -0.068720f, 1.000000f, 0.486194f, 0.871145f, -0.068720f, 0.000000f, 0.124779f, 0.139752f, 0.164708f, -0.496438f, 0.767251f, -0.406048f, 0.000000f, -0.257144f, -0.706498f, 0.659346f, 0.999924f }),
            (20.4f, new[] { 0.000000f, 0.000000f, 0.000000f, 0.000000f, 0.025454f, 0.993250f, -0.113163f, 1.000000f, 0.025454f, 0.993250f, -0.113163f, 0.000000f, 0.125000f, 0.140000f, 0.165000f, -0.846567f, 0.446741f, -0.289392f, 0.000000f, -0.304742f, -0.837272f, 0.453990f, 1.000000f }),
            (2f, new[] { 0.000000f, 0.000000f, 0.000000f, 0.000000f, -0.964068f, 0.199086f, 0.175889f, 0.751084f, -0.964068f, 0.199086f, 0.175889f, 0.000000f, 0.093886f, 0.105152f, 0.123929f, -0.604425f, -0.780948f, 0.157450f, 0.000000f, 0.330366f, 0.907673f, 0.258819f, 1.000000f }),
            };
            foreach (var (hour, want) in reference)
            {
                AurenaSky s = At(hour);
                float[] got =
                {
                    s.Colour.X, s.Colour.Y, s.Colour.Z, s.Day, s.Spark.X, s.Spark.Y, s.Spark.Z, s.White, s.Key.X, s.Key.Y, s.Key.Z, s.Night ? 0f : 1f,
                    s.KeyColour.X, s.KeyColour.Y, s.KeyColour.Z, s.Moon.X, s.Moon.Y, s.Moon.Z, s.Stars.X, s.Stars.Y, s.Stars.Z, s.StarsW, s.Glow,
                };
                TestRunner.AssertEqual(want.Length, got.Length, "values");
                for (int i = 0; i < want.Length; i++) TestRunner.AssertNear(want[i], got[i], 2e-5f, "value " + i + " at " + hour);
            }
        });

        TestRunner.Run("MapManifest: gravity, sky and aloft are optional and checked", () =>
        {
            const string plain = "{\"id\":\"x\",\"prefabName\":\"bs.x\",\"displayName\":\"X\",\"sizeX\":81920,\"sizeY\":81920," +
                "\"gridX\":16,\"gridY\":16,\"offsetX\":80000,\"offsetY\":80000,\"biome\":\"tropical\",\"strips\":[{\"surface\":\"asphalt\"}]";
            MapManifest m = MapManifest.Parse(plain + "}");
            TestRunner.Assert(m.Problem() == null && m.gravity == 1f && m.sky == null && m.aloft == null, "without the keys: as before");
            m = MapManifest.Parse(plain + ",\"gravity\":0.3,\"sky\":{},\"aloft\":{\"hash\":\"0123456789abcdef\",\"gas\":{\"level\":120}}}");
            TestRunner.Assert(m.Problem() == null, "a map with its own sky: " + m.Problem());
            TestRunner.Assert(m.gravity == .3f && m.sky.spark == SparkHour && m.sky.moon == MoonHour && m.sky.aurora == .7f && m.sky.sun.Length == 3 &&
                m.aloft.hash == "0123456789abcdef" && m.aloft.gas.level == 120f && m.aloft.gas.thick == 75f, "values and defaults");
            foreach (string bad in new[] { "\"gravity\":0.01", "\"gravity\":3", "\"sky\":{\"spark\":25}", "\"sky\":{\"moon\":-1}", "\"sky\":{\"aurora\":2}",
                "\"sky\":{\"haze\":0}", "\"sky\":{\"sun\":[1]}", "\"sky\":{\"sun\":[NaN,1,1]}", "\"sky\":{},\"aloft\":{\"gas\":{\"thick\":0}}", "\"sky\":{},\"aloft\":{\"hash\":\"0123\"}",
                "\"sky\":{},\"aloft\":{\"hash\":\"0123456789abcdeg\"}", "\"aloft\":{}" })
                TestRunner.Assert(MapManifest.Parse(plain + "," + bad + "}").Problem() != null, "refused: " + bad);
        });
    }
}
