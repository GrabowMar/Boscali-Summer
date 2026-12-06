using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed partial class SupportManager
{
    private const float FeedKeepSeconds = 8f, ResyncSeconds = 1f;

    private readonly SpaceFeedMirror spaceMirror = new SpaceFeedMirror();
    private SpaceNetHost spaceNet;
    private readonly SpaceReplyQueue inProcessReplies = new SpaceReplyQueue();

    private int spaceRequestId = NewSessionSeed(), mirrorFaction;
    private bool spaceFeedWanted;
    private float nextFeedKeep, nextResync;

    private static int NewSessionSeed() => new System.Random(Guid.NewGuid().GetHashCode()).Next(1, int.MaxValue / 2);

    internal SpaceNetHost SpaceNet => spaceNet;
    internal SpaceFeedMirror SpaceMirror => spaceMirror;
    internal bool SpaceFeedWanted => spaceFeedWanted;

    internal event Action<SpaceReply> SpaceReplied;

    private static readonly Dictionary<FactionHQ, uint> wireIds = new Dictionary<FactionHQ, uint>(4);

    internal static uint FactionWireOf(FactionHQ hq)
    {
        if (hq == null) return 0u;
        if (wireIds.TryGetValue(hq, out uint known)) return known;
        uint id = FactionIdentity.Of(FactionKey(hq));
        if (hq.faction != null && !string.IsNullOrEmpty(hq.faction.factionName))
        {
            if (wireIds.Count >= 16) wireIds.Clear();
            wireIds[hq] = id;
        }
        return id;
    }

    internal int FactionKeyOf(FactionHQ hq) => unchecked((int)FactionWireOf(hq));

    internal static uint LocalFactionWire() => GameManager.GetLocalPlayer<Player>(out Player local) && local != null ? FactionWireOf(local.HQ) : 0u;

    internal ushort SceneEpoch => (ushort)(1 + sceneGeneration % 65535);
    internal Player FindTaskedPlayer(FactionHQ owner, ulong id) => FindPlayer(owner, id);

    internal string PlayerLabel(FactionHQ owner, ulong id)
    {
        if (id == SpaceContacts.WatchOfficerId) return "OVERLORD";
        Player player = FindPlayer(owner, id);
        if (player == null) return "";
        try { return SpaceWire.Clean(player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard), SpaceReply.MaxClaimant); }
        catch (Exception ex) { ModLog.WarnOnce("Support.PlayerLabel", ex); return ""; }
    }

    internal TaskedOutcome TaskedGate(Player viewer, out int detail)
    {
        detail = 0;
        if (viewer == null || viewer.HQ == null) return TaskedOutcome.Unavailable;
        return AuthorizeTasked(viewer.HQ, PlayerIdentity.Of(viewer), SupportActionId.Artillery, true, out _, out _, out detail);
    }

    internal bool HasSpaceBird(FactionHQ owner, BirdKind bird)
    {
        if (owner == null) return false;
        if (GameAccess.IsServer()) return TryGetSpaceStateCoarse(owner, out SpaceState state) && state.HasBird(bird);
        return spaceMirror.Known && spaceMirror.State.Active && GameManager.GetLocalPlayer<Player>(out Player local) &&
            local != null && ReferenceEquals(local.HQ, owner) && (byte)bird < SpaceRules.BirdCount && opsMirror.BirdUp(bird, MissionNow());
    }

    internal bool TryGetSpaceFamily(FactionHQ owner, out SpaceFamilyState family)
    {
        family = SpaceFamilyState.Dark;
        if (owner == null) return false;
        if (GameAccess.IsServer())
        {
            if (!TryGetSpaceStateCoarse(owner, out SpaceState state)) return false;
            family = state.Family(MissionNow());
            return true;
        }
        if (!spaceMirror.Known || !spaceMirror.State.Active || !GameManager.GetLocalPlayer<Player>(out Player local) ||
            local == null || !ReferenceEquals(local.HQ, owner)) return false;
        family = spaceMirror.State.Family;
        return true;
    }

    internal void ReceiveSpaceState(SpaceStateData data)
    {
        if (data == null || data.Protocol != SupportNet.ProtocolVersion) return;
        float now = MissionNow();
        if (!spaceMirror.Apply(data, SupportNet.ProtocolVersion, now, LocalFactionWire()) && logger != null && data.Generation > spaceMirror.Generation)
            logger.LogWarning("[Support.Space] Ignored a SPACE update the mirror could not place (generation " + data.Generation + ").");
    }

    internal void ReceiveSpaceReply(SpaceReply reply)
    {
        if (reply.Protocol != SupportNet.ProtocolVersion || reply.Kind == SpaceCommandKind.None) return;
        try { SpaceReplied?.Invoke(reply); }
        catch (Exception e) { logger?.LogError(e); }
    }

    internal void QueueSpaceReply(SpaceReply reply)
    {
        if (!inProcessReplies.Enqueue(reply)) logger?.LogWarning("[Support.Space] In-process reply queue full; a verdict was dropped.");
    }

    internal void OnSpaceLinked()
    {
        spaceMirror.ResetLink();
        cyberMirror.ResetLink();
        sofMirror.ResetLink();
        opsMirror.ResetLink();
        frontMirror.ResetLink();
        ResetSpaceMirror();
    }

    private void ResetSpaceMirror()
    {
        spaceMirror.Reset();
        cyberMirror.Reset();
        sofMirror.Reset();
        opsMirror.Reset();
        frontMirror.Reset();
        wireIds.Clear();
        inProcessReplies.Clear();
        spaceFeedWanted = false;
        mirrorFaction = 0;
        nextFeedKeep = nextResync = 0f;
    }

    private void UpdateSpaceMirror()
    {
        while (inProcessReplies.TryDequeue(out SpaceReply queued)) ReceiveSpaceReply(queued);
        int key = unchecked((int)LocalFactionWire());
        if (key != mirrorFaction)
        {
            if (mirrorFaction != 0) { spaceMirror.Reset(); cyberMirror.Reset(); sofMirror.Reset(); opsMirror.Reset(); frontMirror.Reset(); }
            mirrorFaction = key;
        }
        if (network == null) return;
        CyberFeed.Update(network);
        SofFeed.Update(network);
        OpsFeed.Want(key != 0);
        OpsFeed.Update(network);
        FrontFeed.Want(key != 0);
        FrontFeed.Update(network);
        OpsFlightVisuals.Tick(opsMirror, MissionNow());
        float t = Time.unscaledTime;
        if (spaceMirror.NeedsFull && t >= nextResync)
        {
            nextResync = t + ResyncSeconds;
            if (spaceFeedWanted) nextFeedKeep = t + FeedKeepSeconds;
            network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion,
                spaceFeedWanted ? SpaceCommandKind.OpenFeed : SpaceCommandKind.FeedActivity, 0));
            return;
        }
        if (!spaceFeedWanted) return;
        bool rowsMissing = spaceMirror.Known && spaceMirror.State.Active && !spaceMirror.State.Feed;
        if (rowsMissing && t >= nextResync)
        {
            nextResync = t + ResyncSeconds; nextFeedKeep = t + FeedKeepSeconds;
            network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.OpenFeed, 0));
        }
        else if (t >= nextFeedKeep)
        {
            nextFeedKeep = t + FeedKeepSeconds;
            network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.FeedActivity, 0));
        }
    }

    private int NextSpaceRequestId() => spaceRequestId = spaceRequestId == int.MaxValue ? 1 : spaceRequestId + 1;

    internal void SpaceOpenFeed()
    {
        spaceFeedWanted = true;
        nextFeedKeep = Time.unscaledTime + FeedKeepSeconds;
        if (network != null) network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.OpenFeed, 0));
    }

    internal void SpaceCloseFeed()
    {
        spaceFeedWanted = false;
        if (network != null) network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.CloseFeed, 0));
    }

    internal void SpaceFeedActivity()
    {
        if (!spaceFeedWanted) return;
        nextFeedKeep = Time.unscaledTime + FeedKeepSeconds;
        if (network != null) network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.FeedActivity, 0));
    }

    internal int SpaceMark(int contactId) => SendSpace(SpaceCommandKind.Mark, contactId, null);

    internal int SpaceSend(int[] markIds) =>
        markIds == null || markIds.Length == 0 || markIds.Length > SpaceCommand.MaxIds ? 0 : SendSpace(SpaceCommandKind.SendTasked, 0, markIds);

    internal int SpaceSendOrbitalIntel(int contactId) => contactId > 0 ? SendSpace(SpaceCommandKind.SendOrbitalIntel, contactId, null) : 0;

    internal TaskedResult SendOrbitalIntel(Player player, int requestId, int contactId) =>
        space != null ? space.SendOrbitalIntel(player, requestId, contactId) : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

    internal int SpaceClaim(int postId) => SendSpace(SpaceCommandKind.ClaimTasked, postId, null);

    private int SendSpace(SpaceCommandKind kind, int target, int[] ids)
    {
        if (network == null) return 0;
        int id = NextSpaceRequestId();
        return network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, kind, id, target, ids)) ? id : 0;
    }

    private static bool TaskedSupported(SupportActionId action) => action == SupportActionId.Artillery;

    internal TaskedDesk CreateTaskedDesk(SpaceService service, FactionHQ owner, SpaceObservations observations)
    {
        if (service == null || owner == null) return null;
        var host = new TaskedFactionHost(this, service, owner, observations);
        return new TaskedDesk(host);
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
            slot.Transaction, job, frontService != null ? frontService.Power(pilot.HQ, Front.Space) : 1f);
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

internal sealed class TaskedFactionHost : ITaskedPorts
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
