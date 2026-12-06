using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal static class SpaceProbable
{
    public static ProbableClass Of(ContactClass truth, int id, int generation, ulong salt, out byte percent, bool booked = false)
    {
        uint h = Deterministic.Hash(id, generation, unchecked((int)salt), unchecked((int)(salt >> 32)));
        int roll = (int)(h % 100u);
        percent = (byte)(55 + (int)((h >> 8) % 36u));
        bool hostile = truth == ContactClass.EnemyGround || truth == ContactClass.Decoy;
        if (booked) return hostile ? ProbableClass.Hostile : truth == ContactClass.Friendly ? ProbableClass.Friendly : ProbableClass.Neutral;
        if (hostile) return roll < 62 ? ProbableClass.Hostile : roll < 86 ? ProbableClass.Unknown : ProbableClass.Neutral;
        if (truth == ContactClass.Friendly) return roll < 55 ? ProbableClass.Friendly : roll < 85 ? ProbableClass.Unknown : ProbableClass.Neutral;
        return roll < 55 ? ProbableClass.Neutral : roll < 85 ? ProbableClass.Unknown : ProbableClass.Hostile;
    }
}

internal sealed class SpaceFeedState
{
    public bool Active, Feed;
    public SpaceFamilyState Family = SpaceFamilyState.Dark;
    public byte UplinksLive, UplinksTotal, LiveMarks;
    public TaskedOutcome Gate;
    public int GateDetail;

    public int NewestPost, RadarReadyAt;
    public SupportActionId NewestAction;
    public byte NewestTargets;
    public bool NewestWatchOfficer, NewestOwn;
    public string NewestMaker = "", Intent = "";
    public readonly List<FeedContact> Contacts = new List<FeedContact>();
    public readonly List<FeedMark> Marks = new List<FeedMark>();
    public readonly List<FeedPost> Posts = new List<FeedPost>();

    public bool ScalarsEqual(SpaceFeedState o) =>
        Active == o.Active && Feed == o.Feed && Family == o.Family && UplinksLive == o.UplinksLive &&
        UplinksTotal == o.UplinksTotal && LiveMarks == o.LiveMarks && Gate == o.Gate && GateDetail == o.GateDetail &&
        NewestPost == o.NewestPost && NewestAction == o.NewestAction && NewestTargets == o.NewestTargets &&
        NewestWatchOfficer == o.NewestWatchOfficer && NewestOwn == o.NewestOwn && (NewestMaker ?? "") == (o.NewestMaker ?? "") &&
        RadarReadyAt == o.RadarReadyAt && (Intent ?? "") == (o.Intent ?? "");

    public void CopyScalars(SpaceFeedState o)
    {
        Active = o.Active; Feed = o.Feed; Family = o.Family; UplinksLive = o.UplinksLive; UplinksTotal = o.UplinksTotal;
        LiveMarks = o.LiveMarks; Gate = o.Gate; GateDetail = o.GateDetail;
        NewestPost = o.NewestPost; NewestAction = o.NewestAction; NewestTargets = o.NewestTargets; NewestWatchOfficer = o.NewestWatchOfficer;
        NewestOwn = o.NewestOwn; NewestMaker = o.NewestMaker ?? ""; RadarReadyAt = o.RadarReadyAt; Intent = o.Intent ?? "";
    }

    public void ClearRows() { Contacts.Clear(); Marks.Clear(); Posts.Clear(); }

    public SpaceFeedState Clone()
    {
        var copy = new SpaceFeedState();
        copy.CopyScalars(this);
        copy.Contacts.AddRange(Contacts); copy.Marks.AddRange(Marks); copy.Posts.AddRange(Posts);
        return copy;
    }

    public bool WithinBounds() => Contacts.Count <= SpaceWire.MaxContacts && Marks.Count <= SpaceWire.MaxMarks && Posts.Count <= SpaceWire.MaxPosts;
}

internal static class SpaceMirror
{
    public const float ExpiryTolerance = 1f;
    public static bool SameExpiry(float a, float b) => Math.Abs(a - b) < ExpiryTolerance;

    public static bool SamePoint(float a, float b) => Math.Abs(a - b) < .1f;

    public static SpaceFeedState Advance(SpaceFeedState previous, SpaceFeedState current, SpaceStateData sent)
    {
        var next = new SpaceFeedState();
        next.CopyScalars(current);
        if (!current.Active || !current.Feed) return next;
        if (sent.Full || previous == null)
        {
            next.Contacts.AddRange(current.Contacts); next.Marks.AddRange(current.Marks); next.Posts.AddRange(current.Posts);
            return next;
        }
        next.Contacts.AddRange(previous.Contacts); next.Marks.AddRange(previous.Marks); next.Posts.AddRange(previous.Posts);
        for (int i = 0; i < sent.RemovedContacts.Count; i++) { int at = IndexOf(next.Contacts, sent.RemovedContacts[i]); if (at >= 0) next.Contacts.RemoveAt(at); }
        for (int i = 0; i < sent.RemovedMarks.Count; i++) { int at = IndexOf(next.Marks, sent.RemovedMarks[i]); if (at >= 0) next.Marks.RemoveAt(at); }
        for (int i = 0; i < sent.RemovedPosts.Count; i++) { int at = IndexOf(next.Posts, sent.RemovedPosts[i]); if (at >= 0) next.Posts.RemoveAt(at); }
        for (int i = 0; i < sent.Contacts.Count; i++) { int at = IndexOf(next.Contacts, sent.Contacts[i].Id); if (at >= 0) next.Contacts[at] = sent.Contacts[i]; else next.Contacts.Add(sent.Contacts[i]); }
        for (int i = 0; i < sent.Marks.Count; i++) { int at = IndexOf(next.Marks, sent.Marks[i].Id); if (at >= 0) next.Marks[at] = sent.Marks[i]; else next.Marks.Add(sent.Marks[i]); }
        for (int i = 0; i < sent.Posts.Count; i++) { int at = IndexOf(next.Posts, sent.Posts[i].CallId); if (at >= 0) next.Posts[at] = sent.Posts[i]; else next.Posts.Add(sent.Posts[i]); }
        return next;
    }

    public static SpaceStateData Diff(SpaceFeedState previous, SpaceFeedState next, byte protocol, int generation, float now, bool full)
    {
        var d = new SpaceStateData
        {
            Protocol = protocol, Full = full || previous == null, Generation = generation, Now = now,
            Active = next.Active, Feed = next.Feed, Family = next.Family, UplinksLive = next.UplinksLive, UplinksTotal = next.UplinksTotal,
            LiveMarks = next.LiveMarks, Gate = next.Gate, GateDetail = next.GateDetail
        };
        CopyHeadline(next, d);
        if (!next.Active || !next.Feed) return d;
        SpaceFeedState basis = d.Full ? null : previous;
        for (int i = 0; i < next.Contacts.Count; i++)
        {
            FeedContact c = next.Contacts[i];
            int at = basis == null ? -1 : IndexOf(basis.Contacts, c.Id);
            if (at < 0 || !basis.Contacts[at].SameAs(c)) d.Contacts.Add(c);
        }
        for (int i = 0; basis != null && i < basis.Contacts.Count; i++)
            if (IndexOf(next.Contacts, basis.Contacts[i].Id) < 0) d.RemovedContacts.Add(basis.Contacts[i].Id);
        for (int i = 0; i < next.Marks.Count; i++)
        {
            FeedMark m = next.Marks[i];
            int at = basis == null ? -1 : IndexOf(basis.Marks, m.Id);
            if (at < 0 || !basis.Marks[at].SameAs(m)) d.Marks.Add(m);
        }
        for (int i = 0; basis != null && i < basis.Marks.Count; i++)
            if (IndexOf(next.Marks, basis.Marks[i].Id) < 0) d.RemovedMarks.Add(basis.Marks[i].Id);
        for (int i = 0; i < next.Posts.Count; i++)
        {
            FeedPost p = next.Posts[i];
            int at = basis == null ? -1 : IndexOf(basis.Posts, p.CallId);
            if (at < 0 || !basis.Posts[at].SameAs(p)) d.Posts.Add(p);
        }
        for (int i = 0; basis != null && i < basis.Posts.Count; i++)
            if (IndexOf(next.Posts, basis.Posts[i].CallId) < 0) d.RemovedPosts.Add(basis.Posts[i].CallId);
        return d;
    }

    private static void CopyHeadline(SpaceFeedState from, SpaceStateData to)
    {
        to.NewestPost = from.NewestPost; to.NewestAction = from.NewestAction; to.NewestTargets = from.NewestTargets;
        to.NewestWatchOfficer = from.NewestWatchOfficer; to.NewestOwn = from.NewestOwn; to.NewestMaker = from.NewestMaker ?? "";
        to.RadarReadyAt = from.RadarReadyAt; to.Intent = from.Intent ?? "";
    }

    public static int ShiftDeadline(int deadline, float offset)
    {
        if (deadline <= 0) return 0;
        if (deadline == SpaceWire.RadarUnavailable) return deadline;
        double shifted = (double)deadline + (float.IsFinite(offset) ? Math.Round(offset) : 0d);
        return (int)Math.Clamp(shifted, 1d, SpaceWire.MaxDeadline);
    }

    public static bool GateIsDeadline(TaskedOutcome gate) => gate == TaskedOutcome.Cooldown || gate == TaskedOutcome.Frozen;

    public static int GateDeadline(float now, float remaining) =>
        (int)Math.Ceiling(Math.Round((double)now + Math.Max(0f, remaining), 1));

    public static SpaceStateData Split(SpaceStateData d)
    {
        if (d == null || SpaceWire.StateSize(d) <= SpaceWire.StateBudget || (d.Posts.Count == 0 && d.RemovedPosts.Count == 0)) return d;
        var follow = new SpaceStateData
        {
            Protocol = d.Protocol, Faction = d.Faction, Epoch = d.Epoch, Full = false, Active = d.Active, Feed = d.Feed, Generation = d.Generation, Now = d.Now,
            Family = d.Family, UplinksLive = d.UplinksLive, UplinksTotal = d.UplinksTotal, LiveMarks = d.LiveMarks, Gate = d.Gate, GateDetail = d.GateDetail,
            NewestPost = d.NewestPost, NewestAction = d.NewestAction, NewestTargets = d.NewestTargets, NewestWatchOfficer = d.NewestWatchOfficer,
            NewestOwn = d.NewestOwn, NewestMaker = d.NewestMaker, RadarReadyAt = d.RadarReadyAt, Intent = d.Intent
        };
        follow.Posts.AddRange(d.Posts); follow.RemovedPosts.AddRange(d.RemovedPosts);
        d.Posts.Clear(); d.RemovedPosts.Clear();
        d.Follow = follow;
        return d;
    }

    public static bool Quiet(SpaceFeedState previous, SpaceFeedState next, SpaceStateData delta) =>
        previous != null && previous.ScalarsEqual(next) && !delta.HasRows;

    internal static int IndexOf(List<FeedContact> list, int id) { for (int i = 0; i < list.Count; i++) if (list[i].Id == id) return i; return -1; }
    internal static int IndexOf(List<FeedMark> list, int id) { for (int i = 0; i < list.Count; i++) if (list[i].Id == id) return i; return -1; }
    internal static int IndexOf(List<FeedPost> list, int id) { for (int i = 0; i < list.Count; i++) if (list[i].CallId == id) return i; return -1; }
}

internal sealed class SpaceFeedMirror
{
    private bool hasFull;
    public SpaceFeedState State { get; private set; } = new SpaceFeedState();
    public int Generation { get; private set; }

    public int Floor { get; private set; }

    public ushort Epoch { get; private set; }

    public bool NeedsFull { get; private set; }

    public bool Known => hasFull;

    public void Reset()
    {
        State = new SpaceFeedState(); Generation = 0; hasFull = false; NeedsFull = false;
    }

    public void ResetLink()
    {
        Reset(); Floor = 0; Epoch = 0;
    }

    public bool Apply(SpaceStateData d, byte protocol, float clientNow, uint faction)
    {
        if (d == null || d.Protocol != protocol || d.Generation <= 0 || !SpaceRules.MissionTime(clientNow)) return false;
        if (!LinkIdentity.Admits(d.Faction, d.Epoch, faction, Epoch)) { if (d.Full && !hasFull) NeedsFull = true; return false; }
        if (d.Full)
        {
            if (d.Generation <= Floor) return false;
            var fresh = new SpaceFeedState();
            if (!Merge(fresh, d, clientNow, true)) return false;
            State = fresh; Generation = d.Generation; Floor = d.Generation; Epoch = d.Epoch; hasFull = true; NeedsFull = false;
            return true;
        }
        if (!hasFull)
        {
            if (d.Generation >= Floor) NeedsFull = true;
            return false;
        }
        if (d.Generation != Generation) { if (d.Generation > Floor) NeedsFull = true; return false; }
        SpaceFeedState merged = State.Clone();
        if (!Merge(merged, d, clientNow, false)) { NeedsFull = true; return false; }
        State = merged; Epoch = d.Epoch;
        return true;
    }

    private static bool Merge(SpaceFeedState into, SpaceStateData d, float clientNow, bool full)
    {
        into.Active = d.Active; into.Feed = d.Feed; into.Family = d.Family; into.UplinksLive = d.UplinksLive;
        into.UplinksTotal = d.UplinksTotal; into.LiveMarks = d.LiveMarks; into.Gate = d.Gate;
        float offset = clientNow - d.Now;

        into.GateDetail = SpaceMirror.GateIsDeadline(d.Gate) ? SpaceMirror.ShiftDeadline(d.GateDetail, offset) : d.GateDetail;
        into.NewestPost = d.NewestPost; into.NewestAction = d.NewestAction; into.NewestTargets = d.NewestTargets;
        into.NewestWatchOfficer = d.NewestWatchOfficer; into.NewestOwn = d.NewestOwn; into.NewestMaker = d.NewestMaker ?? ""; into.Intent = d.Intent ?? "";
        into.RadarReadyAt = SpaceMirror.ShiftDeadline(d.RadarReadyAt, offset);
        if (!d.Active || !d.Feed) { into.ClearRows(); return true; }
        if (full) into.ClearRows();
        for (int i = 0; i < d.RemovedContacts.Count; i++) { int at = SpaceMirror.IndexOf(into.Contacts, d.RemovedContacts[i]); if (at >= 0) into.Contacts.RemoveAt(at); }
        for (int i = 0; i < d.RemovedMarks.Count; i++) { int at = SpaceMirror.IndexOf(into.Marks, d.RemovedMarks[i]); if (at >= 0) into.Marks.RemoveAt(at); }
        for (int i = 0; i < d.RemovedPosts.Count; i++) { int at = SpaceMirror.IndexOf(into.Posts, d.RemovedPosts[i]); if (at >= 0) into.Posts.RemoveAt(at); }
        for (int i = 0; i < d.Contacts.Count; i++)
        {
            FeedContact c = d.Contacts[i]; c.Expires += offset;
            int at = SpaceMirror.IndexOf(into.Contacts, c.Id);
            if (at >= 0) into.Contacts[at] = c; else into.Contacts.Add(c);
        }
        for (int i = 0; i < d.Marks.Count; i++)
        {
            FeedMark m = d.Marks[i]; m.Expires += offset;
            int at = SpaceMirror.IndexOf(into.Marks, m.Id);
            if (at >= 0) into.Marks[at] = m; else into.Marks.Add(m);
        }
        for (int i = 0; i < d.Posts.Count; i++)
        {
            FeedPost p = d.Posts[i]; p.Expires += offset;
            int at = SpaceMirror.IndexOf(into.Posts, p.CallId);
            if (at >= 0) into.Posts[at] = p; else into.Posts.Add(p);
        }
        return into.WithinBounds();
    }
}

internal sealed class SpaceSubscriptions
{
    public const int MaxSubscribers = SpaceContacts.MaxPlayers;
    public const float FeedLeaseSeconds = 20f, PollSeconds = .5f;

    private sealed class Sub
    {
        public int Faction, Generation;
        public ushort Epoch;
        public bool Feed, NeedFull = true, Seen;
        public float FeedUntil, NextAt;
        public SpaceFeedState Last;
    }

    private readonly Dictionary<ulong, Sub> subs = new Dictionary<ulong, Sub>();
    private readonly List<ulong> removed = new List<ulong>();
    private readonly byte protocol;
    private int generation;

    public SpaceSubscriptions(byte protocol) { this.protocol = protocol; }

    public ushort Epoch { get; set; } = 1;

    public bool Ensure(ulong player)
    {
        if (player == 0 || subs.ContainsKey(player) || subs.Count >= MaxSubscribers) return false;
        subs[player] = new Sub();
        return true;
    }

    public bool IsFeeding(ulong player, float wall) =>
        subs.TryGetValue(player, out Sub s) && s.Feed && SpaceRules.MissionTime(wall) && wall < s.FeedUntil;

    public bool OpenFeed(ulong player, float wall)
    {
        if (player == 0 || !SpaceRules.MissionTime(wall)) return false;
        if (!subs.TryGetValue(player, out Sub s))
        {
            if (subs.Count >= MaxSubscribers) return false;
            subs[player] = s = new Sub();
        }
        s.Feed = true; s.NeedFull = true; s.FeedUntil = wall + FeedLeaseSeconds;
        return true;
    }

    public void Touch(ulong player, float wall)
    {
        if (!subs.TryGetValue(player, out Sub s) || !SpaceRules.MissionTime(wall)) return;
        if (s.Feed && wall < s.FeedUntil) s.FeedUntil = wall + FeedLeaseSeconds;
        else s.NeedFull = true;
    }

    public void CloseFeed(ulong player)
    {
        if (subs.TryGetValue(player, out Sub s) && s.Feed) { s.Feed = false; s.NeedFull = true; }
    }

    public void Resync(ulong player)
    {
        if (subs.TryGetValue(player, out Sub s)) { s.NeedFull = true; s.NextAt = 0f; }
    }

    public void Clear() { subs.Clear(); removed.Clear(); }

    public void BeginRound() { foreach (var pair in subs) pair.Value.Seen = false; }

    public void EndRound()
    {
        removed.Clear();
        foreach (var pair in subs) if (!pair.Value.Seen) removed.Add(pair.Key);
        for (int i = 0; i < removed.Count; i++) subs.Remove(removed[i]);
        removed.Clear();
    }

    public void Keep(ulong player) { if (subs.TryGetValue(player, out Sub s)) s.Seen = true; }

    public bool Due(ulong player, float wall) =>
        !subs.TryGetValue(player, out Sub s) || s.NeedFull || !SpaceRules.MissionTime(wall) || wall >= s.NextAt ||
        (s.Feed && wall >= s.FeedUntil);

    public SpaceStateData Next(ulong player, int faction, SpaceFeedState current, float now, float wall = float.NaN)
    {
        if (float.IsNaN(wall)) wall = now;
        if (player == 0 || faction == 0 || current == null || !SpaceRules.MissionTime(now) || !SpaceRules.MissionTime(wall)) return null;
        if (!subs.TryGetValue(player, out Sub s))
        {
            if (subs.Count >= MaxSubscribers) return null;
            subs[player] = s = new Sub();
        }
        s.Seen = true;
        if (s.Feed && wall >= s.FeedUntil) { s.Feed = false; s.NeedFull = true; }
        if (s.Faction != faction || s.Epoch != Epoch) { s.Faction = faction; s.Epoch = Epoch; s.NeedFull = true; s.Last = null; }
        if (!s.NeedFull && wall < s.NextAt) return null;
        if (current.Feed && !s.Feed)
        {
            current = current.Clone(); current.Feed = false; current.ClearRows();
        }
        s.NextAt = wall + PollSeconds;
        if (s.NeedFull || s.Last == null)
        {
            if (generation == int.MaxValue) return null;
            SpaceStateData full = SpaceMirror.Diff(null, current, protocol, s.Generation = ++generation, now, true);
            full.Faction = unchecked((uint)faction); full.Epoch = Epoch;
            s.Last = SpaceMirror.Advance(null, current, full); s.NeedFull = false;
            return SpaceMirror.Split(full);
        }
        SpaceStateData delta = SpaceMirror.Diff(s.Last, current, protocol, s.Generation, now, false);
        if (SpaceMirror.Quiet(s.Last, current, delta)) return null;
        delta.Faction = unchecked((uint)faction); delta.Epoch = Epoch;
        s.Last = SpaceMirror.Advance(s.Last, current, delta);
        return SpaceMirror.Split(delta);
    }
}

internal enum SpaceNoticeKind : byte { None, Tasked, Intent }

internal readonly struct SpaceNotice
{
    public readonly SpaceNoticeKind Kind;
    public readonly string Text;
    public SpaceNotice(SpaceNoticeKind kind, string text) { Kind = kind; Text = text ?? ""; }
    public static readonly SpaceNotice None = new SpaceNotice(SpaceNoticeKind.None, "");
}

internal static class SpaceNoticeWords
{
    public static string Tasked(SupportActionId action, int targets, bool watchOfficer, string maker)
    {
        string label = TaskedKinds.Label(action);
        int n = Math.Max(1, targets);
        string source = watchOfficer ? "OVERLORD" : string.IsNullOrEmpty(maker) ? "OPERATOR" : "OPERATOR " + maker;
        return "TASKED: " + label + " · " + n + (n == 1 ? " TARGET" : " TARGETS") + " · " + source;
    }

    public static string Coalesced(int calls) => "TASKED: " + Math.Max(2, calls) + " NEW CALLS";
}

internal static class IntentWords
{
    public const string Unknown = "ENEMY INTENT: UNKNOWN";
    private const string Lead = "ENEMY INTENT: FOCUSING ";

    public static string ForEnemy(int enemyHumans, string objectiveLabel) => enemyHumans > 0 ? Unknown : Line(objectiveLabel);

    public static string Line(string objectiveLabel)
    {
        if (string.IsNullOrWhiteSpace(objectiveLabel)) return Unknown;
        string clean = SpaceWire.Clean(objectiveLabel.Trim(), SpaceWire.MaxIntent - Lead.Length).ToUpperInvariant().Trim();
        return clean.Length == 0 ? Unknown : Lead + clean;
    }

    public static bool IsKnown(string line) => !string.IsNullOrEmpty(line) && line != Unknown;
}

internal sealed class SpaceNoticeTracker
{
    public const float PostGapSeconds = 20f, IntentGapSeconds = 120f, ToastSeconds = 4f;
    private const int MaxPending = 9;

    private bool primed;
    private int lastSeen, pending;
    private float lastPostAt = float.NegativeInfinity, lastIntentAt = float.NegativeInfinity;
    private string lastIntent = "";
    private SupportActionId pendingAction;
    private int pendingTargets;
    private bool pendingWatchOfficer;
    private string pendingMaker = "";

    public void Reset()
    {
        primed = false; lastSeen = 0; pending = 0;
        lastPostAt = lastIntentAt = float.NegativeInfinity;
        lastIntent = ""; pendingMaker = "";
    }

    public SpaceNotice Observe(bool known, SpaceFeedState s, float now, bool quiet)
    {
        if (!known || s == null || !s.Active || !SpaceRules.MissionTime(now)) { Reset(); return SpaceNotice.None; }
        if (!primed)
        {
            primed = true;
            lastSeen = s.NewestPost;
            lastIntent = s.Intent ?? "";
            return SpaceNotice.None;
        }

        if (s.NewestPost > lastSeen)
        {
            int fresh = Math.Min(MaxPending, s.NewestPost - lastSeen);
            lastSeen = s.NewestPost;

            if (!s.NewestOwn && !quiet)
            {
                pending = Math.Min(MaxPending, pending + fresh);
                pendingAction = s.NewestAction; pendingTargets = s.NewestTargets;
                pendingWatchOfficer = s.NewestWatchOfficer; pendingMaker = s.NewestMaker ?? "";
            }
        }
        if (quiet) pending = 0;
        if (pending > 0 && now - lastPostAt >= PostGapSeconds)
        {
            string text = pending == 1 ? SpaceNoticeWords.Tasked(pendingAction, pendingTargets, pendingWatchOfficer, pendingMaker)
                : SpaceNoticeWords.Coalesced(pending);
            pending = 0;
            lastPostAt = now;
            return new SpaceNotice(SpaceNoticeKind.Tasked, text);
        }

        string intent = s.Intent ?? "";
        if (intent != lastIntent && IntentWords.IsKnown(intent))
        {
            if (quiet) lastIntent = intent;
            else if (now - lastIntentAt >= IntentGapSeconds)
            {
                lastIntent = intent;
                lastIntentAt = now;
                return new SpaceNotice(SpaceNoticeKind.Intent, intent);
            }
        }
        return SpaceNotice.None;
    }
}
