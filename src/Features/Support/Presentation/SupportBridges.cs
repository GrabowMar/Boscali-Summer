using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.C2;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

internal sealed class OpsPerkFan
{
    private readonly SupportManager manager;
    private readonly CallsController calls;
    private readonly List<CallTile> ready = new List<CallTile>(SupportFrontState.Perks.MaxPerks + 1);
    private readonly List<string> fronts = new List<string>(SupportFrontState.Perks.MaxPerks + 1);
    private readonly List<int> cooldowns = new List<int>(SupportFrontState.Perks.MaxPerks + 1);
    private readonly List<float> totals = new List<float>(SupportFrontState.Perks.MaxPerks + 1);
    private int frame = -1;

    public OpsPerkFan(SupportManager manager, CallsController calls) { this.manager = manager; this.calls = calls; }

    private List<CallTile> Ready()
    {
        if (frame == Time.frameCount) return ready;
        frame = Time.frameCount;
        ready.Clear(); fronts.Clear(); cooldowns.Clear(); totals.Clear();
        if (manager == null || calls == null) return ready;
        foreach (CallRow row in CallSheet.Rows)
        {
            float cooldown = manager.LocalCooldownRemaining(row.Id);
            CallTile t = CallsView.Tile(row, manager.Quote(row.Id), manager.LockReason(row.Id), manager.LocalAllocation,
                cooldown, calls.Armed == row.Id, false, !manager.Online);
            if (t.State != CallState.Ready && t.State != CallState.Armed && t.State != CallState.Cooldown) continue;
            ready.Add(t); fronts.Add(row.FrontWord); cooldowns.Add(t.State == CallState.Cooldown ? (int)Math.Ceiling(cooldown) : 0);
            totals.Add(PerkPower.Cooldown(CallSheet.Cooldown(row.Tier), manager.FrontMirror.Power(row.Front)));
        }
        while (ready.Count > SupportFrontState.Perks.MaxPerks)
        {
            int drop = cooldowns.FindLastIndex(c => c > 0);
            if (drop < 0) drop = ready.Count - 1;
            ready.RemoveAt(drop); fronts.RemoveAt(drop); cooldowns.RemoveAt(drop); totals.RemoveAt(drop);
        }
        return ready;
    }

    public int PerkCount => Ready().Count;
    public string PerkLabel(int index) => index >= 0 && index < Ready().Count ? Ready()[index].Label : "";
    public bool PerkArmed(int index) => index >= 0 && index < Ready().Count && Ready()[index].State == CallState.Armed;

    public string PerkNote(int index)
    {
        if (index < 0 || index >= Ready().Count) return "";
        CallTile t = Ready()[index];
        return t.State == CallState.Armed ? "ARMED · PRESS AGAIN" : t.GradeWord + " · " + t.CostText;
    }

    public string PerkFront(int index) => index >= 0 && index < Ready().Count ? fronts[index] : "";
    public int PerkCooldown(int index) => index >= 0 && index < Ready().Count ? cooldowns[index] : 0;
    public float PerkTotal(int index) => index >= 0 && index < Ready().Count ? totals[index] : 0f;

    public void PerkPress(int index)
    {
        if (index >= 0 && index < Ready().Count) calls.Press(Ready()[index].Id);
    }
}

internal sealed class SupportJobs
{
    private const float LeaseSeconds = 2f;
    private readonly SupportManager manager;
    private readonly CallsController calls;
    private readonly SpaceFeedController feed;

    internal SupportJobs(SupportManager supportManager, CallsController callsController, SpaceFeedController feedController)
    {
        manager = supportManager; calls = callsController; feed = feedController;
    }

    public JobBoardState.Source ToSource() => new JobBoardState.Source("support", CopyJobs, Act, Release);

    public void CopyJobs(List<JobRow> into)
    {
        if (manager == null || calls == null) return;
        if (feed != null) feed.WatchUntil = Time.unscaledTime + LeaseSeconds;
        if (!manager.SpaceMirror.Known) return;
        IReadOnlyList<FeedPost> posts = manager.SpaceMirror.State.Posts;
        float now = SupportManager.MissionNow();
        for (int i = 0; i < posts.Count; i++)
        {
            FeedPost post = posts[i];
            PostStatus status = SpaceFeedRules.PostStatusOf(post, now);
            if (status == PostStatus.Stale) continue;
            bool intel = post.Action == SupportActionId.OrbitalIntel;
            bool armed = post.CallId != 0 && calls.TaskedArmedId == post.CallId, launching = status == PostStatus.Launching;
            int targets = post.Points != null ? Mathf.Max(1, post.Points.Length) : 1;
            bool site = post.Points != null && post.Points.Length > 0;
            string origin = post.Own ? "YOU" : post.WatchOfficer ? "OVERLORD" : string.IsNullOrEmpty(post.Maker) ? "OPERATOR" : "OPERATOR " + post.Maker;
            into.Add(new JobRow
            {
                Kind = JobKind.StrikePackage, Id = post.CallId, Title = TaskedKinds.Label(post.Action),
                Detail = TaskedKinds.Slab(post.Domain) + " · " + targets + " TGT" + (site ? " · " + OpsKit.Grid(post.Points[0].X, post.Points[0].Z) : "") + " · FROM " + origin,
                State = (intel ? "CONFIRMED FIX" : launching ? (string.IsNullOrEmpty(post.Claimant) ? "ANOTHER PILOT" : post.Claimant) + " LAUNCHING"
                    : armed ? calls.TaskedClaimPending ? "CLAIM SENT" : "ARMED" : "OPEN") + " · " + FrontRules.Clock(Mathf.Max(0f, post.Expires - now)) + " LEFT",
                Act = intel || launching ? "" : armed ? "FIRE" : "ACCEPT", ActLive = !intel && !launching && !calls.TaskedClaimPending,
                Mine = armed, Pay = -post.Price, Currency = intel ? "" : "ALLOCATION",
                HasSite = site, X = site ? post.Points[0].X : 0f, Z = site ? post.Points[0].Z : 0f,
            });
        }
    }

    public void Act(int id)
    {
        if (calls == null) return;
        foreach (FeedPost post in manager.SpaceMirror.State.Posts)
            if (post.CallId == id && post.Action == SupportActionId.OrbitalIntel) return;
        if (calls.TaskedArmedId == id) calls.FireTasked(id);
        else calls.ArmTasked(id);
    }

    public void Release(int id)
    {
        if (calls != null && calls.TaskedArmedId == id) calls.Disarm();
    }
}

internal sealed class SupportHudLine : HudLineWidget
{
    private const string WidgetOwner = "support-net";

    private CallsController calls;
    private SupportManager manager;
    private readonly SpaceNoticeTracker notices = new SpaceNoticeTracker();
    private readonly CyberNoticeTracker cyberNotices = new CyberNoticeTracker();
    private readonly SofNoticeTracker sofNotices = new SofNoticeTracker();
    private readonly OpsNoticeTracker opsNotices = new OpsNoticeTracker();
    private readonly FrontNoticeTracker frontNotices = new FrontNoticeTracker();

    internal int FrontNoticeCount { get; private set; }
    internal string LastFrontNotice { get; private set; } = "";
    private string text, detail, noticeText;
    private float noticeUntil;
    private HudTone tone;
    private C2HudKind noticeKind;

    protected override string Owner => WidgetOwner;
    protected override string ChannelKey => "support";

    internal void Configure(SupportManager manager, CallsController calls)
    {
        this.manager = manager;
        this.calls = calls;
    }

    protected override bool WantsLine()
    {
        if (calls == null || manager == null) return false;
        PollNotices();
        if (calls.Armed.HasValue)
        {
            SupportActionId id = calls.Armed.Value;
            text = "CALL ARMED · " + (CallSheet.TryGet(id, out CallRow row) ? row.Label : id.ToString());
            detail = manager.Quote(id).Cost + " ALLOC · " + Aim.Label(calls.AimNow);
            tone = HudTone.Caution;
            return true;
        }
        if (calls.Pending) { text = "CALL PENDING"; detail = ""; tone = HudTone.Info; return true; }
        if (!string.IsNullOrEmpty(calls.LastWords) && calls.LastWords.StartsWith("NEGATIVE")
            && SupportManager.MissionNow() - calls.LastWordsAt < 4f)
        {
            text = calls.LastWords; detail = ""; tone = HudTone.Warning; return true;
        }
        if (noticeText != null && SupportManager.MissionNow() < noticeUntil)
        {
            text = noticeText; detail = C2Words.HudStrip(noticeKind);
            C2Tone strip = C2Words.HudStripTone(noticeKind);
            tone = strip == C2Tone.Danger ? HudTone.Warning : strip == C2Tone.Warn ? HudTone.Caution : HudTone.Info;
            return true;
        }
        if (GameManager.GetLocalAircraft(out Aircraft ac) && ac != null && AsatAirStore.AircraftCarriesAsat(ac) &&
            manager.OpsMirror != null && manager.OpsMirror.Known && manager.OpsMirror.State.Active)
        {
            GlobalPosition gp = ac.GlobalPosition();
            float pitchDeg = Mathf.Asin(Mathf.Clamp(ac.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            Vector2 span = TheaterFrame.Resolve();
            AsatAirCue cue = AsatAirEnvelope.Evaluate(gp.y, Mathf.Abs(ac.speed), pitchDeg, gp.x, gp.z,
                manager.OpsMirror.State, SupportManager.MissionNow(), span.x, span.y);
            text = cue.FormatHudLine();
            detail = cue.InEnvelope ? "FIRE BORESIGHT · ZOOM CLIMB" : "CLIMB >8.5KM · >M1.0 · 20-75DEG";
            tone = cue.InEnvelope ? HudTone.Info : HudTone.Caution;
            return true;
        }
        return false;
    }

    private void PollNotices()
    {
        SpaceFeedMirror mirror = manager.SpaceMirror;
        bool quiet = manager.Settings != null && manager.Settings.QuietNotices.Value;
        float now = SupportManager.MissionNow();

        if (noticeText != null && noticeUntil - now > SpaceNoticeTracker.ToastSeconds + 0.5f) noticeText = null;
        CyberNoticeKind cyber = cyberNotices.Observe(manager.CyberMirror.Known, manager.CyberMirror.State, now, quiet);
        if (cyber != CyberNoticeKind.None)
        {
            noticeText = cyber == CyberNoticeKind.Traced ? "INTRUSION TRACED · EW TRUCK REVEALED" : "NODE HELD · HOLD EFFECT RUNNING";
            noticeKind = cyber == CyberNoticeKind.Traced ? C2HudKind.CyberTraced : C2HudKind.CyberHeld;
            noticeUntil = now + SpaceNoticeTracker.ToastSeconds;
            AvUiSound.Play(cyber == CyberNoticeKind.Traced ? AvUiCue.Caution : AvUiCue.Confirm);
        }
        SofNoticeKind sofKind = sofNotices.Observe(manager.SofMirror.Known, manager.SofMirror.State, now, quiet);
        if (sofKind != SofNoticeKind.None)
        {
            noticeText = sofKind == SofNoticeKind.Pinned ? "TEAM PINNED · NEEDS COVER" : sofKind == SofNoticeKind.Lost ? "TEAM LOST" : "MISSION COMPLETE";
            noticeKind = sofKind == SofNoticeKind.Pinned ? C2HudKind.SofPinned : sofKind == SofNoticeKind.Lost ? C2HudKind.SofLost : C2HudKind.SofDone;
            noticeUntil = now + SpaceNoticeTracker.ToastSeconds;
            AvUiSound.Play(sofKind == SofNoticeKind.Success ? AvUiCue.Confirm : AvUiCue.Caution);
        }
        OpsNotice opsNotice = opsNotices.Observe(manager.OpsMirror.Known, manager.OpsMirror.State, now, quiet);
        if (opsNotice.Kind != OpsNoticeKind.None)
        {
            noticeText = opsNotice.Text;
            noticeKind = opsNotice.Kind == OpsNoticeKind.Execute ? C2HudKind.OpsExecute : opsNotice.Kind == OpsNoticeKind.Broken ? C2HudKind.OpsBroken :
                opsNotice.Kind == OpsNoticeKind.Done ? C2HudKind.OpsDone : C2HudKind.OpsPing;
            noticeUntil = now + SpaceNoticeTracker.ToastSeconds;
            AvUiSound.Play(opsNotice.Kind == OpsNoticeKind.Done ? AvUiCue.Confirm : AvUiCue.Caution);
        }

        FrontNotice front = frontNotices.Observe(manager.FrontMirror.Known, manager.FrontMirror.State, now, quiet);
        if (front.Kind != FrontNoticeKind.None)
        {
            noticeText = front.Text;
            FrontNoticeCount++; LastFrontNotice = front.Text;
            noticeKind = front.Kind == FrontNoticeKind.Lost ? C2HudKind.FrontLost : front.Kind == FrontNoticeKind.Failed ? C2HudKind.FrontFailed : C2HudKind.FrontUp;
            noticeUntil = now + SpaceNoticeTracker.ToastSeconds;
            AvUiSound.Play(front.Kind == FrontNoticeKind.Up ? AvUiCue.Confirm : AvUiCue.Caution);
        }
        SpaceNotice notice = notices.Observe(mirror.Known, mirror.State, now, quiet);
        if (notice.Kind == SpaceNoticeKind.None) return;
        noticeText = notice.Text;
        noticeKind = notice.Kind == SpaceNoticeKind.Tasked ? C2HudKind.Tasked : C2HudKind.Intent;
        noticeUntil = now + SpaceNoticeTracker.ToastSeconds;
        AvUiSound.Play(notice.Kind == SpaceNoticeKind.Tasked ? AvUiCue.Confirm : AvUiCue.Navigate);
    }

    protected override void Write(HudLineHandle line) => line.Set(tone, text, detail, 0f);
}
