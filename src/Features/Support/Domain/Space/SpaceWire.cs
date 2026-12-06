using System.Collections.Generic;
using System;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal sealed class SpaceCommandLimiter
{
    public const int Burst = 10, MaxPlayers = SpaceContacts.MaxPlayers;
    public const float RefillPerSecond = 5f;

    private struct Bucket { public float Tokens, At; }
    private readonly Dictionary<ulong, Bucket> buckets = new Dictionary<ulong, Bucket>();

    public bool Admit(ulong player, float wall)
    {
        if (player == 0 || !SpaceRules.MissionTime(wall)) return false;
        if (!buckets.TryGetValue(player, out Bucket b))
        {
            if (buckets.Count >= MaxPlayers && !EvictIdle(wall)) return false;
            b = new Bucket { Tokens = Burst, At = wall };
        }
        float elapsed = Math.Max(0f, wall - b.At);
        b.Tokens = Math.Min(Burst, b.Tokens + elapsed * RefillPerSecond);
        b.At = Math.Max(b.At, wall);
        bool ok = b.Tokens >= 1f;
        if (ok) b.Tokens -= 1f;
        buckets[player] = b;
        return ok;
    }

    public void Clear() => buckets.Clear();

    private bool EvictIdle(float wall)
    {
        ulong victim = 0; float oldest = float.PositiveInfinity; bool found = false;
        foreach (var pair in buckets)
        {
            bool idle = pair.Value.Tokens + Math.Max(0f, wall - pair.Value.At) * RefillPerSecond >= Burst;
            if (idle && pair.Value.At < oldest) { oldest = pair.Value.At; victim = pair.Key; found = true; }
        }
        return found && buckets.Remove(victim);
    }
}

internal sealed class SpaceReplayCache
{
    public const int MaxPlayers = SpaceContacts.MaxPlayers, PerPlayer = 32;

    public enum Lookup : byte { Miss, Replay, Pending, Mismatch }

    private readonly struct Key : IEquatable<Key>
    {
        public readonly int Epoch, Channel, Request;
        public Key(int epoch, int channel, int request) { Epoch = epoch; Channel = channel; Request = request; }
        public bool Equals(Key o) => Epoch == o.Epoch && Channel == o.Channel && Request == o.Request;
        public override bool Equals(object obj) => obj is Key k && Equals(k);
        public override int GetHashCode() => unchecked(Epoch * 397 ^ Channel * 31 ^ Request);
    }

    private sealed class Entry
    {
        public Key Key;
        public SpaceCommandKind Kind;
        public int Fingerprint;
        public SpaceReply Reply;
        public bool Pending;
        public float At;
    }

    private sealed class Ring { public readonly List<Entry> Entries = new List<Entry>(PerPlayer); public long Touched; }

    private readonly Dictionary<ulong, Ring> players = new Dictionary<ulong, Ring>();
    private long tick;

    public Lookup Find(ulong player, int epoch, int channel, in SpaceCommand command, out SpaceReply reply)
    {
        reply = default;
        Entry e = Get(player, new Key(epoch, channel, command.RequestId));
        if (e == null) return Lookup.Miss;
        if (e.Kind != command.Kind || e.Fingerprint != command.Fingerprint()) return Lookup.Mismatch;
        reply = e.Reply;
        return e.Pending ? Lookup.Pending : Lookup.Replay;
    }

    public bool Begin(ulong player, int epoch, int channel, in SpaceCommand command, float now)
    {
        if (player == 0 || command.RequestId <= 0) return false;
        if (!players.TryGetValue(player, out Ring ring))
        {
            if (players.Count >= MaxPlayers && !EvictPlayer()) return false;
            players[player] = ring = new Ring();
        }
        ring.Touched = ++tick;
        if (ring.Entries.Count >= PerPlayer)
        {
            int victim = -1;
            for (int i = 0; i < ring.Entries.Count; i++) if (!ring.Entries[i].Pending) { victim = i; break; }
            if (victim < 0) return false;
            ring.Entries.RemoveAt(victim);
        }
        ring.Entries.Add(new Entry
        {
            Key = new Key(epoch, channel, command.RequestId), Kind = command.Kind, Fingerprint = command.Fingerprint(), Pending = true, At = now,
            Reply = new SpaceReply(command.Protocol, command.Kind, command.RequestId, 0)
        });
        return true;
    }

    public void Complete(ulong player, int epoch, int channel, int request, in SpaceReply reply, bool pending)
    {
        Entry e = Get(player, new Key(epoch, channel, request));
        if (e == null) return;
        e.Reply = reply; e.Pending = pending;
    }

    public int StalePending(ulong player, float now, float ttl, List<int> into)
    {
        into.Clear();
        if (players.TryGetValue(player, out Ring ring))
            for (int i = 0; i < ring.Entries.Count; i++)
                if (ring.Entries[i].Pending && !(now - ring.Entries[i].At < ttl)) into.Add(ring.Entries[i].Key.Request);
        return into.Count;
    }

    public bool Resolve(ulong player, int epoch, int channel, int request, in SpaceReply final)
    {
        Entry e = Get(player, new Key(epoch, channel, request));
        if (e == null) return false;
        e.Reply = final; e.Pending = false;
        return true;
    }

    public void Abort(ulong player, int epoch, int channel, int request)
    {
        if (!players.TryGetValue(player, out Ring ring)) return;
        var key = new Key(epoch, channel, request);
        for (int i = 0; i < ring.Entries.Count; i++)
            if (ring.Entries[i].Key.Equals(key)) { ring.Entries.RemoveAt(i); return; }
    }

    public void Clear() { players.Clear(); }
    public void Forget(ulong player) => players.Remove(player);

    private Entry Get(ulong player, in Key key)
    {
        if (!players.TryGetValue(player, out Ring ring)) return null;
        for (int i = 0; i < ring.Entries.Count; i++) if (ring.Entries[i].Key.Equals(key)) return ring.Entries[i];
        return null;
    }

    private bool EvictPlayer()
    {
        ulong victim = 0; long oldest = long.MaxValue; bool found = false;
        foreach (var pair in players)
        {
            bool live = false;
            for (int i = 0; i < pair.Value.Entries.Count; i++) if (pair.Value.Entries[i].Pending) { live = true; break; }
            if (!live && pair.Value.Touched < oldest) { oldest = pair.Value.Touched; victim = pair.Key; found = true; }
        }
        return found && players.Remove(victim);
    }
}

internal sealed class SpaceReplyQueue
{
    public const int Capacity = 64;
    private readonly Queue<SpaceReply> queue = new Queue<SpaceReply>(Capacity);
    public bool Enqueue(in SpaceReply reply)
    {
        if (queue.Count >= Capacity) return false;
        queue.Enqueue(reply);
        return true;
    }
    public bool TryDequeue(out SpaceReply reply)
    {
        reply = default;
        if (queue.Count == 0) return false;
        reply = queue.Dequeue();
        return true;
    }
    public void Clear() => queue.Clear();
}

internal enum SpaceCommandKind : byte
{
    None = 0, OpenFeed = 1, Mark = 2, SendTasked = 3, ClaimTasked = 4, FeedActivity = 5, CloseFeed = 6,

    CyberHop = 7, CyberBurn = 8, CyberDrop = 9, CyberSync = 10,

    SofRaise = 11, SofOrder = 12, SofMission = 13, SofDivert = 14, SofSync = 15,

    OpFund = 16, OpPlan = 17, OpCancel = 18, OpSync = 19,

    FrontDirective = 20, FrontPriority = 21, FrontFocus = 22, FrontQueue = 23, FrontDonate = 24, FrontSync = 25,

    RelocateBird = 26,

    CyberPurge = 27, SofSweep = 28,

    TruckMove = 29,

    RephaseBird = 30, BookPass = 31, CancelPass = 32,

    SendOrbitalIntel = 33,

    // Protocol 49: per-satellite verbs. Deorbit: Target = slot; SetAutoEvade [slot, on]; Rehome [slot, pad] (reply Detail = new slot); SetAutoRebuild [pad, on].
    Deorbit = 34, SetAutoEvade = 35, Rehome = 36, SetAutoRebuild = 37,
    AirIntercept = 38  // Target = hostile track id. The host resolves the requesting player's aircraft.
}

internal enum ProbableClass : byte { Unknown = 0, Hostile = 1, Neutral = 2, Friendly = 3 }

internal interface ISpaceWriter { void WriteByte(byte value); }

internal sealed class ByteCounter : ISpaceWriter
{
    public int Bytes;
    public void WriteByte(byte value) => Bytes++;
}

internal readonly struct SpaceCommand
{
    public const int MaxIds = TaskedBoard.MaxMarks;
    public readonly byte Protocol;
    public readonly SpaceCommandKind Kind;
    public readonly int RequestId;

    public readonly int Target;

    public readonly int[] Ids;

    public SpaceCommand(byte protocol, SpaceCommandKind kind, int requestId, int target = 0, int[] ids = null)
    {
        Protocol = protocol; Kind = kind; RequestId = requestId; Target = target; Ids = ids;
    }

    public bool Mutating => Kind == SpaceCommandKind.Mark || Kind == SpaceCommandKind.SendTasked || Kind == SpaceCommandKind.SendOrbitalIntel ||
        Kind == SpaceCommandKind.ClaimTasked || IsCyberVerb || IsSofVerb || IsOpsVerb || IsFrontVerb;

    public bool IsFrontVerb => (Kind >= SpaceCommandKind.FrontDirective && Kind <= SpaceCommandKind.FrontDonate) || Kind == SpaceCommandKind.RelocateBird ||
        (Kind >= SpaceCommandKind.TruckMove && Kind <= SpaceCommandKind.CancelPass) || (Kind >= SpaceCommandKind.Deorbit && Kind <= SpaceCommandKind.AirIntercept);

    public bool IsOpsVerb => Kind >= SpaceCommandKind.OpFund && Kind <= SpaceCommandKind.OpCancel;

    public bool IsSofVerb => (Kind >= SpaceCommandKind.SofRaise && Kind <= SpaceCommandKind.SofDivert) || Kind == SpaceCommandKind.SofSweep;

    public bool IsCyberVerb => Kind == SpaceCommandKind.CyberHop || Kind == SpaceCommandKind.CyberBurn || Kind == SpaceCommandKind.CyberDrop || Kind == SpaceCommandKind.CyberPurge;

    public int Fingerprint()
    {
        unchecked
        {
            int h = (int)2166136261u;
            h = (h ^ (int)Kind) * 16777619;
            h = (h ^ Target) * 16777619;
            if (Ids != null)
            {
                h = (h ^ Ids.Length) * 16777619;
                for (int i = 0; i < Ids.Length; i++) h = (h ^ Ids[i]) * 16777619;
            }
            return h;
        }
    }
}

internal readonly struct SpaceReply
{
    public const int MaxClaimant = 20;
    public readonly byte Protocol;
    public readonly SpaceCommandKind Kind;
    public readonly int RequestId, CallId, Charged, Detail;
    public readonly byte Outcome;
    public readonly bool Replayed;

    public readonly string Claimant;

    public SpaceReply(byte protocol, SpaceCommandKind kind, int requestId, byte outcome, int callId = 0,
        int charged = 0, int detail = 0, bool replayed = false, string claimant = null)
    {
        Protocol = protocol; Kind = kind; RequestId = requestId; Outcome = outcome; CallId = callId;
        Charged = charged; Detail = detail; Replayed = replayed; Claimant = claimant ?? "";
    }

    public SpaceReply AsReplay() => new SpaceReply(Protocol, Kind, RequestId, Outcome, CallId, Charged, Detail, true, Claimant);
    public MarkVerdict Verdict => (MarkVerdict)Outcome;
    public TaskedOutcome Tasked => (TaskedOutcome)Outcome;

    public CyberOutcome CyberVerdict => (CyberOutcome)Outcome;

    public SofOutcome SofVerdict => (SofOutcome)Outcome;

    public bool Pending => Kind == SpaceCommandKind.ClaimTasked && Outcome == (byte)TaskedOutcome.Queued;
}

internal struct FeedContact
{
    public int Id;

    public uint UnitId;
    public float X, Z, Expires;
    public ProbableClass Class;
    public byte Percent;
    public bool Moving, Booked;
    public BirdKind Source;

    public bool SameAs(in FeedContact o) =>
        Id == o.Id && UnitId == o.UnitId && SpaceMirror.SamePoint(X, o.X) && SpaceMirror.SamePoint(Z, o.Z) && Class == o.Class && Percent == o.Percent &&
        Moving == o.Moving && Booked == o.Booked && Source == o.Source && SpaceMirror.SameExpiry(Expires, o.Expires);
}

internal struct FeedMark
{
    public int Id;
    public float X, Z, Expires;
    public bool Moving;
    public BirdKind Source;

    public bool SameAs(in FeedMark o) =>
        Id == o.Id && SpaceMirror.SamePoint(X, o.X) && SpaceMirror.SamePoint(Z, o.Z) && Moving == o.Moving && Source == o.Source && SpaceMirror.SameExpiry(Expires, o.Expires);
}

internal struct FeedPoint
{
    public float X, Z;
    public BirdKind Source;
    public bool SameAs(in FeedPoint o) => SpaceMirror.SamePoint(X, o.X) && SpaceMirror.SamePoint(Z, o.Z) && Source == o.Source;
}

internal struct FeedPost
{
    public int CallId;
    public SupportActionId Action;

    public TaskedDomain Domain => TaskedKinds.DomainOf(Action);

    public bool WatchOfficer, Own, Launching;

    public FeedPoint[] Points;

    public int Price, Payoff;
    public float Expires;

    public string Claimant;

    public string Maker;

    public bool SameAs(in FeedPost o)
    {
        if (CallId != o.CallId || Action != o.Action || WatchOfficer != o.WatchOfficer || Own != o.Own ||
            Launching != o.Launching || Price != o.Price || Payoff != o.Payoff ||
            !SpaceMirror.SameExpiry(Expires, o.Expires) || (Claimant ?? "") != (o.Claimant ?? "") || (Maker ?? "") != (o.Maker ?? "")) return false;
        int a = Points?.Length ?? 0, b = o.Points?.Length ?? 0;
        if (a != b) return false;
        for (int i = 0; i < a; i++) if (!Points[i].SameAs(o.Points[i])) return false;
        return true;
    }
}

internal sealed class SpaceStateData
{
    public byte Protocol;

    public uint Faction;
    public ushort Epoch;
    public bool Full, Active, Feed;
    public int Generation;
    public float Now;
    public SpaceFamilyState Family;
    public byte UplinksLive, UplinksTotal, LiveMarks;

    public TaskedOutcome Gate;

    public int GateDetail;

    public int NewestPost;
    public SupportActionId NewestAction;
    public byte NewestTargets;
    public bool NewestWatchOfficer, NewestOwn;
    public string NewestMaker = "";

    public int RadarReadyAt;

    public string Intent = "";

    public SpaceStateData Follow;
    public readonly List<FeedContact> Contacts = new List<FeedContact>();
    public readonly List<int> RemovedContacts = new List<int>();
    public readonly List<FeedMark> Marks = new List<FeedMark>();
    public readonly List<int> RemovedMarks = new List<int>();
    public readonly List<FeedPost> Posts = new List<FeedPost>();
    public readonly List<int> RemovedPosts = new List<int>();

    public bool HasRows => Contacts.Count + RemovedContacts.Count + Marks.Count + RemovedMarks.Count + Posts.Count + RemovedPosts.Count > 0;
}

internal static class SpaceWire
{
    public const int MaxContacts = 48, MaxMarks = 12, MaxPosts = 12;

    public const float CoordinateLimit = 838860f;
    private const int InvalidCoordinate = -8388608;

    public const int StateBudget = 1200;
    public const int MaxMaker = 16, MaxIntent = 56;

    public const int RadarUnavailable = int.MaxValue;

    public const int MaxDeadline = 100000000;
    private const int MinContactBytes = 11, MinMarkBytes = 10, MinPostBytes = 17, MaxExpiryDeciseconds = 65535;
    private const byte FlagFull = 1, FlagActive = 2, FlagFeed = 4;

    public static void WriteCommand(ISpaceWriter w, in SpaceCommand c)
    {
        w.WriteByte(c.Protocol);
        w.WriteByte((byte)c.Kind);
        WriteVar(w, (uint)Math.Max(0, c.RequestId));
        switch (c.Kind)
        {
            case SpaceCommandKind.Mark:
            case SpaceCommandKind.ClaimTasked:
            case SpaceCommandKind.CyberHop:
            case SpaceCommandKind.CyberBurn:
            case SpaceCommandKind.CyberDrop:
            case SpaceCommandKind.CyberPurge:
            case SpaceCommandKind.SofSweep:
            case SpaceCommandKind.SofOrder:
            case SpaceCommandKind.OpFund:
            case SpaceCommandKind.OpCancel:
            case SpaceCommandKind.FrontDirective:
            case SpaceCommandKind.CancelPass:
            case SpaceCommandKind.SendOrbitalIntel:
            case SpaceCommandKind.AirIntercept:
            case SpaceCommandKind.Deorbit:
                WriteVar(w, (uint)Math.Max(0, c.Target));
                break;
            case SpaceCommandKind.SendTasked:
            case SpaceCommandKind.SofMission:
            case SpaceCommandKind.SofDivert:
            case SpaceCommandKind.OpPlan:
            case SpaceCommandKind.FrontPriority:
            case SpaceCommandKind.FrontFocus:
            case SpaceCommandKind.FrontQueue:
            case SpaceCommandKind.FrontDonate:
            case SpaceCommandKind.RelocateBird:
            case SpaceCommandKind.TruckMove:
            case SpaceCommandKind.RephaseBird:
            case SpaceCommandKind.BookPass:
            case SpaceCommandKind.SetAutoEvade:
            case SpaceCommandKind.Rehome:
            case SpaceCommandKind.SetAutoRebuild:
                int count = Math.Min(c.Ids?.Length ?? 0, SpaceCommand.MaxIds);
                w.WriteByte((byte)count);
                for (int i = 0; i < count; i++) WriteVar(w, (uint)Math.Max(0, c.Ids[i]));
                break;
        }
    }

    public static SpaceCommand ReadCommand(SupportNet.WireReader r, byte protocol)
    {
        if (!r.TryReadByte(out byte version)) return default;
        if (version != protocol) return new SpaceCommand(version, SpaceCommandKind.None, 0);
        if (!r.TryReadByte(out byte kindByte) || kindByte < (byte)SpaceCommandKind.OpenFeed || kindByte > (byte)SpaceCommandKind.AirIntercept ||
            !ReadInt(r, out int request)) return default;
        var kind = (SpaceCommandKind)kindByte;
        switch (kind)
        {
            case SpaceCommandKind.Mark:
            case SpaceCommandKind.ClaimTasked:
            case SpaceCommandKind.CyberHop:
            case SpaceCommandKind.CyberBurn:
            case SpaceCommandKind.CyberDrop:
            case SpaceCommandKind.CyberPurge:
            case SpaceCommandKind.SofSweep:
            case SpaceCommandKind.SofOrder:
            case SpaceCommandKind.OpFund:
            case SpaceCommandKind.OpCancel:
            case SpaceCommandKind.FrontDirective:
            case SpaceCommandKind.CancelPass:
            case SpaceCommandKind.SendOrbitalIntel:
            case SpaceCommandKind.AirIntercept:
            case SpaceCommandKind.Deorbit:
                return ReadInt(r, out int target) ? new SpaceCommand(version, kind, request, target) : default;
            case SpaceCommandKind.SendTasked:
            case SpaceCommandKind.SofMission:
            case SpaceCommandKind.SofDivert:
            case SpaceCommandKind.OpPlan:
            case SpaceCommandKind.FrontPriority:
            case SpaceCommandKind.FrontFocus:
            case SpaceCommandKind.FrontQueue:
            case SpaceCommandKind.FrontDonate:
            case SpaceCommandKind.RelocateBird:
            case SpaceCommandKind.TruckMove:
            case SpaceCommandKind.RephaseBird:
            case SpaceCommandKind.BookPass:
            case SpaceCommandKind.SetAutoEvade:
            case SpaceCommandKind.Rehome:
            case SpaceCommandKind.SetAutoRebuild:
                if (!r.TryReadByte(out byte count) || count == 0 || count > SpaceCommand.MaxIds || r.Remaining < count) return default;
                if (kind != SpaceCommandKind.SendTasked && count != (kind == SpaceCommandKind.FrontPriority ? 3 : 2) &&
                    !(kind == SpaceCommandKind.FrontQueue && count == 3)) return default;
                var ids = new int[count];
                for (int i = 0; i < count; i++) if (!ReadInt(r, out ids[i])) return default;
                return new SpaceCommand(version, kind, request, 0, ids);
            default:
                return new SpaceCommand(version, kind, request);
        }
    }

    public static void WriteReply(ISpaceWriter w, in SpaceReply v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte((byte)v.Kind);
        WriteVar(w, (uint)Math.Max(0, v.RequestId));
        w.WriteByte(v.Outcome);
        w.WriteByte(v.Replayed ? (byte)1 : (byte)0);
        WriteVar(w, (uint)Math.Max(0, v.CallId));
        WriteVar(w, (uint)Math.Max(0, v.Charged));
        WriteVar(w, (uint)Math.Max(0, v.Detail));
        WriteText(w, v.Claimant, SpaceReply.MaxClaimant);
    }

    public static SpaceReply ReadReply(SupportNet.WireReader r, byte protocol)
    {
        if (!r.TryReadByte(out byte version)) return default;
        if (version != protocol) return new SpaceReply(version, SpaceCommandKind.None, 0, 0);
        if (!r.TryReadByte(out byte kindByte) || (kindByte != (byte)SpaceCommandKind.Mark && kindByte != (byte)SpaceCommandKind.SendTasked &&
            kindByte != (byte)SpaceCommandKind.ClaimTasked && (kindByte < (byte)SpaceCommandKind.CyberHop || kindByte > (byte)SpaceCommandKind.CyberDrop) &&
            (kindByte < (byte)SpaceCommandKind.SofRaise || kindByte > (byte)SpaceCommandKind.SofDivert) &&
            (kindByte < (byte)SpaceCommandKind.OpFund || kindByte > (byte)SpaceCommandKind.OpCancel) &&
            (kindByte < (byte)SpaceCommandKind.FrontDirective || kindByte > (byte)SpaceCommandKind.FrontDonate) && kindByte != (byte)SpaceCommandKind.RelocateBird &&
            kindByte != (byte)SpaceCommandKind.CyberPurge && kindByte != (byte)SpaceCommandKind.SofSweep &&
            (kindByte < (byte)SpaceCommandKind.TruckMove || kindByte > (byte)SpaceCommandKind.AirIntercept)) || !ReadInt(r, out int request) ||
            !r.TryReadByte(out byte outcome) || !r.TryReadByte(out byte replay) || replay > 1 ||
            !ReadInt(r, out int call) || !ReadInt(r, out int charged) || !ReadInt(r, out int detail) ||
            !ReadText(r, SpaceReply.MaxClaimant, out string claimant)) return default;
        int max = kindByte == (byte)SpaceCommandKind.Mark ? (int)MarkVerdict.Capacity :
            kindByte == (byte)SpaceCommandKind.SendOrbitalIntel ? (int)TaskedOutcome.MarkExpired :
            kindByte == (byte)SpaceCommandKind.CyberPurge ? (int)CyberWords.MaxOutcome :
            kindByte == (byte)SpaceCommandKind.SofSweep ? (int)SofOutcomeWords.MaxOutcome :
            kindByte >= (byte)SpaceCommandKind.FrontDirective ? (int)FrontWords.MaxOutcome :
            kindByte >= (byte)SpaceCommandKind.OpFund ? (int)OpsWords.MaxOutcome :
            kindByte >= (byte)SpaceCommandKind.SofRaise ? (int)SofOutcomeWords.MaxOutcome :
            kindByte >= (byte)SpaceCommandKind.CyberHop ? (int)CyberWords.MaxOutcome : (int)TaskedOutcome.MarkExpired;
        if (outcome > max) return default;
        return new SpaceReply(version, (SpaceCommandKind)kindByte, request, outcome, call, charged, detail, replay == 1, claimant);
    }

    public static void WriteState(ISpaceWriter w, SpaceStateData s)
    {
        w.WriteByte(s.Protocol);
        w.WriteByte((byte)((s.Full ? FlagFull : 0) | (s.Active ? FlagActive : 0) | (s.Feed ? FlagFeed : 0)));
        FactionIdentity.Write(w, s.Faction, s.Epoch);
        WriteVar(w, (uint)Math.Max(0, s.Generation));
        WriteFloat(w, s.Now);
        w.WriteByte((byte)s.Family);
        w.WriteByte(s.UplinksLive);
        w.WriteByte(s.UplinksTotal);
        w.WriteByte(s.LiveMarks);
        w.WriteByte((byte)s.Gate);
        WriteVar(w, (uint)Math.Max(0, s.GateDetail));
        WriteVar(w, (uint)Math.Max(0, s.NewestPost));
        if (s.NewestPost > 0)
        {
            w.WriteByte((byte)s.NewestAction);
            w.WriteByte((byte)((Math.Clamp((int)s.NewestTargets, 1, TaskedBoard.MaxMarks)) | (s.NewestWatchOfficer ? 8 : 0) | (s.NewestOwn ? 16 : 0)));
            WriteText(w, s.NewestMaker, MaxMaker);
        }
        WriteVar(w, (uint)Math.Max(0, s.RadarReadyAt));
        WriteText(w, s.Intent, MaxIntent);
        if (!s.Active || !s.Feed) return;
        int n = Math.Min(s.Contacts.Count, MaxContacts);
        w.WriteByte((byte)n);
        for (int i = 0; i < n; i++)
        {
            FeedContact c = s.Contacts[i];
            WriteVar(w, (uint)Math.Max(0, c.Id));
            WriteVar(w, c.UnitId);
            WriteCoordinate(w, c.X); WriteCoordinate(w, c.Z);
            w.WriteByte((byte)((byte)c.Class | (c.Moving ? 4 : 0) | (c.Source == BirdKind.Radar ? 8 : 0) | (c.Booked ? 16 : 0)));
            w.WriteByte(c.Percent);
            WriteExpiry1(w, c.Expires, s.Now);
        }
        WriteIds(w, s.RemovedContacts, MaxContacts);
        n = Math.Min(s.Marks.Count, MaxMarks);
        w.WriteByte((byte)n);
        for (int i = 0; i < n; i++)
        {
            FeedMark m = s.Marks[i];
            WriteVar(w, (uint)Math.Max(0, m.Id));
            WriteCoordinate(w, m.X); WriteCoordinate(w, m.Z);
            w.WriteByte((byte)((m.Moving ? 1 : 0) | (m.Source == BirdKind.Radar ? 2 : 0)));
            WriteExpiry(w, m.Expires, s.Now);
        }
        WriteIds(w, s.RemovedMarks, MaxMarks);
        n = Math.Min(s.Posts.Count, MaxPosts);
        w.WriteByte((byte)n);
        for (int i = 0; i < n; i++)
        {
            FeedPost p = s.Posts[i];
            WriteVar(w, (uint)Math.Max(0, p.CallId));
            w.WriteByte((byte)p.Action);
            w.WriteByte((byte)((p.WatchOfficer ? 1 : 0) | (p.Own ? 2 : 0) | (p.Launching ? 4 : 0) | ((int)p.Domain << 3)));
            int points = Math.Min(p.Points?.Length ?? 0, TaskedBoard.MaxMarks);
            byte radar = 0;
            for (int j = 0; j < points; j++) if (p.Points[j].Source == BirdKind.Radar) radar |= (byte)(1 << j);
            w.WriteByte(radar);
            w.WriteByte((byte)points);
            for (int j = 0; j < points; j++) { WriteCoordinate(w, p.Points[j].X); WriteCoordinate(w, p.Points[j].Z); }
            WriteVar(w, (uint)Math.Max(0, p.Price));
            WriteVar(w, (uint)Math.Max(0, p.Payoff));
            WriteExpiry(w, p.Expires, s.Now);
            WriteText(w, p.Claimant, SpaceReply.MaxClaimant);
            WriteText(w, p.Maker, MaxMaker);
        }
        WriteIds(w, s.RemovedPosts, MaxPosts);
    }

    public static SpaceStateData ReadState(SupportNet.WireReader r, byte protocol)
    {
        if (!r.TryReadByte(out byte version)) return Bad();
        if (version != protocol) return new SpaceStateData { Protocol = version };
        var s = new SpaceStateData { Protocol = version };
        if (!r.TryReadByte(out byte flags) || (flags & ~(FlagFull | FlagActive | FlagFeed)) != 0 || !FactionIdentity.Read(r, out uint faction, out ushort epoch) ||
            !ReadInt(r, out int generation) || !ReadFloat(r, out float now) || !SpaceRules.MissionTime(now) ||
            !r.TryReadByte(out byte family) || family > (byte)SpaceFamilyState.Dark ||
            !r.TryReadByte(out s.UplinksLive) || !r.TryReadByte(out s.UplinksTotal) || s.UplinksTotal > 2 || s.UplinksLive > s.UplinksTotal ||
            !r.TryReadByte(out s.LiveMarks) || s.LiveMarks > MaxMarks ||
            !r.TryReadByte(out byte gate) || gate > (byte)TaskedOutcome.MarkExpired ||
            !ReadInt(r, out int gateDetail) || !ReadInt(r, out int newest)) return Bad();
        if (newest > 0)
        {
            if (!r.TryReadByte(out byte newestAction) || !TaskedKinds.TryGet((SupportActionId)newestAction, out _) ||
                !r.TryReadByte(out byte newestBits) || (newestBits & ~31) != 0 || (newestBits & 7) < 1 || (newestBits & 7) > TaskedBoard.MaxMarks ||
                !ReadText(r, MaxMaker, out string newestMaker)) return Bad();
            s.NewestPost = newest; s.NewestAction = (SupportActionId)newestAction; s.NewestTargets = (byte)(newestBits & 7);
            s.NewestWatchOfficer = (newestBits & 8) != 0; s.NewestOwn = (newestBits & 16) != 0; s.NewestMaker = newestMaker;
        }
        if (!ReadInt(r, out int radarReady) || !ReadText(r, MaxIntent, out string intent)) return Bad();
        s.RadarReadyAt = radarReady == RadarUnavailable ? RadarUnavailable : Math.Min(radarReady, MaxDeadline); s.Intent = intent;
        s.Full = (flags & FlagFull) != 0; s.Active = (flags & FlagActive) != 0; s.Feed = (flags & FlagFeed) != 0;
        s.Faction = faction; s.Epoch = epoch; s.Generation = generation; s.Now = now; s.Family = (SpaceFamilyState)family; s.Gate = (TaskedOutcome)gate; s.GateDetail = gateDetail;
        if (!s.Active || !s.Feed) return s;

        if (!r.TryReadByte(out byte n) || n > MaxContacts || r.Remaining < n * MinContactBytes) return Bad();
        for (int i = 0; i < n; i++)
        {
            if (!ReadInt(r, out int id) || !ReadVar(r, out uint unit) || !ReadCoordinate(r, out float x) || !ReadCoordinate(r, out float z) ||
                !r.TryReadByte(out byte bits) || (bits & ~31) != 0 || (bits & 3) > (byte)ProbableClass.Friendly ||
                !r.TryReadByte(out byte percent) || percent > 100 || !ReadExpiry1(r, now, out float expires)) return Bad();
            s.Contacts.Add(new FeedContact
            {
                Id = id, UnitId = unit, X = x, Z = z, Class = (ProbableClass)(bits & 3), Moving = (bits & 4) != 0,
                Source = (bits & 8) != 0 ? BirdKind.Radar : BirdKind.Optical, Booked = (bits & 16) != 0, Percent = percent, Expires = expires
            });
        }
        if (!ReadIds(r, s.RemovedContacts, MaxContacts)) return Bad();

        if (!r.TryReadByte(out n) || n > MaxMarks || r.Remaining < n * MinMarkBytes) return Bad();
        for (int i = 0; i < n; i++)
        {
            if (!ReadInt(r, out int id) || !ReadCoordinate(r, out float x) || !ReadCoordinate(r, out float z) ||
                !r.TryReadByte(out byte bits) || (bits & ~3) != 0 || !ReadExpiry(r, now, out float expires)) return Bad();
            s.Marks.Add(new FeedMark { Id = id, X = x, Z = z, Moving = (bits & 1) != 0, Source = (bits & 2) != 0 ? BirdKind.Radar : BirdKind.Optical, Expires = expires });
        }
        if (!ReadIds(r, s.RemovedMarks, MaxMarks)) return Bad();

        if (!r.TryReadByte(out n) || n > MaxPosts || r.Remaining < n * MinPostBytes) return Bad();
        for (int i = 0; i < n; i++)
        {
            if (!ReadInt(r, out int call) || !r.TryReadByte(out byte action) || !TaskedKinds.TryGet((SupportActionId)action, out _) ||
                !r.TryReadByte(out byte bits) || (bits & ~31) != 0 || ((bits >> 3) & 3) != (int)TaskedKinds.DomainOf((SupportActionId)action) || !r.TryReadByte(out byte radar) || (radar & ~63) != 0 ||
                !r.TryReadByte(out byte pointCount) || pointCount == 0 || pointCount > TaskedBoard.MaxMarks || (radar >> pointCount) != 0 ||
                r.Remaining < pointCount * 6) return Bad();
            var points = new FeedPoint[pointCount];
            for (int j = 0; j < pointCount; j++)
            {
                if (!ReadCoordinate(r, out float px) || !ReadCoordinate(r, out float pz)) return Bad();
                points[j] = new FeedPoint { X = px, Z = pz, Source = (radar & (1 << j)) != 0 ? BirdKind.Radar : BirdKind.Optical };
            }
            if (!ReadInt(r, out int price) || !ReadInt(r, out int payoff) || !ReadExpiry(r, now, out float expires) ||
                !ReadText(r, SpaceReply.MaxClaimant, out string claimant) || !ReadText(r, MaxMaker, out string maker)) return Bad();
            s.Posts.Add(new FeedPost
            {
                CallId = call, Action = (SupportActionId)action, WatchOfficer = (bits & 1) != 0, Own = (bits & 2) != 0, Launching = (bits & 4) != 0,
                Points = points, Price = price, Payoff = payoff, Expires = expires, Claimant = claimant, Maker = maker
            });
        }
        return ReadIds(r, s.RemovedPosts, MaxPosts) ? s : Bad();
    }

    private static SpaceStateData Bad() => new SpaceStateData();

    public static bool Codable(float value) => float.IsFinite(value) && Math.Abs(value) <= CoordinateLimit;

    public static int StateSize(SpaceStateData s)
    {
        var counter = new ByteCounter();
        WriteState(counter, s);
        return counter.Bytes;
    }

    internal static void WriteVar(ISpaceWriter w, uint value)
    {
        while (value >= 0x80u) { w.WriteByte((byte)(value | 0x80u)); value >>= 7; }
        w.WriteByte((byte)value);
    }

    internal static bool ReadVar(SupportNet.WireReader r, out uint value)
    {
        value = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            if (!r.TryReadByte(out byte b)) return false;
            if (shift == 28 && (b & 0xF0) != 0) return false;
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return true;
        }
        return false;
    }

    internal static bool ReadInt(SupportNet.WireReader r, out int value)
    {
        value = 0;
        if (!ReadVar(r, out uint raw) || raw > int.MaxValue) return false;
        value = (int)raw;
        return true;
    }

    internal static void WriteFloat(ISpaceWriter w, float value)
    {
        int bits = BitConverter.SingleToInt32Bits(value);
        w.WriteByte((byte)bits); w.WriteByte((byte)(bits >> 8)); w.WriteByte((byte)(bits >> 16)); w.WriteByte((byte)(bits >> 24));
    }

    internal static bool ReadFloat(SupportNet.WireReader r, out float value)
    {
        value = 0;
        if (r.Remaining < 4 || !r.TryReadByte(out byte a) || !r.TryReadByte(out byte b) || !r.TryReadByte(out byte c) || !r.TryReadByte(out byte d)) return false;
        value = BitConverter.Int32BitsToSingle(a | (b << 8) | (c << 16) | (d << 24));
        return true;
    }

    internal static void WriteCoordinate(ISpaceWriter w, float value)
    {
        int v = float.IsFinite(value) && Math.Abs(value) <= CoordinateLimit ? (int)Math.Round(value * 10d) : InvalidCoordinate;
        w.WriteByte((byte)v); w.WriteByte((byte)(v >> 8)); w.WriteByte((byte)(v >> 16));
    }

    internal static bool ReadCoordinate(SupportNet.WireReader r, out float value)
    {
        value = 0;
        if (!r.TryReadByte(out byte a) || !r.TryReadByte(out byte b) || !r.TryReadByte(out byte c)) return false;
        int v = a | (b << 8) | (c << 16);
        if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
        if (v == InvalidCoordinate) return false;
        value = v / 10f;
        return true;
    }

    private static void WriteExpiry1(ISpaceWriter w, float expires, float now)
    {
        double left = float.IsFinite(expires) && float.IsFinite(now) ? Math.Round((expires - now) * 5d) : 0d;
        w.WriteByte((byte)Math.Clamp(left, 0d, byte.MaxValue));
    }

    private static bool ReadExpiry1(SupportNet.WireReader r, float now, out float expires)
    {
        expires = 0;
        if (!r.TryReadByte(out byte fifths)) return false;
        expires = now + fifths / 5f;
        return true;
    }

    internal static void WriteExpiry(ISpaceWriter w, float expires, float now)
    {
        double left = float.IsFinite(expires) && float.IsFinite(now) ? Math.Round((expires - now) * 10d) : 0d;
        int ds = (int)Math.Clamp(left, 0d, MaxExpiryDeciseconds);
        w.WriteByte((byte)ds); w.WriteByte((byte)(ds >> 8));
    }

    internal static bool ReadExpiry(SupportNet.WireReader r, float now, out float expires)
    {
        expires = 0;
        if (!r.TryReadByte(out byte lo) || !r.TryReadByte(out byte hi)) return false;
        expires = now + (lo | (hi << 8)) / 10f;
        return true;
    }

    private static void WriteIds(ISpaceWriter w, List<int> ids, int capacity)
    {
        int n = Math.Min(ids.Count, capacity);
        w.WriteByte((byte)n);
        for (int i = 0; i < n; i++) WriteVar(w, (uint)Math.Max(0, ids[i]));
    }

    private static bool ReadIds(SupportNet.WireReader r, List<int> into, int capacity)
    {
        if (!r.TryReadByte(out byte n) || n > capacity || r.Remaining < n) return false;
        for (int i = 0; i < n; i++)
        {
            if (!ReadInt(r, out int id)) return false;
            into.Add(id);
        }
        return true;
    }

    internal static void WriteText(ISpaceWriter w, string text, int max)
    {
        text = Clean(text, max);
        w.WriteByte((byte)text.Length);
        for (int i = 0; i < text.Length; i++) w.WriteByte((byte)text[i]);
    }

    internal static bool ReadText(SupportNet.WireReader r, int max, out string text)
    {
        text = "";
        if (!r.TryReadByte(out byte n) || n > max || r.Remaining < n) return false;
        var chars = new char[n];
        for (int i = 0; i < n; i++)
        {
            if (!r.TryReadByte(out byte b) || b < 0x20 || b > 0x7E) return false;
            chars[i] = (char)b;
        }
        text = new string(chars);
        return true;
    }

    public static string Clean(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        int n = Math.Min(text.Length, max);
        var chars = new char[n];
        for (int i = 0; i < n; i++) chars[i] = text[i] >= 0x20 && text[i] <= 0x7E ? text[i] : '?';
        return new string(chars);
    }
}
