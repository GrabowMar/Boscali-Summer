using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Fronts;

internal struct FrontWorld
{
    public int PadsLive;
    public byte BirdsUp;
    public int DataCentersLive, TrucksLive, CampsLive, Teams;
    public bool HasHeldBuilding, FobUp;
    public bool FleetLaunches;
}

internal enum DonateStatus : byte { Ok, NotQueued, InvalidAmount }

internal readonly struct DonateResult
{
    public readonly DonateStatus Status;
    public readonly float Accepted;
    public DonateResult(DonateStatus status, float accepted) { Status = status; Accepted = accepted; }
}

internal enum FrontLogCode : byte { Queued = 1, Started = 2, Done = 3, Directive = 4, Priority = 5, Focus = 6, Rebuild = 7, Counter = 8, Effect = 9, Failed = 10, Siphon = 11, Siphoned = 12 }

internal sealed class FrontEvent
{
    public Front Front;
    public ProgrammeId Id;
    public float Cost;
    public bool Settled;
    public byte Kind, Owner;
    public int TargetTrack;
    public bool HasPoint;
    public float X, Z;
    public ushort Row;
    public int Slot = -1;
    public bool Priority, Upgrade;
}

internal sealed class FrontProgrammeEntry
{
    public ProgrammeId Id;
    public float Cost, Build, Funded;
    public ushort Row;
    public byte Kind, Owner;
    public int TargetTrack;
    public bool HasPoint;
    public float X, Z;
    public int Slot = -1;
    public bool Priority, Upgrade;
    public bool Waiting;
    public float BuildEnd = -1f;
    public bool Started => BuildEnd >= 0f;
    public float Remaining => Math.Max(0f, Cost - Funded);
}

internal sealed class FrontSide
{
    public int Superiority;
    public float Budget;
    public byte Terms;
    public FrontDirective Directive;
    public float PriorityWeight = 1f / 3f;
    public bool HasFocus;
    public float FocusX, FocusZ;
    public float DirectiveLockUntil;
    public ulong DirectiveBy;
    public string DirectiveByName = "";
    public readonly List<FrontProgrammeEntry> Queue = new List<FrontProgrammeEntry>();
    public readonly List<FrontLogRow> Log = new List<FrontLogRow>();

    public bool Has(ProgrammeId id)
    {
        for (int i = 0; i < Queue.Count; i++) if (Queue[i].Id == id) return true;
        return false;
    }
}

internal sealed class FrontBook
{
    private readonly FrontSide[] sides = new FrontSide[FrontRules.FrontCount];

    public float CostScale = 1f;
    public float PriorityLockUntil;
    public ulong PriorityBy;
    public string PriorityByName = "";

    private ushort nextRow = 1;
    private float lastNow;

    public readonly float[] LastHumanQueue = { float.NaN, float.NaN, float.NaN };

    public FrontBook() : this(FrontRules.SeedFunds) { }

    public FrontBook(float seed)
    {
        float start = float.IsNaN(seed) ? 0f : Math.Clamp(seed, 0f, FrontRules.MaxSeed);
        for (int i = 0; i < sides.Length; i++) sides[i] = new FrontSide { Directive = FrontRules.DefaultDirective((Front)i), Budget = start };
    }

    public FrontSide Side(Front f) => sides[(int)f];

    public void SetSuperiority(Front f, int value) => sides[(int)f].Superiority = Math.Clamp(value, -100, 100);

    public float ShareTick(float factionFunds, float share, float cap = float.PositiveInfinity)
    {
        float taken = float.IsFinite(factionFunds) && factionFunds > 0f ? Math.Min(factionFunds, factionFunds * FrontRules.ClampShare(share)) : 0f;
        if (!float.IsNaN(cap)) taken = Math.Min(taken, Math.Max(0f, cap));
        float moved = 0f;
        if (taken > 0f)
        {
            float total = 0f;
            for (int i = 0; i < sides.Length; i++) total += sides[i].PriorityWeight;
            for (int i = 0; i < sides.Length; i++)
            {
                float give = Math.Min(total > 0f ? taken * sides[i].PriorityWeight / total : taken / sides.Length, Math.Max(0f, FrontRules.BudgetCap - sides[i].Budget));
                sides[i].Budget += give; moved += give;
            }
        }
        return moved;
    }

    public float TrimToCap()
    {
        float excess = 0f;
        foreach (FrontSide s in sides)
        {
            if (!(s.Budget > FrontRules.BudgetCap)) continue;
            excess += s.Budget - FrontRules.BudgetCap;
            s.Budget = FrontRules.BudgetCap;
        }
        return excess;
    }

    public DonateResult Donate(Front f, ushort row, float amount) => Donate(Find(sides[(int)f], row), amount);

    private static DonateResult Donate(FrontProgrammeEntry e, float amount)
    {
        if (!float.IsFinite(amount) || amount <= 0f) return new DonateResult(DonateStatus.InvalidAmount, 0f);
        if (e == null) return new DonateResult(DonateStatus.NotQueued, 0f);
        float take = Math.Min(amount, e.Remaining);
        e.Funded += take;
        return new DonateResult(DonateStatus.Ok, take);
    }

    public FrontOutcome RefusalCode(Front f, ProgrammeId id, byte kind, in FrontWorld w)
    {
        int normal = 0;
        foreach (FrontProgrammeEntry e in sides[(int)f].Queue) if (!e.Priority) normal++;
        if (normal >= FrontRules.MaxQueue) return FrontOutcome.QueueFull;
        return FrontLadder.Check(f, id, kind, w, Queued(f));
    }

    public QueuedCounts Queued(Front f) => Queued(sides[(int)f], null);

    private static QueuedCounts Queued(FrontSide s, FrontProgrammeEntry except)
    {
        var q = new QueuedCounts();
        foreach (FrontProgrammeEntry e in s.Queue) if (e != except) FrontLadder.Add(ref q, e.Id, e.Kind);
        return q;
    }

    public FrontOutcome Enqueue(Front f, ProgrammeId id, byte kind, bool hasPoint, float x, float z, byte owner, bool human, in FrontWorld w, float now, int targetTrack = 0,
        int slot = -1, float cost = float.NaN, float build = float.NaN, bool priority = false, bool upgrade = false)
    {
        FrontOutcome r = priority || upgrade ? FrontLadder.Check(f, id, kind, w, Queued(f)) : RefusalCode(f, id, kind, w);
        if (r != FrontOutcome.None) return r;
        FrontSide s = sides[(int)f];
        byte normalizedKind = id == ProgrammeId.LaunchSatellite || id == ProgrammeId.UplinkSite || id == ProgrammeId.Asat ? kind : (byte)0;
        var e = new FrontProgrammeEntry
        {
            Id = id, Cost = float.IsFinite(cost) && cost > 0f ? cost : FrontRules.Cost(id, CostScale), Build = float.IsFinite(build) && build >= 0f ? build : FrontRules.BuildSeconds(id),
            Row = nextRow, Kind = normalizedKind, Owner = owner,
            HasPoint = hasPoint && float.IsFinite(x) && float.IsFinite(z), X = x, Z = z, TargetTrack = id == ProgrammeId.Asat ? targetTrack : 0,
            Slot = slot, Priority = priority, Upgrade = upgrade, Waiting = !FrontLadder.Ready(id, w)
        };
        int at = s.Queue.Count;
        if (priority) { at = 0; while (at < s.Queue.Count && (s.Queue[at].Started || s.Queue[at].Priority)) at++; }
        s.Queue.Insert(at, e);
        lastNow = Math.Max(lastNow, now);
        if (++nextRow == 0) nextRow = 1;
        if (human) LastHumanQueue[(int)f] = now;
        AddLog(s, FrontLogCode.Queued, (int)id, 0, now);
        return FrontOutcome.None;
    }

    public bool CancelRow(Front f, ushort row, FrontOutcome why, out float refunded)
    {
        refunded = 0f;
        FrontSide s = sides[(int)f];
        FrontProgrammeEntry e = Find(s, row);
        if (e == null) return false;
        s.Queue.Remove(e);
        refunded = e.Funded;
        s.Budget += refunded;
        AddLog(s, FrontLogCode.Failed, (int)e.Id, (int)why, lastNow);
        return true;
    }

    public bool CancelSlot(Front f, ProgrammeId id, int slot, FrontOutcome why, out float refunded)
    {
        refunded = 0f;
        FrontProgrammeEntry e = FindSlot(sides[(int)f], id, slot);
        return e != null && CancelRow(f, e.Row, why, out refunded);
    }

    public void Reslot(Front f, ProgrammeId id, int from, int to)
    {
        FrontProgrammeEntry e = FindSlot(sides[(int)f], id, from);
        if (e != null) e.Slot = to;
    }

    public bool HasSlotRow(Front f, ProgrammeId id, int slot) => FindSlot(sides[(int)f], id, slot) != null;

    private static FrontProgrammeEntry FindSlot(FrontSide s, ProgrammeId id, int slot)
    {
        if (slot < 0) return null;
        foreach (FrontProgrammeEntry e in s.Queue) if (e.Id == id && e.Slot == slot) return e;
        return null;
    }

    public bool AdoptPick(Front f, ProgrammeId id, float x, float z, float now)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return false;
        FrontSide s = sides[(int)f];
        foreach (FrontProgrammeEntry e in s.Queue)
        {
            if (e.Id != id || e.HasPoint || e.Owner != 0) continue;
            e.HasPoint = true; e.X = x; e.Z = z;
            LastHumanQueue[(int)f] = now;
            AddLog(s, FrontLogCode.Queued, (int)id, 0, now);
            return true;
        }
        return false;
    }

    public bool QuartermasterDue(Front f, float now, bool humanFaction) =>
        sides[(int)f].Queue.Count == 0 && (!humanFaction || now - LastHumanQueue[(int)f] >= FrontRules.QuartermasterIdleSeconds);

    public void SetTerms(Front f, byte packed) => sides[(int)f].Terms = packed;

    private static bool Structural(FrontOutcome o)
    {
        switch (o)
        {
            case FrontOutcome.NoPad: case FrontOutcome.NoDataCenter: case FrontOutcome.NoCamp: case FrontOutcome.PadFull: case FrontOutcome.DataCenterFull:
            case FrontOutcome.CampFull: case FrontOutcome.KindUp: case FrontOutcome.BirdsUp: case FrontOutcome.UplinksMax: case FrontOutcome.DataCentersMax: case FrontOutcome.TrucksMax:
            case FrontOutcome.CampsMax: case FrontOutcome.TeamCap: case FrontOutcome.FobMax: case FrontOutcome.NoHeldBuilding: return true;
            default: return false;
        }
    }

    private void Prune(in FrontWorld w, float now)
    {
        for (int i = 0; i < sides.Length; i++)
        {
            FrontSide s = sides[i];
            bool again = true;
            while (again)
            {
                again = false;
                for (int r = 0; r < s.Queue.Count; r++)
                {
                    FrontProgrammeEntry e = s.Queue[r];
                    if (e.Started) continue;
                    FrontOutcome o = FrontLadder.Check((Front)i, e.Id, e.Kind, w, Queued(s, e));
                    if (!Structural(o)) continue;
                    s.Queue.RemoveAt(r);
                    s.Budget += e.Funded;
                    AddLog(s, FrontLogCode.Failed, (int)e.Id, (int)o, now);
                    again = true;
                    break;
                }
            }
        }
    }

    public List<FrontEvent> Tick(float now, in FrontWorld w)
    {
        var events = new List<FrontEvent>();
        lastNow = Math.Max(lastNow, now);
        for (int i = 0; i < LastHumanQueue.Length; i++) if (float.IsNaN(LastHumanQueue[i])) LastHumanQueue[i] = now;
        Prune(w, now);
        Advance(now, w);
        for (int i = 0; i < sides.Length; i++)
        {
            FrontSide s = sides[i];
            while (s.Queue.Count > 0 && s.Queue[0].Started && now >= s.Queue[0].BuildEnd)
            {
                FrontProgrammeEntry done = s.Queue[0];
                s.Queue.RemoveAt(0);
                events.Add(new FrontEvent { Front = (Front)i, Id = done.Id, Cost = done.Cost, Kind = done.Kind, Owner = done.Owner, HasPoint = done.HasPoint, X = done.X, Z = done.Z, Row = done.Row, TargetTrack = done.TargetTrack, Slot = done.Slot, Priority = done.Priority, Upgrade = done.Upgrade });
                Advance(now, w);
            }
        }
        return events;
    }

    public void Settle(FrontEvent e, FrontOutcome failure, float now)
    {
        if (e == null || e.Settled) return;
        e.Settled = true;
        FrontSide s = sides[(int)e.Front];
        if (failure == FrontOutcome.None) { AddLog(s, FrontLogCode.Done, (int)e.Id, 0, now); return; }
        s.Budget += e.Cost;
        AddLog(s, FrontLogCode.Failed, (int)e.Id, (int)failure, now);
    }

    private void Advance(float now, in FrontWorld w)
    {
        for (int i = 0; i < sides.Length; i++)
        {
            FrontSide s = sides[i];
            if (s.Queue.Count > 0 && !s.Queue[0].Started && !FrontLadder.Ready(s.Queue[0].Id, w))
            {
                for (int r = 1; r < s.Queue.Count; r++)
                {
                    if (s.Queue[r].Started || !FrontLadder.Ready(s.Queue[r].Id, w)) continue;
                    FrontProgrammeEntry up = s.Queue[r];
                    s.Queue.RemoveAt(r); s.Queue.Insert(0, up);
                    break;
                }
            }
            foreach (FrontProgrammeEntry e in s.Queue) e.Waiting = !e.Started && !FrontLadder.Ready(e.Id, w);
            if (s.Queue.Count == 0) continue;
            FrontProgrammeEntry head = s.Queue[0];
            if (head.Started || head.Waiting) continue;
            float pay = Math.Min(s.Budget, head.Remaining);
            s.Budget -= pay; head.Funded += pay;
            if (head.Remaining > 0.0001f) continue;
            head.Funded = head.Cost; head.BuildEnd = now + head.Build;
            AddLog(s, FrontLogCode.Started, (int)head.Id, (int)Math.Round(head.Build), now);
        }
    }

    public bool SetDirective(Front f, FrontDirective d, ulong playerKey, string name, float now, out string reason)
    {
        FrontSide s = sides[(int)f];
        reason = "";
        if (!FrontRules.IsValid(f, d)) { reason = FrontRules.Name(d) + " IS NOT A " + FrontRules.Name(f) + " POSTURE"; return false; }
        if (now < s.DirectiveLockUntil && s.DirectiveBy != playerKey) { reason = Locked(s.DirectiveLockUntil - now, s.DirectiveByName); return false; }
        s.Directive = d; s.DirectiveBy = playerKey; s.DirectiveByName = Trim(name); s.DirectiveLockUntil = now + FrontRules.LockSeconds;
        AddLog(s, FrontLogCode.Directive, (int)d, 0, now);
        return true;
    }

    public bool SetPriority(float[] weights, ulong playerKey, string name, float now, out string reason)
    {
        reason = "";
        float sum = 0f;
        if (weights == null || weights.Length != FrontRules.FrontCount) { reason = "NEEDS THREE WEIGHTS"; return false; }
        for (int i = 0; i < weights.Length; i++)
        {
            if (!float.IsFinite(weights[i]) || weights[i] < 0f) { reason = "WEIGHTS MUST BE 0 OR MORE"; return false; }
            sum += weights[i];
        }
        if (sum <= 0f) { reason = "GIVE AT LEAST ONE FRONT A SHARE"; return false; }
        if (now < PriorityLockUntil && PriorityBy != playerKey) { reason = Locked(PriorityLockUntil - now, PriorityByName); return false; }
        for (int i = 0; i < sides.Length; i++) sides[i].PriorityWeight = weights[i] / sum;
        PriorityBy = playerKey; PriorityByName = Trim(name); PriorityLockUntil = now + FrontRules.LockSeconds;
        AddLog(sides[0], FrontLogCode.Priority, (int)Math.Round(sides[0].PriorityWeight * 100f), (int)Math.Round(sides[1].PriorityWeight * 100f), now);
        return true;
    }

    public void SetFocus(Front f, float x, float z, float now)
    {
        FrontSide s = sides[(int)f];
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        s.HasFocus = true; s.FocusX = x; s.FocusZ = z;
        AddLog(s, FrontLogCode.Focus, 0, 0, now);
    }

    public void ClearFocus(Front f) => sides[(int)f].HasFocus = false;

    public void NoteLog(Front f, FrontLogCode code, int a, int b, float now) => AddLog(sides[(int)f], code, a, b, now);

    private static FrontProgrammeEntry Find(FrontSide s, ushort row)
    {
        for (int i = 0; i < s.Queue.Count; i++) if (s.Queue[i].Row == row) return s.Queue[i];
        return null;
    }

    private static string Locked(float left, string by) => "LOCKED " + FrontRules.Clock(left) + " BY " + (string.IsNullOrEmpty(by) ? "?" : by);

    private static string Trim(string name)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in (name ?? "").Trim()) if (c >= 0x20 && c <= 0x7E && sb.Length < FrontWire.MaxName) sb.Append(c);
        return sb.ToString();
    }

    private static void AddLog(FrontSide s, FrontLogCode code, int a, int b, float now)
    {
        if (s.Log.Count >= FrontRules.LogCapacity) s.Log.RemoveAt(0);
        s.Log.Add(new FrontLogRow { Code = (byte)code, A = (short)Math.Clamp(a, short.MinValue, short.MaxValue), B = (short)Math.Clamp(b, short.MinValue, short.MaxValue), Time = now });
    }

    public FrontStateData Snapshot(byte protocol, int seq, float now)
    {
        var d = new FrontStateData { Protocol = protocol, Seq = seq, Now = now };
        for (int i = 0; i < sides.Length; i++)
        {
            FrontSide s = sides[i];
            FrontRow r = d.Fronts[i];
            bool locked = s.DirectiveLockUntil > now;
            r.Superiority = (sbyte)s.Superiority; r.Terms = s.Terms;
            r.Budget = (ushort)Math.Clamp(Math.Round(s.Budget), 0, ushort.MaxValue);
            r.Directive = s.Directive; r.PriorityPct = (byte)Math.Round(s.PriorityWeight * 100f);
            r.HasFocus = s.HasFocus; r.FocusX = s.FocusX; r.FocusZ = s.FocusZ;
            r.DirectiveLockUntil = locked ? s.DirectiveLockUntil : 0f; r.DirectiveBy = locked ? s.DirectiveByName : "";
            foreach (FrontProgrammeEntry e in s.Queue)
                r.Queue.Add(new FrontQueueRow
                {
                    Id = e.Id, Percent = (byte)(e.Started || e.Remaining <= 0.0001f ? 100 : Math.Clamp(Math.Floor(e.Funded / e.Cost * 100f), 0, 99)),
                    BuildLeft = (ushort)Math.Clamp(Math.Round(e.Started ? e.BuildEnd - now : e.Build), 0, ushort.MaxValue),
                    Row = e.Row, Kind = e.Kind, Owner = e.Owner, HasPoint = e.HasPoint, X = e.X, Z = e.Z, Waiting = e.Waiting, TargetTrack = e.TargetTrack,
                    Slot = e.Slot, Priority = e.Priority, Upgrade = e.Upgrade
                });
            r.Log.AddRange(s.Log);
        }
        bool pl = PriorityLockUntil > now;
        d.PriorityLockUntil = pl ? PriorityLockUntil : 0f;
        d.PriorityBy = pl ? PriorityByName : "";
        return d;
    }
}

internal struct QueuedCounts
{
    public int Pads, DataCenters, Trucks, Camps, Teams, Fobs;
    public byte Birds;
}

internal static class FrontLadder
{
    private static int Bits(int mask) { int n = 0; for (; mask != 0; mask &= mask - 1) n++; return n; }

    private static int Bases(in FrontWorld w, in QueuedCounts q) => w.CampsLive + q.Camps + (w.FobUp || q.Fobs > 0 ? 1 : 0);

    public static byte FreeKind(int mask) { byte k = 0; while (k < 8 && (mask & (1 << k)) != 0) k++; return k; }

    public static void Add(ref QueuedCounts q, ProgrammeId id, byte kind)
    {
        switch (id)
        {
            case ProgrammeId.UplinkSite: q.Pads++; break;
            case ProgrammeId.LaunchSatellite:
                if (GeoSpace.TryUnpackLaunch(kind, out BirdKind bird, out _)) q.Birds |= (byte)(1 << (int)bird);
                break;
            case ProgrammeId.DataCenter: q.DataCenters++; break;
            case ProgrammeId.EwTruck: q.Trucks++; break;
            case ProgrammeId.Camp: q.Camps++; break;
            case ProgrammeId.TrainTeam: q.Teams++; break;
            case ProgrammeId.Fob: q.Fobs++; break;
        }
    }

    public static QueuedCounts Queued(List<FrontQueueRow> rows)
    {
        var q = new QueuedCounts();
        foreach (FrontQueueRow r in rows) Add(ref q, r.Id, r.Kind);
        return q;
    }

    public static FrontOutcome Check(Front f, ProgrammeId id, byte kind, in FrontWorld w, in QueuedCounts q)
    {
        if (!FrontRules.BelongsTo(f, id)) return FrontOutcome.NotAProgramme;
        if (w.FleetLaunches && (id == ProgrammeId.UplinkSite || id == ProgrammeId.LaunchSatellite)) return FrontOutcome.None;
        int pads = w.PadsLive + q.Pads, dcs = w.DataCentersLive + q.DataCenters, bases = Bases(w, q);
        switch (id)
        {
            case ProgrammeId.UplinkSite: return pads >= FrontRules.PadCap ? FrontOutcome.UplinksMax : FrontOutcome.None;
            case ProgrammeId.LaunchSatellite:
                int up = w.BirdsUp | q.Birds;
                if (Bits(up) >= FrontRules.BirdCap) return FrontOutcome.BirdsUp;
                if (!GeoSpace.TryUnpackLaunch(kind, out BirdKind bird, out _) || (up & (1 << (int)bird)) != 0) return FrontOutcome.KindUp;
                if (pads == 0) return FrontOutcome.NoPad;
                return Bits(up) + 1 > FrontRules.BirdsPerPad * pads ? FrontOutcome.PadFull : FrontOutcome.None;
            case ProgrammeId.DataCenter: return dcs >= FrontRules.DataCenterCap ? FrontOutcome.DataCentersMax : FrontOutcome.None;
            case ProgrammeId.EwTruck:
                if (w.TrucksLive + q.Trucks >= FrontRules.TruckCap) return FrontOutcome.TrucksMax;
                if (dcs == 0) return FrontOutcome.NoDataCenter;
                return w.TrucksLive + q.Trucks + 1 > dcs ? FrontOutcome.DataCenterFull : FrontOutcome.None;
            case ProgrammeId.Camp: return w.CampsLive + q.Camps >= FrontRules.CampCap ? FrontOutcome.CampsMax : FrontOutcome.None;
            case ProgrammeId.TrainTeam:
                if (w.Teams + q.Teams >= FrontRules.TeamCap) return FrontOutcome.TeamCap;
                if (bases == 0) return FrontOutcome.NoCamp;
                return w.Teams + q.Teams + 1 > FrontRules.TeamsPerBase * bases ? FrontOutcome.CampFull : FrontOutcome.None;
            case ProgrammeId.Fob:
                if (w.FobUp || q.Fobs > 0) return FrontOutcome.FobMax;
                return w.HasHeldBuilding ? FrontOutcome.None : FrontOutcome.NoHeldBuilding;
            default: return FrontOutcome.None;
        }
    }

    public static int PadSlot(int present, int down, ref int taken)
    {
        for (int s = 0; s < FrontRules.PadCap; s++) if ((present & (1 << s)) == 0 && (taken & (1 << s)) == 0) { taken |= 1 << s; return s; }
        for (int s = 0; s < FrontRules.PadCap; s++) if ((down & (1 << s)) != 0 && (taken & (1 << s)) == 0) { taken |= 1 << s; return s; }
        return -1;
    }

    public static int AnchorSlot(int present, int down, ref int taken, int cap)
    {
        for (int s = 0; s < cap; s++) if ((down & (1 << s)) != 0 && (taken & (1 << s)) == 0) { taken |= 1 << s; return s; }
        for (int s = 0; s < cap; s++) if ((present & (1 << s)) == 0 && (taken & (1 << s)) == 0) { taken |= 1 << s; return s; }
        return -1;
    }

    public static bool Ready(ProgrammeId id, in FrontWorld w)
    {
        switch (id)
        {
            case ProgrammeId.LaunchSatellite: return w.FleetLaunches || Bits(w.BirdsUp) + 1 <= FrontRules.BirdsPerPad * w.PadsLive;
            case ProgrammeId.EwTruck: return w.TrucksLive + 1 <= w.DataCentersLive;
            case ProgrammeId.TrainTeam: return w.Teams + 1 <= FrontRules.TeamsPerBase * (w.CampsLive + (w.FobUp ? 1 : 0));
            default: return true;
        }
    }

    public const float SpaceThirdPadFunds = 800f;

    public static bool NextSpace(SpaceFleet f, float budget, bool humanFloor, out ProgrammeId id, out byte kind, bool padsBlocked = false)
    {
        id = ProgrammeId.Readiness; kind = 0;
        if (f == null) return false;
        bool upgrading = false;
        for (int p = 0; p < SpaceProgression.MaxPads; p++) upgrading |= f.Pad(p).Upgrading;
        bool building = padsBlocked || upgrading || f.FirstPad(PadState.Building) >= 0;
        if (PadStep(f, 0, padsBlocked || f.LivePads > 0, ref id, ref kind) || SatStep(f, BirdKind.Radar, SatelliteBus.Wideband, 1, ref id, ref kind)) return true;
        if (humanFloor) return false;
        if (SatStep(f, BirdKind.Optical, SatelliteBus.Wideband, 1, ref id, ref kind) || PadStep(f, 0, building, ref id, ref kind) || PadStep(f, 1, building, ref id, ref kind))
            return true;
        if (!building && f.HighestLiveTier < 2)
            for (int p = 0; p < SpaceProgression.MaxPads; p++)
                if (f.CanUpgradePad(p)) { id = ProgrammeId.UplinkSite; kind = (byte)(p + 1); return true; }
        if (SatStep(f, BirdKind.Kinetic, SatelliteBus.Balanced, 1, ref id, ref kind) || SatStep(f, BirdKind.Radar, SatelliteBus.Balanced, 2, ref id, ref kind)) return true;
        if ((budget >= SpaceThirdPadFunds || f.FirstPad(PadState.Down) >= 0) && PadStep(f, 2, building, ref id, ref kind)) return true;
        BirdKind thin = f.Count(BirdKind.Radar) <= f.Count(BirdKind.Optical) ? BirdKind.Radar : BirdKind.Optical;
        return SatStep(f, thin, SatelliteBus.Wideband, int.MaxValue, ref id, ref kind) ||
            SatStep(f, thin == BirdKind.Radar ? BirdKind.Optical : BirdKind.Radar, SatelliteBus.Wideband, int.MaxValue, ref id, ref kind);
    }

    private static bool PadStep(SpaceFleet f, int pad, bool wait, ref ProgrammeId id, ref byte kind)
    {
        if (wait || pad >= f.PadCap) return false;
        PadState s = f.State(pad);
        if (s != PadState.None && s != PadState.Down) return false;
        if (s == PadState.Down && f.LastTick < f.Pad(pad).CoolingEnd) return false;
        id = ProgrammeId.UplinkSite; kind = (byte)(pad + 1);
        return true;
    }

    private static bool SatStep(SpaceFleet f, BirdKind bird, SatelliteBus bus, int want, ref ProgrammeId id, ref byte kind)
    {
        if (f.Count(bird) >= want || f.CanLaunch(bird, bus, 0, out _) != FrontOutcome.Ok) return false;
        id = ProgrammeId.LaunchSatellite; kind = GeoSpace.PackLaunch(bird, bus, 0);
        return true;
    }

    public static bool Next(Front f, in FrontWorld w, in QueuedCounts q, out ProgrammeId id, out byte kind)
    {
        kind = 0; id = ProgrammeId.Readiness;
        switch (f)
        {
            case Front.Space:
                int up = w.BirdsUp | q.Birds, pads = w.PadsLive + q.Pads, birds = Bits(up);
                if (birds < FrontRules.BirdCap && birds + 1 <= FrontRules.BirdsPerPad * pads)
                {
                    kind = FreeKind(up);
                    id = ProgrammeId.LaunchSatellite; return true;
                }
                id = ProgrammeId.UplinkSite; return pads < FrontRules.PadCap;
            case Front.Cyber:
                int dcs = w.DataCentersLive + q.DataCenters, trucks = w.TrucksLive + q.Trucks;
                if (trucks < FrontRules.TruckCap && trucks + 1 <= dcs) { id = ProgrammeId.EwTruck; return true; }
                id = ProgrammeId.DataCenter; return dcs < FrontRules.DataCenterCap;
            case Front.Sof:
                int teams = w.Teams + q.Teams;
                if (teams < FrontRules.TeamCap && teams + 1 <= FrontRules.TeamsPerBase * Bases(w, q)) { id = ProgrammeId.TrainTeam; return true; }
                id = ProgrammeId.Camp; return w.CampsLive + q.Camps < FrontRules.CampCap;
            default: return false;
        }
    }
}

internal readonly struct DirectorBias
{
    public const float FocusMeters = 15000f, FocusBoost = 1.5f;

    public readonly FrontDirective Directive;
    public readonly bool HasFocus;
    public readonly float FocusX, FocusZ;

    public DirectorBias(FrontDirective directive, bool hasFocus, float focusX, float focusZ)
    { Directive = directive; HasFocus = hasFocus && float.IsFinite(focusX) && float.IsFinite(focusZ); FocusX = focusX; FocusZ = focusZ; }

    public static DirectorBias Neutral(Front front) => new DirectorBias(FrontRules.DefaultDirective(front), false, 0f, 0f);

    public bool Near(float x, float z)
    {
        if (!HasFocus) return false;
        float dx = x - FocusX, dz = z - FocusZ;
        return dx * dx + dz * dz <= FocusMeters * FocusMeters;
    }

    public float Focus(float x, float z) => Near(x, z) ? FocusBoost : 1f;
    public float NoContactScale => Directive == FrontDirective.Strike ? 1.5f : Directive == FrontDirective.Defend ? 2f : 1f;
    public int MaxPosts => Directive == FrontDirective.Strike ? 3 : Directive == FrontDirective.Defend ? 1 : 2;
    public float RodWindowScale => Directive == FrontDirective.Strike ? 2f : 1f;
    public float HighValue(WatchKind kind) => Directive == FrontDirective.Strike && kind != WatchKind.Other ? 1.25f : 1f;
    public float RestScale => Directive == FrontDirective.Defend ? 2f : Directive == FrontDirective.Attack ? 0.5f : 1f;
    public int MaxHeld => Directive == FrontDirective.Defend ? 1 : 2;

    public int NodePriority(NodeKind kind)
    {
        if (Directive == FrontDirective.Defend)
        {
            switch (kind)
            {
                case NodeKind.Uplink: return 5;
                case NodeKind.Relay: return 4;
                case NodeKind.DataCenter: return 3;
                case NodeKind.Radar: return 2;
                default: return 1;
            }
        }
        switch (kind)
        {
            case NodeKind.SamC2: return 5;
            case NodeKind.Radar: return 4;
            case NodeKind.Uplink: return 3;
            case NodeKind.Relay: return 2;
            default: return 1;
        }
    }

    public float MinSabotageOdds => Directive == FrontDirective.Sabotage ? 45f : Directive == FrontDirective.Hold ? 65f : 55f;
    public float SabotageCooldownScale => Directive == FrontDirective.Sabotage ? 0.5f : Directive == FrontDirective.Hold ? 1.5f : 1f;
    public float NearFrontScale => Directive == FrontDirective.Hold ? 0.5f : 1f;
    public bool AllowRecon => Directive != FrontDirective.Sabotage;
    public int OddsBonus(float x, float z) => Near(x, z) ? 10 : 0;
}

internal readonly struct CounterPressure
{
    public readonly float SofExposure, SpaceCooldown, CyberTrace;
    public CounterPressure(float sofExposure, float spaceCooldown, float cyberTrace) { SofExposure = sofExposure; SpaceCooldown = spaceCooldown; CyberTrace = cyberTrace; }
    public static readonly CounterPressure None = new CounterPressure(1f, 1f, 1f);
}

internal static class FrontCounters
{
    public const float SofExposureFactor = 1.5f, SpaceCooldownFactor = 1.5f, CyberTraceFactor = 1.3f;

    public static CounterPressure Against(bool enemySpaceLeads, bool enemyCyberLeads, bool enemySofLeads) =>
        new CounterPressure(enemySpaceLeads ? SofExposureFactor : 1f, enemyCyberLeads ? SpaceCooldownFactor : 1f, enemySofLeads ? CyberTraceFactor : 1f);
}

internal static class FrontAi
{
    public static bool Doctrine(Front front, in FrontWorld w, in QueuedCounts q, bool samKnown, bool asatReady, out ProgrammeId id)
    {
        id = front == Front.Space ? ProgrammeId.Asat : front == Front.Cyber ? ProgrammeId.ZeroDay : ProgrammeId.Fob;
        return front == Front.Space ? asatReady : front == Front.Cyber ? samKnown : w.HasHeldBuilding && !w.FobUp && q.Fobs == 0;
    }
}

internal static class Siphon
{
    public const float Base = 40f, PerNode = 15f, Minimum = 10f;

    public static float Available(FrontSide side)
    {
        float sum = Math.Max(0f, side.Budget);
        foreach (FrontProgrammeEntry e in side.Queue) if (!e.Started) sum += Math.Max(0f, e.Funded);
        return sum;
    }

    public static float Drain(FrontSide side, float take)
    {
        float left = Math.Max(0f, take);
        float b = Math.Min(left, Math.Max(0f, side.Budget));
        side.Budget -= b; left -= b;
        foreach (FrontProgrammeEntry e in side.Queue)
        {
            if (left <= 0f) break;
            if (e.Started || e.Funded <= 0f) continue;
            float f = Math.Min(left, e.Funded);
            e.Funded -= f; left -= f;
        }
        return take - left;
    }

    public static float Wanted(int heldEnemyNodes, float power) =>
        (float)Math.Floor((Base + PerNode * Math.Max(0, heldEnemyNodes)) * PerkPower.Sane(power));

    public static float Plan(float wanted, float[] budgets, float[] takes)
    {
        for (int i = 0; i < takes.Length; i++) takes[i] = 0f;
        float available = 0f;
        for (int i = 0; i < budgets.Length; i++) if (budgets[i] > 0f && !float.IsNaN(budgets[i])) available += (float)Math.Floor(budgets[i]);
        float total = (float)Math.Floor(Math.Min(wanted, available));
        if (!(total >= Minimum)) return 0f;
        float left = total;
        var used = new bool[budgets.Length];
        while (left > 0f)
        {
            int best = -1;
            for (int i = 0; i < budgets.Length; i++)
                if (!used[i] && budgets[i] >= 1f && (best < 0 || budgets[i] > budgets[best])) best = i;
            if (best < 0) break;
            used[best] = true;
            float take = Math.Min(left, (float)Math.Floor(budgets[best]));
            takes[best] = take;
            left -= take;
        }
        return total - left;
    }
}
