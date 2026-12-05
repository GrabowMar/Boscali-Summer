using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.UrbanCombat.Domain;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed partial class UrbanBattleDirector
    {
        private sealed class Squad
        {
            public bool Active;
            public int Id;
            public int ZoneKey;
            public BattleSide Side;
            public int TargetNestId;
            public FactionHQ Hq;
            public Vector3 AnchorGlobal;
            public Vector3 TargetGlobal;
            public bool Retreating;
            public float RespawnAt;
            public int InitialSize;
            public readonly int[] Members = new int[8];
            public int MemberCount;
            public int PathCursor;
            public readonly List<int> PathPoints = new List<int>(32);
        }

        private readonly StreetSampler sampler = new StreetSampler();
        private readonly List<int> activeZoneKeyScratch = new List<int>(CrowdBudget.MaxActiveZones);
        private readonly List<Squad> squads = new List<Squad>(32);
        private readonly List<int> roofSlotsScratch = new List<int>(8);
        private readonly List<int> candidateIndicesScratch = new List<int>(64);
        private readonly List<int> losingMembersScratch = new List<int>(64);
        private readonly Dictionary<int, Vector3> lastNestPositions = new Dictionary<int, Vector3>(96);
        private readonly Dictionary<int, FactionHQ> lastZoneOwners = new Dictionary<int, FactionHQ>(16);
        private readonly HashSet<int> currentNestIdsScratch = new HashSet<int>();
        private readonly List<int> missingNestIdsScratch = new List<int>(16);

        private int nextSquadId = 1;
        private float nextGlobalPinnedNoticeAt = -60f;
        private uint fxRng = 0x91E10DA5u;

        internal int LastBlastDowned { get; private set; }

        partial void ClearSamplerState()
        {
            sampler.Clear();
            activeZoneKeyScratch.Clear();
            squads.Clear();
            lastNestPositions.Clear();
            lastZoneOwners.Clear();
            nextSquadId = 1;
        }

        partial void OnZoneActivated(ZoneState z, float now)
        {
            lastZoneOwners[z.Key] = z.Owner;
            for (int i = 0; i < z.Nests.Count; i++)
            {
                Building n = z.Nests[i];
                if (n != null)
                    lastNestPositions[n.GetInstanceID()] = n.GlobalPosition().AsVector3();
            }
            sampler.GetOrBegin(z.Key, z.Tier, z.AttackDir, z.Nests);
        }

        partial void OnZoneDeactivated(ZoneState z)
        {
            for (int i = 0; i < squads.Count; i++)
            {
                if (squads[i].Active && squads[i].ZoneKey == z.Key)
                {
                    squads[i].Active = false;
                    squads[i].MemberCount = 0;
                    squads[i].PathPoints.Clear();
                }
            }
        }

        partial void TickSamplers(float now)
        {
            if (activeZones.Count == 0) return;
            activeZoneKeyScratch.Clear();
            for (int i = 0; i < activeZones.Count; i++)
            {
                ZoneState z = activeZones[i];
                sampler.GetOrBegin(z.Key, z.Tier, z.AttackDir, z.Nests);
                activeZoneKeyScratch.Add(z.Key);
            }
            sampler.Step(activeZoneKeyScratch);
        }

        partial void HandleNestLifecycleEvents(ZoneState z, float now)
        {
            // Owner change check.
            if (lastZoneOwners.TryGetValue(z.Key, out FactionHQ prevOwner) && prevOwner != z.Owner)
            {
                lastZoneOwners[z.Key] = z.Owner;
                RetreatZoneSide(z, BattleSide.Defender);
                z.HoldFireUntil = now + 20f;
            }
            else
            {
                lastZoneOwners[z.Key] = z.Owner;
            }

            currentNestIdsScratch.Clear();
            for (int i = 0; i < z.Nests.Count; i++)
            {
                Building nest = z.Nests[i];
                if (nest == null || nest.disabled) continue;
                int id = nest.GetInstanceID();
                currentNestIdsScratch.Add(id);
                Vector3 nestGlobal = nest.GlobalPosition().AsVector3();
                lastNestPositions[id] = nestGlobal;

                if (!z.KnownNests.Contains(id))
                {
                    z.KnownNests.Add(id);
                    z.RoofReadyAt[id] = now + 3f;
                    SpawnOccupationSquad(z, nest, nestGlobal);
                }
            }

            missingNestIdsScratch.Clear();
            foreach (int knownId in z.KnownNests)
            {
                if (!currentNestIdsScratch.Contains(knownId))
                    missingNestIdsScratch.Add(knownId);
            }

            for (int i = 0; i < missingNestIdsScratch.Count; i++)
            {
                int lostId = missingNestIdsScratch[i];
                z.KnownNests.Remove(lostId);
                z.RoofReadyAt.Remove(lostId);
                z.LastLossAt = now;

                bool casualties = urban != null && urban.WarzoneCasualties.Value;
                for (int s = 0; s < SoldierCrowd.Capacity; s++)
                {
                    if (crowd.State[s] == SoldierState.Gone || crowd.ZoneKey[s] != z.Key) continue;
                    if ((crowd.Flags[s] & SoldierCrowd.FlagRooftop) != 0 && crowd.NestId[s] == lostId)
                    {
                        if (casualties) crowd.ForceDown(s);
                        else
                        {
                            battleFx.EmitDustPuff(crowd.Pos[s], 1.1f, 3.0f);
                            crowd.Free(s);
                        }
                    }
                }
                if (lastNestPositions.TryGetValue(lostId, out Vector3 lostPos))
                    battleFx.EmitDustBurst(lostPos, 8);
                RetreatDefendersForNest(z, lostId);
            }
            currentNestIdsScratch.Clear();
            missingNestIdsScratch.Clear();
        }

        partial void UpdateTactics(float now, int soldierBudget)
        {
            for (int zi = 0; zi < activeZones.Count; zi++)
            {
                ZoneState z = activeZones[zi];
                int zoneGrant = zi < budgetGrants.Length ? budgetGrants[zi] : 0;
                if (zoneGrant <= 0) continue;

                sampler.TryGetSamples(z.Key, out StreetSampler.ZoneSamples samples);
                float shotsRate = now < z.HoldFireUntil ? 0f : BattleHeat.ShotsPerSecond(z.Stage);

                UpdateRooftopCrews(z, samples, now, shotsRate, zoneGrant);
                UpdateWindowFlashes(z, samples, now, shotsRate);
                UpdateZoneSquads(z, samples, now, shotsRate, zoneGrant);
                UpdateAttrition(z, now);
                UpdateSetPieceFx(z, samples, now);
            }
        }

        private void UpdateRooftopCrews(
            ZoneState z, StreetSampler.ZoneSamples samples, float now, float shotsRate, int zoneGrant)
        {
            int crewTarget = z.Tier >= 2 ? 3 : 2;
            float baseYaw = Mathf.Atan2(z.AttackDir.x, z.AttackDir.z);

            for (int n = 0; n < z.Nests.Count; n++)
            {
                Building nest = z.Nests[n];
                if (nest == null || nest.disabled || nest.NetworkHQ == null) continue;
                int nestId = nest.GetInstanceID();
                if (z.RoofReadyAt.TryGetValue(nestId, out float readyAt) && now < readyAt) continue;

                float sup = GetNestSuppression(z, nest);
                bool suppressed = sup > 0.5f;
                Vector3 aim = ResolveDefenderAim(z, nest.GlobalPosition().AsVector3(), nestId);

                roofSlotsScratch.Clear();
                for (int i = 0; i < SoldierCrowd.Capacity; i++)
                {
                    if (crowd.State[i] == SoldierState.Gone || crowd.ZoneKey[i] != z.Key) continue;
                    if ((crowd.Flags[i] & SoldierCrowd.FlagRooftop) != 0 && crowd.NestId[i] == nestId)
                        roofSlotsScratch.Add(i);
                }

                for (int i = 0; i < roofSlotsScratch.Count; i++)
                {
                    int idx = roofSlotsScratch[i];
                    crowd.AimAt[idx] = aim;
                    crowd.ShotsPerSec[idx] = shotsRate;
                    if (suppressed) crowd.ForceProne(idx, 2.5f);
                }

                if (roofSlotsScratch.Count >= crewTarget || suppressed) continue;

                bool hasExtents = GarrisonMarkerInfo.TryParse(
                    nest.NetworkUniqueName, out float minX, out float maxX, out float minZ, out float maxZ);
                byte factionSlot = crowd.RegisterFaction(nest.NetworkHQ);

                for (int k = roofSlotsScratch.Count; k < crewTarget && CountZoneSoldiers(z.Key) < zoneGrant; k++)
                {
                    float angle = baseYaw + (k - (crewTarget - 1) * 0.5f) * 0.9f;
                    float ring = 2.5f + (k & 1) * 1.2f;
                    Vector3 worldDir = new Vector3(Mathf.Sin(angle) * ring, 0f, Mathf.Cos(angle) * ring);
                    Vector3 localOffset = nest.transform.InverseTransformDirection(worldDir);
                    if (hasExtents)
                    {
                        localOffset.x = Mathf.Clamp(localOffset.x, minX + 0.8f, maxX - 0.8f);
                        localOffset.z = Mathf.Clamp(localOffset.z, minZ + 0.8f, maxZ - 0.8f);
                    }
                    Vector3 spawnGlobal = nest.transform.TransformPoint(new Vector3(localOffset.x, 0f, localOffset.z))
                        .ToGlobalPosition().AsVector3();
                    bool cover = (k & 1) == 1;
                    byte flags = (byte)(SoldierCrowd.FlagRooftop | SoldierCrowd.FlagStatic | SoldierCrowd.FlagSuppressible | SoldierCrowd.FlagDefender);
                    if (k == 0) flags |= SoldierCrowd.FlagHeavyGunner;
                    crowd.Spawn(
                        spawnGlobal,
                        baseYaw,
                        cover ? SoldierPose.KneelAim : SoldierPose.StandAim,
                        SoldierState.Firing,
                        factionSlot,
                        flags,
                        cover,
                        0,
                        z.Key,
                        nestId,
                        aim,
                        shotsRate);
                }
            }

            // Visual-only occupied buildings: 1-2 rooftop riflemen per building.
            if (samples == null || z.Owner == null || samples.Buildings.Count == 0) return;
            int perBuilding = z.Stage >= BattleStage.Firefight ? 2 : 1;
            byte ownerSlot = crowd.RegisterFaction(z.Owner);

            for (int b = 0; b < samples.Buildings.Count; b++)
            {
                StreetSampler.OccupiedBuilding ob = samples.Buildings[b];
                if (!ob.HasRoof) continue;
                int bId = -(z.Key * 100 + b + 1);
                int count = 0;
                Vector3 aim = ResolveDefenderAim(z, ob.RoofPointGlobal, bId);

                for (int i = 0; i < SoldierCrowd.Capacity; i++)
                {
                    if (crowd.State[i] == SoldierState.Gone || crowd.ZoneKey[i] != z.Key) continue;
                    if ((crowd.Flags[i] & SoldierCrowd.FlagRooftop) != 0 && crowd.NestId[i] == bId)
                    {
                        count++;
                        crowd.AimAt[i] = aim;
                        crowd.ShotsPerSec[i] = shotsRate;
                    }
                }

                for (int k = count; k < perBuilding && CountZoneSoldiers(z.Key) < zoneGrant; k++)
                {
                    Vector3 pos = ob.RoofPointGlobal + new Vector3((k - 0.5f) * 2.2f, 0f, 0f);
                    byte bFlags = (byte)(SoldierCrowd.FlagRooftop | SoldierCrowd.FlagStatic | SoldierCrowd.FlagSuppressible | SoldierCrowd.FlagDefender);
                    if (k == 0 && z.Stage >= BattleStage.Firefight) bFlags |= SoldierCrowd.FlagHeavyGunner;
                    crowd.Spawn(
                        pos,
                        baseYaw,
                        SoldierPose.KneelAim,
                        SoldierState.Firing,
                        ownerSlot,
                        bFlags,
                        true,
                        0,
                        z.Key,
                        bId,
                        aim,
                        shotsRate);
                }
            }
        }

        private void UpdateWindowFlashes(ZoneState z, StreetSampler.ZoneSamples samples, float now, float shotsRate)
        {
            if (samples == null || shotsRate <= 0f || samples.Buildings.Count == 0) return;
            // Suppress window flashes if all nests in zone are heavily suppressed.
            if (z.Nests.Count > 0)
            {
                int supCount = 0;
                for (int i = 0; i < z.Nests.Count; i++)
                    if (GetNestSuppression(z, z.Nests[i]) > 0.5f) supCount++;
                if (supCount >= z.Nests.Count) return;
            }

            // Update runs at 2 Hz (dt = 0.5s): emit fierce window muzzle flashes, occasional outward tracers, and interior fire glow.
            float prob = Mathf.Clamp01(shotsRate * 1.15f);
            Color ownerColor = z.Owner != null && z.Owner.faction != null
                ? z.Owner.faction.color
                : new Color(0.55f, 0.85f, 0.55f, 1f);
            bool heavyBattle = z.Stage >= BattleStage.Assault;
            for (int b = 0; b < samples.Buildings.Count; b++)
            {
                StreetSampler.OccupiedBuilding ob = samples.Buildings[b];
                if (ob.WindowCount <= 0) continue;
                if (NextFx01() < prob)
                {
                    int w = (int)(NextFx01() * ob.WindowCount) % ob.WindowCount;
                    Vector3 winPos = ob.WindowPointsGlobal[w];
                    battleFx.EmitFlash(winPos, 2.2f, new Color(1f, 0.80f, 0.34f, 1f), 0.14f);
                    if (NextFx01() < 0.65f)
                    {
                        Vector3 target = ResolveDefenderAim(z, winPos, b + 1);
                        bool heavy = NextFx01() < UrbanFxPlan.HeavyBurstChance(z.Stage);
                        battleFx.EmitTracer(winPos, target, ownerColor, defender: true, heavy: heavy);
                    }
                }
                if (heavyBattle && (b & 1) == 0 && NextFx01() < 0.45f)
                {
                    int w = (int)(NextFx01() * ob.WindowCount) % ob.WindowCount;
                    battleFx.EmitFlash(ob.WindowPointsGlobal[w], 2.5f, new Color(1f, 0.42f, 0.08f, 0.78f), 0.45f);
                }
            }
        }

        private void UpdateZoneSquads(
            ZoneState z, StreetSampler.ZoneSamples samples, float now, float shotsRate, int zoneGrant)
        {
            BattleHeat.SquadMix(z.Stage, z.Tier, z.AttackerHq != null, out int wantDef, out int wantAtt);
            if (z.Owner == null || z.Nests.Count == 0) wantDef = 0;
            if (z.AttackerHq == null || z.Nests.Count == 0) wantAtt = 0;

            int activeDef = 0;
            int activeAtt = 0;

            for (int i = 0; i < squads.Count; i++)
            {
                Squad sq = squads[i];
                if (!sq.Active || sq.ZoneKey != z.Key) continue;

                PruneDeadMembers(sq);

                if (sq.MemberCount == 0)
                {
                    if (sq.Retreating && now < sq.RespawnAt)
                    {
                        if (sq.Side == BattleSide.Defender) activeDef++; else activeAtt++;
                        continue;
                    }
                    sq.Active = false;
                    sq.PathPoints.Clear();
                    continue;
                }

                if (sq.Side == BattleSide.Defender) activeDef++; else activeAtt++;

                // Check retreat threshold (< 50% alive).
                int half = (sq.InitialSize + 1) / 2;
                if (!sq.Retreating && sq.MemberCount < half)
                {
                    StartSquadRetreat(z, sq, now);
                    continue;
                }

                if (sq.Retreating) continue;

                Building targetNest = FindNestById(z, sq.TargetNestId);
                if (targetNest == null || targetNest.disabled)
                {
                    targetNest = z.Nests.Count > 0 ? z.Nests[0] : null;
                    if (targetNest != null) sq.TargetNestId = targetNest.GetInstanceID();
                }

                Vector3 aimPoint = sq.Side == BattleSide.Defender
                    ? ResolveDefenderAim(z, sq.AnchorGlobal, sq.TargetNestId)
                    : ResolveAttackerAim(z, samples, targetNest);

                float sup = targetNest != null ? GetNestSuppression(z, targetNest) : 0f;
                bool nestSuppressed = sup > 0.5f;
                bool nestPinned = SuppressionMath.IsPinned(sup);
                bool nestBreaching = targetNest != null &&
                    targetNest.TryGetComponent(out OccupiedBuildingMarking mark) && mark.IsBreaching;

                if (sq.Side == BattleSide.Defender && nestSuppressed)
                {
                    for (int m = 0; m < sq.MemberCount; m++)
                    {
                        int slot = sq.Members[m];
                        crowd.ShotsPerSec[slot] = 0f;
                        crowd.ForceProne(slot, 2.5f);
                    }
                    continue;
                }

                for (int m = 0; m < sq.MemberCount; m++)
                {
                    int slot = sq.Members[m];
                    crowd.AimAt[slot] = aimPoint;
                    crowd.ShotsPerSec[slot] = shotsRate;
                }

                // Attacker bounding overwatch & breach rush.
                if (sq.Side == BattleSide.Attacker && z.Stage >= BattleStage.Firefight)
                {
                    AdvanceAttackerSquad(z, samples, sq, targetNest, nestPinned || nestBreaching, now);
                }
            }

            if (samples == null) return;

            for (int d = activeDef; d < wantDef && CountZoneSoldiers(z.Key) < zoneGrant; d++)
                SpawnDefenderSquad(z, samples, d, shotsRate, zoneGrant);

            for (int a = activeAtt; a < wantAtt && CountZoneSoldiers(z.Key) < zoneGrant; a++)
                SpawnAttackerSquad(z, samples, a, shotsRate, zoneGrant);
        }

        private void AdvanceAttackerSquad(
            ZoneState z, StreetSampler.ZoneSamples samples, Squad sq, Building targetNest, bool rushDoor, float now)
        {
            if (targetNest == null) return;
            Vector3 nestGlobal = targetNest.GlobalPosition().AsVector3();

            if (rushDoor)
            {
                Vector3 door = samples != null && samples.DoorPoints.TryGetValue(sq.TargetNestId, out Vector3 dp)
                    ? dp
                    : nestGlobal;
                for (int m = 0; m < sq.MemberCount; m++)
                {
                    int slot = sq.Members[m];
                    if (crowd.State[slot] != SoldierState.Moving)
                        crowd.MoveTo(slot, door, false, exitOnArrival: true);
                }
                return;
            }

            if (sq.PathPoints.Count == 0 || samples == null) return;

            int movingTeam = SquadTactics.MovingTeam(now, sq.Id, z.Stage);
            if (movingTeam < 0) return;

            int nextIdx = Mathf.Min(sq.PathCursor + 1, sq.PathPoints.Count - 1);
            StreetSampler.GroundPoint wp = samples.Ground[sq.PathPoints[nextIdx]];
            if (HorizontalDistSq(wp.Global, nestGlobal) < SquadTactics.AssaultLine * SquadTactics.AssaultLine)
                return;

            bool allClose = true;
            Vector3 lateral = Vector3.Cross(Vector3.up, z.AttackDir).normalized;
            for (int m = 0; m < sq.MemberCount; m++)
            {
                int slot = sq.Members[m];
                if ((m & 1) != movingTeam) continue;
                float lat = ((m - sq.MemberCount * 0.5f) * 1.4f);
                Vector3 dest = wp.Global + lateral * Mathf.Clamp(lat, -3f, 3f);
                if (HorizontalDistSq(crowd.Pos[slot], dest) > 9f)
                {
                    allClose = false;
                    if (crowd.State[slot] != SoldierState.Moving)
                        crowd.MoveTo(slot, dest, wp.HasCover);
                }
            }
            if (allClose && sq.PathCursor < sq.PathPoints.Count - 1)
                sq.PathCursor++;
        }

        private void SpawnDefenderSquad(
            ZoneState z, StreetSampler.ZoneSamples samples, int ordinal, float shotsRate, int zoneGrant)
        {
            if (z.Nests.Count == 0 || z.Owner == null) return;
            Building nest = z.Nests[ordinal % z.Nests.Count];
            if (nest == null || nest.disabled) return;
            int nestId = nest.GetInstanceID();
            Vector3 nestGlobal = nest.GlobalPosition().AsVector3();

            candidateIndicesScratch.Clear();
            for (int i = 0; i < samples.Ground.Count; i++)
            {
                Vector3 p = samples.Ground[i].Global;
                if (HorizontalDistSq(p, nestGlobal) <= 40f * 40f &&
                    Vector3.Dot(p - nestGlobal, z.AttackDir) > 0f)
                {
                    candidateIndicesScratch.Add(i);
                }
            }
            if (candidateIndicesScratch.Count == 0)
            {
                for (int i = 0; i < samples.Ground.Count; i++)
                    if (HorizontalDistSq(samples.Ground[i].Global, nestGlobal) <= 55f * 55f)
                        candidateIndicesScratch.Add(i);
            }
            if (candidateIndicesScratch.Count == 0) return;

            Vector3 door = samples.DoorPoints.TryGetValue(nestId, out Vector3 dp)
                ? dp
                : samples.Ground[candidateIndicesScratch[0]].Global;

            int targetSize = SquadTactics.SquadSize(z.Stage, false);
            Squad sq = AllocSquad(z.Key, BattleSide.Defender, nestId, z.Owner, door, nestGlobal, targetSize);
            byte factionSlot = crowd.RegisterFaction(z.Owner);
            float yaw = Mathf.Atan2(z.AttackDir.x, z.AttackDir.z);
            Vector3 aim = ResolveDefenderAim(z, door, nestId);

            for (int m = 0; m < targetSize && CountZoneSoldiers(z.Key) < zoneGrant; m++)
            {
                int gpIdx = candidateIndicesScratch[(ordinal * 5 + m) % candidateIndicesScratch.Count];
                StreetSampler.GroundPoint gp = samples.Ground[gpIdx];
                Vector3 spawnPos = door + new Vector3((m % 3 - 1) * 1.1f, 0f, (m / 3) * 1.1f);
                int slot = crowd.Spawn(
                    spawnPos, yaw, SoldierPose.RunA, SoldierState.Firing, factionSlot,
                    (byte)(SoldierCrowd.FlagSuppressible | SoldierCrowd.FlagDefender | (m == 0 ? SoldierCrowd.FlagHeavyGunner : 0)),
                    gp.HasCover, sq.Id, z.Key, nestId, aim, shotsRate);
                if (slot < 0) break;
                sq.Members[sq.MemberCount++] = slot;
                crowd.MoveTo(slot, gp.Global, gp.HasCover);
            }
            if (sq.MemberCount == 0) sq.Active = false;
            candidateIndicesScratch.Clear();
        }

        private void SpawnAttackerSquad(
            ZoneState z, StreetSampler.ZoneSamples samples, int ordinal, float shotsRate, int zoneGrant)
        {
            if (z.Nests.Count == 0 || z.AttackerHq == null) return;
            Building targetNest = z.Nests[ordinal % z.Nests.Count];
            if (targetNest == null || targetNest.disabled) return;
            int targetNestId = targetNest.GetInstanceID();
            Vector3 targetGlobal = targetNest.GlobalPosition().AsVector3();

            // Check if zone has an enemy/assault outpost nest to anchor attackers.
            Vector3 anchor = Vector3.zero;
            bool hasOutpost = false;
            for (int i = 0; i < z.Nests.Count; i++)
            {
                Building n = z.Nests[i];
                if (n != null && !n.disabled && n.NetworkHQ != null && n.NetworkHQ != z.Owner)
                {
                    anchor = n.GlobalPosition().AsVector3();
                    hasOutpost = true;
                    break;
                }
            }
            if (!hasOutpost)
            {
                if (z.HasNearestArmor)
                {
                    Vector3 away = (z.NearestArmorGlobal - targetGlobal);
                    away.y = 0f;
                    away = away.sqrMagnitude > 1f ? away.normalized : z.AttackDir;
                    anchor = z.NearestArmorGlobal + away * (30f + (ordinal % 3) * 12f);
                    if (samples.Ground.Count > 0)
                        anchor.y = NearestGroundY(samples, anchor);
                }
                else
                {
                    // Anchor attackers on actual urban street points surrounded by buildings (45-150m from target nest)
                    // so fighting stays inside the city avenues instead of drifting onto airfield grass.
                    bool foundStreet = false;
                    float bestScore = float.MinValue;
                    for (int pass = 0; pass < 2 && !foundStreet; pass++)
                    {
                        bool requireUrban = pass == 0;
                        for (int i = 0; i < samples.Ground.Count; i++)
                        {
                            StreetSampler.GroundPoint g = samples.Ground[i];
                            if (requireUrban && !g.NearBuilding) continue;
                            Vector3 gp = g.Global;
                            float dSq = HorizontalDistSq(gp, targetGlobal);
                            if (dSq < 45f * 45f || dSq > 155f * 155f) continue;
                            Vector3 rel = gp - targetGlobal;
                            rel.y = 0f;
                            float align = Vector3.Dot(rel.normalized, z.AttackDir) * 0.55f;
                            float coverBonus = g.HasCover ? 0.35f : 0f;
                            float spreadBias = ((Deterministic.Hash(ordinal, i, 53) & 255) / 255f) * 0.55f;
                            float score = align + coverBonus + spreadBias;
                            if (score > bestScore)
                            {
                                bestScore = score;
                                anchor = gp;
                                foundStreet = true;
                            }
                        }
                    }
                    if (!foundStreet)
                    {
                        anchor = targetGlobal + z.AttackDir * 95f;
                        if (samples.Ground.Count > 0) anchor.y = NearestGroundY(samples, anchor);
                    }
                }
            }

            int targetSize = SquadTactics.SquadSize(z.Stage, true);
            Squad sq = AllocSquad(z.Key, BattleSide.Attacker, targetNestId, z.AttackerHq, anchor, targetGlobal, targetSize);

            // Build attack path from ground points within 40m of segment anchor -> targetGlobal.
            Vector3 seg = targetGlobal - anchor;
            seg.y = 0f;
            float segLenSq = Mathf.Max(1f, seg.sqrMagnitude);
            for (int i = 0; i < samples.Ground.Count; i++)
            {
                Vector3 gp = samples.Ground[i].Global;
                Vector3 rel = gp - anchor;
                rel.y = 0f;
                float proj = Mathf.Clamp01(Vector3.Dot(rel, seg) / segLenSq);
                Vector3 closest = anchor + seg * proj;
                if (HorizontalDistSq(gp, closest) <= 40f * 40f)
                    sq.PathPoints.Add(i);
            }
            sq.PathPoints.Sort((a, b) =>
                HorizontalDistSq(samples.Ground[a].Global, anchor)
                    .CompareTo(HorizontalDistSq(samples.Ground[b].Global, anchor)));

            byte factionSlot = crowd.RegisterFaction(z.AttackerHq);
            Vector3 toTarget = (targetGlobal - anchor);
            toTarget.y = 0f;
            float yaw = toTarget.sqrMagnitude > 0.1f ? Mathf.Atan2(toTarget.x, toTarget.z) : 0f;
            Vector3 side = Vector3.Cross(Vector3.up, toTarget.sqrMagnitude > 0.1f ? toTarget.normalized : Vector3.forward);
            Vector3 aim = ResolveAttackerAim(z, samples, targetNest);

            for (int m = 0; m < targetSize && CountZoneSoldiers(z.Key) < zoneGrant; m++)
            {
                Vector3 offset = side * ((m % 4 - 1.5f) * 2.2f) - toTarget.normalized * ((m / 4) * 2.5f);
                Vector3 pos = anchor + offset;
                int slot = crowd.Spawn(
                    pos, yaw, SoldierPose.KneelAim, SoldierState.Firing, factionSlot,
                    (byte)(SoldierCrowd.FlagSuppressible | (m == 0 ? SoldierCrowd.FlagHeavyGunner : 0)),
                    true, sq.Id, z.Key, targetNestId, aim, shotsRate);
                if (slot < 0) break;
                sq.Members[sq.MemberCount++] = slot;
                if (sq.PathPoints.Count > 0)
                {
                    int wpIdx = sq.PathPoints[0];
                    crowd.MoveTo(slot, samples.Ground[wpIdx].Global + offset * 0.4f, samples.Ground[wpIdx].HasCover);
                }
            }
            if (sq.MemberCount == 0) sq.Active = false;
        }

        private void SpawnOccupationSquad(ZoneState z, Building nest, Vector3 nestGlobal)
        {
            if (z.Owner == null || nest == null) return;
            if (!sampler.TryGetSamples(z.Key, out StreetSampler.ZoneSamples samples)) return;
            if (!samples.DoorPoints.TryGetValue(nest.GetInstanceID(), out Vector3 door))
                door = nestGlobal;

            Vector3 start = door - z.AttackDir * (60f + (nest.GetInstanceID() & 31));
            if (samples.Ground.Count > 0) start.y = NearestGroundY(samples, start);
            byte factionSlot = crowd.RegisterFaction(z.Owner);
            float yaw = Mathf.Atan2(z.AttackDir.x, z.AttackDir.z);

            for (int k = 0; k < 6; k++)
            {
                Vector3 pos = start + new Vector3((k - 2.5f) * 1.4f, 0f, (k & 1) * 1.5f);
                int slot = crowd.Spawn(
                    pos, yaw, SoldierPose.RunA, SoldierState.Moving, factionSlot,
                    SoldierCrowd.FlagExitOnArrival, false, 0, z.Key, nest.GetInstanceID(), nestGlobal, 0f);
                if (slot >= 0) crowd.MoveTo(slot, door, false, exitOnArrival: true);
            }
        }

        private void UpdateAttrition(ZoneState z, float now)
        {
            float interval = SquadTactics.AttritionInterval(z.Stage);
            if (interval <= 0f) return;
            if (now < z.NextAttritionAt) return;
            z.NextAttritionAt = now + interval;

            float defSup = z.Airbase != null && GameAccess.IsServer()
                ? StrikeSuppression.AverageFor(z.Airbase)
                : AverageLocalSuppression(z);
            int intact = 0;
            for (int i = 0; i < z.Nests.Count; i++)
                if (z.Nests[i] != null && !z.Nests[i].disabled) intact++;

            BattleSide losing = SquadTactics.LosingSide(defSup, z.Contested, z.ControlBalance, intact);
            FactionHQ losingHq = losing == BattleSide.Defender ? z.Owner : z.AttackerHq;
            if (losingHq == null) return;

            losingMembersScratch.Clear();
            for (int i = 0; i < squads.Count; i++)
            {
                Squad sq = squads[i];
                if (!sq.Active || sq.ZoneKey != z.Key || sq.Side != losing || sq.Retreating) continue;
                for (int m = 0; m < sq.MemberCount; m++)
                {
                    int slot = sq.Members[m];
                    SoldierState st = crowd.State[slot];
                    if (st != SoldierState.Gone && st != SoldierState.Down && st != SoldierState.Thrown)
                        losingMembersScratch.Add(slot);
                }
            }
            if (losingMembersScratch.Count > 0)
            {
                int pick = losingMembersScratch[(int)(NextFx01() * losingMembersScratch.Count) % losingMembersScratch.Count];
                crowd.ForceDown(pick);
            }
            losingMembersScratch.Clear();
        }

        private void UpdateSetPieceFx(ZoneState z, StreetSampler.ZoneSamples samples, float now)
        {
            if (z.Stage < BattleStage.Firefight || z.Nests.Count == 0) return;

            // 1. RPG volleys streaking between city streets and occupied facades.
            float rpgInt = UrbanFxPlan.RpgInterval(z.Stage);
            if (rpgInt > 0f && z.AttackerHq != null && now >= z.NextRpgAt)
            {
                z.NextRpgAt = now + rpgInt * (0.7f + NextFx01() * 0.6f);
                Building target = z.Nests[(int)(NextFx01() * z.Nests.Count) % z.Nests.Count];
                if (target != null)
                {
                    Vector3 dst = target.GlobalPosition().AsVector3();
                    if (samples != null && samples.Buildings.Count > 0 && NextFx01() < 0.65f)
                    {
                        StreetSampler.OccupiedBuilding ob = samples.Buildings[(int)(NextFx01() * samples.Buildings.Count) % samples.Buildings.Count];
                        if (ob.WindowCount > 0) dst = ob.WindowPointsGlobal[(int)(NextFx01() * ob.WindowCount) % ob.WindowCount];
                    }
                    Vector3 src = PickContestedStreetPoint(z, samples, dst, 65f, 150f) + Vector3.up * 1.4f;
                    battleFx.EmitRpg(src, dst);
                }
            }

            // 2. Urban mortar / grenade / heavy shell explosions kicking up tall CAS-readable dust & debris plumes
            // strictly anchored near live city blocks/nests (never open farmland).
            float mortarInt = UrbanFxPlan.MortarInterval(z.Stage);
            if (mortarInt > 0f && now >= z.NextMortarAt)
            {
                z.NextMortarAt = now + mortarInt * (0.65f + NextFx01() * 0.7f);
                Building anchorNest = z.Nests[(int)(NextFx01() * z.Nests.Count) % z.Nests.Count];
                Vector3 refPos = anchorNest != null ? anchorNest.GlobalPosition().AsVector3() : z.CenterGlobal;
                Vector3 impact = PickContestedStreetPoint(z, samples, refPos, 16f, 80f);
                float scale = z.Stage >= BattleStage.Assault ? (0.95f + NextFx01() * 0.40f) : (0.75f + NextFx01() * 0.3f);
                battleFx.EmitExplosion(impact, scale);
            }

            // 3. Tactical colored CAS smoke markers (FLOT identification from 250-2000 m AGL).
            if (now >= z.NextTacticalSmokeAt)
            {
                z.NextTacticalSmokeAt = now + 1.45f;
                GameManager.GetLocalAircraft(out Aircraft localAc);
                FactionHQ viewerHq = localAc != null ? localAc.NetworkHQ : null;
                bool defenderFriendly = viewerHq == null || z.Owner == viewerHq;
                Color defSmoke = defenderFriendly ? new Color(0.16f, 0.90f, 0.42f, 1f) : new Color(0.96f, 0.24f, 0.14f, 1f);
                Color attSmoke = defenderFriendly ? new Color(0.96f, 0.24f, 0.14f, 1f) : new Color(0.16f, 0.90f, 0.42f, 1f);

                Building leadNest = z.Nests[0];
                if (leadNest != null)
                {
                    Vector3 defPos = samples != null && samples.DoorPoints.TryGetValue(leadNest.GetInstanceID(), out Vector3 dp)
                        ? dp
                        : leadNest.GlobalPosition().AsVector3();
                    battleFx.EmitTacticalSmoke(defPos, defSmoke);

                    Vector3 attPos = PickContestedStreetPoint(z, samples, defPos, 50f, 120f);
                    battleFx.EmitTacticalSmoke(attPos, attSmoke);

                    if (z.Stage >= BattleStage.Assault && z.Nests.Count > 1 && z.Nests[1] != null)
                    {
                        Vector3 secondRef = z.Nests[1].GlobalPosition().AsVector3();
                        Vector3 attPos2 = PickContestedStreetPoint(z, samples, secondRef, 45f, 110f);
                        battleFx.EmitTacticalSmoke(attPos2, attSmoke);
                    }
                }
            }

            // 4. Burning street wrecks & dark rising smoke on contested blocks (never put fire orbs on clean intact rooftops).
            if (now >= z.NextBattleSmokeAt)
            {
                z.NextBattleSmokeAt = now + 1.4f;
                int plumes = UrbanFxPlan.BattleSmokePlumes(z.Stage, z.Tier);
                if (plumes > 0)
                {
                    wreckPosScratch.Clear();
                    WarzoneDressingService.CopyWreckPoints(wreckPosScratch);
                    int emitted = 0;
                    for (int i = 0; i < wreckPosScratch.Count && emitted < plumes; i++)
                    {
                        Vector3 wp = wreckPosScratch[i];
                        if (!IsNearAnyNest(z, wp, 240f)) continue;
                        battleFx.EmitBattleSmoke(wp, withFire: true);
                        emitted++;
                    }
                    for (int n = 0; n < z.Nests.Count && emitted < plumes; n++)
                    {
                        Building nest = z.Nests[n];
                        if (nest == null || nest.disabled) continue;
                        bool damaged = nest.TryGetComponent(out OccupiedBuildingMarking mark) && mark.Stage >= 1;
                        Vector3 smokePos = damaged
                            ? nest.GlobalPosition().AsVector3()
                            : (samples != null && samples.DoorPoints.TryGetValue(nest.GetInstanceID(), out Vector3 dp)
                                ? dp
                                : nest.GlobalPosition().AsVector3());
                        battleFx.EmitBattleSmoke(smokePos, withFire: damaged);
                        emitted++;
                    }
                    wreckPosScratch.Clear();
                }
            }

            // 5. Night illumination para-flares over contested blocks.
            Light sun = RenderSettings.sun;
            bool isNight = sun != null && sun.transform.forward.y > 0f;
            if (isNight && now >= z.NextFlareAt)
            {
                z.NextFlareAt = now + 16f + NextFx01() * 10f;
                Vector3 side = Vector3.Cross(Vector3.up, z.AttackDir).normalized;
                float lat = (NextFx01() - 0.5f) * 180f;
                Vector3 flarePos = z.CenterGlobal + Vector3.up * 195f + z.AttackDir * 55f + side * lat;
                battleFx.EmitParaFlare(flarePos);
            }
        }

        private Vector3 PickContestedStreetPoint(
            ZoneState z, StreetSampler.ZoneSamples samples, Vector3 refGlobal, float minDist, float maxDist)
        {
            if (samples != null && samples.Ground.Count > 0)
            {
                float minSq = minDist * minDist;
                float maxSq = maxDist * maxDist;
                int start = (int)(NextFx01() * samples.Ground.Count) % samples.Ground.Count;
                for (int pass = 0; pass < 2; pass++)
                {
                    bool requireUrban = pass == 0;
                    for (int k = 0; k < samples.Ground.Count; k++)
                    {
                        StreetSampler.GroundPoint g = samples.Ground[(start + k) % samples.Ground.Count];
                        if (requireUrban && !g.NearBuilding) continue;
                        float dSq = HorizontalDistSq(g.Global, refGlobal);
                        if (dSq >= minSq && dSq <= maxSq) return g.Global;
                    }
                }
                for (int k = 0; k < samples.Ground.Count; k++)
                {
                    StreetSampler.GroundPoint g = samples.Ground[(start + k) % samples.Ground.Count];
                    if (g.NearBuilding) return g.Global;
                }
                return samples.Ground[start].Global;
            }
            Vector3 fallback = refGlobal + z.AttackDir * ((minDist + maxDist) * 0.5f);
            return fallback;
        }

        public void OnBlast(GlobalPosition position, float radius)
        {
            if (!wasActive || urban == null) return;
            Vector3 g = position.AsVector3();
            bool nearAny = false;
            for (int i = 0; i < activeZones.Count; i++)
            {
                if (HorizontalDistSq(activeZones[i].CenterGlobal, g) <= 1500f * 1500f)
                {
                    nearAny = true;
                    break;
                }
            }
            if (!nearAny) return;

            bool casualties = urban.WarzoneCasualties.Value;
            LastBlastDowned = crowd.React(g, SquadTactics.KillRadius(radius), SquadTactics.SuppressRadius(radius),
                casualties, battleFx);

            float now = Time.unscaledTime;
            float reach = SuppressionMath.ReachFromVisualRadius(radius);
            float strength = SuppressionMath.StrengthFromVisualRadius(radius);
            float reachSq = reach * reach;

            GameManager.GetLocalAircraft(out Aircraft localAc);
            FactionHQ viewerHq = localAc != null ? localAc.NetworkHQ : null;
            Vector3 localPos = localAc != null ? localAc.GlobalPosition().AsVector3() : Vector3.zero;

            for (int i = 0; i < activeZones.Count; i++)
            {
                ZoneState z = activeZones[i];
                if (HorizontalDistSq(z.CenterGlobal, g) <= 1500f * 1500f)
                    z.LastBlastAt = now;

                for (int n = 0; n < z.Nests.Count; n++)
                {
                    Building nest = z.Nests[n];
                    if (nest == null || nest.disabled) continue;
                    Vector3 ng = nest.GlobalPosition().AsVector3();
                    float dSq = (ng - g).sqrMagnitude;
                    if (dSq >= reachSq) continue;
                    float impulse = SuppressionMath.Impulse(Mathf.Sqrt(dSq), reach, strength);
                    if (impulse <= 0f) continue;

                    int id = nest.GetInstanceID();
                    float prev = z.LocalSuppression.TryGetValue(id, out float cur) ? cur : 0f;
                    float next = SuppressionMath.Add(prev, impulse);
                    z.LocalSuppression[id] = next;
                    z.LocalSupHitAt[id] = now;

                    if (!SuppressionMath.IsPinned(prev) && SuppressionMath.IsPinned(next) &&
                        viewerHq != null && nest.NetworkHQ != null && nest.NetworkHQ != viewerHq &&
                        localAc != null && HorizontalDistSq(ng, localPos) <= 4000f * 4000f &&
                        now >= nextGlobalPinnedNoticeAt)
                    {
                        nextGlobalPinnedNoticeAt = now + 15f;
                        if (ModuleServices.TryGet(out IHudBoard board))
                            board.Notice("urban.pinned", HudTone.Info, z.Name + " NEST PINNED", "ASSAULT WINDOW");
                    }
                }
            }

            WarzoneDressingService.NoteBlast(position, radius);
        }

        partial void MaybeNotifyFirefight(ZoneState z, float now)
        {
            if (now < z.NextHudNoticeAt) return;
            if (!GameManager.GetLocalAircraft(out Aircraft localAc) || localAc == null || localAc.NetworkHQ == null)
                return;
            if (HorizontalDistSq(z.CenterGlobal, localAc.GlobalPosition().AsVector3()) > 6000f * 6000f)
                return;
            z.NextHudNoticeAt = now + 120f;
            bool friendly = z.Owner == localAc.NetworkHQ;
            if (ModuleServices.TryGet(out IHudBoard board))
            {
                board.Notice("urban.battle", HudTone.Info,
                    z.Name + " STREET FIGHTING",
                    friendly ? "FRIENDLY TROOPS ENGAGED" : "ENEMY GARRISON ENGAGED");
            }
        }

        private Squad AllocSquad(
            int zoneKey, BattleSide side, int targetNestId, FactionHQ hq,
            Vector3 anchor, Vector3 target, int initialSize)
        {
            Squad sq = null;
            for (int i = 0; i < squads.Count; i++)
            {
                if (!squads[i].Active) { sq = squads[i]; break; }
            }
            if (sq == null)
            {
                sq = new Squad();
                squads.Add(sq);
            }
            sq.Active = true;
            sq.Id = nextSquadId++;
            sq.ZoneKey = zoneKey;
            sq.Side = side;
            sq.TargetNestId = targetNestId;
            sq.Hq = hq;
            sq.AnchorGlobal = anchor;
            sq.TargetGlobal = target;
            sq.Retreating = false;
            sq.RespawnAt = 0f;
            sq.InitialSize = initialSize;
            sq.MemberCount = 0;
            sq.PathCursor = 0;
            sq.PathPoints.Clear();
            return sq;
        }

        private void PruneDeadMembers(Squad sq)
        {
            int write = 0;
            for (int i = 0; i < sq.MemberCount; i++)
            {
                int slot = sq.Members[i];
                SoldierState st = crowd.State[slot];
                if (st != SoldierState.Gone && st != SoldierState.Down && st != SoldierState.Thrown)
                    sq.Members[write++] = slot;
            }
            sq.MemberCount = write;
        }

        private void StartSquadRetreat(ZoneState z, Squad sq, float now)
        {
            sq.Retreating = true;
            sq.RespawnAt = now + 20f + NextFx01() * 20f;
            Vector3 escape = sq.Side == BattleSide.Defender
                ? z.CenterGlobal - z.AttackDir * 220f
                : z.CenterGlobal + z.AttackDir * 280f;
            for (int m = 0; m < sq.MemberCount; m++)
                crowd.MoveTo(sq.Members[m], escape, false, exitOnArrival: true);
        }

        private void RetreatZoneSide(ZoneState z, BattleSide side)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < squads.Count; i++)
            {
                Squad sq = squads[i];
                if (sq.Active && sq.ZoneKey == z.Key && sq.Side == side && !sq.Retreating)
                    StartSquadRetreat(z, sq, now);
            }
        }

        private void RetreatDefendersForNest(ZoneState z, int nestId)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < squads.Count; i++)
            {
                Squad sq = squads[i];
                if (sq.Active && sq.ZoneKey == z.Key && sq.Side == BattleSide.Defender &&
                    sq.TargetNestId == nestId && !sq.Retreating)
                {
                    StartSquadRetreat(z, sq, now);
                }
            }
        }

        private Vector3 ResolveDefenderAim(ZoneState z, Vector3 fromGlobal, int nestId)
        {
            for (int i = 0; i < squads.Count; i++)
            {
                Squad sq = squads[i];
                if (sq.Active && sq.ZoneKey == z.Key && sq.Side == BattleSide.Attacker &&
                    !sq.Retreating && sq.MemberCount > 0)
                {
                    int idx = sq.Members[(int)(NextFx01() * sq.MemberCount) % sq.MemberCount];
                    if (crowd.State[idx] != SoldierState.Gone)
                        return crowd.Pos[idx] + Vector3.up * 0.9f;
                }
            }
            if (z.HasNearestArmor) return z.NearestArmorGlobal + Vector3.up * 1.2f;
            if (sampler.TryGetSamples(z.Key, out StreetSampler.ZoneSamples zSamples) && zSamples.Ground.Count > 0)
                return PickContestedStreetPoint(z, zSamples, fromGlobal, 65f, 165f) + Vector3.up * 1.2f;
            float range = 80f + (Deterministic.Hash(nestId, 19, 0) & 127);
            return fromGlobal + z.AttackDir * range + Vector3.up * 1.2f;
        }

        private Vector3 ResolveAttackerAim(ZoneState z, StreetSampler.ZoneSamples samples, Building targetNest)
        {
            if (samples != null && samples.Buildings.Count > 0)
            {
                StreetSampler.OccupiedBuilding ob = samples.Buildings[(int)(NextFx01() * samples.Buildings.Count) % samples.Buildings.Count];
                if (ob.WindowCount > 0)
                    return ob.WindowPointsGlobal[(int)(NextFx01() * ob.WindowCount) % ob.WindowCount];
            }
            if (targetNest != null) return targetNest.GlobalPosition().AsVector3() + Vector3.up * 1.1f;
            return z.CenterGlobal;
        }

        private static Building FindNestById(ZoneState z, int id)
        {
            for (int i = 0; i < z.Nests.Count; i++)
                if (z.Nests[i] != null && z.Nests[i].GetInstanceID() == id)
                    return z.Nests[i];
            return null;
        }

        private int CountZoneSoldiers(int zoneKey)
        {
            int count = 0;
            for (int i = 0; i < SoldierCrowd.Capacity; i++)
                if (crowd.State[i] != SoldierState.Gone && crowd.ZoneKey[i] == zoneKey)
                    count++;
            return count;
        }

        private float AverageLocalSuppression(ZoneState z)
        {
            if (z.Nests.Count == 0) return 0f;
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < z.Nests.Count; i++)
            {
                Building n = z.Nests[i];
                if (n == null || n.disabled) continue;
                sum += GetNestSuppression(z, n);
                count++;
            }
            return count > 0 ? sum / count : 0f;
        }

        private static float NearestGroundY(StreetSampler.ZoneSamples samples, Vector3 global)
        {
            float bestSq = float.MaxValue;
            float y = global.y;
            for (int i = 0; i < samples.Ground.Count; i++)
            {
                float dSq = HorizontalDistSq(samples.Ground[i].Global, global);
                if (dSq < bestSq) { bestSq = dSq; y = samples.Ground[i].Global.y; }
            }
            return y;
        }

        private float NextFx01()
        {
            fxRng ^= fxRng << 13;
            fxRng ^= fxRng >> 17;
            fxRng ^= fxRng << 5;
            return (fxRng & 0x00FFFFFFu) / 16777216f;
        }
    }
}
