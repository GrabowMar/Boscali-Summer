using System.Collections.Generic;
using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal enum WatchKind : byte { Other, AirDefence, Armour }

internal enum WatchAction : byte { None, Scan, Post }

internal enum WatchWhy : byte
{
    None, NotDue, Suspended, NoUplink, Waiting, BoardFull, OverlordCap, MarkRoom, MarkRate, RodNotReady, ScanNotReady, NoSite
}

internal enum WatchScan : byte { Radar, Optical }

internal readonly struct WatchTarget
{
    public readonly int Id;
    public readonly float X, Z, Value, ExpiresAt, FrontMeters;
    public readonly WatchKind Kind;
    public readonly bool Moving, Strategic;

    public WatchTarget(int id, float x, float z, float value, WatchKind kind, bool moving, bool strategic, float expiresAt, float frontMeters)
    {
        Id = id; X = x; Z = z; Value = value; Kind = kind; Moving = moving; Strategic = strategic; ExpiresAt = expiresAt; FrontMeters = frontMeters;
    }
}

internal readonly struct WatchSite
{
    public readonly int Key;
    public readonly float X, Z;

    public readonly bool OpticalOk;
    public WatchSite(int key, float x, float z, bool opticalOk = false) { Key = key; X = x; Z = z; OpticalOk = opticalOk; }
}

internal struct WatchInputs
{
    public float Now;
    public int Humans;

    public bool Linked;
    public int BoardCount, BoardCapacity, OverlordPosts, LiveMarks;
    public float RodReadyIn, RadarReadyIn, OpticalReadyIn;
}

internal readonly struct WatchPlan
{
    public readonly WatchAction Action;
    public readonly WatchWhy Why;
    public readonly WatchScan Scan;
    public readonly int SiteKey, Count;
    public readonly float SiteX, SiteZ;
    private readonly int a, b, c;

    public WatchPlan(WatchAction action, WatchWhy why, WatchScan scan = WatchScan.Radar, int siteKey = 0, float siteX = 0f, float siteZ = 0f,
        int count = 0, int id0 = 0, int id1 = 0, int id2 = 0)
    {
        Action = action; Why = why; Scan = scan; SiteKey = siteKey; SiteX = siteX; SiteZ = siteZ; Count = count; a = id0; b = id1; c = id2;
    }

    public int Id(int index) => index == 0 ? a : index == 1 ? b : index == 2 ? c : 0;
    internal static WatchPlan Idle(WatchWhy why) => new WatchPlan(WatchAction.None, why);
}

internal sealed class WatchOfficerPolicy
{
    public const float ThinkSeconds = 2f, NoContactSeconds = 90f,
        RodWindowSeconds = 90f, ClusterMeters = 1500f, MinRevealLeft = 4f, MarkWindowSeconds = 60f,
        PostedSeconds = TaskedBoard.CallSeconds, SkipSeconds = 60f, FailureBackoffSeconds = 10f, ScanFailureBackoffSeconds = 30f,
        NearnessMeters = 30000f;
    public const int ReserveBoardSlots = 2, ReserveHumanMarks = 4, MarksPerMinute = SpaceContacts.AttemptsPerMinute,
        MaxTargets = 3, MaxRemembered = 32, MaxSites = 16;

    private readonly float[] markTimes = new float[MarksPerMinute];
    private int markHead, markCount;
    private readonly Dictionary<int, float> remembered = new Dictionary<int, float>(MaxRemembered);
    private readonly Dictionary<int, float> scanned = new Dictionary<int, float>(MaxSites);
    private readonly List<int> scratch = new List<int>(MaxRemembered);
    private readonly WatchTarget[] picks = new WatchTarget[MaxTargets];
    private float nextThinkAt, noTargetSince = float.NaN;

    public DirectorBias Bias = DirectorBias.Neutral(Front.Space);

    public static WatchKind KindOf(string code, float antiSurface, float antiAir)
    {
        switch (code)
        {
            case "SAM IR": case "SAM R": case "SPAAG": case "AA": case "AAA": case "MANPADS": case "LADS": case "RDR":
                return WatchKind.AirDefence;
            case "MBT": case "IFV": case "ARTY": case "MLRS": case "TBM":
                return WatchKind.Armour;
        }
        if (float.IsFinite(antiAir) && antiAir >= 0.5f) return WatchKind.AirDefence;
        if (float.IsFinite(antiSurface) && antiSurface >= 0.5f) return WatchKind.Armour;
        return WatchKind.Other;
    }

    public static float Score(in WatchTarget t)
    {
        float value = float.IsFinite(t.Value) && t.Value > 0.1f ? t.Value : 0.1f;
        float weight = t.Kind == WatchKind.AirDefence ? 2f : t.Kind == WatchKind.Armour ? 1.5f : 1f;
        if (t.Strategic) weight *= 1.5f;
        float near = 1f;
        if (float.IsFinite(t.FrontMeters) && t.FrontMeters >= 0f)
            near = 1f + 0.5f * Math.Clamp(1f - t.FrontMeters / NearnessMeters, 0f, 1f);
        return value * weight * near * (t.Moving ? 0.5f : 1f);
    }

    public bool Due(float now) => SpaceRules.MissionTime(now) && now >= nextThinkAt;

    public WatchPlan Think(in WatchInputs inputs, IReadOnlyList<WatchTarget> targets, IReadOnlyList<WatchSite> sites)
    {
        float now = inputs.Now;
        if (!SpaceRules.MissionTime(now) || now < nextThinkAt) return WatchPlan.Idle(WatchWhy.NotDue);
        nextThinkAt = now + ThinkSeconds;
        if (!inputs.Linked) return WatchPlan.Idle(WatchWhy.NoUplink);
        Prune(now);

        WatchWhy gate = Gate(inputs, now);
        int best = -1;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; targets != null && i < targets.Count; i++)
        {
            WatchTarget t = targets[i];
            if (!Usable(t, now)) continue;
            float score = Weighted(t);
            if (score > bestScore || (score == bestScore && t.Id < targets[best].Id)) { best = i; bestScore = score; }
        }
        if (best < 0) return NoTarget(inputs, sites, now, gate);
        noTargetSince = float.NaN;
        return gate != WatchWhy.None ? WatchPlan.Idle(gate) : Strike(inputs, targets, best, now);
    }

    private float Weighted(in WatchTarget t) => Score(t) * Bias.Focus(t.X, t.Z) * Bias.HighValue(t.Kind);

    private bool Usable(in WatchTarget t, float now) =>

        t.Id > 0 && SpaceWire.Codable(t.X) && SpaceWire.Codable(t.Z) && float.IsFinite(t.ExpiresAt) &&
        t.ExpiresAt - now >= MinRevealLeft && !remembered.ContainsKey(t.Id);

    private WatchWhy Gate(in WatchInputs inputs, float now)
    {
        if (remembered.Count >= MaxRemembered) return WatchWhy.Waiting;
        if (inputs.OverlordPosts >= Bias.MaxPosts) return WatchWhy.OverlordCap;
        if (inputs.BoardCount + 1 > inputs.BoardCapacity - ReserveBoardSlots) return WatchWhy.BoardFull;
        if (!(inputs.RodReadyIn <= RodWindowSeconds * Bias.RodWindowScale)) return WatchWhy.RodNotReady;
        if (SpaceContacts.MaxMarks - ReserveHumanMarks - inputs.LiveMarks < 1) return WatchWhy.MarkRoom;
        if (MarksPerMinute - MarksInWindow(now) < 1) return WatchWhy.MarkRate;
        return WatchWhy.None;
    }

    private WatchPlan NoTarget(in WatchInputs inputs, IReadOnlyList<WatchSite> sites, float now, WatchWhy gate)
    {
        if (float.IsNaN(noTargetSince)) noTargetSince = now;
        if (now - noTargetSince < NoContactSeconds * Bias.NoContactScale) return WatchPlan.Idle(WatchWhy.Waiting);
        if (gate != WatchWhy.None) return WatchPlan.Idle(gate);
        int site = -1;
        float oldest = float.PositiveInfinity;
        for (int i = 0; sites != null && i < sites.Count; i++)
        {
            if (!SpaceWire.Codable(sites[i].X) || !SpaceWire.Codable(sites[i].Z)) continue;
            float last = scanned.TryGetValue(sites[i].Key, out float at) ? at : float.NegativeInfinity;
            if (site < 0 || last < oldest) { site = i; oldest = last; }
        }
        if (site < 0) return WatchPlan.Idle(WatchWhy.NoSite);

        WatchScan kind;
        if (inputs.RadarReadyIn <= 0f) kind = WatchScan.Radar;
        else if (sites[site].OpticalOk && inputs.OpticalReadyIn <= 0f) kind = WatchScan.Optical;
        else return WatchPlan.Idle(WatchWhy.ScanNotReady);
        return new WatchPlan(WatchAction.Scan, WatchWhy.None, kind, sites[site].Key, sites[site].X, sites[site].Z);
    }

    private WatchPlan Strike(in WatchInputs inputs, IReadOnlyList<WatchTarget> targets, int best, float now)
    {
        int room = SpaceContacts.MaxMarks - ReserveHumanMarks - inputs.LiveMarks;
        int rate = MarksPerMinute - MarksInWindow(now);
        int limit = Math.Min(MaxTargets, Math.Min(room, rate));

        WatchTarget lead = targets[best];
        int count = 0;
        picks[count++] = lead;

        while (count < limit)
        {
            int next = -1;
            float nextScore = float.NegativeInfinity;
            for (int i = 0; i < targets.Count; i++)
            {
                WatchTarget t = targets[i];
                if (!Usable(t, now) || Taken(t.Id, count)) continue;
                float dx = t.X - lead.X, dz = t.Z - lead.Z;
                if (dx * dx + dz * dz > ClusterMeters * ClusterMeters) continue;
                float score = Weighted(t);
                if (score > nextScore || (score == nextScore && t.Id < targets[next].Id)) { next = i; nextScore = score; }
            }
            if (next < 0) break;
            picks[count++] = targets[next];
        }
        return new WatchPlan(WatchAction.Post, WatchWhy.None, count: count, id0: picks[0].Id,
            id1: count > 1 ? picks[1].Id : 0, id2: count > 2 ? picks[2].Id : 0);
    }

    private bool Taken(int id, int count)
    {
        for (int i = 0; i < count; i++) if (picks[i].Id == id) return true;
        return false;
    }

    public void NoteMarkAttempt(float now)
    {
        if (!SpaceRules.MissionTime(now)) return;
        markTimes[markHead] = now;
        markHead = (markHead + 1) % markTimes.Length;
        if (markCount < markTimes.Length) markCount++;
    }

    public int MarksInWindow(float now)
    {
        int n = 0;
        for (int i = 0; i < markCount; i++) if (now - markTimes[i] < MarkWindowSeconds) n++;
        return n;
    }

    public void NotePosted(int[] ids, int count, float now) => Remember(ids, count, now + PostedSeconds, 0f, now);

    public void NoteFailed(int[] ids, int count, float now) => Remember(ids, count, now + SkipSeconds, FailureBackoffSeconds, now);

    public void NoteScan(float now, int siteKey)
    {
        if (!SpaceRules.MissionTime(now)) return;
        StampSite(now, siteKey);
        noTargetSince = now;
    }

    private void StampSite(float now, int siteKey)
    {
        if (!scanned.ContainsKey(siteKey) && scanned.Count >= MaxSites)
        {
            int oldest = 0;
            float at = float.PositiveInfinity;
            foreach (var pair in scanned) if (pair.Value < at) { at = pair.Value; oldest = pair.Key; }
            scanned.Remove(oldest);
        }
        scanned[siteKey] = now;
    }

    public const int MaxStrandedTries = 3;
    private readonly int[] stranded = new int[MaxTargets];
    private int strandedCount, strandedTries;

    public bool HasStranded => strandedCount > 0;

    public void NoteStranded(int[] ids, int count)
    {
        strandedCount = 0; strandedTries = 0;
        for (int i = 0; ids != null && i < count && i < ids.Length && strandedCount < stranded.Length; i++)
            if (ids[i] > 0) stranded[strandedCount++] = ids[i];
    }

    public int CopyStranded(int[] into)
    {
        int n = Math.Min(strandedCount, into.Length);
        Array.Copy(stranded, into, n);
        return n;
    }

    public void NoteStrandedTry(bool posted)
    {
        if (posted || ++strandedTries >= MaxStrandedTries) strandedCount = 0;
    }

    public void Defer(float now, float seconds)
    {
        if (SpaceRules.MissionTime(now) && float.IsFinite(seconds) && seconds > 0f) nextThinkAt = Math.Max(nextThinkAt, now + seconds);
    }

    public void NoteScanFailed(float now, int siteKey = int.MinValue)
    {
        if (!SpaceRules.MissionTime(now)) return;
        nextThinkAt = Math.Max(nextThinkAt, now + ScanFailureBackoffSeconds);
        if (siteKey != int.MinValue) StampSite(now, siteKey);
    }

    public void Reset()
    {
        markHead = markCount = 0;
        remembered.Clear(); scanned.Clear(); strandedCount = strandedTries = 0;
        nextThinkAt = 0f; noTargetSince = float.NaN;
    }

    private void Remember(int[] ids, int count, float until, float backoff, float now)
    {
        if (!SpaceRules.MissionTime(now) || ids == null) return;
        Prune(now);
        for (int i = 0; i < count && i < ids.Length; i++)
        {
            if (ids[i] <= 0) continue;
            if (remembered.Count >= MaxRemembered && !remembered.ContainsKey(ids[i])) continue;
            remembered[ids[i]] = until;
        }
        if (backoff > 0f) nextThinkAt = Math.Max(nextThinkAt, now + backoff);
    }

    private void Prune(float now)
    {
        if (remembered.Count == 0) return;
        scratch.Clear();
        foreach (var pair in remembered) if (now >= pair.Value) scratch.Add(pair.Key);
        for (int i = 0; i < scratch.Count; i++) remembered.Remove(scratch[i]);
        scratch.Clear();
    }
}

internal interface IWatchHost
{
    int Humans { get; }

    void Gather(float now, ref WatchInputs inputs, List<WatchTarget> targets, List<WatchSite> sites);

    MarkVerdict Mark(int contactId);

    TaskedOutcome Send(int[] markIds, int count);

    bool Scan(WatchScan kind, in WatchSite site);
}

internal sealed class WatchOfficerBrain
{
    private readonly List<WatchTarget> targets = new List<WatchTarget>(SpaceContacts.MaxReveals);
    private readonly List<WatchSite> sites = new List<WatchSite>(8);
    private readonly int[] marked = new int[WatchOfficerPolicy.MaxTargets];
    private readonly int[] one = new int[1];

    public WatchOfficerPolicy Policy { get; } = new WatchOfficerPolicy();
    public int Posts, Marks, Scans, Failures, Thinks;
    public WatchWhy LastWhy { get; private set; }
    public WatchPlan LastPlan { get; private set; }

    public void Reset()
    {
        Policy.Reset();
        targets.Clear(); sites.Clear();
        Posts = Marks = Scans = Failures = Thinks = 0;
        LastWhy = WatchWhy.None; LastPlan = default;
    }

    public WatchPlan Step(IWatchHost host, float now)
    {
        if (!Policy.Due(now)) return WatchPlan.Idle(WatchWhy.NotDue);
        var inputs = new WatchInputs { Now = now, Humans = host.Humans };
        targets.Clear(); sites.Clear();
        host.Gather(now, ref inputs, targets, sites);
        WatchPlan plan = Policy.Think(inputs, targets, sites);
        Thinks++;
        if (plan.Why != WatchWhy.NotDue && Policy.HasStranded) RetryStranded(host, now);
        else if (plan.Action == WatchAction.Post) Post(host, plan, now);
        else if (plan.Action == WatchAction.Scan) Scan(host, plan, now);
        LastPlan = plan;
        LastWhy = plan.Why;
        return plan;
    }

    private void Post(IWatchHost host, in WatchPlan plan, float now)
    {
        int ok = 0;
        for (int i = 0; i < plan.Count; i++)
        {
            int id = plan.Id(i);
            Policy.NoteMarkAttempt(now);
            MarkVerdict verdict = host.Mark(id);
            if (verdict == MarkVerdict.Confirmed) { marked[ok++] = id; Marks++; continue; }
            one[0] = id;
            Policy.NoteFailed(one, 1, now);
        }
        if (ok == 0) { Failures++; return; }
        TaskedOutcome outcome = host.Send(marked, ok);
        if (outcome == TaskedOutcome.Posted) { Posts++; Policy.NotePosted(marked, ok, now); }
        else
        {
            Failures++; Policy.NoteFailed(marked, ok, now); Policy.NoteStranded(marked, ok);
        }
    }

    private void RetryStranded(IWatchHost host, float now)
    {
        int n = Policy.CopyStranded(marked);
        TaskedOutcome outcome = n > 0 ? host.Send(marked, n) : TaskedOutcome.NotPosted;
        bool posted = outcome == TaskedOutcome.Posted;
        if (posted) { Posts++; Policy.NotePosted(marked, n, now); }
        else { Failures++; Policy.Defer(now, WatchOfficerPolicy.FailureBackoffSeconds); }
        Policy.NoteStrandedTry(posted);
    }

    private void Scan(IWatchHost host, in WatchPlan plan, float now)
    {
        var site = new WatchSite(plan.SiteKey, plan.SiteX, plan.SiteZ);
        if (host.Scan(plan.Scan, site)) { Scans++; Policy.NoteScan(now, plan.SiteKey); }
        else { Failures++; Policy.NoteScanFailed(now, plan.SiteKey); }
    }
}
