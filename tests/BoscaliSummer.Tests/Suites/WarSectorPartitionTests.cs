using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Tests dynamic strategic sector partitioning, capture hysteresis, border geometry, and v14 snapshot round-trips.</summary>
internal static class WarSectorPartitionTests
{
    private const byte Blu = 1, Red = 2;

    public static void Run()
    {
        TestRunner.BeginSuite("War Sector Partitioning, Capture Rules, Borders & Snapshot v14");

        TestRunner.Run("N=1..9 produces N single-zone contiguous sectors with valid names and anchors", () =>
        {
            for (int n = 1; n <= 9; n++)
            {
                (Zone[] zones, Link[] links) = MakeGrid(n, cols: Math.Min(n, 4));
                var part = WarSectorPartitioner.Partition(zones, links);
                TestRunner.AssertEqual(n, part.Sectors.Count, $"N={n} -> {n} sectors");
                AssertValidPartition(zones, links, part, $"N={n}");
            }
        });

        TestRunner.Run("N=12, N=58, N=96 produce 10-20 contiguous sectors anchored on airfields or fortresses", () =>
        {
            foreach (int n in new[] { 12, 58, 96 })
            {
                (Zone[] zones, Link[] links) = MakeGrid(n, cols: n == 12 ? 4 : n == 58 ? 8 : 12);
                var part = WarSectorPartitioner.Partition(zones, links);
                TestRunner.Assert(part.Sectors.Count >= 10 && part.Sectors.Count <= 20, $"N={n} count={part.Sectors.Count} in [10,20]");
                int airSectors = 0, fortSectors = 0;
                foreach (Sector s in part.Sectors)
                {
                    if (s.AnchorKind == WarSectorAnchorKind.Airfield) airSectors++;
                    else if (s.AnchorKind == WarSectorAnchorKind.Fortress) fortSectors++;
                    else TestRunner.Assert(false, $"N={n}: unexpected AnchorKind {s.AnchorKind}");
                }
                int expectedAir = 0;
                for (int zi = 0; zi < zones.Length; zi++)
                    if (zones[zi].Kind == WarZoneKind.Airbase) expectedAir++;
                if (expectedAir <= 20)
                    TestRunner.AssertEqual(expectedAir, airSectors, $"N={n}: every land airbase gets its own Airfield sector");
                TestRunner.AssertEqual(part.Sectors.Count, airSectors + fortSectors, $"N={n}: 100% anchored by Airfield or Fortress");
                AssertValidPartition(zones, links, part, $"N={n}");
                TestRunner.Assert(part.SectorLinks.Count > 0, $"N={n} collapsed sector links > 0");
            }
        });

        TestRunner.Run("3-island archipelago preserves distinct island anchors across sea links", () =>
        {
            var zones = new List<Zone>();
            var links = new List<Link>();
            int id = 1, lid = 1;
            for (int isl = 0; isl < 3; isl++)
            {
                float ox = isl * 35000f;
                int a = id++, b = id++, c = id++, d = id++;
                zones.Add(new Zone(a, $"Isl{isl}AB", WarZoneKind.Airbase, ox, 0f, owner: (byte)(isl == 0 ? Blu : Red)));
                zones.Add(new Zone(b, $"Isl{isl}Fac", WarZoneKind.Factory, ox + 2500f, 0f, owner: (byte)(isl == 0 ? Blu : Red)));
                zones.Add(new Zone(c, $"Isl{isl}Port", WarZoneKind.Port, ox + 5000f, 0f, owner: (byte)(isl == 0 ? Blu : Red)));
                zones.Add(new Zone(d, $"Isl{isl}Town", WarZoneKind.Town, ox + 2500f, 2500f, owner: (byte)(isl == 0 ? Blu : Red)));
                links.Add(new Link(lid++, a, b, lengthM: 2500f));
                links.Add(new Link(lid++, b, c, lengthM: 2500f));
                links.Add(new Link(lid++, b, d, lengthM: 2500f));
                links.Add(new Link(lid++, a, d, lengthM: 3500f));
            }
            links.Add(new Link(lid++, 3, 5, lengthM: 30000f, isSeaOrAirFallback: true));
            links.Add(new Link(lid++, 7, 9, lengthM: 30000f, isSeaOrAirFallback: true));

            var part = WarSectorPartitioner.Partition(zones, links);
            int s0 = part.ZoneToSectorId[1], s1 = part.ZoneToSectorId[5], s2 = part.ZoneToSectorId[9];
            TestRunner.Assert(s0 != s1 && s1 != s2 && s0 != s2, "each qualifying island gets its own anchor sector");
            AssertValidPartition(zones, links, part, "3-island");
        });

        TestRunner.Run("airbase-poor map partitions cleanly with towns and factories", () =>
        {
            var zones = new Zone[16];
            var links = new List<Link>();
            for (int i = 0; i < 16; i++)
            {
                WarZoneKind kind = (i % 5 == 0) ? WarZoneKind.Factory : WarZoneKind.Town;
                zones[i] = new Zone(i + 1, $"Hamlet{i}", kind, (i % 4) * 3000f, (i / 4) * 3000f, owner: (byte)(i < 8 ? Blu : Red));
                if (i % 4 > 0) links.Add(new Link(links.Count + 1, i, i + 1, lengthM: 3000f));
                if (i >= 4) links.Add(new Link(links.Count + 1, i - 3, i + 1, lengthM: 3000f));
            }
            var part = WarSectorPartitioner.Partition(zones, links);
            TestRunner.Assert(part.Sectors.Count >= 10 && part.Sectors.Count <= 20, $"airbase-poor count={part.Sectors.Count}");
            foreach (Sector s in part.Sectors)
                TestRunner.Assert(s.AnchorKind == WarSectorAnchorKind.Fortress, "airbase-poor sector anchored by Fortress");
            AssertValidPartition(zones, links, part, "airbase-poor");
        });

        TestRunner.Run("duplicate names deduplicate to unique strict-ASCII sector names", () =>
        {
            var zones = new Zone[10];
            var links = new List<Link>();
            for (int i = 0; i < 10; i++)
            {
                zones[i] = new Zone(i + 1, "Outpost", WarZoneKind.Town, i * 3500f, 0f, owner: Blu);
                if (i > 0) links.Add(new Link(i, i, i + 1, lengthM: 3500f));
            }
            var part = WarSectorPartitioner.Partition(zones, links);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Sector s in part.Sectors)
            {
                TestRunner.Assert(names.Add(s.Name), $"unique sector name '{s.Name}'");
                foreach (char c in s.Name) TestRunner.Assert(c >= 32 && c < 127, $"ASCII sector name '{s.Name}'");
                foreach (char c in s.Code) TestRunner.Assert(c >= 32 && c < 127, $"ASCII sector code '{s.Code}'");
            }
        });

        TestRunner.Run("partitioning is strictly deterministic across shuffled zone and link input orders", () =>
        {
            (Zone[] zones, Link[] links) = MakeGrid(28, cols: 7);
            var p1 = WarSectorPartitioner.Partition(zones, links);

            var rng = new Random(1337);
            var zShuf = (Zone[])zones.Clone();
            var lShuf = (Link[])links.Clone();
            for (int i = zShuf.Length - 1; i > 0; i--) { int j = rng.Next(i + 1); (zShuf[i], zShuf[j]) = (zShuf[j], zShuf[i]); }
            for (int i = lShuf.Length - 1; i > 0; i--) { int j = rng.Next(i + 1); (lShuf[i], lShuf[j]) = (lShuf[j], lShuf[i]); }
            var p2 = WarSectorPartitioner.Partition(zShuf, lShuf);

            TestRunner.AssertEqual(p1.Sectors.Count, p2.Sectors.Count, "same sector count");
            for (int i = 0; i < p1.Sectors.Count; i++)
            {
                TestRunner.AssertEqual(p1.Sectors[i].Id, p2.Sectors[i].Id, $"sector {i} id");
                TestRunner.AssertEqual(p1.Sectors[i].AnchorZoneId, p2.Sectors[i].AnchorZoneId, $"sector {i} anchor");
                TestRunner.AssertEqual(p1.Sectors[i].Name, p2.Sectors[i].Name, $"sector {i} name");
                TestRunner.AssertEqual(p1.Sectors[i].ZoneIds.Length, p2.Sectors[i].ZoneIds.Length, $"sector {i} size");
            }
        });

        TestRunner.Run("EvaluateSectorTargetOwner enforces majority and Airbase-anchor encirclement rule", () =>
        {
            var ab = new Zone(1, "Base", WarZoneKind.Airbase, 0, 0, owner: Red);
            var t1 = new Zone(2, "T1", WarZoneKind.Town, 1000, 0, owner: Blu);
            var t2 = new Zone(3, "T2", WarZoneKind.Town, 2000, 0, owner: Blu);
            var f1 = new Zone(4, "F1", WarZoneKind.Factory, 3000, 0, owner: Blu);
            // Weight: AB=3 (Red), T1=1+T2=1+F1=2=4 (Blu). 4/7 = 57% < 75% -> Red keeps anchor hold!
            byte owner = ZoneCaptureRules.EvaluateSectorTargetOwner(new[] { ab, t1, t2, f1 }, 1, out bool all);
            TestRunner.AssertEqual((byte)0, owner, "57% non-airbase weight blocked by intact Airbase anchor");
            TestRunner.Assert(!all, "not all owned");

            // Add 2 more factories: Blu = 8, Red = 3 -> 8/11 = 72.7% < 75%
            var f2 = new Zone(5, "F2", WarZoneKind.Factory, 4000, 0, owner: Blu);
            var f3 = new Zone(6, "F3", WarZoneKind.Factory, 5000, 0, owner: Blu);
            TestRunner.AssertEqual((byte)0, ZoneCaptureRules.EvaluateSectorTargetOwner(new[] { ab, t1, t2, f1, f2, f3 }, 1, out _), "72.7% still below 75%");

            // Add 1 more town: Blu = 9, Red = 3 -> 9/12 = 75% AND >=2 non-airbase zones -> encirclement succeeds!
            var t3 = new Zone(7, "T3", WarZoneKind.Town, 6000, 0, owner: Blu);
            TestRunner.AssertEqual(Blu, ZoneCaptureRules.EvaluateSectorTargetOwner(new[] { ab, t1, t2, f1, f2, f3, t3 }, 1, out _), "75% encirclement flips Airbase sector");

            // Intact Fortress anchor holds like an Airbase; once breached, >50% majority flips it.
            var fortCore = new Zone(10, "Fort", WarZoneKind.Town, 0, 0, owner: Red);
            var z1 = new Zone(11, "Z1", WarZoneKind.Town, 1000, 0, owner: Blu);
            var z2 = new Zone(12, "Z2", WarZoneKind.Town, 2000, 0, owner: Blu);
            TestRunner.AssertEqual((byte)0,
                ZoneCaptureRules.EvaluateSectorTargetOwner(new[] { fortCore, z1, z2 }, 10, out _, anchorIsFortressIntact: true, fortressOwner: Red),
                "66.7% blocked by intact Fortress anchor");
            TestRunner.AssertEqual(Blu,
                ZoneCaptureRules.EvaluateSectorTargetOwner(new[] { fortCore, z1, z2 }, 10, out _, anchorIsFortressIntact: false, fortressOwner: Red),
                "66.7% flips once Fortress is breached");
        });

        TestRunner.Run("StepSectorCapture enforces 18s hold, 0.5x decay, 6s grace, and 0s hold for 1-zone sector", () =>
        {
            var sec = new Sector(1, "S1", "Test 1", WarSectorArchetype.None, 1, new[] { 1, 2, 3 }, Array.Empty<int>(), 0f, 0f, 0, 0, 0) { Owner = Red };
            TestRunner.Assert(!ZoneCaptureRules.StepSectorCapture(sec, Blu, false, zoneCount: 3, dtSeconds: 10f, gameTime: 10f), "10s < 18s hold");
            TestRunner.AssertNear(10f, sec.CaptureHoldSeconds, 1e-3f, "hold accumulated");
            TestRunner.Assert(!ZoneCaptureRules.StepSectorCapture(sec, 0, false, zoneCount: 3, dtSeconds: 4f, gameTime: 14f), "disrupted decays");
            TestRunner.AssertNear(8f, sec.CaptureHoldSeconds, 1e-3f, "0.5x dt decay: 10 - 2 = 8");
            TestRunner.Assert(ZoneCaptureRules.StepSectorCapture(sec, Blu, false, zoneCount: 3, dtSeconds: 10f, gameTime: 24f), "8+10=18s flips");
            TestRunner.AssertEqual(Blu, sec.Owner, "flipped to Blu");

            // Within 6s grace window, partial flip is blocked (even for 18s), 100% ownership bypasses grace.
            TestRunner.Assert(!ZoneCaptureRules.StepSectorCapture(sec, Red, false, zoneCount: 3, dtSeconds: 18f, gameTime: 26f), "6s grace blocks partial counter-flip");
            TestRunner.Assert(ZoneCaptureRules.StepSectorCapture(sec, Red, true, zoneCount: 3, dtSeconds: 18f, gameTime: 26f), "100% bypasses grace");

            // 1-zone sector flips immediately (0s hold).
            var single = new Sector(2, "S2", "Test 2", WarSectorArchetype.None, 2, new[] { 2 }, Array.Empty<int>(), 0f, 0f, 0, 0, 0) { Owner = Red };
            TestRunner.Assert(ZoneCaptureRules.StepSectorCapture(single, Blu, true, zoneCount: 1, dtSeconds: 0.5f, gameTime: 100f), "1-zone sector flips in 0s");
            TestRunner.AssertEqual(Blu, single.Owner, "single-zone owner updated");
        });

        TestRunner.Run("SectorBorders maps tiles, extracts contiguous edges, and paints RGBA32 tint", () =>
        {
            var tiles = new ControlTiles(
                worldX: 24000f, worldZ: 24000f,
                new[]
                {
                    new ControlTown { X = 0f, Z = 0f, Holder = 1 },
                    new ControlTown { X = 6000f, Z = 0f, Holder = -1 },
                    new ControlTown { X = 0f, Z = 6000f, Holder = 1 },
                    new ControlTown { X = 6000f, Z = 6000f, Holder = -1 },
                },
                isLand: null);
            int[] map = SectorBorders.MapTilesToSectors(tiles, new[] { 1, 2, 1, 2 });
            TestRunner.AssertEqual(tiles.Columns * tiles.Rows, map.Length, "tile map size matches grid");

            WarSectorBorderEdge[] edges = SectorBorders.Extract(tiles, map, smoothChaikin: true, includeCoast: false);
            TestRunner.Assert(edges.Length > 0, "border edges extracted between sectors 1 and 2");
            foreach (WarSectorBorderEdge e in edges)
                TestRunner.Assert(e.SectorA != e.SectorB, "shared internal edges culled");

            (int w, int h) = SectorBorders.TintSize(24000f, 24000f, maxPx: 128);
            var rgba = new byte[w * h * 4];
            SectorBorders.BuildTintPixels(tiles, map, new byte[] { 0, Blu, Red }, Blu, w, h, rgba);
            int nonZeroAlpha = 0;
            for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] > 0) nonZeroAlpha++;
            TestRunner.Assert(nonZeroAlpha > 0, "RGBA32 tint painted land pixels");

            // D-SEC-11: contested sector paints distinct ControlZones hex-grid pixels; uncontested stays smooth.
            var towns = new[]
            {
                new ControlTown { X = 0f, Z = 0f, Holder = 1 },
                new ControlTown { X = 6000f, Z = 0f, Holder = -1 },
                new ControlTown { X = 0f, Z = 6000f, Holder = 1 },
                new ControlTown { X = 6000f, Z = 6000f, Holder = -1 },
            };
            var contestedControl = new ControlZones(tiles, towns);
            var contestedRgba = new byte[w * h * 4];
            SectorBorders.BuildTintPixels(
                tiles, map, new byte[] { 0, Blu, Red }, Blu, w, h, contestedRgba,
                contestedControl: contestedControl,
                contestedBySectorId: new[] { false, true, false });

            int contestedDiffs = 0, uncontestedDiffs = 0;
            (ushort[] picTile, byte[] picRim) = tiles.Picture();
            (int picW, int picH) = ControlTiles.PictureSize(tiles.WorldX, tiles.WorldZ);
            for (int py = 0; py < h; py++)
            {
                int sy = Math.Clamp((int)((py + 0.5f) * picH / h), 0, picH - 1);
                for (int px = 0; px < w; px++)
                {
                    int sx = Math.Clamp((int)((px + 0.5f) * picW / w), 0, picW - 1);
                    int src = sy * picW + sx;
                    if (picRim[src] == ControlTiles.Water) continue;
                    int tileIdx = picTile[src];
                    int sec = tileIdx < map.Length ? map[tileIdx] : 0;
                    int off = (py * w + px) * 4;
                    bool same = rgba[off] == contestedRgba[off] &&
                                rgba[off + 1] == contestedRgba[off + 1] &&
                                rgba[off + 2] == contestedRgba[off + 2] &&
                                rgba[off + 3] == contestedRgba[off + 3];
                    if (same) continue;
                    if (sec == 1) contestedDiffs++;
                    else if (sec == 2) uncontestedDiffs++;
                }
            }
            TestRunner.Assert(contestedDiffs > 0, "contested sector renders distinct hex-grid pixels");
            TestRunner.AssertEqual(0, uncontestedDiffs, "uncontested sector remains smooth and unchanged");
        });

        TestRunner.Run("SectorControlCache caches topology and safe sectors and masks ThreatMap to land", () =>
        {
            var towns = new[]
            {
                new ControlTown { X = -4000f, Z = -4000f, Holder = 1 },
                new ControlTown { X = 4000f, Z = -4000f, Holder = 1 },
                new ControlTown { X = -4000f, Z = 4000f, Holder = -1 },
                new ControlTown { X = 4000f, Z = 4000f, Holder = -1 },
            };
            var tiles = new ControlTiles(
                worldX: 24000f, worldZ: 24000f, towns,
                isLand: (x, z) => x * x + z * z <= 9500f * 9500f);
            int[] townSectors = { 1, 2, 3, 4 };
            var control = new ControlZones(tiles, towns);
            byte[] owners = { 0, Blu, Blu, Red, Red };
            bool[] contested = { false, true, false, false, false };
            bool[] allSafe = { false, false, false, false, false };
            int[] stamps = { 0, 1, 0, 0, 0 };

            (int w, int h) = SectorBorders.TintSize(24000f, 24000f, maxPx: 128);
            var outBuf = new Color32[w * h];
            var smoothBuf = new Color32[w * h];
            var beforeThreat = new Color32[w * h];

            // Verify contested hex grid differs in sector 1 while safe sector 2 stays smooth.
            var smoothCache = new SectorControlCache();
            smoothCache.Compose(tiles, townSectors, owners, allSafe, stamps, Blu, 0, 0.35f, false, control, null, smoothBuf, w, h);

            var cache = new SectorControlCache();
            bool changed0 = cache.Compose(tiles, townSectors, owners, contested, stamps, Blu, 0, 0.35f, false, control, null, outBuf, w, h);
            TestRunner.Assert(changed0, "initial compose populates output buffer");
            TestRunner.AssertEqual(1, cache.TotalTopologyRebuilds, "initial compose builds topology once");
            TestRunner.AssertEqual(4, cache.LastRepaintedSectors, "initial compose paints all 4 sectors");

            (ushort[] picTile, byte[] picRim) = tiles.Picture();
            (int picW, int picH) = ControlTiles.PictureSize(tiles.WorldX, tiles.WorldZ);
            int[] tileSectors = SectorBorders.MapTilesToSectors(tiles, townSectors);
            int sec1HexDiffs = 0, sec2Diffs = 0;
            for (int py = 0; py < h; py++)
            {
                int sy = Math.Clamp((int)((py + 0.5f) * picH / h), 0, picH - 1);
                for (int px = 0; px < w; px++)
                {
                    int sx = Math.Clamp((int)((px + 0.5f) * picW / w), 0, picW - 1);
                    int src = sy * picW + sx;
                    if (picRim[src] == ControlTiles.Water) continue;
                    int sec = picTile[src] < tileSectors.Length ? tileSectors[picTile[src]] : 0;
                    int dst = py * w + px;
                    bool same = outBuf[dst].r == smoothBuf[dst].r &&
                                outBuf[dst].g == smoothBuf[dst].g &&
                                outBuf[dst].b == smoothBuf[dst].b &&
                                outBuf[dst].a == smoothBuf[dst].a;
                    if (same) continue;
                    if (sec == 1) sec1HexDiffs++;
                    else if (sec == 2) sec2Diffs++;
                }
            }
            TestRunner.Assert(sec1HexDiffs > 0, "contested sector paints distinct hex-grid pixels");
            TestRunner.AssertEqual(0, sec2Diffs, "safe sector remains smooth");

            // Selection switch (2 -> 3) repaints ONLY 2 sectors.
            cache.Compose(tiles, townSectors, owners, contested, stamps, Blu, 2, 0.35f, false, control, null, outBuf, w, h);
            bool selChanged = cache.Compose(tiles, townSectors, owners, contested, stamps, Blu, 3, 0.35f, false, control, null, outBuf, w, h);
            TestRunner.Assert(selChanged, "selection switch updates output");
            TestRunner.AssertEqual(1, cache.TotalTopologyRebuilds, "selection switch does not rebuild topology");
            TestRunner.AssertEqual(2, cache.LastRepaintedSectors, "selection switch repaints only 2 sectors");
            TestRunner.Assert(cache.LastSkippedSafeSectors >= 2, "selection switch skips unchanged sectors");

            // Contested capture update repaints ONLY 1 sector.
            stamps[1] = 2;
            bool capChanged = cache.Compose(tiles, townSectors, owners, contested, stamps, Blu, 3, 0.35f, false, control, null, outBuf, w, h);
            TestRunner.Assert(capChanged, "contested stamp change updates output");
            TestRunner.AssertEqual(1, cache.TotalTopologyRebuilds, "capture update does not rebuild topology");
            TestRunner.AssertEqual(1, cache.LastRepaintedSectors, "capture update repaints only contested sector");
            TestRunner.AssertEqual(3, cache.LastSkippedSafeSectors, "capture update skips all 3 safe sectors");

            // Threat-only update repaints 0 sectors and modifies 0 ocean pixels.
            Array.Copy(outBuf, beforeThreat, outBuf.Length);
            var threat = new ThreatMap();
            threat.Add(0f, 0f, 40f);
            threat.Add(8500f, 0f, 40f);
            bool threatChanged = cache.Compose(tiles, townSectors, owners, contested, stamps, Blu, 3, 0.35f, false, control, threat, outBuf, w, h);
            TestRunner.Assert(threatChanged, "threat update composites threat layer");
            TestRunner.AssertEqual(1, cache.TotalTopologyRebuilds, "threat update does not rebuild topology");
            TestRunner.AssertEqual(0, cache.LastRepaintedSectors, "threat-only update repaints 0 sectors");
            TestRunner.AssertEqual(4, cache.LastSkippedSafeSectors, "threat-only update skips all 4 sectors");

            int landDiffs = 0, oceanDiffs = 0;
            for (int py = 0; py < h; py++)
            {
                int sy = Math.Clamp((int)((py + 0.5f) * picH / h), 0, picH - 1);
                for (int px = 0; px < w; px++)
                {
                    int sx = Math.Clamp((int)((px + 0.5f) * picW / w), 0, picW - 1);
                    int src = sy * picW + sx;
                    int dst = py * w + px;
                    bool same = outBuf[dst].r == beforeThreat[dst].r &&
                                outBuf[dst].g == beforeThreat[dst].g &&
                                outBuf[dst].b == beforeThreat[dst].b &&
                                outBuf[dst].a == beforeThreat[dst].a;
                    if (same) continue;
                    if (picRim[src] == ControlTiles.Water) oceanDiffs++;
                    else landDiffs++;
                }
            }
            TestRunner.Assert(landDiffs > 0, "threat update paints land pixels");
            TestRunner.AssertEqual(0, oceanDiffs, "threat update modifies 0 ocean pixels");
        });

        TestRunner.Run("WarModel v14 sector snapshot round-trips static/dynamic state and FOW-redacts enemy", () =>
        {
            (Zone[] zones, Link[] links) = MakeGrid(14, cols: 7);
            var server = new WarModel();
            server.SetGraph(zones, links, gameTime: 42f);
            int sid1 = server.Sectors[0].Id;
            server.SetSectorOrder(Blu, sid1, WarSectorOrderKind.Attack);
            server.SetSectorOrder(Red, sid1, WarSectorOrderKind.Reserve);

            SectorStaticSnapshot[] sStat = server.ExportStaticSectors();
            SectorLinkStaticSnapshot[] lStat = server.ExportStaticSectorLinks();
            WarSectorSnapshot[] sDyn = server.ExportDynamicSectors(viewerSide: Blu);
            WarSectorOrderSnapshot[] orders = server.ExportSectorOrders();
            TestRunner.Assert(sStat.Length >= 8 && lStat.Length > 0 && sDyn.Length == sStat.Length, "exports populated");

            WarModelSnapshot full = server.ExportSnapshot(includeStaticGraph: true);
            WarModelSnapshot filtered = WarModel.FilterSnapshotForViewer(full, viewerSide: Blu);
            for (int i = 0; i < filtered.SectorOrders.Length; i++)
                TestRunner.AssertEqual(Blu, filtered.SectorOrders[i].Side, "FOW hides enemy sector orders");
            if (filtered.Pools != null)
                for (int i = 0; i < filtered.Pools.Length; i++)
                    TestRunner.AssertEqual(Blu, filtered.Pools[i].Side, "FOW redacts enemy pools");
            if (filtered.Sides != null)
                for (int i = 0; i < filtered.Sides.Length; i++)
                    TestRunner.AssertEqual(Blu, filtered.Sides[i].Side, "FOW redacts enemy sides");

            // Verify FilterDeltaForViewer also redacts enemy pools/sides/orders.
            var delta = new WarModelDelta
            {
                Pools = new[] { new WarPoolSnapshot { Side = Blu, Balance = 100f }, new WarPoolSnapshot { Side = Red, Balance = 200f } },
                SidesChanged = true,
                Sides = new[] { new WarSideSnapshot { Side = Blu }, new WarSideSnapshot { Side = Red } },
                SectorOrdersChanged = true,
                SectorOrders = new[] { new WarSectorOrderSnapshot { Side = Blu, SectorId = sid1, Order = WarSectorOrderKind.Attack }, new WarSectorOrderSnapshot { Side = Red, SectorId = sid1, Order = WarSectorOrderKind.Reserve } },
            };
            WarModelDelta fDelta = WarModel.FilterDeltaForViewer(delta, viewerSide: Blu, server);
            TestRunner.AssertEqual(1, fDelta.Pools.Length, "delta pools redacted to viewer side");
            TestRunner.AssertEqual(Blu, fDelta.Pools[0].Side, "delta pool belongs to viewer");
            TestRunner.AssertEqual(1, fDelta.Sides.Length, "delta sides redacted to viewer side");
            TestRunner.AssertEqual(1, fDelta.SectorOrders.Length, "delta orders redacted to viewer side");

            var client = new WarModel();
            client.SetGraph(zones, links, gameTime: 0f);
            client.ApplyDynamicSectors(sDyn);
            client.ApplySectorOrders(filtered.SectorOrders);
            TestRunner.AssertEqual(WarSectorOrderKind.Attack, client.GetSectorOrder(Blu, sid1), "friendly order synced");
            TestRunner.AssertEqual(WarSectorOrderKind.Garrison, client.GetSectorOrder(Red, sid1), "enemy order redacted");
            TestRunner.Assert(client.TryGetSector(sid1, out Sector cSec) && cSec.Owner == server.Sectors[0].Owner, "sector owner synced");
        });

        TestRunner.EndSuite();
    }

    private static (Zone[], Link[]) MakeGrid(int n, int cols)
    {
        var zones = new Zone[n];
        var links = new List<Link>();
        for (int i = 0; i < n; i++)
        {
            int c = i % cols, r = i / cols;
            WarZoneKind kind = i == 0 || i == n - 1 ? WarZoneKind.Airbase
                : i % 5 == 0 ? WarZoneKind.Factory
                : i % 7 == 0 ? WarZoneKind.Port
                : WarZoneKind.Town;
            byte owner = c < cols / 2 ? Blu : Red;
            zones[i] = new Zone(i + 1, $"Zone{i + 1}", kind, c * 4000f, r * 4000f, owner: owner, strength: 0.7f);
            if (c > 0) links.Add(new Link(links.Count + 1, i, i + 1, lengthM: 4000f));
            if (r > 0) links.Add(new Link(links.Count + 1, i - cols + 1, i + 1, lengthM: 4000f));
        }
        return (zones, links.ToArray());
    }

    private static void AssertValidPartition(IReadOnlyList<Zone> zones, IReadOnlyList<Link> links, WarSectorPartitioner.PartitionResult part, string label)
    {
        var seenZones = new HashSet<int>();
        var adj = new Dictionary<int, List<int>>();
        foreach (Zone z in zones) adj[z.Id] = new List<int>();
        foreach (Link l in links)
        {
            adj[l.ZoneA].Add(l.ZoneB);
            adj[l.ZoneB].Add(l.ZoneA);
        }
        foreach (Sector s in part.Sectors)
        {
            TestRunner.Assert(s.ZoneIds.Length > 0, $"{label}: sector {s.Id} non-empty");
            var member = new HashSet<int>(s.ZoneIds);
            TestRunner.Assert(member.Contains(s.AnchorZoneId), $"{label}: sector {s.Id} contains its anchor");
            foreach (int zid in s.ZoneIds)
                TestRunner.Assert(seenZones.Add(zid), $"{label}: zone {zid} assigned once");

            // BFS contiguity check inside the sector.
            var visited = new HashSet<int> { s.AnchorZoneId };
            var q = new Queue<int>();
            q.Enqueue(s.AnchorZoneId);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                foreach (int nb in adj[cur])
                    if (member.Contains(nb) && visited.Add(nb)) q.Enqueue(nb);
            }
            TestRunner.AssertEqual(member.Count, visited.Count, $"{label}: sector {s.Id} is contiguous");
        }
        TestRunner.AssertEqual(zones.Count, seenZones.Count, $"{label}: all zones partitioned");
    }
}
