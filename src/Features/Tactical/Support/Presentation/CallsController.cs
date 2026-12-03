using System.Collections.Generic;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Support.Configuration;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;

namespace BoscaliSummer.Features.Support.Presentation
{
    internal sealed class CallsController : MonoBehaviour, ISceneService
    {
        private static readonly SupportActionId[] Defaults =
            { SupportActionId.Recon, SupportActionId.Prsm, SupportActionId.JtacMark, SupportActionId.Cruise };

        private readonly ArmState arm = new ArmState();
        private readonly CallRequestTracker request = new CallRequestTracker();
        private readonly TaskedIntent tasked = new TaskedIntent();
        private const float ClaimTimeoutSeconds = 30f;
        private int callGeneration = 1;
        private int claimRequest, claimPost;
        private float claimStartedAt;
        private bool steering;
        private bool cruiseClearAwaited;
        private SupportActionId? pendingAction;
        private SupportManager manager;
        private SupportSettings settings;
        private GlobalPosition? mapAim;
        private bool armHasPick;
        public float LastWordsAt { get; private set; }

        public SupportActionId?[] Favourites { get; } = new SupportActionId?[4];
        public SupportActionId? Armed => arm.Armed;
        public AimSource AimNow { get; private set; }
        public string LastWords { get; private set; } = "";
        public bool Pending => request.Pending;

        public SupportActionId? PendingAction => request.Pending ? pendingAction : null;

        public int TaskedArmedId => tasked.PostId;

        public bool TaskedClaimPending => claimRequest != 0;

        public bool SteeringCruise => steering;

        internal event System.Action<string> Spoke;

        public bool TryAimPoint(out GlobalPosition point)
        {
            if (TryPod(out point)) return true;
            if (mapAim.HasValue) { point = mapAim.Value; return true; }
            if (TryTeamAim(out point)) return true;
            point = default;
            return false;
        }

        private bool TryTeamAim(out GlobalPosition point)
        {
            point = default;
            if (manager == null || !manager.SofMirror.TryLase(out _, out float x, out float z)) return false;
            point = new GlobalPosition(x, 0f, z);
            return true;
        }

        public void Configure(SupportManager manager, SupportSettings settings)
        {
            this.manager = manager;
            this.settings = settings;
            for (int i = 0; i < Favourites.Length; i++) Favourites[i] = Defaults[i];
            if (manager != null) { manager.SpaceReplied += OnSpaceReply; manager.CruiseReplied += OnCruiseReply; }
        }

        private void OnDestroy()
        {
            if (manager != null) { manager.SpaceReplied -= OnSpaceReply; manager.CruiseReplied -= OnCruiseReply; }
        }

        public void ResetForScene()
        {
            arm.Clear();
            request.Clear();
            ClearTasked();
            claimRequest = claimPost = 0;
            steering = false;
            mapAim = null;
            armHasPick = false;
            cruiseClearAwaited = false;
            pendingAction = null;
            LastWords = "";
            LastWordsAt = -100f;
        }

        private bool Check(SupportActionId id)
        {
            bool unlase = id == SupportActionId.JtacUnlase;
            bool free = SupportManager.IsFreeCall(id);
            if (request.Pending || manager.RequestPending) { Say(CallWords.Refusal(CallRefusal.Busy), AvUiCue.Caution); return false; }
            string locked = unlase ? "" : manager.LockReason(id);
            if (locked.Length > 0) { Say(CallWords.Refusal(CallRefusal.Locked, unlock: locked), AvUiCue.Caution); return false; }
            if (!free && manager.LocalCooldownRemaining(id) > 0.5f)
            {
                Say(CallWords.Refusal(CallRefusal.Cooldown, seconds: Mathf.CeilToInt(manager.LocalCooldownRemaining(id))), AvUiCue.Caution);
                return false;
            }
            int cost = free ? 0 : manager.Quote(id).Cost;
            if (!free && !manager.BypassRequirements && manager.LocalAllocation + 0.001f < cost) { Say(CallWords.Refusal(CallRefusal.LowCredit, need: cost), AvUiCue.Caution); return false; }
            return true;
        }

        public void Press(SupportActionId id)
        {
            if (manager == null) return;
            float now = SupportManager.MissionNow();
            if (!Check(id)) return;

            ArmStep step = arm.Press(id, now);
            if (step == ArmStep.Bounce) return;
            if (step == ArmStep.Armed)
            {
                if (armHasPick || steering) manager.Disarm();
                steering = false;
                tasked.Clear();
                mapAim = null;
                bool mapOk = manager.ArmLocalPick(Label(id), point =>
                {
                    mapAim = point;
                    armHasPick = false;
                    if (arm.Armed != id) return;
                    if (Check(id)) Fire(id, point, SupportManager.MissionNow());
                    else arm.Clear();
                });
                armHasPick = mapOk;
                Say("ARMED · " + Label(id) + (mapOk ? " · FIRE, OR RIGHT-CLICK THE MAP" : " · FIRE TO SEND (MAP BUSY)"), AvUiCue.Engage);
                return;
            }
            if (TryPod(out GlobalPosition pod)) { Fire(id, pod, now); return; }
            if (mapAim.HasValue) { Fire(id, mapAim.Value, now); return; }
            if (TryTeamAim(out GlobalPosition team)) { Fire(id, team, now); return; }

            if (!CallSheet.NeedsAim(id) && GameManager.GetLocalAircraft(out Aircraft self) && self != null) { Fire(id, self.GlobalPosition(), now); return; }
            Say(CallWords.Refusal(CallRefusal.NoAim), AvUiCue.Caution);
        }

        public void Arm(SupportActionId id)
        {
            if (arm.Armed != id) Press(id);
        }

        public void FireArmed(SupportActionId id)
        {
            if (arm.Armed != id) { Say("NEGATIVE: " + Label(id) + " NOT ARMED — ARM IT FIRST", AvUiCue.Caution); return; }
            Press(id);
        }

        public void FireDirect(SupportActionId id, GlobalPosition target)
        {
            if (manager == null) return;
            float now = SupportManager.MissionNow();
            if (request.Pending || manager.RequestPending) { Say(CallWords.Refusal(CallRefusal.Busy), AvUiCue.Caution); return; }
            string locked = manager.LockReason(id);
            if (!string.IsNullOrEmpty(locked)) { Say(locked, AvUiCue.Caution); return; }
            bool free = SupportManager.IsFreeCall(id);
            int cost = free ? 0 : manager.Quote(id).Cost;
            if (!free)
            {
                CallQuote quote = manager.Quote(id);
                if (!string.IsNullOrEmpty(quote.Reason)) { Say(quote.Reason, AvUiCue.Caution); return; }
                cost = quote.Cost;
            }
            if (!free && cost > 0 && !manager.BypassRequirements && manager.LocalAllocation + 0.001f < cost)
            {
                Say(CallWords.Refusal(CallRefusal.LowCredit, need: cost), AvUiCue.Caution);
                return;
            }
            Fire(id, target, now);
        }

        public void Disarm()
        {
            arm.Clear();
            ClearTasked();
            steering = false;
            armHasPick = false;
            mapAim = null;
            if (manager != null) manager.Disarm();
            Say("DISARMED", AvUiCue.Release);
        }

        private void ClearTasked()
        {
            tasked.Clear();
            callGeneration++;
        }

        private bool TryFindPost(int postId, out FeedPost post)
        {
            var posts = manager.SpaceMirror.State.Posts;
            for (int i = 0; i < posts.Count; i++)
                if (posts[i].CallId == postId) { post = posts[i]; return true; }
            post = default;
            return false;
        }

        private bool CheckTasked(in FeedPost post, float now)
        {
            if (request.Pending || manager.RequestPending || claimRequest != 0) { Say(CallWords.Refusal(CallRefusal.Busy), AvUiCue.Caution); return false; }
            SpaceFeedState state = manager.SpaceMirror.State;
            if (!manager.SpaceMirror.Known || !state.Active) { Say(CallWords.Refusal(CallRefusal.Offline), AvUiCue.Caution); return false; }
            switch (SpaceFeedRules.PostStatusOf(post, now))
            {
                case PostStatus.Stale: Say(TaskedWords.Of(TaskedOutcome.NoCall), AvUiCue.Caution); return false;
                case PostStatus.Launching: Say(TaskedWords.Of(TaskedOutcome.ClaimedByOther), AvUiCue.Caution); return false;
            }
            if (state.Gate != TaskedOutcome.None && post.Domain == TaskedDomain.Space)
            {
                int detail = SpaceMirror.GateIsDeadline(state.Gate) ? Mathf.Max(1, state.GateDetail - Mathf.FloorToInt(now)) : state.GateDetail;
                Say(TaskedWords.Of(state.Gate, detail), AvUiCue.Caution);
                return false;
            }
            if (post.Price > 0 && manager.LocalAllocation + 0.001f < post.Price)
            {
                Say(CallWords.Refusal(CallRefusal.LowCredit, need: post.Price), AvUiCue.Caution);
                return false;
            }
            return true;
        }

        public void PressTasked(int postId)
        {
            if (manager == null) return;
            float now = SupportManager.MissionNow();
            if (!TryFindPost(postId, out FeedPost post))
            {
                tasked.Clear();
                Say(TaskedWords.Of(TaskedOutcome.NoCall), AvUiCue.Caution);
                return;
            }
            if (!CheckTasked(post, now)) { if (!StillOpen(postId, now)) tasked.Clear(); return; }
            if (tasked.Press(postId, manager.SpaceMirror.Generation, callGeneration, now) == ArmStep.Armed)
            {
                arm.Clear();
                steering = false;
                manager.Disarm();
                Say("ARMED · TASKED " + (post.Points != null ? post.Points.Length : 0) + " TARGET" +
                    (post.Points != null && post.Points.Length == 1 ? "" : "S") + " · " + (post.Price > 0 ? post.Price + " ALLOC" : "FREE") + " · FIRE TO LAUNCH", AvUiCue.Engage);
                return;
            }

            int id = manager.SpaceClaim(postId);
            if (id <= 0) { Say(CallWords.Refusal(CallRefusal.Unavailable), AvUiCue.Caution); return; }
            claimRequest = id;
            claimPost = postId;
            claimStartedAt = now;
            AnswerTasked(id, TaskedReceiptState.Pending, TaskedReceipts.Words(TaskedReceiptState.Pending, TaskedOutcome.Queued, 0));
        }

        public void ArmTasked(int postId)
        {
            if (tasked.PostId != postId) PressTasked(postId);
        }

        public void FireTasked(int postId)
        {
            if (postId == 0 || tasked.PostId != postId) { Say("NEGATIVE: THAT POST IS NOT ARMED — ARM IT FIRST", AvUiCue.Caution); return; }
            PressTasked(postId);
        }

        internal void AnswerTasked(int requestId, TaskedReceiptState state, string words)
        {
            if (requestId != claimRequest) return;
            if (state == TaskedReceiptState.Launched || state == TaskedReceiptState.Refused) { claimRequest = 0; claimPost = 0; }
            Say(words, state == TaskedReceiptState.Launched ? AvUiCue.Confirm
                : state == TaskedReceiptState.Refused ? AvUiCue.Caution
                : state == TaskedReceiptState.Launching ? AvUiCue.Engage : AvUiCue.Press);
        }

        private void OnCruiseReply(SupportResult result, int legs)
        {
            bool cleared = cruiseClearAwaited;
            cruiseClearAwaited = false;
            if (result == SupportResult.Accepted)
                Say(cleared ? "CRUISE ROUTE CLEARED \u00B7 FLYING DIRECT" : "LEG CONFIRMED \u00B7 " + legs + " SET \u00B7 ADD LEG FOR ANOTHER", AvUiCue.Confirm);
            else
                Say("NEGATIVE: CRUISE " + (cleared ? "CLEAR" : "LEG") + " REFUSED \u2014 CHECK THE ROUTE AND TRY AGAIN", AvUiCue.Caution);
        }

        private void OnSpaceReply(SpaceReply reply)
        {
            if ((reply.Kind >= SpaceCommandKind.CyberHop && reply.Kind <= SpaceCommandKind.CyberDrop) || reply.Kind == SpaceCommandKind.CyberPurge)
            {
                CyberResult verdict = new CyberResult(reply.CyberVerdict, reply.CallId, reply.Charged, reply.Detail);
                Say((reply.Replayed ? "EARLIER · " : "") + verdict.Words, verdict.Ok ? AvUiCue.Confirm : AvUiCue.Caution);
                return;
            }
            if ((reply.Kind >= SpaceCommandKind.SofRaise && reply.Kind <= SpaceCommandKind.SofDivert) || reply.Kind == SpaceCommandKind.SofSweep)
            {
                var verdict = new SofResult(reply.SofVerdict, reply.CallId, reply.Charged, reply.Detail);
                Say((reply.Replayed ? "EARLIER · " : "") + verdict.Words, verdict.Ok ? AvUiCue.Confirm : AvUiCue.Caution);
                return;
            }
            if (reply.Kind >= SpaceCommandKind.OpFund && reply.Kind <= SpaceCommandKind.OpCancel)
            {
                var verdict = new OpResult((OpOutcome)reply.Outcome, (OpKind)Mathf.Clamp(reply.CallId, 0, (int)OpKind.Fob), reply.Charged, reply.Detail);
                Say((reply.Replayed ? "EARLIER · " : "") + verdict.Words, verdict.Ok ? AvUiCue.Confirm : AvUiCue.Caution);
                return;
            }
            if (reply.Kind != SpaceCommandKind.ClaimTasked || reply.RequestId != claimRequest || claimRequest == 0) return;
            bool launching = TryFindPost(claimPost, out FeedPost post) && post.Launching;
            TaskedReceiptState state = TaskedReceipts.State(reply.Tasked, launching);
            string words = TaskedReceipts.Words(state, reply.Tasked, reply.Detail);
            if (reply.Tasked == TaskedOutcome.ClaimedByOther && !string.IsNullOrEmpty(reply.Claimant))
                words = "NEGATIVE: CLAIMED BY " + reply.Claimant + " — IT REOPENS IF THEIR LAUNCH FAILS";
            if (reply.Replayed) words = "EARLIER · " + words;
            AnswerTasked(reply.RequestId, state, words);
        }

        internal void Answer(int requestId, bool accepted, string words)
        {
            if (!request.Resolve(requestId)) return;
            pendingAction = null;
            Say(accepted ? "SHOT · " + words : words, accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        }

        public void ClearRoute()
        {
            if (manager == null) return;
            if (steering) { steering = false; manager.Disarm(); }
            cruiseClearAwaited = manager.ClearCruiseLegs();
            Say(cruiseClearAwaited ? "CLEAR SENT · STAND BY FOR THE HOST" : "NEGATIVE: NO CRUISE ROUTE TO CLEAR", cruiseClearAwaited ? AvUiCue.Release : AvUiCue.Caution);
        }

        public void CancelPick()
        {
            if (!steering) return;
            steering = false;
            if (manager != null) manager.Disarm();
            Say("PICK CANCELLED · ROUTE KEPT", AvUiCue.Release);
        }

        public void AddLeg()
        {
            if (manager == null || steering) return;
            if (!manager.TryFlyingCruise(out int id, out int legs)) { Say("NEGATIVE: NO CRUISE IN FLIGHT \u2014 FIRE CRUISE FIRST", AvUiCue.Caution); return; }
            if (legs >= StrikeBallistics.MaxLegs) { Say("NEGATIVE: ROUTE FULL \u2014 " + StrikeBallistics.MaxLegs + " LEGS ALREADY SET", AvUiCue.Caution); return; }
            arm.Clear(); tasked.Clear();
            if (armHasPick || steering) { manager.Disarm(); armHasPick = false; }
            steering = true;
            bool ok = manager.ArmLocalPick("CRUISE LEG " + (legs + 1) + " OF " + StrikeBallistics.MaxLegs, point =>
            {
                steering = false;
                if (!manager.RequestWaypoint(point)) { Say(CallWords.Refusal(CallRefusal.Unavailable), AvUiCue.Caution); return; }
                cruiseClearAwaited = false;
                Say("LEG SENT \u00B7 STAND BY FOR THE HOST", AvUiCue.Engage);
            });
            if (!ok) { steering = false; Say(CallWords.Refusal(CallRefusal.Unavailable), AvUiCue.Caution); return; }
            Say("ADD LEG \u00B7 RIGHT-CLICK THE MAP FOR THE LEG \u00B7 CANCEL PICK KEEPS THE ROUTE", AvUiCue.Engage);
        }

        private void Fire(SupportActionId id, GlobalPosition target, float now)
        {
            int requestId = manager.RequestAt(id, target, rid => request.Begin(rid, manager.Quote(id).Cost, now));
            if (requestId <= 0) { Say(CallWords.Refusal(CallRefusal.Unavailable), AvUiCue.Caution); return; }
            if (id != SupportActionId.JtacUnlase) { arm.Clear(); manager.Disarm(); armHasPick = false; mapAim = null; }
            if (manager.LastRequestOffline) { request.Clear(); Say(CallWords.Refusal(CallRefusal.Offline), AvUiCue.Caution); return; }
            pendingAction = id;
            if (!request.Pending) { pendingAction = null; return; }
            AimNow = AimSource.None;
            Say("PENDING · " + Label(id) + (id == SupportActionId.Cruise ? " · STEER IT ON PERKS" : ""), AvUiCue.Press);
        }

        private void Update()
        {
            if (manager == null) return;
            float now = SupportManager.MissionNow();
            if (arm.Tick(now)) { manager.Disarm(); Say("DISARMED", AvUiCue.Release); }
            else if (arm.Armed != null && armHasPick && !manager.LocalPickArmed)
            {
                arm.Clear();
                Say("DISARMED", AvUiCue.Release);
            }
            if (request.Tick(now, out _)) { pendingAction = null; manager.AbandonPending(); Say(CallWords.Refusal(CallRefusal.Timeout), AvUiCue.Caution); }
            if (tasked.Tick(now)) Say("DISARMED", AvUiCue.Release);
            else if (tasked.PostId != 0 && (tasked.Revalidate(manager.SpaceMirror.Generation, callGeneration) || !StillOpen(tasked.PostId, now)))
            {
                tasked.Clear();
                Say(TaskedWords.Of(TaskedOutcome.NoCall), AvUiCue.Caution);
            }
            if (claimRequest != 0 && now - claimStartedAt > ClaimTimeoutSeconds)
            {
                claimRequest = claimPost = 0;
                Say("NEGATIVE: NO ANSWER — CHECK THE BOARD BEFORE PRESSING AGAIN", AvUiCue.Caution);
            }
            if (steering && !manager.LocalPickArmed) steering = false;
            AimNow = arm.Armed == null ? AimSource.None : Aim.Pick(TryPod(out _), mapAim.HasValue, TryTeamAim(out _));

            if (GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || !Application.isFocused) return;
            Poll(settings.CallKey1, 0);
            Poll(settings.CallKey2, 1);
            Poll(settings.CallKey3, 2);
            Poll(settings.CallKey4, 3);
        }

        private bool StillOpen(int postId, float now) =>
            TryFindPost(postId, out FeedPost post) && SpaceFeedRules.PostStatusOf(post, now) == PostStatus.Open;

        private void Poll(ConfigEntry<KeyboardShortcut> key, int slot)
        {
            if (key == null || key.Value.MainKey == KeyCode.None || !key.Value.IsDown()) return;
            if (Favourites[slot].HasValue) Press(Favourites[slot].Value);
        }

        private bool TryPod(out GlobalPosition point)
        {
            point = default;
            if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled
                && aircraft.weaponManager != null)
            {
                List<Unit> targets = aircraft.weaponManager.GetTargetList();
                if (targets != null && targets.Count > 0 && targets[0] != null && !targets[0].disabled)
                {
                    point = targets[0].GlobalPosition();
                    return true;
                }
            }
            if (ModuleServices.TryGet(out IObservationSource observations) && observations.TryGet(out ObservationPoint mark))
            {
                point = new GlobalPosition(mark.X, mark.Y, mark.Z);
                return true;
            }
            return false;
        }

        private void Say(string words, AvUiCue cue)
        {
            LastWords = words ?? "";
            LastWordsAt = SupportManager.MissionNow();
            AvUiSound.Play(cue);
            Spoke?.Invoke(LastWords);
        }

        private static string Label(SupportActionId id) => CallSheet.TryGet(id, out CallRow row) ? row.Label : id.ToString();
    }
}
