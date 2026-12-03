using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.C2;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;

namespace BoscaliSummer.Features.Support.Presentation
{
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

        protected override void Write(IHudLine line) => line.Set(tone, text, detail, 0f);
    }
}
