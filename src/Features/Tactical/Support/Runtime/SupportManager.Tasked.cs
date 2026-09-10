using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private static bool TaskedSupported(SupportActionId action) => action == SupportActionId.Artillery;

        internal TaskedDesk CreateTaskedDesk(SpaceService service, FactionHQ owner, SpaceObservations observations)
        {
            if (service == null || owner == null) return null;
            var host = new TaskedFactionHost(this, service, owner, observations);
            return new TaskedDesk(host, host);
        }

        internal TaskedResult SendTasked(Player player, int[] markIds, int requestId) =>
            space != null ? space.SendTasked(player, markIds, requestId) : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        internal TaskedResult ClaimTasked(Player player, int postId, int requestId, bool favorite = false) =>
            space != null ? space.ClaimTasked(player, postId, requestId, favorite) : new TaskedResult(TaskedOutcome.Unavailable, postId, requestId);

        internal bool TryTaskedResult(Player player, int requestId, out TaskedResult result)
        {
            result = default;
            return space != null && space.TryTaskedResult(player, requestId, out result);
        }

        internal bool ActionEnabled(SupportActionId id) => catalog?.Find(id)?.Enabled == true;

        internal float TaskSecondsOf(SupportActionId id) => catalog?.Find(id)?.TaskSeconds ?? 0f;

        internal int HumanCount(FactionHQ owner)
        {
            int humans = 0;
            List<Player> players = owner != null ? owner.GetPlayers(false) : null;
            if (players == null) return 0;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && PlayerIdentity.Of(players[i]) != PlayerIdentity.None) humans++;
            return humans;
        }

        private static Player FindPlayer(FactionHQ owner, ulong id)
        {
            List<Player> players = owner != null ? owner.GetPlayers(false) : null;
            if (players == null || id == PlayerIdentity.None) return null;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && PlayerIdentity.Of(players[i]) == id) return players[i];
            return null;
        }

        internal TaskedOutcome AuthorizeTasked(FactionHQ owner, ulong playerId, SupportActionId action, bool claiming,
            out int baselinePrice, out bool charge, out int detail)
        {
            baselinePrice = 0; charge = !BypassRequirements; detail = 0;

            if (settings == null || !settings.Enabled.Value) return TaskedOutcome.Unavailable;
            if (action == SupportActionId.OrbitalIntel)
            {
                if (claiming || !GameAccess.IsServer() || FindPlayer(owner, playerId) == null || !TryGetSpaceState(owner, out SpaceState intel))
                    return TaskedOutcome.Unavailable;
                return intel.LiveUplinkCount > 0 ? TaskedOutcome.None : TaskedOutcome.UplinkDown;
            }
            if (SofPosts.IsPost(action)) return AuthorizeSofTasked(owner, playerId, action, claiming, out baselinePrice, out charge, out detail);
            if (TaskedKinds.DomainOf(action) == TaskedDomain.Cyber && CyberPackages.TryOfAction(action, out _))
                return AuthorizeCyberTasked(owner, playerId, action, claiming, out baselinePrice, out charge, out detail);
            if (!GameAccess.IsServer() || catalog == null || !TaskedSupported(action)) return TaskedOutcome.Unavailable;
            SupportActionDefinition definition = catalog.Find(action);

            bool overlord = playerId == SpaceContacts.WatchOfficerId;
            if (overlord && claiming) return TaskedOutcome.Unavailable;
            Player player = overlord ? null : FindPlayer(owner, playerId);
            if (definition == null || !definition.Enabled || (!overlord && (player == null || player.HQ != owner))) return TaskedOutcome.Unavailable;
            if (!TryGetSpaceState(owner, out SpaceState state) || !HasRequiredBird(state, definition.RequiredBird)) return TaskedOutcome.Unavailable;
            if (state.LiveUplinkCount == 0) return TaskedOutcome.UplinkDown;
            if (!claiming) return TaskedOutcome.None;
            float now = MissionNow();
            if (!BypassRequirements && !HostAuthorised(player, definition)) return TaskedOutcome.Locked;
            if (definition.SpaceTask.HasValue && !state.CanStart(definition.SpaceTask.Value, now)) return TaskedOutcome.BirdBusy;
            if (!DisableCooldowns && ledger.IsCoolingDown(playerId, (byte)action, now, CooldownFor(player, action)))
            {
                detail = Mathf.CeilToInt(ledger.CooldownRemaining(playerId, (byte)action, now, CooldownFor(player, action)));
                return TaskedOutcome.Cooldown;
            }
            CallQuote price = QuoteFor(definition, player);
            if (price.Cost <= 0) return TaskedOutcome.Unavailable;
            baselinePrice = price.Cost;
            return TaskedOutcome.None;
        }

        internal ITaskedSlot ReserveTasked(SpaceService service, FactionHQ owner, SupportActionId action, out TaskedOutcome refusal)
        {
            refusal = TaskedOutcome.Unavailable;
            if (CyberPackages.TryOfAction(action, out _)) return ReserveCyberTasked(owner, out refusal);
            if (SofPosts.IsPost(action)) return ReserveSofTasked(owner, out refusal);
            SupportActionDefinition definition = catalog?.Find(action);
            if (definition == null || !definition.SpaceTask.HasValue || !TryGetSpaceState(owner, out SpaceState state)) return null;
            if (!state.TryReserve(definition.SpaceTask.Value, MissionNow(), out SpaceTaskReservation receipt))
            {
                refusal = state.LiveUplinkCount == 0 ? TaskedOutcome.UplinkDown : TaskedOutcome.BirdBusy;
                return null;
            }
            refusal = TaskedOutcome.None;
            return new TaskedSlot(new SpaceActionTransaction(service, owner, state, receipt, definition.TaskSeconds));
        }

        internal void LaunchTasked(FactionHQ owner, TaskedLaunchJob job)
        {
            if (CyberPackages.TryOfAction(job.Action, out _)) { LaunchCyberTasked(owner, job); return; }
            if (SofPosts.IsPost(job.Action)) { LaunchSofTasked(owner, job); return; }
            SupportActionDefinition definition = catalog?.Find(job.Action);
            Player pilot = FindPlayer(owner, job.Pilot);
            if (definition == null || pilot == null || !(job.Slot is TaskedSlot slot)) { job.ReportFailure(); return; }
            var context = new SupportContext(pilot, new GlobalPosition(job.Aim.X, 0f, job.Aim.Z), job.RequestId, this,
                slot.Transaction, job, fronts.Power(pilot.HQ, Front.Space));
            SupportResult result;
            try { result = definition.Action.Execute(context); }
            catch (Exception e) { logger.LogError(e); result = SupportResult.SpawnFailed; }
            if (result != SupportResult.Accepted) job.ReportFailure(TaskedReason(result, job));

            else if (!job.Final && !job.Deferred) job.ReportFailure();
        }

        private static TaskedOutcome TaskedReason(SupportResult result, TaskedLaunchJob job)
        {
            switch (result)
            {
                case SupportResult.FriendlyNear: return TaskedOutcome.FriendlyNear;
                case SupportResult.UplinkDown:
                case SupportResult.InvalidTarget:
                    TaskedOutcome why = job.WhyNot;
                    return why == TaskedOutcome.None ? TaskedOutcome.DeliveryFailed : why;
                default: return TaskedOutcome.DeliveryFailed;
            }
        }

        internal void TaskedFired(TaskedLaunchJob job)
        {
            float now = MissionNow();

            if (!SofPosts.IsPost(job.Action)) ledger.StartCooldown(job.Pilot, (byte)job.Action, now);
            logger.LogInfo("[Support] TASKED call " + job.CallId + " fired by " + job.Pilot + " request " + job.RequestId + " (free claim).");
        }

        private sealed class TaskedSlot : ITaskedSlot
        {
            public readonly SpaceActionTransaction Transaction;
            public TaskedSlot(SpaceActionTransaction transaction) { Transaction = transaction; }
            public bool CanCommit() => Transaction.CanLaunch;
            public bool Commit() => Transaction.ReportPhysicalLaunch();
            public void Cancel() => Transaction.Cancel();
        }
    }

    internal sealed class TaskedFactionHost : ITaskedPorts, ITaskedLauncher
    {
        private readonly SupportManager manager;
        private readonly SpaceService service;
        private readonly FactionHQ owner;
        private readonly SpaceObservations observations;

        public TaskedFactionHost(SupportManager manager, SpaceService service, FactionHQ owner, SpaceObservations observations)
        {
            this.manager = manager; this.service = service; this.owner = owner; this.observations = observations;
        }

        public float Now => SupportManager.MissionNow();
        public int Humans => manager.HumanCount(owner);
        public SpaceContacts Contacts => observations?.Contacts;

        public TaskedOutcome Authorize(ulong player, SupportActionId action, bool claiming,
            out int baselinePrice, out bool charge, out int detail) =>
            manager.AuthorizeTasked(owner, player, action, claiming, out baselinePrice, out charge, out detail);

        public ITaskedSlot Reserve(ulong player, in TaskedCall call, out TaskedOutcome refusal) =>
            manager.ReserveTasked(service, owner, call.Action, out refusal);

        public void Fired(TaskedLaunchJob job) => manager.TaskedFired(job);
        public bool ImpactClear(float x, float z) => !RodGuard.FriendlyNear(owner, new GlobalPosition(x, 0f, z));
        public void Warn(string message) => Plugin.Logger?.LogWarning(message);
        public void Launch(TaskedLaunchJob job) => manager.LaunchTasked(owner, job);
    }
}
