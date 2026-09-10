using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal enum TaskedOutcome : byte
    {
        None = 0,
        Posted, Queued, Fired,
        Unavailable, NoCall, NotPosted, ClaimedByOther, Busy,
        LowCredit, Frozen, Locked, Cooldown, BirdBusy, UplinkDown,
        DeliveryFailed, TimedOut, SceneEnded, Reopened, FriendlyNear, MarkExpired
    }

    internal static class TaskedWords
    {
        public static string Of(TaskedOutcome outcome, int detail = 0)
        {
            switch (outcome)
            {
                case TaskedOutcome.None: return "";
                case TaskedOutcome.Posted: return "TASKED CALL POSTED — FIRST PILOT TO CLAIM IT FIRES";
                case TaskedOutcome.Queued: return "CLAIM SENT — STAND BY";
                case TaskedOutcome.Fired: return "TASKED CALL FIRED";
                case TaskedOutcome.NoCall: return "NEGATIVE: NO SUCH TASKED CALL — IT EXPIRED OR WAS FIRED";
                case TaskedOutcome.NotPosted: return "NEGATIVE: NOT POSTED — MARK AGAIN OR WAIT FOR A FREE SLOT";
                case TaskedOutcome.ClaimedByOther: return "NEGATIVE: ANOTHER PILOT HAS THIS CALL — IT REOPENS IF THEIR LAUNCH FAILS";
                case TaskedOutcome.Busy: return CallWords.Refusal(CallRefusal.Busy);
                case TaskedOutcome.LowCredit: return CallWords.Refusal(CallRefusal.LowCredit, need: detail);
                case TaskedOutcome.Frozen: return CallWords.Refusal(CallRefusal.Unavailable);
                case TaskedOutcome.Locked: return CallWords.Refusal(CallRefusal.Locked);
                case TaskedOutcome.Cooldown: return CallWords.Refusal(CallRefusal.Cooldown, seconds: detail);
                case TaskedOutcome.BirdBusy: return "NEGATIVE: BIRD BUSY — WAIT FOR THE NEXT TASK";
                case TaskedOutcome.UplinkDown: return "NEGATIVE: NO LIVE PAD — BUILD ONE";
                case TaskedOutcome.DeliveryFailed: return "NEGATIVE: LAUNCH FAILED — NOTHING CHARGED, CALL REOPENED";
                case TaskedOutcome.TimedOut: return "NEGATIVE: LAUNCH TIMED OUT — NOTHING CHARGED, CALL REOPENED";
                case TaskedOutcome.SceneEnded: return "NEGATIVE: MISSION ENDED — START A NEW MISSION";
                case TaskedOutcome.Reopened: return "NEGATIVE: CALL REOPENED — PRESS AGAIN";
                case TaskedOutcome.FriendlyNear: return "NEGATIVE: FRIENDLY TOO CLOSE TO THE IMPACT — NOTHING CHARGED, CALL REOPENED";
                case TaskedOutcome.MarkExpired: return "NEGATIVE: MARK EXPIRED — NOTHING CHARGED, MARK AGAIN";
                default: return CallWords.Refusal(CallRefusal.Unavailable);
            }
        }
    }

    internal readonly struct TaskedResult
    {
        public readonly TaskedOutcome Outcome;
        public readonly int CallId, RequestId, Charged, Detail;
        public readonly bool Replayed;

        public TaskedResult(TaskedOutcome outcome, int callId, int requestId, int charged = 0, int detail = 0, bool replayed = false)
        {
            Outcome = outcome; CallId = callId; RequestId = requestId; Charged = charged; Detail = detail; Replayed = replayed;
        }

        public bool Final => Outcome != TaskedOutcome.Queued;
        internal TaskedResult AsReplay() => new TaskedResult(Outcome, CallId, RequestId, Charged, Detail, true);
    }

    internal readonly struct TaskedAim
    {
        public readonly float X, Z;
        public readonly bool ConfirmedMark, SarOnly;
        public TaskedAim(float x, float z, bool confirmedMark, bool sarOnly) { X = x; Z = z; ConfirmedMark = confirmedMark; SarOnly = sarOnly; }
    }

    internal interface ITaskedSlot
    {
        bool CanCommit();

        bool Commit();
        void Cancel();
    }

    internal interface ITaskedPorts
    {
        float Now { get; }

        int Humans { get; }
        SpaceContacts Contacts { get; }

        TaskedOutcome Authorize(ulong player, SupportActionId action, bool claiming,
            out int baselinePrice, out bool charge, out int detail);

        ITaskedSlot Reserve(ulong player, in TaskedCall call, out TaskedOutcome refusal);

        void Fired(TaskedLaunchJob job);

        bool ImpactClear(float x, float z);
        void Warn(string message);
    }

    internal interface ITaskedLauncher
    {
        void Launch(TaskedLaunchJob job);
    }

    internal sealed class TaskedLaunchJob
    {
        public readonly int CallId, RequestId;
        public readonly ulong Pilot;
        public readonly SupportActionId Action;
        public readonly TaskedAim Aim;
        public readonly float LaunchedAt;
        internal readonly TaskedDesk Desk;
        internal readonly ITaskedSlot Slot;
        internal readonly TaskedClaim Claim;
        internal readonly TaskedCall Call;

        internal TaskedLaunchJob(TaskedDesk desk, ITaskedSlot slot, in TaskedClaim claim, TaskedCall call,
            ulong pilot, int requestId, float launchedAt)
        {
            Desk = desk; Slot = slot; Claim = claim; Call = call; Pilot = pilot; RequestId = requestId;
            LaunchedAt = launchedAt; CallId = call.Id; Action = call.Action;

            SpaceMark mark = call.MarkAt(0);
            Aim = new TaskedAim(mark.X, mark.Z, true, mark.Source == BirdKind.Radar);
            ImpactX = mark.X; ImpactZ = mark.Z;
        }

        public float ImpactX { get; private set; }
        public float ImpactZ { get; private set; }

        public bool SetImpact(float x, float z)
        {
            if (Final || !float.IsFinite(x) || !float.IsFinite(z)) return false;
            ImpactX = x; ImpactZ = z;
            return true;
        }

        public bool Final { get; internal set; }
        public bool Spawned { get; internal set; }

        public bool Deferred { get; private set; }

        public bool Defer()
        {
            if (Final) return false;
            Deferred = true;
            return true;
        }

        public bool CanLaunch => Desk.CanLaunch(this);

        public TaskedOutcome WhyNot => Desk.WhyNot(this);

        public bool ReportSpawn() => Desk.ReportSpawn(this);

        public void ReportFailure(TaskedOutcome reason = TaskedOutcome.DeliveryFailed) => Desk.ReportFailure(this, reason);
    }

    internal sealed class TaskedDesk
    {
        public const int MaxReceipts = 256;
        private const float HousekeepingSeconds = .5f;

        private enum Kind : byte { Send, Claim }
        private readonly struct Key : IEquatable<Key>
        {
            public readonly ulong Player;
            public readonly int Request;
            public readonly Kind Kind;
            public Key(ulong player, int request, Kind kind) { Player = player; Request = request; Kind = kind; }
            public bool Equals(Key other) => Player == other.Player && Request == other.Request && Kind == other.Kind;
            public override bool Equals(object obj) => obj is Key key && Equals(key);
            public override int GetHashCode() => unchecked((int)Player * 397 ^ Request * 31 ^ (int)Kind);
        }
        private sealed class Receipt { public TaskedResult Result; public bool Pending; }
        private sealed class Contender { public ulong Pilot; public int RequestId; }
        private sealed class Waiting { public int CallId; public float FirstAt; public readonly List<Contender> Contenders = new List<Contender>(); }

        private readonly ITaskedPorts ports;
        private readonly ITaskedLauncher launcher;
        private readonly TaskedBoard board = new TaskedBoard();
        private readonly Dictionary<Key, Receipt> receipts = new Dictionary<Key, Receipt>();
        private readonly Queue<Key> order = new Queue<Key>();
        private readonly List<Waiting> waiting = new List<Waiting>(TaskedBoard.MaxCalls);
        private readonly List<TaskedLaunchJob> inflight = new List<TaskedLaunchJob>(4);
        private TaskedHumanProfile profile;
        private float nextHousekeeping;
        private int nextCallId;
        private bool retired, advancing;

        public TaskedDesk(ITaskedPorts ports, ITaskedLauncher launcher)
        {
            this.ports = ports; this.launcher = launcher;
        }

        public TaskedBoard Board => board;

        public event Action<ulong, int, TaskedResult> Resolved;

        public TaskedResult Send(ulong player, int requestId, int[] markIds)
        {
            if (player == SpaceContacts.WatchOfficerId) return new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);
            return SendGuarded(player, requestId, markIds, false, SupportActionId.Artillery);
        }

        public TaskedResult SendOrbitalIntel(ulong player, int requestId, int contactId) =>
            player == SpaceContacts.WatchOfficerId ? new TaskedResult(TaskedOutcome.Unavailable, 0, requestId) :
                SendGuarded(player, requestId, new[] { contactId }, false, SupportActionId.OrbitalIntel);

        public TaskedResult SendWatchOfficer(int requestId, int[] markIds) =>
            SendGuarded(SpaceContacts.WatchOfficerId, requestId, markIds, true, SupportActionId.Artillery);

        public int Capacity
        {
            get
            {
                if (profile == null) profile = new TaskedHumanProfile(ports.Humans, ports.Now);
                return TaskedBoard.CapacityFor(profile.Observe(ports.Humans, ports.Now));
            }
        }

        private TaskedResult SendGuarded(ulong player, int requestId, int[] markIds, bool watchOfficer, SupportActionId action)
        {
            try { return SendCore(player, requestId, markIds, watchOfficer, action); }
            catch (Exception e)
            {
                Warn("Send threw: " + e.Message);
                return new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);
            }
        }

        private TaskedResult SendCore(ulong player, int requestId, int[] markIds, bool watchOfficer, SupportActionId action)
        {
            if (player == 0 || requestId <= 0) return new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);
            var key = new Key(player, requestId, Kind.Send);
            if (receipts.TryGetValue(key, out Receipt known)) return known.Result.AsReplay();
            if (retired) return new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);
            Advance();
            float now = ports.Now;
            if (!SpaceRules.MissionTime(now)) return new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);
            TaskedOutcome refusal = ports.Authorize(player, action, false, out _, out _, out int detail);
            if (refusal != TaskedOutcome.None) return Remember(key, refusal, 0, 0, detail);
            SpaceContacts contacts = ports.Contacts;
            if (contacts == null) return Remember(key, TaskedOutcome.Unavailable, 0, 0, 0);
            if (action == SupportActionId.OrbitalIntel &&
                (!contacts.TryReveal(markIds[0], now, out SpaceContact contact) || !contact.IsBooked(now) ||
                 !contacts.TryProvenance(contact.Id, now, out SpaceMarkProvenance mark) || mark.ObservationGeneration != contact.ObservationGeneration))
                return Remember(key, TaskedOutcome.NotPosted, 0, 0, 0);
            if (profile == null) profile = new TaskedHumanProfile(ports.Humans, now);
            int humans = profile.Observe(ports.Humans, now);
            int id = nextCallId + 1;
            if (!MakeRoom()) return new TaskedResult(TaskedOutcome.Busy, 0, requestId);
            if (id <= 0 || !board.TryPostVerified(id, action, player, watchOfficer, humans, markIds, contacts, now, out _))
                return Remember(key, TaskedOutcome.NotPosted, 0, 0, 0);
            nextCallId = id;
            return Remember(key, TaskedOutcome.Posted, id, 0, 0);
        }

        public TaskedResult PostPackage(ulong maker, SupportActionId action, int nodeId, float x, float z, float effort)
        {
            try
            {
                float now = ports.Now;
                if (retired || maker == 0 || maker == SpaceContacts.WatchOfficerId || nodeId <= 0 || !SpaceRules.MissionTime(now) ||
                    !TaskedKinds.IsHostPost(action) || !float.IsFinite(effort) || effort <= 0f)
                    return new TaskedResult(TaskedOutcome.Unavailable, 0, 0);
                if (profile == null) profile = new TaskedHumanProfile(ports.Humans, now);
                int humans = profile.Observe(ports.Humans, now);
                int id = nextCallId + 1;
                var marks = new[] { new SpaceMark(nodeId, x, z, false, now + TaskedBoard.CallSeconds, BirdKind.Radar) };
                var shares = new[] { new EffortShare(maker, effort) };
                var call = new TaskedCall(id, action, maker, false, humans, now, marks, shares);
                if (!board.TryPost(call, now)) return new TaskedResult(TaskedOutcome.NotPosted, 0, 0);
                nextCallId = id;
                return new TaskedResult(TaskedOutcome.Posted, id, 0);
            }
            catch (Exception e)
            {
                Warn("PostPackage threw: " + e.Message);
                return new TaskedResult(TaskedOutcome.Unavailable, 0, 0);
            }
        }

        public const int MaxWatchPostsPerDomain = 1, WatchReserveSlots = 2;

        public TaskedResult PostWatchOfficerPackage(SupportActionId action, int nodeId, float x, float z)
        {
            try
            {
                float now = ports.Now;
                if (retired || nodeId <= 0 || !SpaceRules.MissionTime(now) || !TaskedKinds.IsHostPost(action)) return new TaskedResult(TaskedOutcome.Unavailable, 0, 0);
                if (profile == null) profile = new TaskedHumanProfile(ports.Humans, now);
                int humans = profile.Observe(ports.Humans, now);

                if (action == SupportActionId.SofCover && board.CountWatchOfficer(now, TaskedKinds.DomainOf(action)) >= MaxWatchPostsPerDomain) WithdrawOwnLase(now);
                if (board.CountWatchOfficer(now, TaskedKinds.DomainOf(action)) >= MaxWatchPostsPerDomain || board.Count + 1 > TaskedBoard.CapacityFor(humans) - WatchReserveSlots)
                    return new TaskedResult(TaskedOutcome.NotPosted, 0, 0);
                int id = nextCallId + 1;
                var marks = new[] { new SpaceMark(nodeId, x, z, false, now + TaskedBoard.CallSeconds, BirdKind.Radar) };
                var call = new TaskedCall(id, action, SpaceContacts.WatchOfficerId, true, humans, now, marks, Array.Empty<EffortShare>());
                if (!board.TryPost(call, now)) return new TaskedResult(TaskedOutcome.NotPosted, 0, 0);
                nextCallId = id;
                return new TaskedResult(TaskedOutcome.Posted, id, 0);
            }
            catch (Exception e)
            {
                Warn("PostWatchOfficerPackage threw: " + e.Message);
                return new TaskedResult(TaskedOutcome.Unavailable, 0, 0);
            }
        }

        private void WithdrawOwnLase(float now)
        {
            var info = new List<TaskedPostInfo>(TaskedBoard.MaxCalls);
            board.Snapshot(now, info);
            for (int i = 0; i < info.Count; i++)
                if (info[i].Call.WatchOfficer && info[i].Call.Action == SupportActionId.SofLase && !info[i].Held) { board.Withdraw(info[i].Call.Id); return; }
        }

        public bool WithdrawPost(SupportActionId action, int markId)
        {
            try
            {
                var info = new List<TaskedPostInfo>(TaskedBoard.MaxCalls);
                board.Snapshot(ports.Now, info);
                for (int i = 0; i < info.Count; i++)
                    if (info[i].Call.Action == action && !info[i].Held && info[i].Call.MarkCount > 0 && info[i].Call.MarkAt(0).Id == markId) return board.Withdraw(info[i].Call.Id);
                return false;
            }
            catch (Exception e)
            {
                Warn("WithdrawPost threw: " + e.Message);
                return false;
            }
        }

        public TaskedResult Claim(ulong player, int requestId, int callId, bool favorite = false)
        {
            try { return ClaimCore(player, requestId, callId, favorite); }
            catch (Exception e)
            {
                Warn("Claim threw: " + e.Message);
                return new TaskedResult(TaskedOutcome.Unavailable, callId, requestId);
            }
        }

        private TaskedResult ClaimCore(ulong player, int requestId, int callId, bool favorite)
        {
            if (player == 0 || requestId <= 0) return new TaskedResult(TaskedOutcome.Unavailable, callId, requestId);
            var key = new Key(player, requestId, Kind.Claim);
            if (receipts.TryGetValue(key, out Receipt known)) return known.Result.AsReplay();
            if (retired) return new TaskedResult(TaskedOutcome.Unavailable, callId, requestId);
            Advance();
            if (receipts.TryGetValue(key, out known)) return known.Result.AsReplay();
            float now = ports.Now;
            if (!SpaceRules.MissionTime(now)) return new TaskedResult(TaskedOutcome.Unavailable, callId, requestId);
            if (!board.TryGet(callId, out TaskedCall call)) return Remember(key, TaskedOutcome.NoCall, callId, 0, 0);
            if (call.Action == SupportActionId.OrbitalIntel) return Remember(key, TaskedOutcome.Unavailable, callId, 0, 0);
            TaskedOutcome refusal = Judge(player, call, out int detail);
            if (refusal != TaskedOutcome.None) return Remember(key, refusal, callId, 0, detail);
            Waiting queue = FindWaiting(callId);
            if (queue != null)
                for (int i = 0; i < queue.Contenders.Count; i++)
                    if (queue.Contenders[i].Pilot == player) return new TaskedResult(TaskedOutcome.Busy, callId, requestId);
            if (!MakeRoom()) return new TaskedResult(TaskedOutcome.Busy, callId, requestId);
            if (!board.EnqueueClaim(callId, requestId, player, favorite, now))
                return Remember(key, board.TryGet(callId, out _) ? TaskedOutcome.ClaimedByOther : TaskedOutcome.NoCall, callId, 0, 0);
            if (queue == null) { queue = new Waiting { CallId = callId, FirstAt = now }; waiting.Add(queue); }
            queue.Contenders.Add(new Contender { Pilot = player, RequestId = requestId });
            var queued = new TaskedResult(TaskedOutcome.Queued, callId, requestId);
            Store(key, queued, true);
            return queued;
        }

        public bool TryHolder(int callId, out ulong pilot)
        {
            pilot = 0;
            var info = new List<TaskedPostInfo>(TaskedBoard.MaxCalls);
            board.Snapshot(ports.Now, info);
            for (int i = 0; i < info.Count; i++)
                if (info[i].Call.Id == callId && info[i].Held) { pilot = info[i].Holder; return true; }
            return false;
        }

        public bool TryResult(ulong player, int requestId, out TaskedResult result)
        {
            if (receipts.TryGetValue(new Key(player, requestId, Kind.Claim), out Receipt claim)) { result = claim.Result; return true; }
            if (receipts.TryGetValue(new Key(player, requestId, Kind.Send), out Receipt send)) { result = send.Result; return true; }
            result = default;
            return false;
        }

        public void Tick() => Advance();

        private void Advance()
        {
            if (retired || advancing) return;
            float now = ports.Now;
            if (!SpaceRules.MissionTime(now)) return;
            advancing = true;
            try
            {
                try
                {
                    for (int i = inflight.Count - 1; i >= 0; i--)
                        if (i < inflight.Count && now >= inflight[i].LaunchedAt + TaskedBoard.LaunchSeconds) Fail(inflight[i], TaskedOutcome.TimedOut);
                    if (waiting.Count > 0 || now >= nextHousekeeping)
                    {
                        nextHousekeeping = now + HousekeepingSeconds;
                        profile?.Observe(ports.Humans, now);
                        board.Prune(now);
                    }
                }
                catch (Exception e) { Warn("Housekeeping threw: " + e.Message); }
                for (int i = waiting.Count - 1; i >= 0; i--)
                {
                    if (i >= waiting.Count) continue;
                    Waiting queue = waiting[i];
                    try
                    {
                        if (!board.TryGet(queue.CallId, out TaskedCall call))
                        {
                            waiting.RemoveAt(i);
                            FinishAll(queue, TaskedOutcome.NoCall);
                        }
                        else if (now >= queue.FirstAt + TaskedBoard.ArbitrationSeconds)
                        {
                            waiting.RemoveAt(i);
                            Arbitrate(queue, call, now);
                        }
                    }
                    catch (Exception e)
                    {
                        Warn("Arbitration threw: " + e.Message);
                        if (i < waiting.Count && ReferenceEquals(waiting[i], queue)) waiting.RemoveAt(i);
                        FinishAll(queue, TaskedOutcome.Reopened);
                    }
                }
            }
            finally { advancing = false; }
        }

        private void Arbitrate(Waiting queue, TaskedCall call, float now)
        {
            if (!board.TryReserve(queue.CallId, now, out TaskedClaim claim)) { FinishAll(queue, TaskedOutcome.NoCall); return; }
            Contender winner = null;
            for (int c = 0; c < queue.Contenders.Count; c++)
                if (queue.Contenders[c].Pilot == claim.Pilot && queue.Contenders[c].RequestId == claim.RequestId) winner = queue.Contenders[c];
            if (winner == null) { board.Release(claim); FinishAll(queue, TaskedOutcome.Reopened); return; }
            bool launching = Start(winner, claim, call, now);

            TaskedOutcome verdict = launching ? TaskedOutcome.ClaimedByOther : TaskedOutcome.Reopened;
            for (int c = 0; c < queue.Contenders.Count; c++)
                if (!ReferenceEquals(queue.Contenders[c], winner))
                    Finish(new Key(queue.Contenders[c].Pilot, queue.Contenders[c].RequestId, Kind.Claim), verdict, queue.CallId, 0, 0);
        }

        private bool Start(Contender winner, in TaskedClaim claim, TaskedCall call, float now)
        {
            var key = new Key(winner.Pilot, winner.RequestId, Kind.Claim);
            ITaskedSlot slot = null;
            TaskedLaunchJob job = null;
            try
            {
                TaskedOutcome refusal = Judge(winner.Pilot, call, out int detail);
                if (refusal != TaskedOutcome.None) { board.Release(claim); Finish(key, refusal, call.Id, 0, detail); return false; }
                slot = ports.Reserve(winner.Pilot, call, out refusal);
                if (slot == null) { board.Release(claim); Finish(key, refusal == TaskedOutcome.None ? TaskedOutcome.BirdBusy : refusal, call.Id, 0, 0); return false; }
                if (!board.BeginLaunch(claim, now))
                {
                    Undo(slot, claim);
                    Finish(key, TaskedOutcome.DeliveryFailed, call.Id, 0, 0);
                    return false;
                }
                job = new TaskedLaunchJob(this, slot, claim, call, winner.Pilot, winner.RequestId, now);
                inflight.Add(job);
            }
            catch (Exception e)
            {
                Warn("Start threw: " + e.Message);
                if (job != null) Fail(job, TaskedOutcome.DeliveryFailed);
                else { Undo(slot, claim); Finish(key, TaskedOutcome.DeliveryFailed, call.Id, 0, 0); }
                return false;
            }
            try { launcher.Launch(job); }
            catch (Exception e)
            {
                Warn("Launch threw: " + e.Message);
                if (!job.Spawned) Fail(job, TaskedOutcome.DeliveryFailed);
            }
            return true;
        }

        private void Undo(ITaskedSlot slot, in TaskedClaim claim)
        {
            if (slot != null) try { slot.Cancel(); } catch (Exception e) { Warn("Bird release threw: " + e.Message); }
            try { board.Release(claim); } catch (Exception e) { Warn("Claim release threw: " + e.Message); }
        }

        private void Warn(string message)
        {
            try { ports.Warn("[Support.Tasked] " + message); } catch { }
        }

        internal bool CanLaunch(TaskedLaunchJob job)
        {
            if (job == null || job.Final || retired || !ReferenceEquals(job.Desk, this)) return false;
            float now = ports.Now;
            return SpaceRules.MissionTime(now) && board.CanLaunch(job.Claim, now) && Clear(job) && job.Slot.CanCommit();
        }

        internal TaskedOutcome WhyNot(TaskedLaunchJob job)
        {
            if (job == null || retired) return TaskedOutcome.DeliveryFailed;
            float now = ports.Now;
            if (!SpaceRules.MissionTime(now)) return TaskedOutcome.DeliveryFailed;
            if (now >= job.LaunchedAt + TaskedBoard.LaunchSeconds) return TaskedOutcome.TimedOut;
            if (!board.CanLaunch(job.Claim, now)) return TaskedOutcome.DeliveryFailed;
            if (!Clear(job)) return TaskedOutcome.FriendlyNear;
            return job.Slot.CanCommit() ? TaskedOutcome.None : TaskedOutcome.UplinkDown;
        }

        private bool Clear(TaskedLaunchJob job)
        {
            if (job.Call.Domain != TaskedDomain.Space) return true;
            try { return ports.ImpactClear(job.ImpactX, job.ImpactZ); }
            catch (Exception e) { Warn("Standoff check threw: " + e.Message); return false; }
        }

        internal bool ReportSpawn(TaskedLaunchJob job)
        {
            if (job == null || job.Final || !ReferenceEquals(job.Desk, this)) return false;
            float now = ports.Now;
            if (!CanLaunch(job))
            {
                TaskedOutcome why = WhyNot(job);
                Fail(job, why == TaskedOutcome.None ? TaskedOutcome.DeliveryFailed : why);
                return false;
            }
            if (!board.Commit(job.Claim, now)) { Fail(job, TaskedOutcome.DeliveryFailed); return false; }
            job.Final = true; job.Spawned = true;
            inflight.Remove(job);
            bool committed = false;
            try { committed = job.Slot.Commit(); } catch (Exception e) { Warn("Bird commit threw: " + e.Message); }
            if (!committed) Warn("Physical launch accepted but the bird commit was refused.");
            try { ports.Fired(job); } catch (Exception e) { Warn("Fired callback threw: " + e.Message); }
            Finish(new Key(job.Pilot, job.RequestId, Kind.Claim), TaskedOutcome.Fired, job.CallId, 0, 0);
            return true;
        }

        internal void ReportFailure(TaskedLaunchJob job, TaskedOutcome reason)
        {
            if (job == null || job.Final || !ReferenceEquals(job.Desk, this)) return;
            Fail(job, reason == TaskedOutcome.None || reason == TaskedOutcome.Fired ? TaskedOutcome.DeliveryFailed : reason);
        }

        private void Fail(TaskedLaunchJob job, TaskedOutcome outcome)
        {
            if (job.Final) return;
            job.Final = true;
            inflight.Remove(job);
            Undo(job.Slot, job.Claim);
            Finish(new Key(job.Pilot, job.RequestId, Kind.Claim), outcome, job.CallId, 0, 0);
        }

        private TaskedOutcome Judge(ulong player, TaskedCall call, out int detail) =>
            ports.Authorize(player, call.Action, true, out _, out _, out detail);

        public void Retire()
        {
            if (retired) return;
            retired = true;
            var jobs = inflight.ToArray();
            for (int i = 0; i < jobs.Length; i++) Fail(jobs[i], TaskedOutcome.SceneEnded);
            for (int i = 0; i < waiting.Count; i++) FinishAll(waiting[i], TaskedOutcome.SceneEnded);
            waiting.Clear();
            board.Clear();
        }

        private Waiting FindWaiting(int callId)
        {
            for (int i = 0; i < waiting.Count; i++) if (waiting[i].CallId == callId) return waiting[i];
            return null;
        }

        private TaskedResult Remember(in Key key, TaskedOutcome outcome, int callId, int charged, int detail)
        {
            var result = new TaskedResult(outcome, callId, key.Request, charged, detail);

            if (outcome == TaskedOutcome.Posted && MakeRoom()) Store(key, result, false);
            return result;
        }

        private void Store(in Key key, in TaskedResult result, bool pending)
        {
            receipts[key] = new Receipt { Result = result, Pending = pending };
            order.Enqueue(key);
        }

        private bool MakeRoom()
        {
            if (receipts.Count < MaxReceipts) return true;
            for (int n = order.Count; n > 0; n--)
            {
                Key oldest = order.Dequeue();
                if (!receipts.TryGetValue(oldest, out Receipt receipt)) continue;
                if (receipt.Pending) { order.Enqueue(oldest); continue; }
                receipts.Remove(oldest);
                return true;
            }
            return false;
        }

        private void FinishAll(Waiting queue, TaskedOutcome outcome)
        {
            for (int i = 0; i < queue.Contenders.Count; i++)
                Finish(new Key(queue.Contenders[i].Pilot, queue.Contenders[i].RequestId, Kind.Claim), outcome, queue.CallId, 0, 0);
        }

        private void Finish(in Key key, TaskedOutcome outcome, int callId, int charged, int detail)
        {
            var result = new TaskedResult(outcome, callId, key.Request, charged, detail);
            if (!receipts.TryGetValue(key, out Receipt receipt))
            {
                if (MakeRoom()) Store(key, result, false);
            }
            else if (receipt.Pending)
            {
                receipt.Result = result; receipt.Pending = false;
            }
            else return;
            try { Resolved?.Invoke(key.Player, key.Request, result); }
            catch (Exception e) { Warn("Resolved handler threw: " + e.Message); }
        }
    }
}
