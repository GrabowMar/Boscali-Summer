using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Fronts;

internal struct FrontQueueRow
{
    public ProgrammeId Id;
    public byte Percent;
    public ushort BuildLeft;
    public ushort Row;
    public byte Kind, Owner;
    public int TargetTrack;
    public bool HasPoint, Waiting;
    public float X, Z;
    public int Slot = -1;
    public bool Priority, Upgrade;

    public FrontQueueRow() { }
}

internal struct FrontLogRow
{
    public byte Code;
    public short A, B;
    public float Time;
}

internal sealed class FrontRow
{
    public sbyte Superiority;
    public byte Terms;
    public ushort Budget;
    public FrontDirective Directive;
    public byte PriorityPct;
    public bool HasFocus;
    public float FocusX, FocusZ;
    public float DirectiveLockUntil;
    public string DirectiveBy = "";
    public readonly List<FrontQueueRow> Queue = new List<FrontQueueRow>();
    public readonly List<FrontLogRow> Log = new List<FrontLogRow>();

    public FrontRow Clone()
    {
        var c = new FrontRow
        {
            Superiority = Superiority, Terms = Terms, Budget = Budget, Directive = Directive, PriorityPct = PriorityPct, HasFocus = HasFocus,
            FocusX = FocusX, FocusZ = FocusZ, DirectiveLockUntil = DirectiveLockUntil, DirectiveBy = DirectiveBy
        };
        c.Queue.AddRange(Queue); c.Log.AddRange(Log);
        return c;
    }

    public bool SameAs(FrontRow o)
    {
        if (Superiority != o.Superiority || Terms != o.Terms || Budget != o.Budget || Directive != o.Directive || PriorityPct != o.PriorityPct ||
            HasFocus != o.HasFocus || !SpaceMirror.SamePoint(FocusX, o.FocusX) || !SpaceMirror.SamePoint(FocusZ, o.FocusZ) ||
            !SpaceMirror.SameExpiry(DirectiveLockUntil, o.DirectiveLockUntil) || (DirectiveBy ?? "") != (o.DirectiveBy ?? "") ||
            Queue.Count != o.Queue.Count || Log.Count != o.Log.Count) return false;

        for (int i = 0; i < Queue.Count; i++)
        {
            FrontQueueRow a = Queue[i], b = o.Queue[i];
            if (a.Id != b.Id || a.Percent != b.Percent || a.Row != b.Row || a.Waiting != b.Waiting || a.Kind != b.Kind || a.Owner != b.Owner || a.HasPoint != b.HasPoint || a.TargetTrack != b.TargetTrack ||
                a.Slot != b.Slot || a.Priority != b.Priority || a.Upgrade != b.Upgrade ||
                (a.HasPoint && (!SpaceMirror.SamePoint(a.X, b.X) || !SpaceMirror.SamePoint(a.Z, b.Z)))) return false;
        }
        for (int i = 0; i < Log.Count; i++) if (Log[i].Code != o.Log[i].Code || Log[i].A != o.Log[i].A || Log[i].B != o.Log[i].B) return false;
        return true;
    }
}

internal sealed class FrontStateData : FactionStateData<FrontStateData>
{
    public readonly FrontRow[] Fronts = { new FrontRow(), new FrontRow(), new FrontRow() };
    public float PriorityLockUntil;
    public string PriorityBy = "";

    public override FrontStateData Clone()
    {
        var c = new FrontStateData { Protocol = Protocol, Faction = Faction, Epoch = Epoch, Seq = Seq, Now = Now, PriorityLockUntil = PriorityLockUntil, PriorityBy = PriorityBy };
        for (int i = 0; i < Fronts.Length; i++) c.Fronts[i] = Fronts[i].Clone();
        return c;
    }

    public override bool SameAs(FrontStateData o)
    {
        if (o == null || !SpaceMirror.SameExpiry(PriorityLockUntil, o.PriorityLockUntil) || (PriorityBy ?? "") != (o.PriorityBy ?? "")) return false;
        for (int i = 0; i < Fronts.Length; i++) if (!Fronts[i].SameAs(o.Fronts[i])) return false;
        return true;
    }
}

internal static class FrontWire
{
    public const int MaxQueue = FrontRules.MaxQueue + SpaceProgression.MaxPads, MaxLog = FrontRules.LogCapacity, MaxName = 16;
    private const int MinQueueBytes = 7, MaxOwner = 8, MinLogBytes = 7;
    private const byte FlagFocus = 1, FlagLock = 2;

    public static void WriteState(ISpaceWriter w, FrontStateData s)
    {
        w.WriteByte(s.Protocol);
        s.WriteHeader(w);
        for (int i = 0; i < s.Fronts.Length; i++)
        {
            FrontRow f = s.Fronts[i];
            bool locked = f.DirectiveLockUntil > s.Now;
            w.WriteByte((byte)f.Superiority);
            w.WriteByte((byte)f.Budget); w.WriteByte((byte)(f.Budget >> 8));
            w.WriteByte((byte)f.Directive); w.WriteByte(f.PriorityPct);
            w.WriteByte((byte)((f.HasFocus ? FlagFocus : 0) | (locked ? FlagLock : 0)));
            w.WriteByte(f.Terms);
            if (f.HasFocus) { SpaceWire.WriteCoordinate(w, f.FocusX); SpaceWire.WriteCoordinate(w, f.FocusZ); }
            if (locked) { SpaceWire.WriteExpiry(w, f.DirectiveLockUntil, s.Now); SpaceWire.WriteText(w, f.DirectiveBy, MaxName); }
            int n = Math.Min(f.Queue.Count, MaxQueue);
            w.WriteByte((byte)n);
            for (int q = 0; q < n; q++)
            {
                FrontQueueRow r = f.Queue[q];
                w.WriteByte((byte)r.Id); w.WriteByte(r.Percent); w.WriteByte((byte)r.BuildLeft); w.WriteByte((byte)(r.BuildLeft >> 8));
                w.WriteByte((byte)r.Row); w.WriteByte((byte)(r.Row >> 8));
                w.WriteByte((byte)((r.HasPoint ? 1 : 0) | (r.Waiting ? 2 : 0) | ((r.Kind & 3) << 2) | ((r.Owner & 15) << 4)));
                if (r.Id == ProgrammeId.LaunchSatellite) { w.WriteByte((byte)((r.Kind >> 2) & 15)); w.WriteByte((byte)(r.Slot + 1)); }
                else if (r.Id == ProgrammeId.UplinkSite) w.WriteByte((byte)((r.Slot + 1) | (r.Priority ? 0x10 : 0) | (r.Upgrade ? 0x20 : 0)));
                if (r.Id == ProgrammeId.Asat) SpaceWire.WriteVar(w, (uint)Math.Max(0, r.TargetTrack));
                if (r.HasPoint) { SpaceWire.WriteCoordinate(w, r.X); SpaceWire.WriteCoordinate(w, r.Z); }
            }
            n = Math.Min(f.Log.Count, MaxLog);
            w.WriteByte((byte)n);
            for (int l = 0; l < n; l++)
            {
                FrontLogRow r = f.Log[l];
                w.WriteByte(r.Code);
                w.WriteByte((byte)r.A); w.WriteByte((byte)(r.A >> 8)); w.WriteByte((byte)r.B); w.WriteByte((byte)(r.B >> 8));
                int age = (int)Math.Clamp(Math.Round(s.Now - r.Time), 0d, ushort.MaxValue);
                w.WriteByte((byte)age); w.WriteByte((byte)(age >> 8));
            }
        }
        bool pl = s.PriorityLockUntil > s.Now;
        w.WriteByte(pl ? (byte)1 : (byte)0);
        if (pl) { SpaceWire.WriteExpiry(w, s.PriorityLockUntil, s.Now); SpaceWire.WriteText(w, s.PriorityBy, MaxName); }
    }

    public static FrontStateData ReadState(SupportNet.WireReader r, byte protocol)
    {
        if (!r.TryReadByte(out byte version)) return new FrontStateData();
        if (version != protocol) return new FrontStateData { Protocol = version };
        var s = new FrontStateData { Protocol = version };
        if (!s.ReadHeader(r)) return Bad();
        float now = s.Now;
        for (int i = 0; i < s.Fronts.Length; i++)
        {
            FrontRow f = s.Fronts[i];
            var front = (Front)i;
            if (!r.TryReadByte(out byte sup) ||
                !r.TryReadByte(out byte b0) || !r.TryReadByte(out byte b1) || !r.TryReadByte(out byte dir) || !r.TryReadByte(out f.PriorityPct) || f.PriorityPct > 100 ||
                !r.TryReadByte(out byte flags) || (flags & ~(FlagFocus | FlagLock)) != 0 ||
                !r.TryReadByte(out f.Terms) || (f.Terms & 0xC0) != 0 || (f.Terms & 3) == 3 || ((f.Terms >> 2) & 3) == 3 || ((f.Terms >> 4) & 3) == 3) return Bad();
            f.Superiority = (sbyte)sup;
            if (f.Superiority < -100 || f.Superiority > 100) return Bad();
            f.Budget = (ushort)(b0 | (b1 << 8));
            f.Directive = (FrontDirective)dir;
            if (!FrontRules.IsValid(front, f.Directive)) return Bad();
            if ((flags & FlagFocus) != 0)
            {
                f.HasFocus = true;
                if (!SpaceWire.ReadCoordinate(r, out f.FocusX) || !SpaceWire.ReadCoordinate(r, out f.FocusZ)) return Bad();
            }
            if ((flags & FlagLock) != 0)
            {
                if (!SpaceWire.ReadExpiry(r, now, out float until) || !SpaceWire.ReadText(r, MaxName, out string by)) return Bad();
                f.DirectiveLockUntil = until <= now ? 0f : until; f.DirectiveBy = by;
            }
            if (!r.TryReadByte(out byte n) || n > MaxQueue || r.Remaining < n * MinQueueBytes) return Bad();
            for (int q = 0; q < n; q++)
            {
                if (!r.TryReadByte(out byte id) || !FrontRules.BelongsTo(front, (ProgrammeId)id) || !r.TryReadByte(out byte pct) || pct > 100 ||
                    !r.TryReadByte(out byte lo) || !r.TryReadByte(out byte hi) || !r.TryReadByte(out byte r0) || !r.TryReadByte(out byte r1) ||
                    !r.TryReadByte(out byte qf) || (qf >> 4) > MaxOwner) return Bad();
                var row = new FrontQueueRow
                {
                    Id = (ProgrammeId)id, Percent = pct, BuildLeft = (ushort)(lo | (hi << 8)), Row = (ushort)(r0 | (r1 << 8)),
                    HasPoint = (qf & 1) != 0, Waiting = (qf & 2) != 0, Kind = (byte)((qf >> 2) & 3), Owner = (byte)(qf >> 4)
                };
                if (row.Id == ProgrammeId.LaunchSatellite)
                {
                    if (!r.TryReadByte(out byte busPad) || busPad > 15 || !r.TryReadByte(out byte slot) || slot > SpaceProgression.SlotCount) return Bad();
                    row.Kind |= (byte)(busPad << 2);
                    row.Slot = slot - 1;
                    if (!GeoSpace.TryUnpackLaunch(row.Kind, out _, out _)) return Bad();
                }
                else if (row.Id == ProgrammeId.UplinkSite)
                {
                    if (!r.TryReadByte(out byte pad) || (pad & ~0x3F) != 0 || (pad & 15) > SpaceProgression.MaxPads) return Bad();
                    row.Slot = (pad & 15) - 1; row.Priority = (pad & 0x10) != 0; row.Upgrade = (pad & 0x20) != 0;
                }
                else if (row.Id == ProgrammeId.Asat)
                {
                    if (row.Kind > SpaceProgression.MaxPads) return Bad();
                }
                else if (row.Kind != 0) return Bad();
                if (row.Id == ProgrammeId.Asat && !SpaceWire.ReadInt(r, out row.TargetTrack)) return Bad();
                if (row.HasPoint && (!SpaceWire.ReadCoordinate(r, out row.X) || !SpaceWire.ReadCoordinate(r, out row.Z))) return Bad();
                f.Queue.Add(row);
            }
            if (!r.TryReadByte(out n) || n > MaxLog || r.Remaining < n * MinLogBytes) return Bad();
            for (int l = 0; l < n; l++)
            {
                if (!r.TryReadByte(out byte code) || !r.TryReadByte(out byte a0) || !r.TryReadByte(out byte a1) || !r.TryReadByte(out byte c0) ||
                    !r.TryReadByte(out byte c1) || !r.TryReadByte(out byte g0) || !r.TryReadByte(out byte g1)) return Bad();
                f.Log.Add(new FrontLogRow { Code = code, A = (short)(a0 | (a1 << 8)), B = (short)(c0 | (c1 << 8)), Time = now - (g0 | (g1 << 8)) });
            }
        }
        if (!r.TryReadByte(out byte pflag) || pflag > 1) return Bad();
        if (pflag == 1)
        {
            if (!SpaceWire.ReadExpiry(r, now, out float until) || !SpaceWire.ReadText(r, MaxName, out string by)) return Bad();
            s.PriorityLockUntil = until <= now ? 0f : until; s.PriorityBy = by;
        }
        return s;
    }

    private static FrontStateData Bad() => new FrontStateData();
}

internal sealed class FrontMirror : FactionMirror<FrontStateData>
{
    public float HostNow { get; private set; }

    protected override bool Bounds(FrontStateData d)
    {
        for (int i = 0; i < d.Fronts.Length; i++)
            if (d.Fronts[i].Queue.Count > FrontWire.MaxQueue || d.Fronts[i].Log.Count > FrontWire.MaxLog) return false;
        return true;
    }

    protected override FrontStateData Shift(FrontStateData d, float offset, float clientNow)
    {
        HostNow = d.Now;
        FrontStateData copy = d.Clone();
        copy.Now = clientNow;
        if (copy.PriorityLockUntil > 0f) copy.PriorityLockUntil += offset;
        for (int i = 0; i < copy.Fronts.Length; i++)
        {
            FrontRow f = copy.Fronts[i];
            if (f.DirectiveLockUntil > 0f) f.DirectiveLockUntil += offset;
            for (int l = 0; l < f.Log.Count; l++) { FrontLogRow r = f.Log[l]; r.Time += offset; f.Log[l] = r; }
        }
        return copy;
    }

    public float Power(Front front) => Known ? FrontSuperiority.Power(State.Fronts[(int)front].Superiority) : 1f;
}

internal enum FrontNoticeKind : byte { None, Up, Failed, Lost }

internal readonly struct FrontNotice
{
    public static readonly FrontNotice None = new FrontNotice(FrontNoticeKind.None, "");
    public readonly FrontNoticeKind Kind;
    public readonly string Text;
    public FrontNotice(FrontNoticeKind kind, string text) { Kind = kind; Text = text; }
}

internal sealed class FrontNoticeTracker : NoticeTrackerBase
{
    private readonly float[] seen = { -1f, -1f, -1f };

    public void Reset() { seen[0] = seen[1] = seen[2] = -1f; ResetGate(); }

    public FrontNotice Observe(bool known, FrontStateData state, float now, bool quiet)
    {
        if (!known || state == null) { Reset(); return FrontNotice.None; }
        FrontNotice found = FrontNotice.None;
        for (int f = 0; f < state.Fronts.Length && f < seen.Length; f++)
        {
            FrontRow row = state.Fronts[f];
            float newest = 0f;
            foreach (FrontLogRow l in row.Log) newest = Math.Max(newest, l.Time);
            if (seen[f] < 0f) { seen[f] = newest; continue; }
            foreach (FrontLogRow l in row.Log)
            {
                if (l.Time <= seen[f]) continue;
                FrontNotice n = Classify((Front)f, l);
                if (n.Kind > found.Kind) found = n;
            }
            seen[f] = Math.Max(seen[f], newest);
        }
        return Admit(found.Kind != FrontNoticeKind.None, now, quiet) ? found : FrontNotice.None;
    }

    private static FrontNotice Classify(Front f, in FrontLogRow l)
    {
        switch ((FrontLogCode)l.Code)
        {
            case FrontLogCode.Done:
                return new FrontNotice(FrontNoticeKind.Up, FrontWords.Line(f, l));
            case FrontLogCode.Failed: return new FrontNotice(FrontNoticeKind.Failed, FrontWords.Line(f, l));
            case FrontLogCode.Rebuild: return new FrontNotice(FrontNoticeKind.Lost, FrontWords.Line(f, l));
            default: return FrontNotice.None;
        }
    }
}
