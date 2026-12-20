using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.AirSurvival;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

internal static class AirFormationDirectorTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Theater Air & Helicopter Formations (WarAirDoctrine & AirStationPolicy)");

        TestRunner.Run("All 7 package kinds x Pair2/Flight4/Package6 map cleanly to valid FormationCatalog keys", () =>
        {
            var parseErrors = new List<string>();
            List<FormationDefinition> shippedCatalog = FormationCatalog.Parse(TestRepo.Asset("WingCommand.formations.json"), parseErrors);
            TestRunner.AssertEqual(0, parseErrors.Count, "WingCommand.formations.json parse errors");

            List<FormationDefinition> fallbackCatalog = WarAirDoctrine.BuiltInFallbackCatalog();
            for (int i = 0; i < WarAirDoctrine.RequiredCatalogIds.Length; i++)
            {
                string key = WarAirDoctrine.RequiredCatalogIds[i];
                TestRunner.Assert(FormationCatalog.Find(shippedCatalog, key) != null, $"shipped catalog contains '{key}'");
                TestRunner.Assert(FormationCatalog.Find(fallbackCatalog, key) != null, $"fallback catalog contains '{key}'");
            }

            WarAirPackageKind[] kinds =
            {
                WarAirPackageKind.CapSweep,
                WarAirPackageKind.CasStrike,
                WarAirPackageKind.Sead,
                WarAirPackageKind.EscortedStrike,
                WarAirPackageKind.HeloAttack,
                WarAirPackageKind.HeloGunshipEscort,
                WarAirPackageKind.HeloAirAssault,
            };
            WarFormationSize[] sizes =
            {
                WarFormationSize.Pair2,
                WarFormationSize.Flight4,
                WarFormationSize.Package6,
            };

            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < kinds.Length; k++)
            {
                for (int s = 0; s < sizes.Length; s++)
                {
                    WarAirShapeSpec spec = WarAirDoctrine.ResolveShape(kinds[k], sizes[s]);
                    TestRunner.AssertEqual((int)sizes[s], spec.TotalCount, $"{kinds[k]}/{sizes[s]} total count");
                    TestRunner.Assert(spec.PrimaryCount >= 2, $"{kinds[k]}/{sizes[s]} primary count >= 2");
                    TestRunner.AssertEqual(WarAirDoctrine.IsRotaryKind(kinds[k]), spec.IsRotary, $"{kinds[k]}/{sizes[s]} rotary flag");

                    FormationDefinition primaryDef = FormationCatalog.Find(shippedCatalog, spec.PrimaryFormationId);
                    TestRunner.Assert(primaryDef != null, $"{kinds[k]}/{sizes[s]} primary key '{spec.PrimaryFormationId}' in shipped catalog");
                    usedKeys.Add(spec.PrimaryFormationId);

                    if (spec.HasSplitEscort)
                    {
                        FormationDefinition escortDef = FormationCatalog.Find(shippedCatalog, spec.EscortFormationId);
                        TestRunner.Assert(escortDef != null, $"{kinds[k]}/{sizes[s]} escort key '{spec.EscortFormationId}' in shipped catalog");
                        usedKeys.Add(spec.EscortFormationId);
                    }

                    // Verify every ship slot computes finite, non-colliding poses respecting terrain clearance.
                    float groundY = 1200f;
                    Vec3 leadPos = new Vec3(1000f, spec.IsRotary ? groundY + 120f : groundY + 1500f, 2000f);
                    Vec3 leadVel = new Vec3(0f, 0f, spec.IsRotary ? 60f : 210f);
                    Vec3 leadFwd = Vec3.Forward;

                    var poses = new Vec3[spec.TotalCount];
                    for (int shipIdx = 0; shipIdx < spec.TotalCount; shipIdx++)
                    {
                        WarAirDoctrine.ComputeFormationSlotPose(
                            shippedCatalog,
                            spec,
                            shipIdx,
                            leadPos,
                            leadVel,
                            leadFwd,
                            leaderBankDeg: 25f,
                            groundY: groundY,
                            out Vec3 pos,
                            out Vec3 vel,
                            out float tgtAlt);

                        TestRunner.AssertFinite(pos.X + pos.Y + pos.Z, $"{kinds[k]}/{sizes[s]} ship {shipIdx} pos");
                        TestRunner.AssertFinite(vel.X + vel.Y + vel.Z, $"{kinds[k]}/{sizes[s]} ship {shipIdx} vel");
                        TestRunner.AssertFinite(tgtAlt, $"{kinds[k]}/{sizes[s]} ship {shipIdx} alt");

                        float minClear = spec.IsRotary
                            ? WarAirDoctrine.RotaryTerrainClearanceM
                            : WarAirDoctrine.FixedWingTerrainClearanceM;
                        TestRunner.Assert(pos.Y >= groundY + minClear - 1e-2f,
                            $"{kinds[k]}/{sizes[s]} ship {shipIdx} terrain floor Y={pos.Y} >= {groundY + minClear}");

                        poses[shipIdx] = pos;
                    }

                    for (int a = 0; a < poses.Length; a++)
                    {
                        for (int b = a + 1; b < poses.Length; b++)
                        {
                            float sep = (poses[a] - poses[b]).Length;
                            TestRunner.Assert(sep >= 20f,
                                $"{kinds[k]}/{sizes[s]} ship {a}-{b} 3D separation {sep:F1}m >= 20m");
                        }
                    }
                }
            }

            // Confirm all 14 blueprint FormationCatalog keys are actively exercised by the doctrine table.
            for (int i = 0; i < WarAirDoctrine.RequiredCatalogIds.Length; i++)
            {
                string key = WarAirDoctrine.RequiredCatalogIds[i];
                TestRunner.Assert(usedKeys.Contains(key), $"doctrine table exercises required key '{key}'");
            }
        });

        TestRunner.Run("Package state transitions: Launching -> Ingress -> OnStation -> Engaging -> Rejoining -> Rtb", () =>
        {
            WarAirPhase p = WarAirPhase.Launching;

            // Still waiting on staggered hangar launches -> stays Launching.
            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: false, hasPendingSpawns: true,
                distToTargetM: 18000f, engageZoneRadiusM: 6500f, anyShipEngaging: false, anyTargetInArea: false,
                shouldRtb: false, allInFormation: false, elapsedSinceCreateS: 8f);
            TestRunner.AssertEqual(WarAirPhase.Launching, p, "stays Launching while pending & climbing");

            // All spawned and airborne above floor -> transitions to Ingress.
            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 18000f, engageZoneRadiusM: 6500f, anyShipEngaging: false, anyTargetInArea: false,
                shouldRtb: false, allInFormation: true, elapsedSinceCreateS: 14f);
            TestRunner.AssertEqual(WarAirPhase.Ingress, p, "Launching -> Ingress once airborne");

            // Arrives near target with no contacts yet -> OnStation.
            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5200f, engageZoneRadiusM: 6500f, anyShipEngaging: false, anyTargetInArea: false,
                shouldRtb: false, allInFormation: true, elapsedSinceCreateS: 90f);
            TestRunner.AssertEqual(WarAirPhase.OnStation, p, "Ingress -> OnStation at target zone");

            // Contacts appear on station -> Engaging.
            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5000f, engageZoneRadiusM: 6500f, anyShipEngaging: true, anyTargetInArea: true,
                shouldRtb: false, allInFormation: false, elapsedSinceCreateS: 110f);
            TestRunner.AssertEqual(WarAirPhase.Engaging, p, "OnStation -> Engaging when contacts present");

            // Area cleared -> Rejoining until wingmen reform.
            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5400f, engageZoneRadiusM: 6500f, anyShipEngaging: false, anyTargetInArea: false,
                shouldRtb: false, allInFormation: false, elapsedSinceCreateS: 160f);
            TestRunner.AssertEqual(WarAirPhase.Rejoining, p, "Engaging -> Rejoining once area clear");

            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5400f, engageZoneRadiusM: 6500f, anyShipEngaging: false, anyTargetInArea: false,
                shouldRtb: false, allInFormation: false, elapsedSinceCreateS: 165f);
            TestRunner.AssertEqual(WarAirPhase.Rejoining, p, "stays Rejoining while scattered");

            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5400f, engageZoneRadiusM: 6500f, anyShipEngaging: false, anyTargetInArea: false,
                shouldRtb: false, allInFormation: true, elapsedSinceCreateS: 178f);
            TestRunner.AssertEqual(WarAirPhase.OnStation, p, "Rejoining -> OnStation once reformed near zone");

            // Bingo/winchester/deadline -> Rtb immediately and sticky.
            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5400f, engageZoneRadiusM: 6500f, anyShipEngaging: true, anyTargetInArea: true,
                shouldRtb: true, allInFormation: false, elapsedSinceCreateS: 300f);
            TestRunner.AssertEqual(WarAirPhase.Rtb, p, "shouldRtb -> Rtb");

            p = WarAirDoctrine.StepPackagePhase(p, allAirborneAboveFloor: true, hasPendingSpawns: false,
                distToTargetM: 5400f, engageZoneRadiusM: 6500f, anyShipEngaging: true, anyTargetInArea: true,
                shouldRtb: false, allInFormation: true, elapsedSinceCreateS: 310f);
            TestRunner.AssertEqual(WarAirPhase.Rtb, p, "Rtb stays sticky");

            // Wingman wake hysteresis & instant missile evasion wake.
            TestRunner.Assert(WarAirDoctrine.ShouldWakeWingmanToEngage(
                hasMissileWarning: true, hasValidTarget: false, distanceToTargetM: 50000f,
                maxWeaponRangeM: 4000f, isRotary: false, isCurrentlyEngaging: false, now: 10f, wakeUntilTime: 0f),
                "missile warning wakes wingman immediately");
            TestRunner.Assert(!WarAirDoctrine.ShouldWakeWingmanToEngage(
                hasMissileWarning: false, hasValidTarget: true, distanceToTargetM: 12000f,
                maxWeaponRangeM: 8000f, isRotary: false, isCurrentlyEngaging: false, now: 10f, wakeUntilTime: 0f),
                "out of 1.15x range stays lobotomized");
            TestRunner.Assert(WarAirDoctrine.ShouldWakeWingmanToEngage(
                hasMissileWarning: false, hasValidTarget: true, distanceToTargetM: 9000f,
                maxWeaponRangeM: 8000f, isRotary: false, isCurrentlyEngaging: false, now: 10f, wakeUntilTime: 0f),
                "within 1.15x weapon range wakes wingman");
            TestRunner.Assert(WarAirDoctrine.ShouldWakeWingmanToEngage(
                hasMissileWarning: false, hasValidTarget: false, distanceToTargetM: 30000f,
                maxWeaponRangeM: 8000f, isRotary: false, isCurrentlyEngaging: true, now: 15f, wakeUntilTime: 22f),
                "wake hold hysteresis retains engagement until wakeUntilTime");
        });

        TestRunner.Run("Leader failover on death/ejection and UnitControl possession detach", () =>
        {
            int[] flight = { 101, 102, 103, 104 };
            var deadOrPossessed = new HashSet<int>();

            bool changed = WarAirDoctrine.ResolveLeaderFailover(flight, id => !deadOrPossessed.Contains(id),
                out int newLeader, out int[] compacted);
            TestRunner.Assert(!changed, "healthy flight keeps leader");
            TestRunner.AssertEqual(101, newLeader, "leader remains 101");
            TestRunner.AssertEqual(4, compacted.Length, "all 4 ships retained");

            // Leader 101 shot down -> ship #2 (102) promoted automatically.
            deadOrPossessed.Add(101);
            changed = WarAirDoctrine.ResolveLeaderFailover(compacted, id => !deadOrPossessed.Contains(id),
                out newLeader, out compacted);
            TestRunner.Assert(changed, "leader death triggers failover");
            TestRunner.AssertEqual(102, newLeader, "ship #2 promoted to leader");
            TestRunner.AssertEqual(3, compacted.Length, "3 surviving ships remain");

            // Wingman 103 possessed via UnitControl -> cleanly detached, leader 102 stays lead.
            deadOrPossessed.Add(103);
            changed = WarAirDoctrine.ResolveLeaderFailover(compacted, id => !deadOrPossessed.Contains(id),
                out newLeader, out compacted);
            TestRunner.Assert(!changed, "wingman UnitControl detach keeps leader 102");
            TestRunner.AssertEqual(102, newLeader, "leader still 102");
            TestRunner.AssertEqual(2, compacted.Length, "2 ships remain after wingman detach");
            TestRunner.AssertEqual(104, compacted[1], "ship 104 slides into slot #2");

            // Leader 102 possessed via UnitControl -> detached cleanly, 104 promoted.
            deadOrPossessed.Add(102);
            changed = WarAirDoctrine.ResolveLeaderFailover(compacted, id => !deadOrPossessed.Contains(id),
                out newLeader, out compacted);
            TestRunner.Assert(changed, "leader UnitControl detach promotes next ship");
            TestRunner.AssertEqual(104, newLeader, "104 promoted after leader detach");
            TestRunner.AssertEqual(1, compacted.Length, "1 ship remains");

            // Final ship lost -> empty flight, leader 0.
            deadOrPossessed.Add(104);
            changed = WarAirDoctrine.ResolveLeaderFailover(compacted, id => !deadOrPossessed.Contains(id),
                out newLeader, out compacted);
            TestRunner.Assert(changed, "last ship loss reports change");
            TestRunner.AssertEqual(0, newLeader, "no leader on empty flight");
            TestRunner.AssertEqual(0, compacted.Length, "empty compacted array");
        });

        TestRunner.Run("TargetAllocator spread prevents 4-on-1 pileup and enforces role/escort filtering", () =>
        {
            // 4 CAS jets vs 4 enemy armor vehicles -> each jet gets a distinct target.
            var casShips = new[]
            {
                new WarAirShipQuery(1, 0f, 1500f, 0f, 12000f, isEscort: false, canEngageAir: false, canEngageGround: true, canEngageRadar: true),
                new WarAirShipQuery(2, 200f, 1500f, -100f, 12000f, isEscort: false, canEngageAir: false, canEngageGround: true, canEngageRadar: true),
                new WarAirShipQuery(3, 400f, 1500f, -200f, 12000f, isEscort: false, canEngageAir: false, canEngageGround: true, canEngageRadar: true),
                new WarAirShipQuery(4, 600f, 1500f, -300f, 12000f, isEscort: false, canEngageAir: false, canEngageGround: true, canEngageRadar: true),
            };
            var armorTargets = new[]
            {
                new WarAirTargetCandidate(501, 100f, 10f, 4000f, isAir: false, isRadarOrSam: false, isGround: true, isShip: false, threatScore: 1f),
                new WarAirTargetCandidate(502, 250f, 10f, 4200f, isAir: false, isRadarOrSam: false, isGround: true, isShip: false, threatScore: 1f),
                new WarAirTargetCandidate(503, 450f, 10f, 4400f, isAir: false, isRadarOrSam: false, isGround: true, isShip: false, threatScore: 1f),
                new WarAirTargetCandidate(504, 650f, 10f, 4600f, isAir: false, isRadarOrSam: false, isGround: true, isShip: false, threatScore: 1f),
            };

            int[] current = new int[4];
            float[] lost = new float[4];
            int[] assigned = new int[4];
            int count = WarAirDoctrine.PlanTargetSpread(WarAirPackageKind.CasStrike, casShips, armorTargets, current, lost, 2.5f, assigned);
            TestRunner.AssertEqual(4, count, "all 4 CAS ships assigned");

            var distinct = new HashSet<int>(assigned);
            TestRunner.AssertEqual(4, distinct.Count, "4 ships spread across 4 distinct ground targets (no 4-on-1 pileup)");

            // 6-ship package vs 2 targets -> respects TargetAllocator.PerTarget cap (<= 2 per target in first pass, evenly balanced).
            var sixShips = new[]
            {
                new WarAirShipQuery(11, 0f, 1500f, 0f, 12000f, false, false, true, true),
                new WarAirShipQuery(12, 100f, 1500f, 0f, 12000f, false, false, true, true),
                new WarAirShipQuery(13, 200f, 1500f, 0f, 12000f, false, false, true, true),
                new WarAirShipQuery(14, 300f, 1500f, 0f, 12000f, false, false, true, true),
                new WarAirShipQuery(15, 400f, 1500f, 0f, 12000f, false, false, true, true),
                new WarAirShipQuery(16, 500f, 1500f, 0f, 12000f, false, false, true, true),
            };
            var twoTargets = new[]
            {
                new WarAirTargetCandidate(601, 50f, 10f, 4000f, false, false, true, false, 1f),
                new WarAirTargetCandidate(602, 450f, 10f, 4100f, false, false, true, false, 1f),
            };
            int[] assignedSix = new int[6];
            WarAirDoctrine.PlanTargetSpread(WarAirPackageKind.CasStrike, sixShips, twoTargets, new int[6], new float[6], 2.5f, assignedSix);
            int hits601 = 0, hits602 = 0;
            for (int i = 0; i < 6; i++)
            {
                if (assignedSix[i] == 601) hits601++;
                else if (assignedSix[i] == 602) hits602++;
            }
            TestRunner.Assert(hits601 >= 2 && hits602 >= 2, $"6 ships spread across both targets (601={hits601}, 602={hits602})");

            // EscortedStrike: 2 strike jets hit ground/radar while 2 escort fighters take hostile aircraft.
            var mixedShips = new[]
            {
                new WarAirShipQuery(21, 0f, 3000f, 0f, 15000f, isEscort: false, canEngageAir: true, canEngageGround: true, canEngageRadar: true),
                new WarAirShipQuery(22, 150f, 3000f, 0f, 15000f, isEscort: false, canEngageAir: true, canEngageGround: true, canEngageRadar: true),
                new WarAirShipQuery(23, -200f, 3600f, -200f, 25000f, isEscort: true, canEngageAir: true, canEngageGround: false, canEngageRadar: false),
                new WarAirShipQuery(24, 200f, 3600f, -200f, 25000f, isEscort: true, canEngageAir: true, canEngageGround: false, canEngageRadar: false),
            };
            var mixedTargets = new[]
            {
                new WarAirTargetCandidate(701, 0f, 10f, 6000f, isAir: false, isRadarOrSam: true, isGround: true, isShip: false, threatScore: 2f),
                new WarAirTargetCandidate(702, 200f, 10f, 6200f, isAir: false, isRadarOrSam: false, isGround: true, isShip: false, threatScore: 1f),
                new WarAirTargetCandidate(801, -100f, 3500f, 7000f, isAir: true, isRadarOrSam: false, isGround: false, isShip: false, threatScore: 2f),
                new WarAirTargetCandidate(802, 100f, 3500f, 7100f, isAir: true, isRadarOrSam: false, isGround: false, isShip: false, threatScore: 2f),
            };
            int[] assignedMixed = new int[4];
            WarAirDoctrine.PlanTargetSpread(WarAirPackageKind.EscortedStrike, mixedShips, mixedTargets, new int[4], new float[4], 2.5f, assignedMixed);
            TestRunner.Assert(assignedMixed[0] == 701 || assignedMixed[0] == 702, "strike lead engages ground/radar");
            TestRunner.Assert(assignedMixed[1] == 701 || assignedMixed[1] == 702, "strike wingman engages ground/radar");
            TestRunner.Assert(assignedMixed[0] != assignedMixed[1], "strike pair splits ground targets");
            TestRunner.Assert(assignedMixed[2] == 801 || assignedMixed[2] == 802, "escort 1 engages air threat");
            TestRunner.Assert(assignedMixed[3] == 801 || assignedMixed[3] == 802, "escort 2 engages air threat");
            TestRunner.Assert(assignedMixed[2] != assignedMixed[3], "escort pair splits air threats");

            // CAP Sweep refuses ground targets.
            var capOnly = new[] { new WarAirShipQuery(31, 0f, 4500f, 0f, 28000f, false, true, true, true) };
            var groundOnly = new[] { new WarAirTargetCandidate(901, 0f, 10f, 4000f, false, true, true, false, 3f) };
            int[] capAssigned = new int[1];
            int capHits = WarAirDoctrine.PlanTargetSpread(WarAirPackageKind.CapSweep, capOnly, groundOnly, new int[1], new float[1], 2.5f, capAssigned);
            TestRunner.AssertEqual(0, capHits, "CAP sweep ignores ground-only targets");
        });

        TestRunner.Run("Role-to-airframe scoring, callsigns, and auto-sortie planning", () =>
        {
            var candidates = new[]
            {
                new WarAirframeCandidate(0, "Fighter1", "Revoker", antiAir: 0.9f, antiSurface: 0.3f, antiRadar: 0.2f, takeoffSpeed: 75f, maxSpeed: 550f, cost: 60f, isRotary: false, isTransport: false, canSlingLoad: false, hasJammerOrArm: false, canBaseSpawn: true, availableSupply: 8),
                new WarAirframeCandidate(1, "Coin", "Cricket", antiAir: 0.2f, antiSurface: 0.7f, antiRadar: 0.1f, takeoffSpeed: 40f, maxSpeed: 180f, cost: 20f, isRotary: false, isTransport: false, canSlingLoad: false, hasJammerOrArm: false, canBaseSpawn: true, availableSupply: 8),
                new WarAirframeCandidate(2, "EW1", "Medusa", antiAir: 0.15f, antiSurface: 0.35f, antiRadar: 0.95f, takeoffSpeed: 65f, maxSpeed: 310f, cost: 85f, isRotary: false, isTransport: false, canSlingLoad: false, hasJammerOrArm: true, canBaseSpawn: true, availableSupply: 6),
                new WarAirframeCandidate(3, "AttackHelo1", "Chicane", antiAir: 0.2f, antiSurface: 0.85f, antiRadar: 0.25f, takeoffSpeed: 0f, maxSpeed: 110f, cost: 35f, isRotary: true, isTransport: false, canSlingLoad: false, hasJammerOrArm: false, canBaseSpawn: true, availableSupply: 8),
                new WarAirframeCandidate(4, "UtilityHelo1", "Ibis", antiAir: 0.05f, antiSurface: 0.1f, antiRadar: 0f, takeoffSpeed: 0f, maxSpeed: 95f, cost: 25f, isRotary: true, isTransport: true, canSlingLoad: true, hasJammerOrArm: false, canBaseSpawn: true, availableSupply: 8),
            };

            TestRunner.AssertEqual(0, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.CapSweep, false, candidates, 4), "CAP picks Revoker");
            TestRunner.AssertEqual(1, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.CasStrike, false, candidates, 4), "CAS picks Cricket");
            TestRunner.AssertEqual(2, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.Sead, false, candidates, 4), "SEAD picks Medusa");
            TestRunner.AssertEqual(0, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.EscortedStrike, true, candidates, 2), "Strike escort picks Revoker");
            TestRunner.AssertEqual(3, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.HeloAttack, false, candidates, 4), "HeloAttack picks Chicane");
            TestRunner.AssertEqual(3, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.HeloAirAssault, true, candidates, 2), "HeloAirAssault escort picks Chicane");
            TestRunner.AssertEqual(4, WarAirDoctrine.SelectBestAirframeIndex(WarAirPackageKind.HeloAirAssault, false, candidates, 2), "HeloAirAssault transport picks Ibis");

            string cs1 = WarAirDoctrine.BuildCallsign(1, WarAirPackageKind.CapSweep, 1);
            string cs2 = WarAirDoctrine.BuildCallsign(2, WarAirPackageKind.CapSweep, 1);
            TestRunner.Assert(!string.IsNullOrWhiteSpace(cs1) && !string.IsNullOrWhiteSpace(cs2), "callsigns non-empty");
            TestRunner.Assert(cs1 != cs2, "side 1 and side 2 use distinct callsign pools");

            // Synthetic WarModel with active front between side 1 and side 2.
            var model = new WarModel();
            var z1 = new Zone(1, "Boscali Base", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f);
            var z2 = new Zone(2, "Primeva Town", WarZoneKind.Town, 18000f, 0f, owner: 2, strength: 0.4f);
            var link = new Link(1, 1, 2);
            model.SetGraph(new[] { z1, z2 }, new[] { link }, gameTime: 100f);

            var doctrine = new WarAirDoctrineState(1)
            {
                Priority = WarAirPriority.AirAssault,
                FormationSize = WarFormationSize.Package6,
            };

            // Headroom of 3 clamps Package6 down to Pair2 (never a solo 1-ship).
            WarAutoSortiePlan plan = WarAirDoctrine.PlanAutoSortie(
                model, side: 1, doctrine,
                activeSidePackages: 0, activeSideAircraft: 17,
                maxPackages: 6, maxAircraft: 20,
                readyFixed: 8, readyRotary: 8,
                enemyAirCount: 0, activeFriendlyCapCount: 0, rotationSeed: 0);
            TestRunner.Assert(plan.Valid, "auto-sortie plan valid with headroom 3");
            TestRunner.AssertEqual(WarAirPackageKind.HeloAirAssault, plan.Kind, "AirAssault priority chooses HeloAirAssault");
            TestRunner.AssertEqual(WarFormationSize.Pair2, plan.Size, "headroom 3 clamps Package6 to Pair2");

            // Headroom of 1 refuses solo spawn.
            WarAutoSortiePlan blocked = WarAirDoctrine.PlanAutoSortie(
                model, side: 1, doctrine,
                activeSidePackages: 0, activeSideAircraft: 19,
                maxPackages: 6, maxAircraft: 20,
                readyFixed: 8, readyRotary: 8,
                enemyAirCount: 0, activeFriendlyCapCount: 0, rotationSeed: 0);
            TestRunner.Assert(!blocked.Valid, "auto-sortie never spawns a 1-ship solo");
        });

        TestRunner.Run("AirStationPolicy removes 50%-drop odd-identity scatter hack and computes clean waypoints", () =>
        {
            for (int id = 0; id < 16; id++)
            {
                bool ok = AirStationPolicy.TryOperationFix(id, 5000f, -3000f, 2500f, out float sx, out float sz);
                TestRunner.Assert(ok, $"TryOperationFix accepts identity {id} (even and odd alike)");
                TestRunner.AssertFinite(sx + sz, $"TryOperationFix finite for identity {id}");
            }

            TestRunner.Assert(AirStationPolicy.ComputeOrbitWaypoint(1000f, 2000f, 3500f, 20f, 0.05f, 0f, out float ox, out float oz),
                "ComputeOrbitWaypoint succeeds");
            float orbitDist = MathF.Sqrt((ox - 1000f) * (ox - 1000f) + (oz - 2000f) * (oz - 2000f));
            TestRunner.AssertNear(3500f, orbitDist, 1e-2f, "orbit waypoint lies on orbit radius");

            TestRunner.Assert(AirStationPolicy.ComputeIngressWaypoint(0f, 0f, 20000f, 0f, 4000f, out float ix, out float iz),
                "ComputeIngressWaypoint succeeds");
            TestRunner.AssertNear(4000f, ix, 1e-2f, "ingress X standoff from base");
            TestRunner.AssertNear(0f, iz, 1e-2f, "ingress Z along axis");
        });

        TestRunner.Run("Path A Launching timeout (45s) & near-base rally orbit prevent permanent stall and runaway", () =>
        {
            // Blocked hangar: 1 ship airborne, others still grounded -> stays Launching at 30s.
            WarAirPhase p30 = WarAirDoctrine.StepPackagePhase(
                WarAirPhase.Launching,
                allAirborneAboveFloor: false,
                hasPendingSpawns: true,
                distToTargetM: 18000f,
                engageZoneRadiusM: 6500f,
                anyShipEngaging: false,
                anyTargetInArea: false,
                shouldRtb: false,
                allInFormation: false,
                elapsedSinceCreateS: 30f,
                anyAirborneAboveFloor: true);
            TestRunner.AssertEqual(WarAirPhase.Launching, p30, "stays Launching at 30s with straggler");

            // At 45s with >=1 airborne ship -> forces transition to Ingress.
            WarAirPhase p45 = WarAirDoctrine.StepPackagePhase(
                WarAirPhase.Launching,
                allAirborneAboveFloor: false,
                hasPendingSpawns: true,
                distToTargetM: 18000f,
                engageZoneRadiusM: 6500f,
                anyShipEngaging: false,
                anyTargetInArea: false,
                shouldRtb: false,
                allInFormation: false,
                elapsedSinceCreateS: WarAirDoctrine.LaunchingTimeoutSeconds,
                anyAirborneAboveFloor: true);
            TestRunner.AssertEqual(WarAirPhase.Ingress, p45, "45s timeout forces Launching -> Ingress when >=1 airborne");

            // At 50s with 0 ships airborne -> stays Launching (never Ingres with grounded-only package).
            WarAirPhase p50Grounded = WarAirDoctrine.StepPackagePhase(
                WarAirPhase.Launching,
                allAirborneAboveFloor: false,
                hasPendingSpawns: true,
                distToTargetM: 18000f,
                engageZoneRadiusM: 6500f,
                anyShipEngaging: false,
                anyTargetInArea: false,
                shouldRtb: false,
                allInFormation: false,
                elapsedSinceCreateS: 50f,
                anyAirborneAboveFloor: false);
            TestRunner.AssertEqual(WarAirPhase.Launching, p50Grounded, "stays Launching when 0 ships airborne");

            // Rally orbit stays near home base (~1.4..4.6 km from home, never 20 km away at target).
            TestRunner.Assert(WarAirDoctrine.ComputeRallyOrbitWaypoint(
                homeX: 0f, homeZ: 0f, targetX: 25000f, targetZ: 0f,
                isRotary: false, gameTime: 10f, phaseOffsetRad: 0f, out float rx, out float rz),
                "ComputeRallyOrbitWaypoint fixed-wing succeeds");
            float distFromHome = MathF.Sqrt(rx * rx + rz * rz);
            TestRunner.Assert(distFromHome >= 1200f && distFromHome <= 5000f,
                $"fixed-wing rally orbit stays near home base ({distFromHome:F0}m)");

            TestRunner.Assert(WarAirDoctrine.ComputeRallyOrbitWaypoint(
                homeX: 0f, homeZ: 0f, targetX: 12000f, targetZ: 0f,
                isRotary: true, gameTime: 10f, phaseOffsetRad: 0f, out float hrx, out float hrz),
                "ComputeRallyOrbitWaypoint rotary succeeds");
            float heloDistFromHome = MathF.Sqrt(hrx * hrx + hrz * hrz);
            TestRunner.Assert(heloDistFromHome >= 600f && heloDistFromHome <= 2500f,
                $"rotary rally orbit stays near home base ({heloDistFromHome:F0}m)");
        });

        TestRunner.Run("Balanced rotation exercises all 7 kinds (incl. HeloGunshipEscort) and CAP override preserves rotary slot", () =>
        {
            var model = new WarModel();
            var z1 = new Zone(1, "Boscali Base", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f);
            var z2 = new Zone(2, "Primeva Town", WarZoneKind.Town, 18000f, 0f, owner: 2, strength: 0.7f);
            var link = new Link(1, 1, 2);
            model.SetGraph(new[] { z1, z2 }, new[] { link }, gameTime: 100f);

            var balanced = new WarAirDoctrineState(1)
            {
                Priority = WarAirPriority.Balanced,
                FormationSize = WarFormationSize.Flight4,
            };

            // Full 7-slot cycle covers ALL 7 fixed-wing & rotary kinds including HeloGunshipEscort.
            var seen = new HashSet<WarAirPackageKind>();
            for (int seed = 0; seed < 7; seed++)
            {
                WarAutoSortiePlan p = WarAirDoctrine.PlanAutoSortie(
                    model, side: 1, balanced,
                    activeSidePackages: 0, activeSideAircraft: 0,
                    maxPackages: 6, maxAircraft: 20,
                    readyFixed: 16, readyRotary: 16,
                    enemyAirCount: 0, activeFriendlyCapCount: 1, rotationSeed: seed);
                TestRunner.Assert(p.Valid, $"balanced slot {seed} valid");
                TestRunner.Assert(p.ConsumedRotationSlot, $"normal balanced slot {seed} consumes rotation slot");
                seen.Add(p.Kind);
            }
            TestRunner.Assert(seen.Contains(WarAirPackageKind.CapSweep), "Balanced includes CapSweep");
            TestRunner.Assert(seen.Contains(WarAirPackageKind.CasStrike), "Balanced includes CasStrike");
            TestRunner.Assert(seen.Contains(WarAirPackageKind.Sead), "Balanced includes Sead");
            TestRunner.Assert(seen.Contains(WarAirPackageKind.EscortedStrike), "Balanced includes EscortedStrike");
            TestRunner.Assert(seen.Contains(WarAirPackageKind.HeloAttack), "Balanced includes HeloAttack");
            TestRunner.Assert(seen.Contains(WarAirPackageKind.HeloGunshipEscort), "Balanced includes HeloGunshipEscort");
            TestRunner.Assert(seen.Contains(WarAirPackageKind.HeloAirAssault), "Balanced includes HeloAirAssault");

            // When enemyAirCount >= 2 and activeFriendlyCapCount == 0 on rotary slot 1 (HeloAttack):
            // CAP override fires with ConsumedRotationSlot == false so slot 1 is NOT skipped next sortie!
            WarAutoSortiePlan capPreempt = WarAirDoctrine.PlanAutoSortie(
                model, side: 1, balanced,
                activeSidePackages: 0, activeSideAircraft: 0,
                maxPackages: 6, maxAircraft: 20,
                readyFixed: 16, readyRotary: 16,
                enemyAirCount: 4, activeFriendlyCapCount: 0, rotationSeed: 1);
            TestRunner.Assert(capPreempt.Valid, "CAP override valid");
            TestRunner.AssertEqual(WarAirPackageKind.CapSweep, capPreempt.Kind, "CAP override dispatches CapSweep");
            TestRunner.Assert(!capPreempt.ConsumedRotationSlot, "CAP override does NOT consume rotary rotation slot");

            // Next call with unincremented rotationSeed == 1 and activeFriendlyCapCount == 1 dispatches HeloAttack.
            WarAutoSortiePlan nextHelo = WarAirDoctrine.PlanAutoSortie(
                model, side: 1, balanced,
                activeSidePackages: 1, activeSideAircraft: 4,
                maxPackages: 6, maxAircraft: 20,
                readyFixed: 16, readyRotary: 16,
                enemyAirCount: 4, activeFriendlyCapCount: 1, rotationSeed: 1);
            TestRunner.Assert(nextHelo.Valid, "preserved rotary slot valid");
            TestRunner.AssertEqual(WarAirPackageKind.HeloAttack, nextHelo.Kind, "rotary slot 1 still spawns HeloAttack");
            TestRunner.Assert(nextHelo.ConsumedRotationSlot, "rotary sortie consumes rotation slot");
        });

        TestRunner.Run("HeloAirAssault LZ escort wake, 350m LZ orbit, and post-drop RTB lifecycle", () =>
        {
            // Far from LZ at cruise speed -> stay in formation escort.
            TestRunner.Assert(!WarAirDoctrine.ShouldAssaultEscortCoverLz(distToLzM: 6000f, transportSpeedMps: 50f, transportLandedOrHovering: false),
                "escorts stay in formation far from LZ");
            // Within 3 km of LZ -> wake into overhead LZ cover.
            TestRunner.Assert(WarAirDoctrine.ShouldAssaultEscortCoverLz(distToLzM: 2800f, transportSpeedMps: 45f, transportLandedOrHovering: false),
                "escorts wake within 3 km of LZ");
            // Transport hovering/landed -> wake regardless of distance jitter.
            TestRunner.Assert(WarAirDoctrine.ShouldAssaultEscortCoverLz(distToLzM: 3500f, transportSpeedMps: 4f, transportLandedOrHovering: true),
                "escorts wake when transport hovers/lands");

            // Two escorts orbit LZ at 350m radius on opposite phases (~700m apart).
            TestRunner.Assert(WarAirDoctrine.ComputeLzEscortOrbitWaypoint(5000f, -2000f, 15f, escortIndex: 0, out float e0x, out float e0z),
                "LZ orbit escort 0 succeeds");
            TestRunner.Assert(WarAirDoctrine.ComputeLzEscortOrbitWaypoint(5000f, -2000f, 15f, escortIndex: 1, out float e1x, out float e1z),
                "LZ orbit escort 1 succeeds");
            float r0 = MathF.Sqrt((e0x - 5000f) * (e0x - 5000f) + (e0z + 2000f) * (e0z + 2000f));
            float sep = MathF.Sqrt((e0x - e1x) * (e0x - e1x) + (e0z - e1z) * (e0z - e1z));
            TestRunner.AssertNear(WarAirDoctrine.AssaultLzEscortOrbitRadiusM, r0, 1e-2f, "escort 0 on 350m LZ orbit");
            TestRunner.AssertNear(WarAirDoctrine.AssaultLzEscortOrbitRadiusM * 2f, sep, 1e-1f, "escort 0 and 1 opposite sides of LZ");

            // Post-drop RTB: stays active while transports still inserting (even if escorts low fuel/ammo),
            // then immediately RTBs once all transports finish drop or despawn.
            TestRunner.Assert(!WarAirDoctrine.ShouldAssaultPackageRtb(
                hadAssaultTransports: true, activeTransportCount: 2, allTransportsReturningOrDone: false,
                missionExpired: false, allEscortsWinchester: true, escortsBingo: true),
                "do NOT abort escorts before transports finish inserting");
            TestRunner.Assert(WarAirDoctrine.ShouldAssaultPackageRtb(
                hadAssaultTransports: true, activeTransportCount: 2, allTransportsReturningOrDone: true,
                missionExpired: false, allEscortsWinchester: false, escortsBingo: false),
                "RTB cleanly once all transports enter Returning/post-drop");
            TestRunner.Assert(WarAirDoctrine.ShouldAssaultPackageRtb(
                hadAssaultTransports: true, activeTransportCount: 0, allTransportsReturningOrDone: true,
                missionExpired: false, allEscortsWinchester: false, escortsBingo: false),
                "RTB cleanly once all transports despawn");

            // Zero-alloc ResolveLeaderFailover preserves array reference when no ship dropped.
            int[] healthy = { 201, 202, 203, 204 };
            bool changed = WarAirDoctrine.ResolveLeaderFailover(healthy, _ => true, out int leader, out int[] outArr);
            TestRunner.Assert(!changed, "healthy flight unchanged");
            TestRunner.AssertEqual(201, leader, "leader 201 preserved");
            TestRunner.Assert(ReferenceEquals(healthy, outArr), "unchanged flight avoids reallocating array");
        });

        TestRunner.EndSuite();
    }
}
