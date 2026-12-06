using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Cyber;

internal enum AnchorKind : byte { EwTruck = 0, DataCenter = 1 }
internal enum AnchorHealth : byte { Live = 0, Damaged = 1, Down = 2 }

internal static class AnchorRules
{
    public const float DamagedHealth = 0.5f, GraceSeconds = 120f;
    public const float EwReach = 32000f, DamagedReachFactor = 0.6f;
    public const float RebuildTruck = 100f, RebuildDataCenter = 300f;
    public const float TraceLockSeconds = 90f, TraceRevealSeconds = 120f;
    public const int MaxTrucks = 2, MaxDataCenters = 2;

    public static AnchorHealth Of(float healthFraction, bool down)
    {
        if (down) return AnchorHealth.Down;
        if (!float.IsFinite(healthFraction)) return AnchorHealth.Down;
        return healthFraction <= DamagedHealth ? AnchorHealth.Damaged : AnchorHealth.Live;
    }

    public static float Reach(AnchorHealth health) =>
        health == AnchorHealth.Live ? EwReach : health == AnchorHealth.Damaged ? EwReach * DamagedReachFactor : 0f;

    public static float RebuildGoal(AnchorKind kind) => kind == AnchorKind.EwTruck ? RebuildTruck : RebuildDataCenter;
}

internal readonly struct SiteCandidate
{
    public readonly int Id;
    public readonly float X, Z, RearScore, FrontDistance;
    public SiteCandidate(int id, float x, float z, float rearScore, float frontDistance) { Id = id; X = x; Z = z; RearScore = rearScore; FrontDistance = frontDistance; }
}

internal static class CyberPlacement
{
    public const float FrontFraction = 0.15f, SeparationFraction = 0.15f;
    public const int MaxCandidates = 128;

    public static int Pick(IReadOnlyList<SiteCandidate> legal, float diagonal, int max, IReadOnlyList<SiteCandidate> avoid, float avoidRadius, List<int> chosen)
    {
        chosen.Clear();
        if (legal == null || legal.Count > MaxCandidates || max <= 0 || !float.IsFinite(diagonal) || diagonal <= 0f) return 0;
        double minFront = diagonal * (double)FrontFraction, minSep = diagonal * (double)SeparationFraction;
        var order = new List<SiteCandidate>();
        for (int i = 0; i < legal.Count; i++)
        {
            SiteCandidate c = legal[i];
            if (c.Id < 0 || float.IsNaN(c.X) || float.IsNaN(c.Z) || float.IsInfinity(c.X) || float.IsInfinity(c.Z) || float.IsNaN(c.RearScore) || float.IsNaN(c.FrontDistance)) continue;
            if (c.FrontDistance < minFront) continue;
            order.Add(c);
        }
        order.Sort((a, b) => { int r = b.RearScore.CompareTo(a.RearScore); return r != 0 ? r : a.Id.CompareTo(b.Id); });
        var picked = new List<SiteCandidate>();
        foreach (SiteCandidate c in order)
        {
            if (picked.Count >= max) break;
            bool ok = true;
            for (int k = 0; k < picked.Count && ok; k++) ok = Dist(c, picked[k]) >= minSep;
            for (int k = 0; avoid != null && k < avoid.Count && ok; k++) ok = Dist(c, avoid[k]) >= avoidRadius;
            if (!ok) continue;
            picked.Add(c);
            chosen.Add(c.Id);
        }
        return chosen.Count;
    }

    private static double Dist(in SiteCandidate a, in SiteCandidate b)
    {
        double dx = (double)a.X - b.X, dz = (double)a.Z - b.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}

internal sealed class CyberAnchorSet
{
    private readonly AnchorSlotSet[] sets = new AnchorSlotSet[2];

    public CyberAnchorSet(int trucks, int dataCenters)
    {
        sets[(int)AnchorKind.EwTruck] = new AnchorSlotSet(trucks, AnchorRules.MaxTrucks);
        sets[(int)AnchorKind.DataCenter] = new AnchorSlotSet(dataCenters, AnchorRules.MaxDataCenters);
    }

    public int Count(AnchorKind kind) => sets[(int)kind].Capacity;
    public int Add(AnchorKind kind, float x, float z) => sets[(int)kind].Add(x, z);
    public int LiveCount(AnchorKind kind) => sets[(int)kind].LiveCount();
    public bool DataCenterUp => LiveCount(AnchorKind.DataCenter) > 0;
    public AnchorHealth Health(AnchorKind kind, int index) => sets[(int)kind].Health(index);
    public void SetPosition(AnchorKind kind, int index, float x, float z) => sets[(int)kind].SetPosition(index, x, z);
    public void Set(AnchorKind kind, int index, float healthFraction, bool down, float now) => sets[(int)kind].Set(index, healthFraction, down, now);
    public float DownSince(AnchorKind kind, int index) => sets[(int)kind].DownSince(index);
    public bool PastGrace(AnchorKind kind, int index, float now) => sets[(int)kind].PastGrace(index, now, AnchorRules.GraceSeconds);
    public void Restore(AnchorKind kind, int index, float x, float z, float now) => sets[(int)kind].Restore(index, x, z);
    public bool TryPosition(AnchorKind kind, int index, out float x, out float z) => sets[(int)kind].TryPosition(index, out x, out z);

    public bool TruckLocked(int index, float now)
    {
        AnchorSlotSet.Slot s = sets[0].Raw(index);
        return s != null && now < s.LockUntil;
    }

    public void Trace(int index, float now)
    {
        AnchorSlotSet.Slot s = sets[0].Raw(index);
        if (s == null) return;
        s.LockUntil = now + AnchorRules.TraceLockSeconds;
        s.RevealUntil = now + AnchorRules.TraceRevealSeconds;
    }

    public float LockUntil(int index) => sets[0].Raw(index)?.LockUntil ?? 0f;
    public float RevealUntil(int index) => sets[0].Raw(index)?.RevealUntil ?? 0f;

    public int CopyTrucks(List<EwSource> into)
    {
        into.Clear();
        AnchorSlotSet trucks = sets[0];
        for (int i = 0; i < trucks.Capacity; i++)
        {
            AnchorSlotSet.Slot s = trucks.Raw(i);
            float reach = AnchorRules.Reach(s.Health);
            if (s.Placed && reach > 0f) into.Add(new EwSource(i, s.X, s.Z, reach));
        }
        return into.Count;
    }
}

internal readonly struct EwSource
{
    public readonly int Index;
    public readonly float X, Z, Reach;
    public EwSource(int index, float x, float z, float reach) { Index = index; X = x; Z = z; Reach = reach; }
}

internal static class CyberGraph
{
    public const float ChainReach = 12000f;
    public const int MaxNodes = 16;

    public static bool InReach(float ax, float az, float bx, float bz, float reach)
    {
        if (!float.IsFinite(reach) || reach <= 0f) return false;
        double dx = (double)ax - bx, dz = (double)az - bz;
        if (double.IsNaN(dx) || double.IsNaN(dz)) return false;
        return dx * dx + dz * dz <= (double)reach * reach;
    }

    public static bool Reachable(in CyberNode node, IReadOnlyList<EwSource> trucks, IReadOnlyList<CyberNode> held, out int viaTruck, out int viaNode)
    {
        viaTruck = -1; viaNode = 0;
        double bestTruck = double.MaxValue, bestNode = double.MaxValue;
        for (int i = 0; trucks != null && i < trucks.Count; i++)
        {
            EwSource t = trucks[i];
            if (!InReach(t.X, t.Z, node.X, node.Z, t.Reach)) continue;
            double d = Dist2(t.X, t.Z, node.X, node.Z);
            if (d < bestTruck) { bestTruck = d; viaTruck = t.Index; }
        }
        for (int i = 0; held != null && i < held.Count; i++)
        {
            CyberNode h = held[i];
            if (h.Id == node.Id || !InReach(h.X, h.Z, node.X, node.Z, ChainReach)) continue;
            double d = Dist2(h.X, h.Z, node.X, node.Z);
            if (d < bestNode) { bestNode = d; viaNode = h.Id; }
        }
        return viaTruck >= 0 || viaNode != 0;
    }

    public static void Hops(IReadOnlyList<CyberNode> nodes, IReadOnlyList<EwSource> trucks, IReadOnlyList<CyberNode> held, bool[] busy, int maxHops, int[] into)
    {
        int n = nodes.Count;
        for (int i = 0; i < n; i++) into[i] = !busy[i] && Reachable(nodes[i], trucks, held, out _, out _) ? 1 : 0;
        for (int d = 1; d < maxHops; d++)
            for (int i = 0; i < n; i++)
            {
                if (into[i] != d) continue;
                for (int j = 0; j < n; j++)
                    if (into[j] == 0 && !busy[j] && InReach(nodes[i].X, nodes[i].Z, nodes[j].X, nodes[j].Z, ChainReach)) into[j] = d + 1;
            }
    }

    public static int Select(IReadOnlyList<CyberNode> candidates, HashSet<int> keep, int cap, List<CyberNode> into)
    {
        into.Clear();
        if (candidates == null || cap <= 0) return 0;
        var all = new List<CyberNode>(candidates);
        all.Sort((a, b) =>
        {
            bool ka = keep != null && keep.Contains(a.Id), kb = keep != null && keep.Contains(b.Id);
            if (ka != kb) return ka ? -1 : 1;
            int c = a.FrontDistance.CompareTo(b.FrontDistance);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
        for (int i = 0; i < all.Count; i++)
        {
            bool kept = keep != null && keep.Contains(all[i].Id);
            if (!kept && into.Count >= cap) continue;
            into.Add(all[i]);
        }
        return into.Count;
    }

    private static double Dist2(float ax, float az, float bx, float bz)
    {
        double dx = (double)ax - bx, dz = (double)az - bz;
        return dx * dx + dz * dz;
    }
}

internal enum NodeKind : byte { Radar = 0, SamC2 = 1, Relay = 2, Uplink = 3, DataCenter = 4 }

internal readonly struct CyberNode
{
    public readonly int Id, Victim;
    public readonly NodeKind Kind;
    public readonly float X, Z, FrontDistance;
    public readonly uint UnitId;

    public CyberNode(int id, NodeKind kind, float x, float z, uint unitId, float frontDistance, int victim)
    {
        Id = id; Kind = kind; X = x; Z = z; UnitId = unitId; FrontDistance = frontDistance; Victim = victim;
    }
}

internal enum SourceClass : byte { Other = 0, Radar = 1, SamRadar = 2, SamLauncher = 3 }

internal readonly struct SourceUnit
{
    public readonly uint UnitId;
    public readonly SourceClass Class;
    public readonly float X, Z, FrontDistance;
    public SourceUnit(uint unitId, SourceClass cls, float x, float z, float frontDistance)
    { UnitId = unitId; Class = cls; X = x; Z = z; FrontDistance = frontDistance; }
}

internal readonly struct SourcePoint
{
    public readonly uint Key;
    public readonly NodeKind Kind;
    public readonly float X, Z, FrontDistance;
    public SourcePoint(uint key, NodeKind kind, float x, float z, float frontDistance)
    { Key = key; Kind = kind; X = x; Z = z; FrontDistance = frontDistance; }
}

internal readonly struct NodeSeed
{
    public readonly NodeKind Kind;
    public readonly uint Key;
    public readonly float X, Z, FrontDistance;
    public NodeSeed(NodeKind kind, uint key, float x, float z, float frontDistance)
    { Kind = kind; Key = key; X = x; Z = z; FrontDistance = frontDistance; }
}

internal static class CyberNodeBuilder
{
    public const float SamClusterRadius = 3000f;
    public const int SamClusterMax = 4, MaxUnits = 4096, MaxPoints = 64;

    public static void Build(IReadOnlyList<SourceUnit> units, IReadOnlyList<SourcePoint> points, List<NodeSeed> into)
    {
        into.Clear();
        if (units != null && units.Count <= MaxUnits)
        {
            var order = new List<SourceUnit>(units);
            order.Sort((a, b) => a.UnitId.CompareTo(b.UnitId));
            var claimed = new HashSet<uint>();
            for (int i = 0; i < order.Count; i++)
            {
                SourceUnit seed = order[i];
                if (seed.Class != SourceClass.SamRadar || !(float.IsFinite(seed.X) && float.IsFinite(seed.Z)) || claimed.Contains(seed.UnitId)) continue;
                claimed.Add(seed.UnitId);
                for (int take = 1; take < SamClusterMax; take++)
                {
                    int best = -1;
                    double bestD = (double)SamClusterRadius * SamClusterRadius;
                    for (int j = 0; j < order.Count; j++)
                    {
                        SourceUnit c = order[j];
                        if (c.Class != SourceClass.SamLauncher || claimed.Contains(c.UnitId) || !(float.IsFinite(c.X) && float.IsFinite(c.Z))) continue;
                        double dx = (double)c.X - seed.X, dz = (double)c.Z - seed.Z, d = dx * dx + dz * dz;
                        if (d < bestD || (best < 0 && d == bestD)) { best = j; bestD = d; }
                    }
                    if (best < 0) break;
                    claimed.Add(order[best].UnitId);
                }
                into.Add(new NodeSeed(NodeKind.SamC2, seed.UnitId, seed.X, seed.Z, seed.FrontDistance));
            }
            for (int i = 0; i < order.Count; i++)
                if (order[i].Class == SourceClass.Radar && float.IsFinite(order[i].X) && float.IsFinite(order[i].Z))
                    into.Add(new NodeSeed(NodeKind.Radar, order[i].UnitId, order[i].X, order[i].Z, order[i].FrontDistance));
        }
        if (points == null || points.Count > MaxPoints) return;
        for (int i = 0; i < points.Count; i++)
            if (float.IsFinite(points[i].X) && float.IsFinite(points[i].Z))
                into.Add(new NodeSeed(points[i].Kind, points[i].Key, points[i].X, points[i].Z, points[i].FrontDistance));
    }
}

internal sealed class NodeIdTable
{
    public const int Capacity = 256;
    private readonly Dictionary<(NodeKind, uint), int> ids = new Dictionary<(NodeKind, uint), int>();
    private readonly Dictionary<int, (NodeKind, uint)> keys = new Dictionary<int, (NodeKind, uint)>();
    private int next;

    public int GetOrAdd(NodeKind kind, uint key)
    {
        if (ids.TryGetValue((kind, key), out int id)) return id;
        if (ids.Count >= Capacity) return 0;
        id = ++next;
        ids.Add((kind, key), id);
        keys.Add(id, (kind, key));
        return id;
    }

    public bool TryGet(NodeKind kind, uint key, out int id) => ids.TryGetValue((kind, key), out id);

    public bool TryKey(int id, out NodeKind kind, out uint key)
    {
        if (keys.TryGetValue(id, out var pair)) { kind = pair.Item1; key = pair.Item2; return true; }
        kind = default; key = 0;
        return false;
    }

    public void Clear() { ids.Clear(); keys.Clear(); }
}

internal sealed class NodeReveal
{
    public const float VisibleSeconds = 90f, AfterReleaseSeconds = 30f;
    public const int Capacity = NodeIdTable.Capacity;
    private readonly Dictionary<int, float> seen = new Dictionary<int, float>();
    private readonly Dictionary<int, float> linger = new Dictionary<int, float>();

    public void Note(int id, float now)
    {
        if (id <= 0 || !float.IsFinite(now)) return;
        if (!seen.ContainsKey(id) && seen.Count >= Capacity) return;
        seen[id] = now;
    }

    public void Linger(int id, float now)
    {
        if (id <= 0 || !float.IsFinite(now)) return;
        if (!linger.ContainsKey(id) && linger.Count >= Capacity) return;
        linger[id] = now + AfterReleaseSeconds;
    }

    public bool Visible(int id, float now, bool held)
    {
        if (held) return true;
        if (seen.TryGetValue(id, out float at) && now >= at && now - at < VisibleSeconds) return true;
        return linger.TryGetValue(id, out float until) && now < until;
    }

    public void Forget(int id) { seen.Remove(id); linger.Remove(id); }
    public void Clear() { seen.Clear(); linger.Clear(); }
}

internal static class CyberNetWords
{
    public static string Code(NodeKind kind) =>
        kind == NodeKind.Radar ? "RDR" : kind == NodeKind.SamC2 ? "SAM" : kind == NodeKind.Relay ? "RLY" : kind == NodeKind.Uplink ? "UPL" : "DC";

    public static string Name(NodeKind kind) =>
        kind == NodeKind.Radar ? "RADAR" : kind == NodeKind.SamC2 ? "SAM C2" : kind == NodeKind.Relay ? "RELAY" : kind == NodeKind.Uplink ? "UPLINK" : "DATA CENTER";

    public static string Node(NodeKind kind, int id) => Name(kind) + " #" + id.ToString(CultureInfo.InvariantCulture);

    public static int TraceTone(int trace) => trace >= 80 ? 2 : trace >= 50 ? 1 : 0;

    public static float HopProgress(in CyberIntrusionRow x, float now)
    {
        if (x.Phase != IntrusionPhase.Hopping || x.HopSeconds == 0) return 0f;
        float left = x.HopEndsAt - now;
        return Math.Clamp(1f - left / x.HopSeconds, 0f, 1f);
    }
}

internal enum CyberNoticeKind : byte { None, Held, Traced }

internal sealed class CyberNoticeTracker : NoticeTrackerBase
{
    private int lastSeq = -1;

    public void Reset() { lastSeq = -1; ResetGate(); }

    public CyberNoticeKind Observe(bool known, CyberStateData state, float now, bool quiet)
    {
        if (!known || state == null) { Reset(); return CyberNoticeKind.None; }
        int newest = 0;
        foreach (CyberEventRow e in state.Events) newest = Math.Max(newest, e.Seq);
        if (lastSeq < 0) { lastSeq = newest; return CyberNoticeKind.None; }
        CyberNoticeKind found = CyberNoticeKind.None;
        foreach (CyberEventRow e in state.Events)
        {
            if (e.Seq <= lastSeq || !e.Own) continue;
            if (e.Kind == CyberEventKind.Traced) found = CyberNoticeKind.Traced;
            else if (e.Kind == CyberEventKind.NodeHeld && found != CyberNoticeKind.Traced) found = CyberNoticeKind.Held;
        }
        lastSeq = Math.Max(lastSeq, newest);
        return Admit(found != CyberNoticeKind.None, now, quiet) ? found : CyberNoticeKind.None;
    }
}
