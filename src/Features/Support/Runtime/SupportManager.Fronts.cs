using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime;

internal readonly struct ObjectiveCount
{
    public readonly int held, contested, n;

    public ObjectiveCount(int held, int contested, int n)
    {
        this.held = held;
        this.contested = contested;
        this.n = n;
    }
}

internal sealed partial class SupportManager
{
    private FrontService frontService;
    private readonly FrontMirror frontMirror = new FrontMirror();
    private MirrorFeed<FrontStateData> frontFeed;

    private CyberService cyber;
    private readonly CyberMirror cyberMirror = new CyberMirror();
    private MirrorFeed<CyberStateData> cyberFeed;

    private SofService sof;
    private readonly SofMirror sofMirror = new SofMirror();
    private MirrorFeed<SofStateData> sofFeed;

    private OpsService ops;
    private readonly OpsMirror opsMirror = new OpsMirror();
    private MirrorFeed<OpsStateData> opsFeed;

    private OverlordService overlord;

    private const float CensusSeconds = 2f;
    private readonly Dictionary<FactionHQ, (float at, ObjectiveCount count)> census =
        new Dictionary<FactionHQ, (float, ObjectiveCount)>();

    internal FrontService Fronts => frontService;
    internal void AttachFronts(FrontService service) => frontService = service;
    internal FrontMirror FrontMirror => frontMirror;
    internal MirrorFeed<FrontStateData> FrontFeed => frontFeed ??= new MirrorFeed<FrontStateData>(frontMirror, SpaceCommandKind.FrontSync);

    private static int Pack(Front front, int value) => (int)front | (value << 2);

    internal int FrontSetDirective(Front front, FrontDirective directive) =>
        FrontRules.IsValid(front, directive) ? SendSpace(SpaceCommandKind.FrontDirective, Pack(front, (int)directive), null) : 0;

    internal int FrontQueue(Front front, ProgrammeId programme, byte kind = 0, bool hasPoint = false, float x = 0f, float z = 0f) =>
        FrontRules.BelongsTo(front, programme) && (programme == ProgrammeId.LaunchSatellite ? GeoSpace.TryUnpackLaunch(kind, out _, out _) : kind <= SpaceProgression.MaxPads)
            ? SendSpace(SpaceCommandKind.FrontQueue, 0, new[] { Pack(front, (int)programme | (kind << 4)), hasPoint ? SofCodes.PackPoint(x, z) : 0 }) : 0;

    internal int FrontQueueAsat(int trackId, int padChoice = 0) =>
        trackId > 0 && padChoice >= 0 && padChoice <= SpaceProgression.MaxPads
            ? SendSpace(SpaceCommandKind.FrontQueue, 0, new[] { Pack(Front.Space, (int)ProgrammeId.Asat | (padChoice << 4)), 0, trackId }) : 0;

    internal int AirIntercept(int trackId) => trackId > 0 ? SendSpace(SpaceCommandKind.AirIntercept, trackId, null) : 0;

    internal int FrontDonate(Front front, ushort row, int amount) =>
        amount > 0 && (int)front < FrontRules.FrontCount ? SendSpace(SpaceCommandKind.FrontDonate, 0, new[] { Pack(front, row), amount }) : 0;

    internal int MoveTruck(int truck, float x, float z) =>
        truck >= 0 ? SendSpace(SpaceCommandKind.TruckMove, 0, new[] { truck, SofCodes.PackPoint(x, z) }) : 0;

    private static bool ValidSlot(int slot) => slot >= 0 && slot < SpaceProgression.SlotCount;
    private static bool ValidPad(int pad) => pad >= 0 && pad < SpaceProgression.MaxPads;

    internal int RelocateBird(int slot, float u, float v) =>
        ValidSlot(slot) ? SendSpace(SpaceCommandKind.RelocateBird, 0, new[] { slot, GeoSpace.Pack(u, v) }) : 0;

    internal int FrontRephaseBird(int slot, bool advance) =>
        ValidSlot(slot) ? SendSpace(SpaceCommandKind.RephaseBird, 0, new[] { slot, advance ? 1 : 0 }) : 0;

    internal int FrontBookPass(int slot, float u, float v) =>
        ValidSlot(slot) ? SendSpace(SpaceCommandKind.BookPass, 0, new[] { slot, GeoSpace.Pack(u, v) }) : 0;

    internal int FrontCancelPass(int slot) => ValidSlot(slot) ? SendSpace(SpaceCommandKind.CancelPass, slot, null) : 0;
    internal int FrontDeorbit(int slot) => ValidSlot(slot) ? SendSpace(SpaceCommandKind.Deorbit, slot, null) : 0;
    internal int FrontSetAutoEvade(int slot, bool on) => ValidSlot(slot) ? SendSpace(SpaceCommandKind.SetAutoEvade, 0, new[] { slot, on ? 1 : 0 }) : 0;
    internal int FrontRehome(int slot, int pad) => ValidSlot(slot) && ValidPad(pad) ? SendSpace(SpaceCommandKind.Rehome, 0, new[] { slot, pad }) : 0;
    internal int FrontSetAutoRebuild(int pad, bool on) => ValidPad(pad) ? SendSpace(SpaceCommandKind.SetAutoRebuild, 0, new[] { pad, on ? 1 : 0 }) : 0;

    internal CyberMirror CyberMirror => cyberMirror;
    internal MirrorFeed<CyberStateData> CyberFeed => cyberFeed ??= new MirrorFeed<CyberStateData>(cyberMirror, SpaceCommandKind.CyberSync);
    internal int CyberHop(int nodeId) => SendCyber(SpaceCommandKind.CyberHop, nodeId);
    internal int CyberBurn(int nodeId) => SendCyber(SpaceCommandKind.CyberBurn, nodeId);
    internal int CyberDrop(int nodeId) => SendCyber(SpaceCommandKind.CyberDrop, nodeId);
    internal int CyberPurge() => SendSpace(SpaceCommandKind.CyberPurge, 0, null);
    private int SendCyber(SpaceCommandKind kind, int nodeId) => nodeId < 0 ? 0 : SendSpace(kind, nodeId, null);

    internal bool CyberExploit(FactionHQ owner)
    {
        if (owner == null) return false;
        if (GameAccess.IsServer()) return cyber != null && cyber.HoldsAnyNode(owner);
        return cyberMirror.HoldsAnyNode && GameManager.GetLocalPlayer<Player>(out Player local) && local != null && ReferenceEquals(local.HQ, owner);
    }

    internal CyberService Cyber => cyber;
    internal void AttachCyber(CyberService service) => cyber = service;

    internal CyberOutcome CyberSpend(FactionHQ owner, ulong op, int cr, out int detail)
    {
        detail = 0;
        if (cr <= 0 || BypassRequirements) return CyberOutcome.None;
        if (op == SpaceContacts.WatchOfficerId) return CyberOutcome.None;
        Player player = FindPlayer(owner, op);
        if (player == null) return CyberOutcome.Unavailable;
        if (TrySpendAllocation(player, cr)) return CyberOutcome.None;
        detail = cr;
        return CyberOutcome.LowCredit;
    }

    internal void CyberRefund(FactionHQ owner, ulong op, int cr)
    {
        if (cr <= 0 || BypassRequirements || op == SpaceContacts.WatchOfficerId) return;
        RefundAllocation(FindPlayer(owner, op), cr);
    }

    internal CyberOutcome PostCyberPackage(FactionHQ owner, ulong op, in CyberNode node, in PackageDef def, float effort)
    {
        if (space == null || !space.TryGetDesk(owner, out TaskedDesk desk)) return CyberOutcome.NoBoard;
        TaskedResult r = op == SpaceContacts.WatchOfficerId ? desk.PostWatchOfficerPackage(def.Action, node.Id, node.X, node.Z)
            : desk.PostPackage(op, def.Action, node.Id, node.X, node.Z, effort);
        if (r.Outcome == TaskedOutcome.Posted) return CyberOutcome.None;
        if (r.Outcome == TaskedOutcome.NotPosted)
            return desk.Board.Count < 6 ? CyberOutcome.AlreadyPosted : CyberOutcome.BoardFull;
        return CyberOutcome.Unavailable;
    }

    internal TaskedOutcome AuthorizeCyberTasked(FactionHQ owner, ulong playerId, SupportActionId action, bool claiming,
        out int baselinePrice, out bool charge, out int detail)
    {
        baselinePrice = 0; charge = !BypassRequirements; detail = 0;
        if (!GameAccess.IsServer() || cyber == null || settings == null || !settings.CyberEnabled.Value || !cyber.HasCyber(owner) ||
            (playerId == SpaceContacts.WatchOfficerId && claiming) || !TaskedKinds.TryGet(action, out _)) return TaskedOutcome.Unavailable;
        Player player = playerId == SpaceContacts.WatchOfficerId ? null : FindPlayer(owner, playerId);
        if (playerId != SpaceContacts.WatchOfficerId && (player == null || player.HQ != owner)) return TaskedOutcome.Unavailable;
        if (!claiming) return TaskedOutcome.None;
        float now = MissionNow();
        if (!DisableCooldowns && ledger.IsCoolingDown(playerId, (byte)action, now, CooldownFor(player, action)))
        {
            detail = Mathf.CeilToInt(ledger.CooldownRemaining(playerId, (byte)action, now, CooldownFor(player, action)));
            return TaskedOutcome.Cooldown;
        }
        baselinePrice = 1;
        return TaskedOutcome.None;
    }

    internal ITaskedSlot ReserveCyberTasked(FactionHQ owner, out TaskedOutcome refusal)
    {
        refusal = cyber != null && cyber.HasCyber(owner) ? TaskedOutcome.None : TaskedOutcome.Unavailable;
        return refusal == TaskedOutcome.None ? new CyberSlot(cyber, owner) : null;
    }

    internal void LaunchCyberTasked(FactionHQ owner, TaskedLaunchJob job)
    {
        bool started;
        try { started = cyber != null && cyber.FirePackage(owner, job); }
        catch (Exception e) { logger.LogError(e); started = false; }
        if (!started) { job.ReportFailure(); return; }
        if (!job.ReportSpawn()) logger.LogWarning("[Support.Cyber] A package launch receipt was refused after its effect started.");
    }

    internal void CyberAssist(FactionHQ owner, ulong op, float amount)
    {
        if (op == SpaceContacts.WatchOfficerId) return;
        RefundAllocation(FindPlayer(owner, op), amount);
    }

    private sealed class CyberSlot : ITaskedSlot
    {
        private readonly CyberService service;
        private readonly FactionHQ owner;
        public CyberSlot(CyberService service, FactionHQ owner) { this.service = service; this.owner = owner; }
        public bool CanCommit() => service != null && service.HasCyber(owner);
        public bool Commit() => true;
        public void Cancel() { }
    }

    internal SofMirror SofMirror => sofMirror;
    internal MirrorFeed<SofStateData> SofFeed => sofFeed ??= new MirrorFeed<SofStateData>(sofMirror, SpaceCommandKind.SofSync);
    internal int SofSweep() => SendSpace(SpaceCommandKind.SofSweep, 0, null);
    internal int SofOrder(int slot, TeamVerb verb) => slot < 0 || slot >= SofRules.MaxTeams ? 0 : SendSpace(SpaceCommandKind.SofOrder, SofCodes.PackOrder(slot, verb), null);

    internal int SofMission(int slot, MissionKind kind, int targetId, float x, float z) =>
        slot < 0 || slot >= SofRules.MaxTeams || kind == MissionKind.None ? 0 :
        SendSpace(SpaceCommandKind.SofMission, 0, new[] { SofCodes.PackMission(slot, kind), kind == MissionKind.Recon ? SofCodes.PackPoint(x, z) : targetId });

    internal SofService Sof => sof;
    internal void AttachSof(SofService service) => sof = service;

    internal SofOutcome SofSpend(FactionHQ owner, ulong op, int cr, out int detail)
    {
        CyberOutcome o = CyberSpend(owner, op, cr, out detail);
        return o == CyberOutcome.None ? SofOutcome.None : o == CyberOutcome.LowCredit ? SofOutcome.LowCredit : o == CyberOutcome.Frozen ? SofOutcome.Frozen : SofOutcome.Unavailable;
    }

    internal void SofRefund(FactionHQ owner, ulong op, int cr) => CyberRefund(owner, op, cr);

    internal void SofPay(FactionHQ owner, ulong pilot, int cr)
    {
        if (owner == null || pilot == 0 || cr <= 0) return;
        RefundAllocation(FindPlayer(owner, pilot), cr);
    }

    internal bool PostSofPost(FactionHQ owner, SupportActionId action, int slot, float x, float z, ulong maker)
    {
        if (space == null || !space.TryGetDesk(owner, out TaskedDesk desk) || maker == 0) return false;
        TaskedResult r = maker == SpaceContacts.WatchOfficerId ? desk.PostWatchOfficerPackage(action, slot + 1, x, z) : desk.PostPackage(maker, action, slot + 1, x, z, 1f);
        return r.Outcome == TaskedOutcome.Posted;
    }

    internal void WithdrawSofPost(FactionHQ owner, SupportActionId action, int slot)
    {
        if (space != null && space.TryGetDesk(owner, out TaskedDesk desk)) desk.WithdrawPost(action, slot + 1);
    }

    internal TaskedOutcome AuthorizeSofTasked(FactionHQ owner, ulong playerId, SupportActionId action, bool claiming,
        out int baselinePrice, out bool charge, out int detail)
    {
        baselinePrice = 0; charge = !BypassRequirements; detail = 0;
        if (!GameAccess.IsServer() || sof == null || settings == null || !settings.SofEnabled.Value || !sof.HasSof(owner) ||
            (playerId == SpaceContacts.WatchOfficerId && claiming) || !SofPosts.IsPost(action)) return TaskedOutcome.Unavailable;
        Player player = playerId == SpaceContacts.WatchOfficerId ? null : FindPlayer(owner, playerId);
        if (playerId != SpaceContacts.WatchOfficerId && (player == null || player.HQ != owner)) return TaskedOutcome.Unavailable;
        if (claiming) baselinePrice = 1;
        return TaskedOutcome.None;
    }

    internal ITaskedSlot ReserveSofTasked(FactionHQ owner, out TaskedOutcome refusal)
    {
        refusal = sof != null && sof.HasSof(owner) ? TaskedOutcome.None : TaskedOutcome.Unavailable;
        return refusal == TaskedOutcome.None ? new SofSlot(sof, owner) : null;
    }

    internal void LaunchSofTasked(FactionHQ owner, TaskedLaunchJob job)
    {
        bool done;
        try { done = sof != null && sof.FirePost(owner, job); }
        catch (Exception e) { logger.LogError(e); done = false; }
        if (!done) { job.ReportFailure(); WithdrawSofPost(owner, job.Action, job.Call.MarkCount > 0 ? job.Call.MarkAt(0).Id - 1 : 0); return; }
        if (!job.ReportSpawn()) logger.LogWarning("[Support.Sof] A post launch receipt was refused after its effect started.");
    }

    private sealed class SofSlot : ITaskedSlot
    {
        private readonly SofService service;
        private readonly FactionHQ owner;
        public SofSlot(SofService service, FactionHQ owner) { this.service = service; this.owner = owner; }
        public bool CanCommit() => service != null && service.HasSof(owner);
        public bool Commit() => true;
        public void Cancel() { }
    }

    internal OpsService Ops => ops;
    internal void AttachOps(OpsService service) => ops = service;
    internal OpsMirror OpsMirror => opsMirror;
    internal MirrorFeed<OpsStateData> OpsFeed => opsFeed ??= new MirrorFeed<OpsStateData>(opsMirror, SpaceCommandKind.OpSync);

    internal bool InFaction(FactionHQ owner, ulong op) => FindPlayer(owner, op) != null;

    internal float ObjectiveShare(FactionHQ hq)
    {
        if (hq == null) return 0f;
        ObjectiveCount c = Census(hq);
        if (c.n <= 0) return float.NaN;
        return Mathf.Clamp01((Mathf.Max(0, c.held) + 0.5f * Mathf.Max(0, c.contested)) / c.n);
    }

    internal void OpsRefund(FactionHQ owner, ulong op, int cr)
    {
        if (cr <= 0 || BypassRequirements) return;
        if (op == SpaceContacts.WatchOfficerId) { if (owner != null) owner.AddFunds(cr); return; }
        RefundAllocation(FindPlayer(owner, op), cr);
    }

    internal void AttachOverlord(OverlordService service) => overlord = service;

    internal int CopyOverlordLog(FactionHQ owner, List<WatchLogRow> into)
    {
        into.Clear();
        return overlord != null ? overlord.CopyLog(owner, into) : 0;
    }

    internal ObjectiveCount Census(FactionHQ hq)
    {
        if (hq == null) return default;
        float t = Time.unscaledTime;
        if (census.TryGetValue(hq, out var cached) && t - cached.at < CensusSeconds) return cached.count;

        int held = 0, contested = 0, n = 0;
        if (FactionRegistry.airbaseLookup != null)
        {
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
                n++;
                if (airbase.CurrentHQ == hq) held++;
                else if (airbase.capture != null && airbase.capture.capturingHQ == hq) contested++;
            }
        }
        var count = new ObjectiveCount(held, contested, n);
        census[hq] = (t, count);
        return count;
    }

    internal bool StartCyberPerk(FactionHQ owner, SupportActionId package, GlobalPosition target, float power, float durationBonus = 1f) =>
        cyber != null && cyber.StartPerkEffect(owner, package, target, power, durationBonus);

    internal SupportResult StartSofRecon(FactionHQ owner, GlobalPosition target, float power) =>
        sof != null ? sof.PerkRecon(owner, target, power) : SupportResult.NoCamp;

    internal SupportResult StartSofSabotage(FactionHQ owner, GlobalPosition target, float power, out bool succeeded)
    {
        succeeded = false;
        return sof != null ? sof.PerkSabotage(owner, target, power, out succeeded) : SupportResult.NoCamp;
    }

    internal FrontSides Facts(FactionHQ owner) => frontService != null ? frontService.Facts(owner) : default;

    internal int BirdsCovering(FactionHQ owner, GlobalPosition at)
    {
        if (!TryGetSpaceStateCoarse(owner, out SpaceState state)) return 0;
        Vector2 span = TheaterFrame.Resolve();
        float now = MissionNow(), u = GeoSpace.U((float)at.x, span.x), v = GeoSpace.V((float)at.z, span.y);
        int kinds = 0;
        for (int slot = 0; slot < SpaceProgression.SlotCount; slot++)
        {
            if (!state.Linked(slot, now)) continue;
            GeoBird g = state.SlotGeo(slot);
            BirdKind kind = state.Fleet.Sat(slot).Kind;
            if (g.Covers(now, u, v, GeoSpace.Footprint(kind, g.Bus))) kinds |= 1 << (int)kind;
        }
        return (kinds & 1) + ((kinds >> 1) & 1) + ((kinds >> 2) & 1);
    }

    internal SupportResult StartOverwatch(FactionHQ owner, GlobalPosition at, float radius, int units, float seconds, out int followed)
    {
        followed = 0;
        return space != null ? space.Overwatch(owner, at, radius, units, seconds, out followed) : SupportResult.CapabilityUnavailable;
    }

    internal SupportResult StartSiphon(FactionHQ owner, float power, out int taken)
    {
        taken = 0;
        return frontService != null ? frontService.Siphon(owner, power, out taken) : SupportResult.CapabilityUnavailable;
    }

    internal SupportResult StartDirectAction(Player pilot, GlobalPosition at, float power) =>
        sof != null ? sof.PerkDirectAction(pilot, at, power) : SupportResult.NoReadyTeam;
}
