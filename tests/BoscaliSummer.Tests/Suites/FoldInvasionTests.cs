using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>
/// Offline verification suite for the Aperture / Fold rework: SplitMix64 golden vectors, 200-seed procedural layout sweep,
/// far-pocket off-map placement, non-Euclidean boundary distortion and fold safety, Resonance Tiers, and suspended entry.
/// </summary>
internal static class FoldInvasionTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Fold Invasion & Procedural Dimension");

        TestRunner.Run("SplitMix64 matches pinned golden vector and forks independent streams", () =>
        {
            var rng = new SplitMix64(0UL);
            TestRunner.AssertEqual(0xE220A8397B1DCDAFUL, rng.NextU64(), "SplitMix64(0) output #1");
            TestRunner.AssertEqual(0x6E789E6AA1B965F4UL, rng.NextU64(), "SplitMix64(0) output #2");
            TestRunner.AssertEqual(0x06C45D188009454FUL, rng.NextU64(), "SplitMix64(0) output #3");

            var a = new SplitMix64(42UL);
            var b = new SplitMix64(42UL);
            SplitMix64 aChild1 = a.Fork();
            SplitMix64 aChild2 = a.Fork();
            SplitMix64 bChild1 = b.Fork();
            SplitMix64 bChild2 = b.Fork();

            // Extra draws on child 1 must not alter child 2.
            for (int i = 0; i < 50; i++) aChild1.NextU64();
            TestRunner.AssertEqual(bChild2.NextU64(), aChild2.NextU64(), "forked child streams stay isolated");

            var rangeRng = new SplitMix64(1337UL);
            for (int i = 0; i < 256; i++)
            {
                int bucket = rangeRng.NextInt(7);
                TestRunner.Assert(bucket >= 0 && bucket < 7, "NextInt stays in [0, 7)");
                float f = rangeRng.NextFloat();
                TestRunner.Assert(f >= 0f && f < 1f && float.IsFinite(f), "NextFloat stays in [0, 1)");
            }
        });

        TestRunner.Run("a rock covers from a pulse only on its far side, and the safe altitude is the one the altimeter shows", () =>
        {
            var pulse = new Vec3(0f, 600f, 0f);
            var rock = new Vec3(1000f, 700f, 0f);
            TestRunner.Assert(HellRules.Covered(new Vec3(1150f, 700f, 40f), pulse, rock, 260f), "behind the rock");
            TestRunner.Assert(!HellRules.Covered(new Vec3(850f, 700f, 40f), pulse, rock, 260f), "in front of the rock");
            TestRunner.Assert(!HellRules.Covered(new Vec3(1300f, 700f, 0f), pulse, rock, 260f), "behind it, but too far off");
            TestRunner.AssertEqual(HellRules.AnomalyPulseShownAltitude, HellRules.AnomalyPulseSafeAltitude + HellRules.PocketBaseY, "safe altitude above the sea");
        });

        TestRunner.Run("200-seed procedural FoldLayout sweep passes determinism, archetypes, corridors, and spatial invariants", () =>
        {
            const int seedCount = 200;
            var digests = new HashSet<ulong>();
            var archetypeCounts = new int[3];
            float minObservedAnchorSep = float.PositiveInfinity;
            int minPlateaus = int.MaxValue, maxPlateaus = 0;
            int minMonoliths = int.MaxValue, minRings = int.MaxValue, minCeiling = int.MaxValue;
            int shearCrossSpanSeeds = 0, ringTiltSeeds = 0;

            for (ulong seed = 0; seed < seedCount; seed++)
            {
                FoldLayoutData layout = FoldLayout.Generate(seed);
                FoldLayoutData repeat = FoldLayout.Generate(seed);
                ulong d1 = layout.ComputeDigest();
                ulong d2 = repeat.ComputeDigest();
                TestRunner.AssertEqual(d1, d2, $"seed {seed}: exact determinism across repeated runs");
                digests.Add(d1);

                archetypeCounts[(int)layout.Archetype]++;

                // Entry corridor geometry.
                TestRunner.Assert(layout.EntryCorridorRadius >= FoldLayout.MinCorridorClearance,
                    $"seed {seed}: entry corridor radius >= 500 m");
                TestRunner.AssertNear(1f, layout.EntryForward.Length, 1e-3f, $"seed {seed}: EntryForward is unit vector");
                Vec3 entryStart = layout.EntryPoint;
                Vec3 entryEnd = entryStart + layout.EntryForward * layout.EntryCorridorLength;
                float entryR = MathF.Sqrt(entryStart.X * entryStart.X + entryStart.Z * entryStart.Z);
                TestRunner.Assert(entryR < HellRules.DimensionRadius * HellRules.BoundaryOnsetRatio,
                    $"seed {seed}: entry point sits inside distortion-free airspace");

                // 3 Resonant Anchors on 3 distinct altitude tiers with >= 3200 m separation.
                TestRunner.AssertEqual(HellRules.Anchors, layout.Anchors.Length, $"seed {seed}: 3 anchors");
                TestRunner.AssertEqual(HellRules.Anchors, layout.Tethers.Length, $"seed {seed}: 3 tethers");
                bool[] seenTier = new bool[3];
                for (int i = 0; i < layout.Anchors.Length; i++)
                {
                    FoldAnchorSite a = layout.Anchors[i];
                    TestRunner.Assert(a.AltitudeTier <= 2, $"seed {seed}: valid tier");
                    TestRunner.Assert(!seenTier[a.AltitudeTier], $"seed {seed}: distinct altitude tiers across 3 anchors");
                    seenTier[a.AltitudeTier] = true;
                    TestRunner.Assert(a.Position.Y >= 100f && a.Position.Y <= 900f, $"seed {seed}: anchor Y in [100, 900]");
                    TestRunner.Assert(a.CorridorClearRadius >= FoldLayout.MinCorridorClearance,
                        $"seed {seed}: anchor {i} corridor clear radius >= 500 m");
                    TestRunner.Assert(a.RibPetalCount >= 4 && a.RibPetalCount <= 6,
                        $"seed {seed}: Resonant Anchor {i} has 4..6 flanking obsidian pylons");
                    TestRunner.Assert(float.IsFinite(a.HeartPulsePhase), $"seed {seed}: finite HeartPulsePhase");
                    float ar = MathF.Sqrt(a.Position.X * a.Position.X + a.Position.Z * a.Position.Z);
                    TestRunner.Assert(ar < HellRules.DimensionRadius * 0.65f, $"seed {seed}: anchor {i} well inside rim");

                    for (int j = i + 1; j < layout.Anchors.Length; j++)
                    {
                        float sep = Scalar.Distance2D(a.Position.X, a.Position.Z,
                            layout.Anchors[j].Position.X, layout.Anchors[j].Position.Z);
                        if (sep < minObservedAnchorSep) minObservedAnchorSep = sep;
                        TestRunner.Assert(sep >= FoldLayout.MinAnchorSeparation,
                            $"seed {seed}: anchors {i}&{j} separation {sep:0} m >= {FoldLayout.MinAnchorSeparation} m");
                        TestRunner.Assert(sep > a.PadRadius + layout.Anchors[j].PadRadius + 500f,
                            $"seed {seed}: zero anchor pad overlap");
                    }
                }
                for (int t = 0; t < layout.Tethers.Length; t++)
                {
                    TestRunner.Assert(layout.Tethers[t].SagAmplitude >= 15f && layout.Tethers[t].SagAmplitude <= 50f,
                        $"seed {seed}: horizon tether {t} subtle bow in [15, 50] m");
                }

                // Colossal hollow geodesic fly-through rings: 5-7 hero chain + 4 flanking (>= 9 total), 260-420 m dia.
                TestRunner.Assert(layout.Rings.Length >= 9, $"seed {seed}: at least 9 colossal geodesic fly-through rings");
                if (layout.Rings.Length < minRings) minRings = layout.Rings.Length;
                for (int i = 0; i < layout.Rings.Length; i++)
                {
                    FoldRing ring = layout.Rings[i];
                    TestRunner.Assert(ring.Diameter >= 260f && ring.Diameter <= 420f,
                        $"seed {seed}: ring {i} diameter {ring.Diameter:0.0} m in [260, 420]");
                    TestRunner.Assert(ring.InnerRadius >= 105f, $"seed {seed}: ring {i} flyable inner bore >= 210 m");
                    TestRunner.AssertNear(1f, ring.Axis.Length, 1e-3f, $"seed {seed}: ring {i} unit axis");
                    TestRunner.Assert(ring.RibSpread >= 0.99f && MathF.Abs(ring.CurveTwistDeg) <= 10f,
                        $"seed {seed}: ring {i} architectural geodesic framing in bounds");
                }

                // Stepped brutalist plateaus: bounds, anchor pad parity, bold 220-620 m widths, corridor clearance.
                int anchorPadCount = 0;
                bool hasCrossSpan = false, hasTilt = false;
                if (layout.Plateaus.Length < minPlateaus) minPlateaus = layout.Plateaus.Length;
                if (layout.Plateaus.Length > maxPlateaus) maxPlateaus = layout.Plateaus.Length;
                TestRunner.Assert(layout.Plateaus.Length >= 10, $"seed {seed}: bold plateau count ({layout.Plateaus.Length})");

                for (int i = 0; i < layout.Plateaus.Length; i++)
                {
                    FoldPlateau p = layout.Plateaus[i];
                    TestRunner.Assert(float.IsFinite(p.Center.X) && float.IsFinite(p.Center.Y) && float.IsFinite(p.Center.Z),
                        $"seed {seed}: finite plateau center");
                    TestRunner.Assert(p.Thickness >= 100f && p.Thickness <= 500f,
                        $"seed {seed}: plateau {i} sculpted thickness {p.Thickness:0} m >= 100 m (no thin wafers)");
                    if (!p.IsCrossSpan)
                        TestRunner.Assert(p.Thickness >= 250f,
                            $"seed {seed}: floating island {i} deep rocky thickness {p.Thickness:0} m >= 250 m");
                    float pr = MathF.Sqrt(p.Center.X * p.Center.X + p.Center.Z * p.Center.Z);
                    TestRunner.Assert(pr < layout.Radius * 0.82f, $"seed {seed}: plateau {i} inside boundary distortion onset");
                    if (p.IsCrossSpan) hasCrossSpan = true;
                    if (MathF.Abs(p.TiltXDeg) > 1f || MathF.Abs(p.TiltZDeg) > 1f) hasTilt = true;

                    if (p.IsAnchorPad)
                    {
                        TestRunner.Assert(p.LobeIrregularity <= 0.10f, $"seed {seed}: anchor temple dais stays crisp & walkable");
                        anchorPadCount++;
                        continue;
                    }

                    // Non-anchor plateaus must never obstruct Entry Corridor, Anchor Approach Corridors, Anchor Pads, or Ring bores.
                    float entryDist = FoldLayout.DistancePointToSegment(p.Center, entryStart, entryEnd);
                    TestRunner.Assert(entryDist >= layout.EntryCorridorRadius + p.BoundingRadius - 1f,
                        $"seed {seed}: plateau {i} clears entry corridor ({entryDist:0} m)");
                    for (int a = 0; a < layout.Anchors.Length; a++)
                    {
                        FoldAnchorSite anchor = layout.Anchors[a];
                        float padDist = Scalar.Distance2D(p.Center.X, p.Center.Z, anchor.Position.X, anchor.Position.Z);
                        TestRunner.Assert(padDist >= anchor.PadRadius + p.BoundingRadius + 100f,
                            $"seed {seed}: plateau {i} clears anchor {a} pad");
                        float corrDist = FoldLayout.DistancePointToSegment(p.Center, anchor.CorridorStart, anchor.CorridorEnd);
                        TestRunner.Assert(corrDist >= anchor.CorridorClearRadius + p.BoundingRadius - 1f,
                            $"seed {seed}: plateau {i} clears anchor {a} approach corridor");
                    }
                    for (int ri = 0; ri < layout.Rings.Length; ri++)
                    {
                        float rDist = (p.Center - layout.Rings[ri].Center).Length;
                        TestRunner.Assert(rDist >= layout.Rings[ri].OuterRadius + p.BoundingRadius,
                            $"seed {seed}: plateau {i} clears geodesic ring {ri}");
                    }
                }
                TestRunner.AssertEqual(HellRules.Anchors, anchorPadCount, $"seed {seed}: exactly 3 anchor pads");
                if (layout.Archetype == FoldArchetype.MonolithShear && hasCrossSpan) shearCrossSpanSeeds++;
                if (layout.Archetype == FoldArchetype.ConcentricRiftRings && hasTilt) ringTiltSeeds++;

                // Towering inverted brutalist ceiling monoliths: 350-1100 m tall, top y in [2200, 3800], bottom >= 1950.
                TestRunner.Assert(layout.CeilingTowers.Length >= 10, $"seed {seed}: towering inverted ceiling monoliths >= 10");
                if (layout.CeilingTowers.Length < minCeiling) minCeiling = layout.CeilingTowers.Length;
                for (int i = 0; i < layout.CeilingTowers.Length; i++)
                {
                    FoldCeilingTower c = layout.CeilingTowers[i];
                    TestRunner.Assert(c.TopAnchor.Y >= FoldLayout.CeilingMinTopY && c.TopAnchor.Y <= FoldLayout.CeilingMaxTopY,
                        $"seed {seed}: inverted monolith {i} top Y in [2200, 3800]");
                    TestRunner.Assert(c.DropLength >= FoldLayout.CeilingMinDrop && c.DropLength <= FoldLayout.CeilingMaxDrop,
                        $"seed {seed}: inverted monolith {i} height {c.DropLength:0} m in [350, 1100]");
                    TestRunner.Assert(c.BottomY >= FoldLayout.CeilingMinBottomY - 0.5f,
                        $"seed {seed}: inverted monolith {i} bottom tip >= 1950 m above combat deck");
                    TestRunner.Assert(c.StalkCurvature >= 0.01f && c.StalkCurvature <= 0.12f && c.SegmentCount >= 3 && c.SegmentCount <= 5,
                        $"seed {seed}: inverted monolith {i} architectural skew & tier count in bounds");
                    for (int a = 0; a < layout.Anchors.Length; a++)
                    {
                        float d = Scalar.Distance2D(c.TopAnchor.X, c.TopAnchor.Z,
                            layout.Anchors[a].Position.X, layout.Anchors[a].Position.Z);
                        TestRunner.Assert(d >= layout.Anchors[a].PadRadius + c.BoundingRadiusXZ + 100f,
                            $"seed {seed}: inverted monolith {i} clears anchor {a} vertical beacon");
                    }
                }

                // Towering floating brutalist monoliths (350-1100 m tall, incl. foreground framing canyon monoliths).
                TestRunner.Assert(layout.Monoliths.Length >= 15, $"seed {seed}: towering floating monolith scatter >= 15");
                if (layout.Monoliths.Length < minMonoliths) minMonoliths = layout.Monoliths.Length;
                int canyonFramers = 0;
                for (int i = 0; i < layout.Monoliths.Length; i++)
                {
                    FoldMonolith m = layout.Monoliths[i];
                    TestRunner.Assert(m.Height >= FoldLayout.MonolithMinHeight && m.Height <= FoldLayout.MonolithMaxHeight,
                        $"seed {seed}: floating monolith {i} height {m.Height:0} m in [350, 1100]");
                    TestRunner.Assert(m.CurveLean >= 0.01f && m.CurveLean <= 0.12f && float.IsFinite(m.SwayPhase),
                        $"seed {seed}: floating monolith {i} architectural lean & sway phase in bounds");
                    float rXZ = MathF.Sqrt(m.HalfExtents.X * m.HalfExtents.X + m.HalfExtents.Z * m.HalfExtents.Z);
                    float entryClear = FoldLayout.ClearanceSegmentToVerticalCylinder(m.Center, rXZ, m.HalfExtents.Y, entryStart, entryEnd);
                    TestRunner.Assert(entryClear >= layout.EntryCorridorRadius - 1f,
                        $"seed {seed}: monolith {i} clears entry corridor ({entryClear:0} m >= {layout.EntryCorridorRadius} m)");
                    if (m.Height >= FoldLayout.CanyonMonolithMinHeight && entryClear <= 950f) canyonFramers++;
                    for (int a = 0; a < layout.Anchors.Length; a++)
                    {
                        float corrClear = FoldLayout.ClearanceSegmentToVerticalCylinder(m.Center, rXZ, m.HalfExtents.Y,
                            layout.Anchors[a].CorridorStart, layout.Anchors[a].CorridorEnd);
                        TestRunner.Assert(corrClear >= layout.Anchors[a].CorridorClearRadius - 1f,
                            $"seed {seed}: monolith {i} clears anchor {a} approach corridor ({corrClear:0} m)");
                    }
                    for (int ri = 0; ri < layout.Rings.Length; ri++)
                    {
                        FoldRing ring = layout.Rings[ri];
                        float dxz = System.Math.Max(0f, Scalar.Distance2D(ring.Center.X, ring.Center.Z, m.Center.X, m.Center.Z) - rXZ);
                        float dy = System.Math.Max(0f, MathF.Abs(ring.Center.Y - m.Center.Y) - m.HalfExtents.Y);
                        float rDist = MathF.Sqrt(dxz * dxz + dy * dy);
                        TestRunner.Assert(rDist >= ring.OuterRadius + 60f,
                            $"seed {seed}: monolith {i} clears geodesic ring {ri}");
                    }
                }
                TestRunner.Assert(canyonFramers >= 1, $"seed {seed}: foreground canyon-monoliths frame Entry Vista");
            }

            TestRunner.AssertEqual(seedCount, digests.Count, "all 200 seeds produce distinct Fold layouts");
            for (int a = 0; a < 3; a++)
                TestRunner.Assert(archetypeCounts[a] >= 40,
                    $"archetype {(FoldArchetype)a} well-represented across 200 seeds (count={archetypeCounts[a]})");
            TestRunner.Assert(shearCrossSpanSeeds == archetypeCounts[(int)FoldArchetype.MonolithShear],
                "every MonolithShear seed generates suspended cross-spans");
            TestRunner.Assert(ringTiltSeeds == archetypeCounts[(int)FoldArchetype.ConcentricRiftRings],
                "every ConcentricRiftRings seed generates tilted terraced ring arcs");
            TestRunner.Assert(minObservedAnchorSep >= FoldLayout.MinAnchorSeparation,
                $"minimum anchor separation across 200 seeds ({minObservedAnchorSep:0} m) >= 3200 m");
        });

        TestRunner.Run("HellRules.PickFarPocket places Fold strictly off-map, 64m-aligned, above sea, and float32-crisp", () =>
        {
            var maps = new[]
            {
                (81_920f, 81_920f, true),
                (163_840f, 81_920f, true),
                (163_840f, 163_840f, true),
                (200_000f, 200_000f, false),
            };
            var gates = new[] { (12_000f, 8_000f), (-15_000f, 9_000f), (18_000f, -11_000f), (-5_000f, -5_000f), (float.NaN, 0f) };

            for (int m = 0; m < maps.Length; m++)
            {
                (float mapW, float mapH, bool official) = maps[m];
                float halfX = mapW * 0.5f;
                float halfZ = mapH * 0.5f;
                for (int g = 0; g < gates.Length; g++)
                {
                    (float gx, float gz) = gates[g];
                    HellRules.PickFarPocket(mapW, mapH, gx, gz, HellRules.DimensionRadius, out float cx, out float cy, out float cz);

                    TestRunner.Assert(HellRules.IsOutsideMapBounds(cx, cz, HellRules.DimensionRadius, mapW, mapH),
                        $"map {mapW}x{mapH} gate ({gx},{gz}): entire pocket sits outside playable map");
                    TestRunner.AssertNear(HellRules.PocketBaseY, cy, 1e-4f, "PocketBaseY = 384 m");
                    TestRunner.Assert(cy + HellRules.DimensionFloor >= 200f,
                        "deepest Fold floor stays >= 200 m above infinite global sea level (Y=0)");

                    // Exact multiples of FloatingOrigin.originShiftStep (64 m).
                    TestRunner.AssertNear(0f, MathF.Abs(cx) % HellRules.OriginGridStep, 1e-4f, "cx snapped to 64 m grid");
                    TestRunner.AssertNear(0f, MathF.Abs(cy) % HellRules.OriginGridStep, 1e-4f, "cy snapped to 64 m grid");
                    TestRunner.AssertNear(0f, MathF.Abs(cz) % HellRules.OriginGridStep, 1e-4f, "cz snapped to 64 m grid");

                    // Diagonal clearance from nearest map corner exceeds 220 km (beyond all radar/visual ranges).
                    float dx = MathF.Abs(cx) - halfX;
                    float dz = MathF.Abs(cz) - halfZ;
                    float cornerDist = MathF.Sqrt(dx * dx + dz * dz) - HellRules.DimensionRadius;
                    TestRunner.Assert(cornerDist >= 220_000f,
                        $"map {mapW}x{mapH}: rim-to-map-corner clearance {cornerDist:0} m >= 220 km");

                    // Official maps stay below 2^18 (262,144 m) so GlobalPosition float32 ULP is 1.56 cm everywhere inside The Fold.
                    if (official)
                    {
                        float maxAxis = System.Math.Max(MathF.Abs(cx), MathF.Abs(cz)) + HellRules.DimensionRadius;
                        TestRunner.Assert(maxAxis < 262_144f,
                            $"official map {mapW}x{mapH}: max Fold coordinate {maxAxis:0} m < 262,144 m (1.56 cm ULP)");
                    }

                    // Placed in opposite quadrant from finite gate coordinates.
                    if (float.IsFinite(gx) && gx != 0f)
                        TestRunner.Assert(MathF.Sign(cx) == -MathF.Sign(gx), "cx opposite quadrant from gateX");
                    if (float.IsFinite(gz) && gz != 0f)
                        TestRunner.Assert(MathF.Sign(cz) == -MathF.Sign(gz), "cz opposite quadrant from gateZ");
                }
            }
        });

        TestRunner.Run("Non-Euclidean BoundaryDistortion onset (r > 0.82*R) and TryFold antipodal return stay safe", () =>
        {
            const float R = HellRules.DimensionRadius;
            TestRunner.AssertNear(0f, HellRules.BoundaryDistortion(0f, 1000f, 0f), 1e-6f, "center has 0 distortion");
            TestRunner.AssertNear(0f, HellRules.BoundaryDistortion(R * 0.82f, 1000f, 0f), 1e-6f, "at 0.82*R onset distortion is 0");
            float mid = HellRules.BoundaryDistortion(R * 0.91f, 1000f, 0f);
            TestRunner.Assert(mid > 0.1f && mid < 0.9f, $"at 0.91*R smooth distortion ramps ({mid:0.00})");
            TestRunner.AssertNear(1f, HellRules.BoundaryDistortion(R, 1000f, 0f), 1e-5f, "at rim distortion saturates to 1");
            TestRunner.AssertNear(0f, HellRules.BoundaryDistortion(float.NaN, 1000f, 0f), 1e-6f, "NaN returns 0");

            TestRunner.Assert(HellRules.BoundaryDistortion(0f, HellRules.DimensionFloor + 50f, 0f) > 0f,
                "low-altitude floor approach ramps vertical distortion");
            TestRunner.Assert(HellRules.BoundaryDistortion(0f, HellRules.DimensionCeiling - 100f, 0f) > 0f,
                "high-altitude ceiling approach ramps vertical distortion");

            TestRunner.Assert(!HellRules.TryFold(R * 0.99f, 1500f, 0f, out _), "inside rim does not fold");
            TestRunner.Assert(HellRules.TryFold(R, 200f, 0f, out Vec3 rimReturn), "rim contact folds");
            TestRunner.Assert(rimReturn.X < 0f && MathF.Abs(rimReturn.X) <= R * HellRules.BoundaryFoldInsetRatio + 1f,
                "antipodal fold returns to opposite side at 0.63*R");
            TestRunner.Assert(rimReturn.Y >= HellRules.FoldReturnMinAltitude && rimReturn.Y <= HellRules.FoldReturnMaxAltitude,
                "rim fold lifts low pilot into clear mid-airspace above 900 m plateaus");
            TestRunner.Assert(!HellRules.TryFold(rimReturn.X, rimReturn.Y, rimReturn.Z, out _),
                "folded destination never re-triggers TryFold");
            TestRunner.AssertNear(0f, HellRules.BoundaryDistortion(rimReturn.X, rimReturn.Y, rimReturn.Z), 1e-6f,
                "folded destination lands in 0-distortion zone");

            TestRunner.Assert(HellRules.TryFold(0f, HellRules.DimensionFloor - 1f, 0f, out Vec3 floorReturn), "floor breach folds");
            TestRunner.AssertNear(HellRules.FoldReturnAltitude, floorReturn.Y, 1e-4f, "vertical breach returns at 1500 m safe deck");
            TestRunner.AssertNear(0f, HellRules.BoundaryDistortion(floorReturn.X, floorReturn.Y, floorReturn.Z), 1e-6f,
                "floor fold return has 0 distortion");

            TestRunner.Assert(HellRules.TryFold(0f, HellRules.DimensionCeiling, -R - 200f, out Vec3 cornerReturn),
                "simultaneous rim + ceiling breach resolves in one fold");
            TestRunner.Assert(cornerReturn.Z > 0f && !HellRules.TryFold(cornerReturn.X, cornerReturn.Y, cornerReturn.Z, out _),
                "corner breach resolves cleanly with no second fold");
            TestRunner.Assert(!HellRules.TryFold(float.NaN, 500f, R, out _), "NaN rejected");
        });

        TestRunner.Run("Suspended aerial Aperture entry (140 m AGL, 110 m radius) and Resonance Tier 1..3 math", () =>
        {
            TestRunner.AssertNear(140f, HellRules.ApertureAltitudeAgl, 1e-5f, "ApertureAltitudeAgl = 140 m");
            TestRunner.AssertNear(110f, HellRules.PortalRadius, 1e-5f, "PortalRadius = 110 m");
            TestRunner.Assert(HellRules.EnteredAperture(140f, HellRules.ApertureAltitudeAgl, 0f, HellRules.PortalRadius),
                "dead-center pass at 140 m AGL enters");
            TestRunner.Assert(HellRules.EnteredAperture(245f, HellRules.ApertureAltitudeAgl, 100f, HellRules.PortalRadius),
                "high pass inside suspended cylinder enters");
            TestRunner.Assert(!HellRules.EnteredAperture(20f, HellRules.ApertureAltitudeAgl, 0f, HellRules.PortalRadius),
                "nap-of-earth 20 m AGL flies underneath suspended Aperture");
            TestRunner.Assert(!HellRules.EnteredAperture(300f, HellRules.ApertureAltitudeAgl, 0f, HellRules.PortalRadius),
                "high overflight 300 m AGL clears suspended Aperture");
            TestRunner.Assert(!HellRules.EnteredAperture(140f, HellRules.ApertureAltitudeAgl, 130f, HellRules.PortalRadius),
                "outside 110*1.15=126.5 m horizontal rim misses");

            // Resonance Tier 1..3 from 3 Outer Pylons + bled airbases.
            TestRunner.AssertEqual(1, HellRules.ResonanceTier(0, 0), "0 pylons + 0 bases -> Tier 1");
            TestRunner.AssertEqual(2, HellRules.ResonanceTier(1, 0), "1 pylon + 0 bases -> Tier 2");
            TestRunner.AssertEqual(2, HellRules.ResonanceTier(2, 0), "2 pylons + 0 bases -> Tier 2");
            TestRunner.AssertEqual(2, HellRules.ResonanceTier(0, 2), "0 pylons + 2 bases -> Tier 2");
            TestRunner.AssertEqual(3, HellRules.ResonanceTier(3, 0), "3 pylons + 0 bases -> Tier 3");
            TestRunner.AssertEqual(3, HellRules.ResonanceTier(2, 1), "2 pylons + 1 base -> Tier 3");
            TestRunner.AssertEqual(3, HellRules.ResonanceTier(0, 3), "0 pylons + 3 bases -> Tier 3");

            // Anomaly Pulse interval 32s / 24s / 18s and interior patrols.
            TestRunner.AssertNear(32f, HellRules.AnomalyPulseInterval(1), 1e-5f, "Tier 1 Anomaly Pulse = 32 s");
            TestRunner.AssertNear(24f, HellRules.AnomalyPulseInterval(2), 1e-5f, "Tier 2 Anomaly Pulse = 24 s");
            TestRunner.AssertNear(18f, HellRules.AnomalyPulseInterval(3), 1e-5f, "Tier 3 Anomaly Pulse = 18 s");
            TestRunner.AssertEqual(0, HellRules.InteriorPatrolShards(1), "Tier 1: 0 ambient Shard patrols");
            TestRunner.AssertEqual(1, HellRules.InteriorPatrolShards(2), "Tier 2: 1 ambient Shard patrol");
            TestRunner.AssertEqual(2, HellRules.InteriorPatrolShards(3), "Tier 3: 2 ambient Shard patrols");
            TestRunner.AssertEqual(1, HellRules.AnchorEscalationShards(1), "Anchor 1 broken -> 1 Shard");
            TestRunner.AssertEqual(2, HellRules.AnchorEscalationShards(2), "Anchor 2 broken -> 2 Shards");
            TestRunner.AssertEqual(0, HellRules.AnchorEscalationShards(3), "Anchor 3 broken -> collapse, 0 Shards");

            // 2-unit roster, Breach Pulse caps, and delay scaling.
            TestRunner.AssertEqual("NULL STRIDER", HellRules.GroundUnitName, "single ground unit name");
            TestRunner.AssertEqual("RIFT SHARD", HellRules.AirUnitName, "single flying unit name");
            TestRunner.Assert(HellRules.GroundDonorKeys.Length > 0 && HellRules.AirDonorHints.Length > 0, "donor fallbacks populated");
            TestRunner.Assert(HellRules.PulseGroundToSpawn(0, HellRules.MaxAlive, 3, 2, 0) == 0, "MaxAlive ground cap holds");
            TestRunner.Assert(HellRules.PulseAirToSpawn(4, HellRules.MaxAir, 3, 2, 0) == 0, "MaxAir cap holds");
            TestRunner.Assert(HellRules.PulseDelay(0, 0, 0, 0) > HellRules.PulseDelay(0, 3, 0, 0),
                "destroying Outer Pylons slows Breach Pulses");
            TestRunner.Assert(HellRules.PulseDelay(0, 3, 2, 0) < HellRules.PulseDelay(0, 3, 0, 0),
                "bled airbases accelerate Breach Pulses");
            TestRunner.Assert(HellRules.PulseDelay(0, 3, 0, 2) > HellRules.PulseDelay(0, 3, 0, 0),
                "shattered Anchors slow Breach Pulses");
            TestRunner.Assert(!HellRules.DimensionWon(2) && HellRules.DimensionWon(3), "3 shattered anchors win The Fold");
        });

        TestRunner.EndSuite();
    }
}
