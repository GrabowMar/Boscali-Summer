using System;
using System.IO;
using System.Linq;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class MapCodecTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("22. Map & Relief Lossless Codecs");

        TestRunner.Run("Scenery_ALevelReachesFartherInAZoomedCamera", () =>
        {
            TestRunner.Assert(Math.Abs(SceneryCells.Zoom(60f) - 1f) < .001f && SceneryCells.Zoom(90f) == 1f, "a wide camera changes nothing");
            TestRunner.Assert(Math.Abs(SceneryCells.Zoom(20f) - 3.274f) < .01f, "at 20 degrees a house is 3.3 times as large");
            TestRunner.Assert(!float.IsInfinity(SceneryCells.Zoom(0f)), "a camera without a lens yet");
        });
        TestRunner.Run("A ring train stands at its stops, never jumps and is back after a lap", () =>
        {
            TestRunner.Assert(MapMotion.Turned(0, 1440, 12) == 0f && MapMotion.Turned(19.9, 1440, 12) == 0f, "it stands at the first stop");
            TestRunner.Assert(Math.Abs(MapMotion.Turned(5 * 120 + 10, 1440, 12) - 150f) < .001f, "ten minutes on it stands at the sixth");
            TestRunner.Assert(Math.Abs(MapMotion.Turned(1440 * 7 + 10, 1440, 12)) < .001f, "after seven laps it stands where it began");
            TestRunner.Assert(Math.Abs(MapMotion.Turned(237.6 / 4, -237.6f, 0) - 270f) < .001f, "a lap below 0 runs the other way");
            foreach (var (lap, stops) in new[] { (1440f, 12), (-1440f, 12), (-237.6f, 0) })
                for (double t = 0; t < 1500; t += .02)
                {
                    float step = Math.Abs(MapMotion.Turned(t + .02, lap, stops) - MapMotion.Turned(t, lap, stops));
                    TestRunner.Assert(Math.Min(step, 360 - step) < .0305f, "no more than 500 km/h at " + t);   // .0303 degrees of a ring of 5,250 m in 20 ms
                }
        });

        TestRunner.Run("A goods train comes out again at the start of its line, a lift goes there and back", () =>
        {
            TestRunner.Assert(MapMotion.Along(0, 36, 16800, -54, false) == 16746f, "the last wagon is still in the shed at the end");
            TestRunner.Assert(Math.Abs(MapMotion.Along(100, 36, 16800, 1500, false) - 5100f) < .01f, "100 s at 36 m/s");
            TestRunner.Assert(MapMotion.Along(0, 14, 630, 0, true) == 0f && Math.Abs(MapMotion.Along(45, 14, 630, 0, true) - 630f) < .01f && Math.Abs(MapMotion.Along(90, 14, 630, 0, true)) < .01f, "up in 45 s, down in 45 s");
            for (double t = 0; t < 200; t += .02)
                TestRunner.Assert(Math.Abs(MapMotion.Along(t + .02, 14, 630, 400, true) - MapMotion.Along(t, 14, 630, 400, true)) < 1.5f * 14 * .02f + .001f, "a lift never jumps at " + t);
        });

        TestRunner.Run("MapHeightCodec BSHG round-trips R16 edges, wraparound and ridges bit-exact", () =>
        {
            const int res = 64;
            var samples = new ushort[res * res];
            var rng = new Random(1337);
            for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                int i = y * res + x;
                samples[i] = i == 0 ? (ushort)0 : i == 1 ? (ushort)65535 : i == 2 ? (ushort)32768
                    : (ushort)Math.Clamp(12000 + x * 41 + y * 57 + rng.Next(-120, 121), 0, 65535);
            }
            byte[] encoded = MapHeightCodec.EncodeR16(samples, res);
            TestRunner.Assert(MapHeightCodec.IsCompressed(encoded), "BSHG magic detected");
            TestRunner.Assert(encoded.Length < samples.Length * 2, "BSHG shrinks smooth heightfield");

            ushort[] decoded = MapHeightCodec.DecodeR16(encoded, out int outRes);
            TestRunner.AssertEqual(res, outRes, "decoded res");
            TestRunner.AssertEqual(samples.Length, decoded.Length, "decoded length");
            for (int i = 0; i < samples.Length; i++)
                TestRunner.AssertEqual(samples[i], decoded[i], $"sample mismatch at {i}");

            byte[] encodedV2 = MapHeightCodec.EncodeR16Planar(samples, res);
            TestRunner.Assert(MapHeightCodec.IsCompressed(encodedV2), "BSHG v2 magic detected");
            TestRunner.AssertEqual((int)MapHeightCodec.VersionPlanar, (int)BitConverter.ToUInt16(encodedV2, 4), "BSHG v2 version");
            ushort[] decodedV2 = MapHeightCodec.DecodeR16(encodedV2, out int outResV2);
            TestRunner.AssertEqual(res, outResV2, "decoded v2 res");
            for (int i = 0; i < samples.Length; i++)
                TestRunner.AssertEqual(samples[i], decodedV2[i], $"v2 sample mismatch at {i}");

            // Also verify raw DeflateStream BSHG v2 path (matches Rust bsmap-baker output).
            int n = res * res;
            var rawPlanes = new byte[n * 2];
            for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                int i = y * res + x;
                int pred = x == 0 ? (y == 0 ? 0 : samples[i - res])
                    : y == 0 ? samples[i - 1]
                    : Math.Clamp(samples[i - 1] + samples[i - res] - samples[i - res - 1], 0, 65535);
                int diff = unchecked((short)(samples[i] - pred));
                ushort zz = (ushort)((diff << 1) ^ (diff >> 15));
                rawPlanes[i] = (byte)(zz >> 8);
                rawPlanes[n + i] = (byte)(zz & 0xFF);
            }
            using var dms = new MemoryStream();
            using (var ds = new System.IO.Compression.DeflateStream(dms, System.IO.Compression.CompressionLevel.Optimal, true))
                ds.Write(rawPlanes, 0, rawPlanes.Length);
            byte[] defPayload = dms.ToArray();
            var defBshg = new byte[MapHeightCodec.HeaderBytes + defPayload.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(MapHeightCodec.Magic), 0, defBshg, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(MapHeightCodec.VersionPlanar), 0, defBshg, 4, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(res), 0, defBshg, 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(defPayload.Length), 0, defBshg, 12, 4);
            Buffer.BlockCopy(defPayload, 0, defBshg, MapHeightCodec.HeaderBytes, defPayload.Length);
            ushort[] decodedDef = MapHeightCodec.DecodeR16(defBshg, out int outResDef);
            TestRunner.AssertEqual(res, outResDef, "deflate v2 res");
            for (int i = 0; i < samples.Length; i++)
                TestRunner.AssertEqual(samples[i], decodedDef[i], $"deflate v2 mismatch at {i}");

            // Reject invalid BSHG version
            var bad = (byte[])encodedV2.Clone();
            bad[4] = 99;
            bool threw = false;
            try { MapHeightCodec.DecodeR16(bad, out _); } catch (InvalidDataException) { threw = true; }
            TestRunner.Assert(threw, "invalid BSHG version rejected");
        });

        TestRunner.Run("MapForestCodec BSF1 v2 round-trips 3D XYZ within 6.25 cm and exposes XZ capacity", () =>
        {
            var xyzIn = new float[] { -500.25f, 4123.5f, 210.75f, 1200.0f, 6800.125f, -340.5f, 0f, 5200.0f, 0f };
            byte[] packed = MapForestCodec.EncodePositions3D(xyzIn, 3);
            TestRunner.Assert(MapForestCodec.IsCompressed(packed), "BSF1 v2 magic detected");
            TestRunner.AssertEqual((int)MapForestCodec.Version3D, (int)BitConverter.ToUInt16(packed, 4), "BSF1 v2 version");
            TestRunner.AssertEqual(3, MapForestCodec.Count(packed), "3D plant count");
            float[] decoded = MapForestCodec.DecodeXYZ(packed, null, out int count);
            TestRunner.AssertEqual(3, count, "decoded 3D count");
            bool foundMid = false;
            for (int i = 0; i < count; i++)
                if (Math.Abs(decoded[i * 3] - 0f) < 0.07f && Math.Abs(decoded[i * 3 + 1] - 5200f) < 0.07f && Math.Abs(decoded[i * 3 + 2] - 0f) < 0.07f)
                    foundMid = true;
            TestRunner.Assert(foundMid, "3D Y preserved without TerrainField");
            float[] xz = MapForestCodec.DecodeXZ(packed, out int xzCount, out float sink);
            TestRunner.AssertEqual(3, xzCount, "v2 DecodeXZ count");
            TestRunner.AssertEqual(0f, sink, "v2 DecodeXZ sink");
            TestRunner.AssertEqual(6, xz.Length, "v2 DecodeXZ len");
        });

        TestRunner.Run("CaveSight decodes BSCZ Deflate-compressed visibility table identically to raw", () =>
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(1); bw.Write(1); bw.Write(1); // nx, ny, nz
            bw.Write(1); bw.Write(1); bw.Write(8); // cubes, openings, parts
            bw.Write(0f); bw.Write(0f); bw.Write(0f); bw.Write(100f);
            bw.Write((ushort)1); // index[0] -> cube 0
            bw.Write((byte)CaveSight.Daylight); bw.Write((byte)128); bw.Write((byte)200);
            for (int i = 0; i < 6; i++) bw.Write(i == 4 ? 1f : 0f); // opening way
            bw.Write((byte)0b0000_0101); // cube 0 sees parts 0 and 2
            bw.Write((byte)0b0000_0010); // opening 0 sees part 1
            byte[] raw = ms.ToArray();
            byte[] compressed = CaveSight.EncodeCompressed(raw);
            var sight = new CaveSight(compressed);
            TestRunner.AssertEqual(1, sight.Openings, "openings");
            TestRunner.AssertEqual(8, sight.Parts, "parts");
            TestRunner.Assert(sight.Has(0, CaveSight.Daylight), "daylight flag");
            TestRunner.Assert(sight.Sees(0, 0) && sight.Sees(0, 2) && !sight.Sees(0, 1), "cube visibility bits");
            TestRunner.Assert(sight.SeenThrough(0, 1) && !sight.SeenThrough(0, 0), "opening visibility bits");
        });

        TestRunner.Run("MapForestCodec BSF1 round-trips XZ within 6.25 cm and reconstructs Y = Height - sink", () =>
        {
            const int res = 32;
            var samples = new ushort[res * res];
            for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
                samples[y * res + x] = (ushort)(10000 + x * 200 + y * 300);
            var field = new TerrainField(samples, res, 20f, -100f, 1000f);

            var xz = new float[] { -120.1f, 84.3f, 45.7f, -200.4f, 0f, 0f, 199.9f, 188.2f };
            byte[] packed = MapForestCodec.EncodePositions(xz, 4, 1.0f);
            TestRunner.Assert(MapForestCodec.IsCompressed(packed), "BSF1 magic detected");
            TestRunner.AssertEqual(4, MapForestCodec.Count(packed), "tree count");

            float[] xyz = MapForestCodec.DecodeXYZ(packed, field, out int count);
            TestRunner.AssertEqual(4, count, "decoded count");
            for (int i = 0; i < count; i++)
            {
                float x = xyz[i * 3], y = xyz[i * 3 + 1], z = xyz[i * 3 + 2];
                float expectedY = field.Height(x, z) - 1.0f;
                TestRunner.Assert(Math.Abs(y - expectedY) < 1e-4f, $"tree {i} Y matches field.Height - sink");
            }
            int cap = ForestVisibilityBudget.VisibleCapacityXZ(
                MapForestCodec.DecodeXZ(packed, out int xzCount, out float sink), xzCount, 81920f, 81920f, 6000f);
            TestRunner.AssertEqual(4, cap, "visible capacity covers cluster");
            TestRunner.Assert(Math.Abs(sink - 1.0f) < 1e-6f, "sink preserved");
        });

        TestRunner.Run("MapSceneryCodec BSS1 preserves exact order, seated Y and unseated Y", () =>
        {
            const int res = 32;
            var samples = new ushort[res * res];
            for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
                samples[y * res + x] = (ushort)(20000 + x * 100 + y * 50);
            var field = new TerrainField(samples, res, 20f, -200f, 1200f);

            // 3 records: seated, unseated (floating/sunk), seated street tree at end
            var raw = new byte[3 * 20];
            void Put(int idx, float x, float y, float z, float scale, byte kind, byte variant, ushort yaw)
            {
                int o = idx * 20;
                Buffer.BlockCopy(BitConverter.GetBytes(x), 0, raw, o, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(y), 0, raw, o + 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(z), 0, raw, o + 8, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(scale), 0, raw, o + 12, 4);
                raw[o + 16] = kind;
                raw[o + 17] = variant;
                raw[o + 18] = (byte)yaw;
                raw[o + 19] = (byte)(yaw >> 8);
            }
            Put(0, -100.125f, field.Nearest(-100.125f, 40.25f), 40.25f, 1.25f, 3, 2, 12345);
            Put(1, 55.5f, -12.75f, -80.0f, 0.85f, 7, 1, 54321);
            Put(2, 12.0f, field.Nearest(12.0f, -15.5f), -15.5f, 1.0f, 9, 0, 777);

            byte[] packed = MapSceneryCodec.EncodeFromRaw20(raw, field);
            TestRunner.Assert(MapSceneryCodec.IsCompressed(packed), "BSS1 magic detected");
            TestRunner.AssertEqual(3, SceneryRecord.Count(packed), "scenery count");

            SceneryRecord[] recs = SceneryRecord.DecodeAll(packed, field, out int seated);
            TestRunner.AssertEqual(3, recs.Length, "record count");
            TestRunner.AssertEqual(2, seated, "2 seated, 1 unseated");
            TestRunner.AssertEqual((byte)3, recs[0].kind, "order preserved 0");
            TestRunner.AssertEqual((byte)7, recs[1].kind, "order preserved 1");
            TestRunner.AssertEqual((byte)9, recs[2].kind, "order preserved 2");
            TestRunner.Assert(Math.Abs(recs[0].y - field.Height(recs[0].x, recs[0].z)) < 1e-4f, "rec 0 seated on field");
            TestRunner.Assert(Math.Abs(recs[1].y - (-12.75f)) < 1e-5f, "rec 1 kept exact unseated Y");
            TestRunner.AssertEqual((ushort)54321, recs[1].yaw, "yaw exact");
            TestRunner.Assert(Math.Abs(recs[1].scale - 0.85f) < 0.002f, "scale within 0.001");
        });

        TestRunner.Run("TerrainField.BuildRelief513 computes 513x513 max grid with edge padding", () =>
        {
            const int res = 512;
            var samples = new ushort[res * res];
            // Fill cell (0,0) underwater (-50 m) and cell (10,20) at +100 m
            // floor=-200, span=1000 => -50 m is 0.15*65535=9830, +100 m is 0.30*65535=19661
            for (int i = 0; i < samples.Length; i++) samples[i] = 9830;
            samples[20 * res + 10] = 19661;
            var field = new TerrainField(samples, res, 160f, -200f, 1000f);
            ushort[] grid = field.BuildRelief513();
            TestRunner.AssertEqual(513 * 513, grid.Length, "513x513 grid");
            TestRunner.AssertEqual((ushort)0, grid[0], "sea encodes as 0");
            int expected = (int)Math.Round(((19661 / 65535f * 1000f - 200f) / 0.25f)) + 1;
            TestRunner.AssertEqual((ushort)expected, grid[20 * 513 + 10], "land peak matches 0.25 m encoding");
        });

        TestRunner.Run("TerrainField.BuildRelief513 on a 2:1 map reads only the middle half of the square field's rows", () =>
        {
            const int res = 512;
            var samples = new ushort[res * res];
            for (int i = 0; i < samples.Length; i++) samples[i] = 9830;   // -50 m: sea
            samples[130 * res + 10] = 19661;   // inside the middle half (rows 128..383)
            samples[10 * res + 20] = 19661;    // deep sea beyond the map's north or south edge
            var field = new TerrainField(samples, res, 160f, -200f, 1000f);
            ushort[] grid = field.BuildRelief513(81920f, 40960f);
            int land = 0;
            for (int z = 0; z < 512; z++)
                for (int x = 0; x < 512; x++) if (grid[z * 513 + x] != 0) land++;
            TestRunner.AssertEqual(2, land, "only the in-map peak shows, over two half-row blocks");
            TestRunner.Assert(grid[4 * 513 + 10] != 0 && grid[5 * 513 + 10] != 0, "row 130 lands on grid rows 4 and 5");
            TestRunner.AssertEqual(field.BuildRelief513().Length, grid.Length, "same grid size as the square map");
        });

        TestRunner.Run("Strip.OffLane measures to the lane, not to its ends or its line", () =>
        {
            var strip = new MapManifest.Strip { taxi = new[] { 0f, 5f, 0f, 100f, 5f, 0f, 100f, 5f, 0f, 100f, 5f, 0f } };
            TestRunner.AssertEqual((0f, 19f, 19f), strip.OffLane(50f, 19f), "19 m beside the middle of the lane");
            TestRunner.AssertEqual((21f, 0f, 21f), strip.OffLane(121f, 0f), "21 m past its end");
            TestRunner.Assert(new MapManifest.Strip().OffLane(0f, 0f).metres > 1e6f, "a strip without lanes");
        });

        TestRunner.Run("A helipad that reaches into a taxi lane is moved clear of it, any other stays", () =>
        {
            MapManifest map = MapManifest.Parse("{\"strips\":[{\"taxi\":[0,5,0,0,5,100],\"pad\":[-20,5,50,90]}],\"structures\":[{\"type\":\"Helipad\",\"x\":-20,\"z\":50,\"airbase\":0},"
                + "{\"type\":\"Helipad\",\"x\":42,\"z\":50,\"airbase\":0},{\"type\":\"shelter1\",\"x\":20,\"z\":50,\"airbase\":0},{\"type\":\"Helipad\",\"x\":20,\"z\":50}]}");
            TestRunner.AssertEqual("-33 42 20 20", string.Join(" ", map.structures.Select(s => Math.Round(s.x, 2))), "only the pad 20 m from its field's lane moves");
            TestRunner.AssertEqual("-33 5 50 90", string.Join(" ", map.strips[0].pad.Select(v => Math.Round(v, 2))), "the landing point moves with its pad");
        });

        TestRunner.Run("MapManifest.Problem takes 2:1 and the four squares, refuses other shapes", () =>
        {
            MapManifest Make(float x, float y, int gx, int gy, int ox, int oy) => new MapManifest
            {
                id = "t", prefabName = "t", displayName = "T", biome = "tropical", sizeX = x, sizeY = y,
                gridX = gx, gridY = gy, offsetX = ox, offsetY = oy,
                strips = new[] { new MapManifest.Strip { surface = "paved" }, new MapManifest.Strip { surface = "paved" } },
            };
            TestRunner.AssertEqual(null, Make(40960f, 40960f, 16, 16, 80000, 80000).Problem(), "square 41 km");
            TestRunner.AssertEqual(null, Make(81920f, 81920f, 16, 16, 80000, 80000).Problem(), "square 82 km");
            TestRunner.AssertEqual(null, Make(102400f, 102400f, 18, 18, 90000, 90000).Problem(), "square 102 km");
            TestRunner.AssertEqual(null, Make(163840f, 163840f, 24, 24, 120000, 120000).Problem(), "square 164 km");
            TestRunner.AssertEqual(null, Make(163840f, 81920f, 24, 16, 120000, 80000).Problem(), "2:1 like Ignus");
            TestRunner.Assert(Make(81920f, 163840f, 16, 24, 80000, 120000).Problem() != null, "tall 1:2 is refused");
            TestRunner.Assert(Make(163840f, 40960f, 24, 16, 120000, 80000).Problem() != null, "4:1 is refused");
            TestRunner.Assert(Make(102400f, 81920f, 18, 18, 90000, 90000).Problem() != null, "a mix of two sizes is refused");
            TestRunner.Assert(Make(81920f, 40960f, 16, 16, 80000, 80000).Problem() != null, "small 2:1 is refused");
            TestRunner.Assert(Make(163840f, 81920f, 16, 16, 80000, 80000).Problem() != null, "2:1 on a grid that does not cover it is refused");
        });

        TestRunner.Run("a map's bases stand behind its strips once it is read, and need pads", () =>
        {
            MapManifest map = MapManifest.Parse("{\"strips\":[{\"name\":\"A\",\"surface\":\"asphalt\"}],\"bases\":[{\"name\":\"Float\",\"pads\":[1,12,3,90,30,180]}]}");
            TestRunner.AssertEqual(2, map.strips.Length, "strip and base");
            TestRunner.Assert(!map.strips[0].Based && map.strips[1].Based && map.strips[1].HasAirfieldPlan && map.strips[1].name == "Float", "the base comes last and is built by code");
            map.id = map.prefabName = map.displayName = "m"; map.biome = "tropical"; map.sizeX = map.sizeY = MapManifest.SupportedSize;
            map.gridX = map.gridY = 16; map.offsetX = map.offsetY = 80000;
            TestRunner.AssertEqual(null, map.Problem(), "a base with a pad");
            map.strips[1].pads = new float[5];
            TestRunner.Assert(map.Problem()?.StartsWith("base Float") == true, "a pad short of a number");
        });

        TestRunner.Run("every map is marked unfinished in menus and keeps its name for missions", () =>
        {
            MapManifest map = MapManifest.Parse("{\"displayName\":\"Kaizen\",\"wip\":true}");
            TestRunner.AssertEqual("Kaizen [WIP]", map.MenuName, "in a menu");
            TestRunner.AssertEqual("Kaizen", map.displayName, "in a mission");
            TestRunner.AssertEqual("Tassara [WIP]", MapManifest.Parse("{\"displayName\":\"Tassara\"}").MenuName, "without the flag too");
        });

        TestRunner.Run("MapManifest.Problem takes no strips only on open sea", () =>
        {
            MapManifest Make(int strips, float land) => new MapManifest
            {
                id = "t", prefabName = "t", displayName = "T", biome = "tropical", sizeX = 81920f, sizeY = 81920f,
                gridX = 16, gridY = 16, offsetX = 80000, offsetY = 80000, stats = new MapManifest.Stats { landPercent = land },
                strips = Enumerable.Range(0, strips).Select(_ => new MapManifest.Strip { surface = "paved" }).ToArray(),
            };
            TestRunner.AssertEqual(null, Make(0, 0f).Problem(), "all water, no strips");
            TestRunner.Assert(Make(0, 0.38f).OpenSea && Make(0, 0.38f).Problem() == null, "an island on the horizon, as Clause Nine's map has");
            TestRunner.Assert(Make(0, 0f).OpenSea && !Make(2, 0f).OpenSea && !Make(0, 12f).OpenSea, "only that is open sea");
            TestRunner.Assert(Make(0, 12f).Problem() != null, "land without strips is a broken bake");
            TestRunner.AssertEqual(null, Make(1, 2.3f).Problem(), "one airport for both sides to fight over");
            TestRunner.AssertEqual(null, Make(2, 0f).Problem(), "two strips");
        });

        TestRunner.Run("a helicopter bound for a tower's pad holds its height over the pad, not over the ground", () =>
        {
            TestRunner.AssertEqual(2305f, HighPad.Hold(45f, 2300f, 40f), "45 m over a pad 2,260 m above the ground");
            TestRunner.AssertEqual(45f, HighPad.Hold(45f, 20f, 0f), "a ship's deck stays the game's own business");
            TestRunner.AssertEqual(45f, HighPad.Hold(45f, 0f, 900f), "a pad far below, in a valley");
            TestRunner.Assert(HighPad.Under(2310f, 2300f, 300f) && !HighPad.Under(2331f, 2300f, 300f) && !HighPad.Under(2310f, 2300f, 95f) && HighPad.Under(2300f, 2300f, 80f) && !HighPad.Under(2300f, 2300f, 10f), "it climbs clear of the deck before it slides in, and may settle over it");
        });

        TestRunner.Run("MapManifest.Problem validates water blocks and the tree cap", () =>
        {
            MapManifest.Water Box(float sy = 4f) => new MapManifest.Water { kind = "river", x = 10f, y = 5f, z = -20f, sx = 800f, sy = sy, sz = 90f, yaw = 30f };
            MapManifest Make(MapManifest.Water[] water, int trees = 0, float sizeX = 81920f, float sizeY = 81920f) => new MapManifest
            {
                id = "t", prefabName = "t", displayName = "T", biome = "alpine", sizeX = sizeX, sizeY = sizeY, gridX = 24, gridY = 24,
                offsetX = 120000, offsetY = 120000, water = water, forests = new[] { new MapManifest.Forest { count = trees } },
                strips = new[] { new MapManifest.Strip { surface = "paved" }, new MapManifest.Strip { surface = "paved" } },
            };
            TestRunner.AssertEqual(null, Make(new[] { Box() }).Problem(), "one box");
            TestRunner.AssertEqual(null, Make(new MapManifest.Water[0]).Problem(), "no boxes (old manifests)");
            TestRunner.AssertEqual(null, Make(Enumerable.Range(0, 254).Select(_ => Box()).ToArray()).Problem(), "254 boxes");
            TestRunner.Assert(Make(Enumerable.Range(0, 255).Select(_ => Box()).ToArray()).Problem() != null, "255 boxes");
            TestRunner.Assert(Make(new[] { Box(0f) }).Problem() != null, "zero depth");
            TestRunner.Assert(Make(new[] { Box(-1f) }).Problem() != null, "negative depth");
            MapManifest.Water nan = Box();
            nan.y = float.NaN;
            TestRunner.Assert(Make(new[] { nan }).Problem() != null, "NaN surface");
            MapManifest.Water inf = Box();
            inf.sx = float.PositiveInfinity;
            TestRunner.Assert(Make(new[] { inf }).Problem() != null, "infinite size");
            TestRunner.Assert(Make(new MapManifest.Water[] { null }).Problem() != null, "null box");
            TestRunner.AssertEqual(null, Make(null, 500000).Problem(), "500,000 trees on an 82 km map");
            TestRunner.Assert(Make(null, 500001).Problem() != null, "500,001 trees on an 82 km map");
            TestRunner.AssertEqual(null, Make(null, 1000000, 163840f, 81920f).Problem(), "1,000,000 trees on a 2:1 map");
            TestRunner.AssertEqual(null, Make(null, 0).Problem(), "forests without counts (old manifests)");
            MapManifest small = Make(null, 720000, 40960f, 40960f);
            TestRunner.Assert(small.Problem() != null, "720,000 trees of our own on a 41 km map");
            small.forests[0].mesh = "native:TreeClump1";
            TestRunner.AssertEqual(null, small.Problem(), "720,000 of the game's own clumps on a 41 km map");
            small.forests[0].count++;
            TestRunner.Assert(small.Problem() != null, "720,001 of the game's own clumps");
        });

        TestRunner.Run("ReliefCodec BMZ1 and BDX2 round-trip bit-exact", () =>
        {
            const int side = 33;
            var enc = new ushort[side * side];
            for (int i = 0; i < enc.Length; i++) enc[i] = (ushort)(i % 13 == 0 ? 0 : (i * 17) % 12000);
            byte[] bmz = ReliefCodec.EncodeBmz1(side, 81920f, 81920f, -200f, enc);
            using (var ms = new MemoryStream(bmz))
            {
                bool ok = ReliefCodec.DecodeBmap(ms, side, 0f, out float w, out float h, out float sea, out ushort[] dec);
                TestRunner.Assert(ok, "BMZ1 decoded");
                TestRunner.AssertEqual(81920f, w, "width");
                TestRunner.AssertEqual(81920f, h, "height");
                TestRunner.AssertEqual(-200f, sea, "seaLevel");
                for (int i = 0; i < enc.Length; i++)
                    TestRunner.AssertEqual(enc[i], dec[i], $"bmap sample {i}");
            }

            // BDX2 16x16 with 3 mips: 16x16(16 blk) + 8x8(4 blk) + 4x4(1 blk) = 21 blocks = 168 bytes
            var rawDxt = new byte[21 * 8];
            new Random(42).NextBytes(rawDxt);
            var range = new byte[] { 10, 20, 30, 200, 210, 220 };
            byte[] bdx2 = ReliefCodec.EncodeBdx2(2, 3, 16, 16, 10, range, rawDxt);
            using (var ms = new MemoryStream(bdx2))
            {
                bool ok = ReliefCodec.DecodeBdxt(ms, 10, out int ver, out int mips, out int w, out int h, out byte[] outRange, out byte[] dec);
                TestRunner.Assert(ok, "BDX2 decoded");
                TestRunner.AssertEqual(2, ver, "version");
                TestRunner.AssertEqual(3, mips, "mips");
                TestRunner.AssertEqual(16, w, "width");
                TestRunner.AssertEqual(16, h, "height");
                for (int i = 0; i < 6; i++) TestRunner.AssertEqual(range[i], outRange[i], $"range[{i}]");
                TestRunner.AssertEqual(rawDxt.Length, dec.Length, "dxt1 length");
                for (int i = 0; i < rawDxt.Length; i++) TestRunner.AssertEqual(rawDxt[i], dec[i], $"dxt1 byte {i}");
            }
        });

        TestRunner.Run("MinHeap (road search queue) pops keys in order through interleaved pushes, ties and reuse", () =>
        {
            var heap = new MinHeap<int>();
            var rng = new Random(7);
            for (int round = 0; round < 2; round++)
            {
                var expected = new System.Collections.Generic.List<float>();
                for (int i = 0; i < 2000; i++)
                {
                    if (expected.Count > 0 && rng.Next(3) == 0)
                    {
                        expected.Sort();
                        int item = heap.Pop(out float key);
                        TestRunner.AssertEqual(expected[0], key, "popped key is the minimum");
                        TestRunner.AssertEqual((int)(key * 4f), item, "item travels with its key");
                        expected.RemoveAt(0);
                    }
                    float push = rng.Next(0, 500) * .25f;   // quarter steps repeat, so ties occur
                    heap.Push((int)(push * 4f), push);
                    expected.Add(push);
                }
                expected.Sort();
                TestRunner.AssertEqual(expected.Count, heap.Count, "count");
                foreach (float key in expected)
                {
                    int item = heap.Pop(out float popped);
                    TestRunner.AssertEqual(key, popped, "drain order");
                    TestRunner.AssertEqual((int)(popped * 4f), item, "drained item travels with its key");
                }
                TestRunner.AssertEqual(0, heap.Count, "drained");
                heap.Push(1, 1f);
                heap.Clear();
                TestRunner.AssertEqual(0, heap.Count, "cleared");
            }
        });

        AurenaSkyTests.Run();

        TestRunner.EndSuite();
    }
}
