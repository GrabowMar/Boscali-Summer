using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Tracks battle group state, translates sector-level orders (Garrison/Attack/Reserve) into
/// road/zone execution targets for ColumnTrail/GroundColumn, and handles ownership flips cleanly.
/// </summary>
internal sealed partial class WarGeneralAi
{
    private const float NoReplacementsS = 480f;
    private const float MinHoldSeconds = 120f;
    private const float InContactM = 2000f;
    private const float ThreatBreakRatio = 1.5f;
    private const float PlayerAttackReadiness = 0.35f;

    private sealed class GroupRecord
    {
        public int Alive;
        public int Full;
        public float LostShare;
        public float GrewAt;
        public float AssignedAt = float.NegativeInfinity;
        public bool Worn;
        public bool PlayerOrdered;
        public int LastSectorId;
        public WarSectorOrderKind LastOrder;
    }

    private readonly Dictionary<int, GroupRecord> records = new Dictionary<int, GroupRecord>(48);
    private readonly List<int> goneScratch = new List<int>(8);
    private readonly List<BattleGroup> idleGroups = new List<BattleGroup>(16);
    private readonly HashSet<int> pathVisited = new HashSet<int>(32);
    private readonly Queue<int> pathQueue = new Queue<int>(32);
    private readonly Dictionary<int, int> pathParent = new Dictionary<int, int>(32);

    private GroupRecord RecordOf(BattleGroup g)
    {
        if (!records.TryGetValue(g.Id, out GroupRecord rec))
            records[g.Id] = rec = new GroupRecord
            {
                Alive = g.AliveCount,
                Full = g.PendingSpawns > 0 || g.Restored ? g.MaxCount : g.AliveCount,
                LastSectorId = g.AssignedSectorId,
                LastOrder = g.SectorOrder,
            };
        return rec;
    }

    private bool Free(BattleGroup g) => g.IsAutoAdopted || !IsPlayerSeated(g.Side);

    private static bool CanFight(BattleGroup g) =>
        g.AliveCount > 0 && WarAttackRules.IsCombat(g.Template) && g.Activity != WarGroupActivity.Withdraw;

    private void TrackGroups(WarModel model)
    {
        float now = model.GameTime;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            GroupRecord rec = RecordOf(g);
            if (g.AliveCount < rec.Alive) rec.LostShare += 1f - (float)g.AliveCount / Math.Max(1, rec.Alive);
            rec.Full = Math.Max(rec.Full, g.AliveCount);
            bool worn = g.AliveCount > 0 && WarAttackRules.IsWorn(rec.Worn, g.AliveCount, rec.Full);
            if (g.AliveCount > rec.Alive || (worn && !rec.Worn)) rec.GrewAt = now;
            if (worn && now - rec.GrewAt >= NoReplacementsS)
            {
                rec.Full = g.AliveCount;
                worn = false;
            }
            rec.Worn = worn;
            rec.Alive = g.AliveCount;
        }
        if (records.Count <= model.Groups.Count) return;
        goneScratch.Clear();
        foreach (int id in records.Keys)
            if (model.FindGroup(id) == null) goneScratch.Add(id);
        for (int i = 0; i < goneScratch.Count; i++) records.Remove(goneScratch[i]);
    }

    /// <summary>Immediately assigns and resolves a group after a player RTS command.</summary>
    internal void ReleaseAndResolveGroup(WarModel model, BattleGroup g, bool playerOrdered)
    {
        GroupRecord rec = RecordOf(g);
        rec.PlayerOrdered = playerOrdered;
        rec.AssignedAt = model.GameTime;
        rec.LastSectorId = g.AssignedSectorId;
        rec.LastOrder = g.SectorOrder;
        g.GoesIn = false;
        ResolveGroupExecution(model, g, rec, GetSideState(g.Side));
    }

    private void AssignGroupToSector(WarModel model, BattleGroup g, int sectorId, WarSectorOrderKind order, bool playerOrdered)
    {
        GroupRecord rec = RecordOf(g);
        bool changed = g.AssignedSectorId != sectorId || g.SectorOrder != order;
        g.AssignedSectorId = sectorId;
        g.SectorOrder = order;
        if (changed || float.IsNegativeInfinity(rec.AssignedAt))
        {
            rec.AssignedAt = model.GameTime;
            rec.LastSectorId = sectorId;
            rec.LastOrder = order;
            rec.PlayerOrdered = playerOrdered;
            g.GoesIn = false;
        }
        ResolveGroupExecution(model, g, rec, GetSideState(g.Side));
    }

    private void ResolveAllGroups(WarModel model, byte side, SidePlannerState st)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || g.AliveCount <= 0) continue;
            GroupRecord rec = RecordOf(g);

            // Seed legacy/stray groups onto their current sector.
            if (g.AssignedSectorId == 0 || !model.TryGetSector(g.AssignedSectorId, out Sector sec))
            {
                if (model.TryGetSectorOfZone(g.TargetZoneId, out Sector fromZone))
                    g.AssignedSectorId = fromZone.Id;
                else if (FindNearestSector(model, side, g.X, g.Z, ownedOnly: true) is { } nearOwn)
                    g.AssignedSectorId = nearOwn.Id;
                if (!model.TryGetSector(g.AssignedSectorId, out sec)) continue;
            }

            // Sector flip handling.
            if (g.SectorOrder == WarSectorOrderKind.Attack && sec.Owner == side && !sec.IsContested)
            {
                g.SectorOrder = WarSectorOrderKind.Garrison;
                rec.AssignedAt = model.GameTime;
                g.GoesIn = false;
                Notify?.Invoke(side, $"{g.Name} secured {sec.Name} - now garrisoning");
            }
            else if (g.SectorOrder != WarSectorOrderKind.Attack && sec.Owner != side && !HasOwnedZone(model, side, sec))
            {
                float localOdds = EstimateGroupOdds(model, side, g, sec);
                if (Free(g) && CanFight(g) && localOdds >= 0.8f)
                {
                    g.SectorOrder = WarSectorOrderKind.Attack;
                    rec.AssignedAt = model.GameTime;
                    Notify?.Invoke(side, $"{g.Name} counterattacking {sec.Name}");
                }
                else
                {
                    Sector fallback = FindNearestSector(model, side, g.X, g.Z, ownedOnly: true);
                    if (fallback != null)
                    {
                        g.AssignedSectorId = fallback.Id;
                        g.SectorOrder = WarSectorOrderKind.Reserve;
                        rec.AssignedAt = model.GameTime;
                        g.GoesIn = false;
                        sec = fallback;
                        Notify?.Invoke(side, $"{g.Name} falling back to {fallback.Name}");
                    }
                }
            }

            // Worn AI groups withdraw to nearest safe owned sector until healed to >= 75%.
            if (Free(g) && rec.Worn && g.SectorOrder != WarSectorOrderKind.Reserve)
            {
                Sector safe = FindSafestOwnedSector(model, side, g.X, g.Z);
                if (safe != null)
                {
                    g.AssignedSectorId = safe.Id;
                    g.SectorOrder = WarSectorOrderKind.Reserve;
                    rec.AssignedAt = model.GameTime;
                    g.GoesIn = false;
                }
            }

            ResolveGroupExecution(model, g, rec, st);
        }
    }

    private void ResolveGroupExecution(WarModel model, BattleGroup g, GroupRecord rec, SidePlannerState st)
    {
        if (!model.TryGetSector(g.AssignedSectorId, out Sector sec)) return;

        switch (g.SectorOrder)
        {
            case WarSectorOrderKind.Reserve:
            {
                Zone hub = BestOwnedZoneInSector(model, g.Side, sec, preferFront: false)
                    ?? model.NearestOwnTown(g.Side, g.X, g.Z);
                if (hub != null)
                {
                    g.GoesIn = false;
                    model.Assign(g, WarGroupMission.Reserve, hub.Id, 0);
                }
                break;
            }

            case WarSectorOrderKind.Garrison:
            {
                if (PickBestBorderRoad(model, g.Side, sec, out Zone ours, out Link road))
                {
                    g.GoesIn = false;
                    model.Assign(g, WarGroupMission.Objective, ours.Id, road.Id);
                }
                else
                {
                    Zone hub = BestOwnedZoneInSector(model, g.Side, sec, preferFront: true)
                        ?? model.NearestOwnTown(g.Side, g.X, g.Z);
                    if (hub != null)
                    {
                        g.GoesIn = false;
                        model.Assign(g, WarGroupMission.Garrison, hub.Id, 0);
                    }
                }
                break;
            }

            case WarSectorOrderKind.Attack:
            {
                if (!TryPickAttackLeg(model, g.Side, sec, out Zone targetZone, out int roadId))
                {
                    // No enemy zone left in sector: hold hub.
                    Zone hub = BestOwnedZoneInSector(model, g.Side, sec, preferFront: true);
                    if (hub != null) model.Assign(g, WarGroupMission.Garrison, hub.Id, 0);
                    g.GoesIn = false;
                    break;
                }

                model.Assign(g, WarGroupMission.Objective, targetZone.Id, roadId);

                if (!g.GoesIn && CanFight(g))
                {
                    bool player = rec.PlayerOrdered && IsPlayerSeated(g.Side);
                    float reqReady = player ? PlayerAttackReadiness : WarAttackRules.NeededReadiness();
                    bool nearOrStaged = g.ToGoM <= InContactM || Distance(g.X, g.Z, targetZone.X, targetZone.Z) <= 7500f;
                    if (nearOrStaged && g.Readiness >= reqReady)
                    {
                        if (player)
                        {
                            g.GoesIn = true;
                        }
                        else
                        {
                            float waited = MathF.Max(0f, model.GameTime - st.AttackWaitingSince);
                            float odds = EstimateGroupOdds(model, g.Side, g, sec);
                            if (odds >= WarAttackRules.NeededOdds(waited))
                                g.GoesIn = true;
                        }
                    }
                }
                break;
            }
        }
    }

    private bool PickBestBorderRoad(WarModel model, byte side, Sector sec, out Zone ours, out Link bestRoad)
    {
        ours = null;
        bestRoad = null;
        float bestThreat = -1f;
        for (int i = 0; i < sec.ZoneIds.Length; i++)
        {
            if (!model.TryGetZone(sec.ZoneIds[i], out Zone z) || z.Owner != side) continue;
            for (int l = 0; l < z.LinkIds.Length; l++)
            {
                if (!model.LeadsAcross(z.LinkIds[l], side) || !model.TryGetLink(z.LinkIds[l], out Link road)) continue;
                int otherId = road.ZoneA == z.Id ? road.ZoneB : road.ZoneA;
                if (!model.TryGetZone(otherId, out Zone enemy)) continue;
                float threat = KnownEnemyNear(side, enemy.X, enemy.Z, 3000f) + (enemy.Owner != 0 ? 1f : 0f);
                if (threat > bestThreat)
                {
                    bestThreat = threat;
                    ours = z;
                    bestRoad = road;
                }
            }
        }
        return bestRoad != null;
    }

    private bool TryPickAttackLeg(WarModel model, byte side, Sector targetSector, out Zone attackZone, out int roadId)
    {
        attackZone = null;
        roadId = 0;

        // 1. Direct land foothold into an enemy-owned zone inside the target sector.
        int bestPriority = int.MaxValue;
        float bestDist = float.PositiveInfinity;
        for (int i = 0; i < targetSector.ZoneIds.Length; i++)
        {
            if (!model.TryGetZone(targetSector.ZoneIds[i], out Zone z) || z.Owner == side) continue;
            for (int l = 0; l < z.LinkIds.Length; l++)
            {
                if (!model.TryGetLink(z.LinkIds[l], out Link road) || road.IsSeaOrAirFallback) continue;
                int otherId = road.ZoneA == z.Id ? road.ZoneB : road.ZoneA;
                if (!model.TryGetZone(otherId, out Zone ours) || ours.Owner != side) continue;
                int pri = ZoneAttackPriority(z.Kind);
                if (pri < bestPriority || (pri == bestPriority && road.LengthM < bestDist))
                {
                    bestPriority = pri;
                    bestDist = road.LengthM;
                    attackZone = z;
                    roadId = road.Id;
                }
            }
        }
        if (attackZone != null) return true;

        // 2. Multi-hop land BFS backwards from target sector to first friendly-adjacent enemy zone.
        pathVisited.Clear();
        pathQueue.Clear();
        pathParent.Clear();
        for (int i = 0; i < targetSector.ZoneIds.Length; i++)
        {
            int zid = targetSector.ZoneIds[i];
            if (model.TryGetZone(zid, out Zone tz) && tz.Owner != side && pathVisited.Add(zid))
                pathQueue.Enqueue(zid);
        }

        while (pathQueue.Count > 0)
        {
            int curId = pathQueue.Dequeue();
            if (!model.TryGetZone(curId, out Zone cur)) continue;
            for (int l = 0; l < cur.LinkIds.Length; l++)
            {
                if (!model.TryGetLink(cur.LinkIds[l], out Link road) || road.IsSeaOrAirFallback) continue;
                int nextId = road.ZoneA == curId ? road.ZoneB : road.ZoneA;
                if (!model.TryGetZone(nextId, out Zone next)) continue;
                if (next.Owner == side)
                {
                    attackZone = cur;
                    roadId = road.Id;
                    return true;
                }
                if (pathVisited.Add(nextId))
                {
                    pathParent[nextId] = curId;
                    pathQueue.Enqueue(nextId);
                }
            }
        }

        return false;
    }

    private float EstimateGroupOdds(WarModel model, byte side, BattleGroup g, Sector sec)
    {
        float own = WarAttackRules.Strength(g);
        float enemy = KnownEnemyNear(side, sec.CenterX, sec.CenterZ, 5000f);
        if (enemy <= 0.1f && model.TryGetZone(sec.AnchorZoneId, out Zone az))
            enemy = WarAttackRules.DefendersOf(az);
        if (sec.Owner != side && sec.AnchorKind == WarSectorAnchorKind.Fortress && sec.FortressIntact)
            enemy *= 1.25f;
        return own / MathF.Max(0.5f, enemy);
    }

    private bool CanReassignWithHysteresis(WarModel model, BattleGroup g, Sector currentSec)
    {
        GroupRecord rec = RecordOf(g);
        if (model.GameTime - rec.AssignedAt >= MinHoldSeconds) return true;
        if (currentSec == null) return true;
        if (currentSec.Owner != g.Side && !HasOwnedZone(model, g.Side, currentSec)) return true;
        if (rec.Worn) return true;
        if (sectorFacts.TryGetValue((g.Side, currentSec.Id), out SectorFact cur) &&
            cur.EnemyPower > ThreatBreakRatio * MathF.Max(1f, cur.OwnPower))
            return true;
        return false;
    }

    private void TakeOver(WarModel model, byte side)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side) continue;
            g.Stance = WarGroupStance.Balanced;
            g.IsAutoAdopted = true;
            RecordOf(g).PlayerOrdered = false;
        }
    }

    private static bool HasOwnedZone(WarModel model, byte side, Sector sec)
    {
        for (int i = 0; i < sec.ZoneIds.Length; i++)
            if (model.TryGetZone(sec.ZoneIds[i], out Zone z) && z.Owner == side) return true;
        return false;
    }

    private static Zone BestOwnedZoneInSector(WarModel model, byte side, Sector sec, bool preferFront)
    {
        Zone best = null;
        int bestRank = int.MaxValue;
        for (int i = 0; i < sec.ZoneIds.Length; i++)
        {
            if (!model.TryGetZone(sec.ZoneIds[i], out Zone z) || z.Owner != side) continue;
            bool front = false;
            for (int l = 0; l < z.LinkIds.Length; l++)
                if (model.LeadsAcross(z.LinkIds[l], side)) { front = true; break; }
            int rank = ZoneAttackPriority(z.Kind) + (preferFront ? (front ? 0 : 10) : (front ? 10 : 0));
            if (rank < bestRank) { bestRank = rank; best = z; }
        }
        return best;
    }

    private static int ZoneAttackPriority(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Airbase => 0,
        WarZoneKind.Factory => 1,
        WarZoneKind.Port => 2,
        WarZoneKind.Town => 3,
        _ => 4,
    };

    private static Sector FindNearestSector(WarModel model, byte side, float x, float z, bool ownedOnly)
    {
        Sector best = null;
        float bestD2 = float.PositiveInfinity;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            if (ownedOnly && s.Owner != side && !HasOwnedZone(model, side, s)) continue;
            float dx = s.CenterX - x, dz = s.CenterZ - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; best = s; }
        }
        return best;
    }

    private Sector FindSafestOwnedSector(WarModel model, byte side, float x, float z)
    {
        Sector best = null;
        float bestScore = float.PositiveInfinity;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            if (s.Owner != side && !HasOwnedZone(model, side, s)) continue;
            float score = Distance(x, z, s.CenterX, s.CenterZ) + (s.IsContested ? 20000f : 0f);
            if (score < bestScore) { bestScore = score; best = s; }
        }
        return best;
    }
}
