using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal sealed class GeneralSeatState
{
    public byte Side { get; }
    public bool HasPlayerSeat { get; set; }
    public ulong HolderPlayerId { get; set; }
    public string HolderName { get; set; } = string.Empty;
    public bool SeatLocked { get; set; }

    public GeneralSeatState(byte side) => Side = side;

    public WarSeatView ToView(ulong localPlayerId, bool canAppointSeat) =>
        new(Side, HasPlayerSeat, HolderName, HolderPlayerId,
            (!HasPlayerSeat && (!SeatLocked || canAppointSeat)) || HolderPlayerId == localPlayerId,
            canAppointSeat, SeatLocked);
}

/// <summary>
/// Manages each side's commander seat and executes host-authoritative RTS sector verbs:
/// deploy/command army groups by sector, assign generals, fortify sectors, manage production, and accept contracts.
/// </summary>
internal sealed class WarCommandController
{
    private readonly Dictionary<byte, GeneralSeatState> seats = new Dictionary<byte, GeneralSeatState>(4);
    private WarGeneralAi boundAi;
    private bool seatAutoTaken;

    public bool SeatsClosed { get; set; }
    private const string SeatsClosedReason = "Living war is off. STR only watches this mission";

    public void BindAi(WarGeneralAi ai) => boundAi = ai;

    public void Reset()
    {
        seats.Clear();
        seatAutoTaken = false;
    }

    public WarOrderResult NoteSeatTaken(WarOrderResult result)
    {
        if (!seatAutoTaken) return result;
        seatAutoTaken = false;
        return new WarOrderResult(result.Accepted, "You now command your side (AI resumes on release) / " + result.CausalSentence);
    }

    public GeneralSeatState GetOrCreateSeat(byte side)
    {
        if (!seats.TryGetValue(side, out GeneralSeatState seat))
        {
            seat = new GeneralSeatState(side);
            seats[side] = seat;
        }
        return seat;
    }

    public WarSeatView GetSeatView(byte side, ulong localPlayerId, bool isHost) =>
        side == 0 ? new WarSeatView(0, false, string.Empty, 0UL, false, false) : GetOrCreateSeat(side).ToView(localPlayerId, isHost);

    public WarOrderResult TakeSeat(byte side, ulong playerId, string playerName, WarGeneralAi ai, bool isHost = false)
    {
        if (ai != null) boundAi = ai;
        if (side == 0) return new WarOrderResult(false, "Join a faction to claim the command seat");
        if (SeatsClosed) return new WarOrderResult(false, SeatsClosedReason);
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (seat.SeatLocked && !isHost && seat.HolderPlayerId != playerId)
            return new WarOrderResult(false, "The host locked the command seat");
        if (seat.HasPlayerSeat && seat.HolderPlayerId != playerId)
            return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        seat.HasPlayerSeat = true;
        seat.HolderPlayerId = playerId;
        seat.HolderName = string.IsNullOrWhiteSpace(playerName) ? "Commander" : playerName.Trim();
        (ai ?? boundAi)?.SetPlayerSeated(side, true);
        return new WarOrderResult(true, "Command seat taken");
    }

    public WarOrderResult SetSeatLocked(byte side, ulong actorId, bool isHost, bool locked)
    {
        if (!isHost) return new WarOrderResult(false, "Only the host can lock or unlock the command seat");
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GetOrCreateSeat(side).SeatLocked = locked;
        return new WarOrderResult(true, locked ? "Command seat locked by host" : "Command seat unlocked");
    }

    public bool EnsureSeatAuthority(byte side, ulong actorId, bool isSingleplayer, WarGeneralAi ai, out WarOrderResult denied)
    {
        if (ai != null) boundAi = ai;
        if (side == 0)
        {
            denied = new WarOrderResult(false, "No faction selected");
            return false;
        }
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (!seat.HasPlayerSeat)
        {
            if (isSingleplayer && !SeatsClosed)
            {
                seat.HasPlayerSeat = seatAutoTaken = true;
                seat.HolderPlayerId = actorId != 0UL ? actorId : 1UL;
                seat.HolderName = "Commander";
                (ai ?? boundAi)?.SetPlayerSeated(side, true);
            }
            else
            {
                denied = new WarOrderResult(false, SeatsClosed ? SeatsClosedReason : "Take command first");
                return false;
            }
        }
        if (seat.HolderPlayerId != actorId && !isSingleplayer)
        {
            denied = new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
            return false;
        }
        denied = default;
        return true;
    }

    private bool CheckSeatAuthority(byte side, ulong actorId, bool isSingleplayer, out WarOrderResult denied) =>
        EnsureSeatAuthority(side, actorId, isSingleplayer, boundAi, out denied);

    public WarOrderResult ReleaseSeat(byte side, ulong actorId, bool isHost, WarGeneralAi ai)
    {
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (!seat.HasPlayerSeat) return new WarOrderResult(false, "AI general already in command");
        if (seat.HolderPlayerId != actorId && !isHost)
            return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        seat.HasPlayerSeat = false;
        seat.HolderPlayerId = 0UL;
        seat.HolderName = string.Empty;
        ai?.SetPlayerSeated(side, false);
        return new WarOrderResult(true, "Seat released. AI general resumes command");
    }

    public WarOrderResult AppointSeat(byte side, ulong targetPlayerId, string targetName, bool isHost, WarGeneralAi ai)
    {
        if (!isHost) return new WarOrderResult(false, "Only the host can appoint the command seat");
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (targetPlayerId != 0UL && SeatsClosed) return new WarOrderResult(false, SeatsClosedReason);
        if (targetPlayerId == 0UL)
        {
            seat.HasPlayerSeat = false;
            seat.HolderPlayerId = 0UL;
            seat.HolderName = string.Empty;
            ai?.SetPlayerSeated(side, false);
            return new WarOrderResult(true, "Command seat returned to AI general");
        }
        string cleanName = string.IsNullOrWhiteSpace(targetName) ? $"Player {targetPlayerId}" : targetName.Trim();
        seat.HasPlayerSeat = true;
        seat.HolderPlayerId = targetPlayerId;
        seat.HolderName = cleanName;
        ai?.SetPlayerSeated(side, true);
        return new WarOrderResult(true, $"{cleanName} appointed to command seat");
    }

    public WarOrderResult DeployGroupInSector(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        WarGroupTemplate template,
        int sectorId,
        bool allowEmergencyBuy,
        Func<byte, WarGroupTemplate, int, int, bool, WarOrderResult> spawnApply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if ((byte)template >= WarGroupCatalog.GroupTemplateCount)
            return new WarOrderResult(false, "Unknown army group template");

        Zone spawnZone = ResolveDeployZoneInSector(model, side, sectorId);
        if (spawnZone == null)
            return new WarOrderResult(false, "Select a sector with a friendly zone to deploy");

        int sideCount = 0;
        for (int i = 0; i < model.Groups.Count; i++)
            if (model.Groups[i].Side == side) sideCount++;
        if (sideCount >= WarRules.MaxGroupsPerSide)
            return new WarOrderResult(false, $"Army group cap ({WarRules.MaxGroupsPerSide}) reached");

        if (spawnApply != null)
            return spawnApply(side, template, spawnZone.Id, spawnZone.Id, allowEmergencyBuy);

        WarGroupTemplateDef def = WarGroupCatalog.GetGroupTemplate(template);
        int totalUnits = WarGroupCatalog.GetGroupTotalUnitCount(template, side);
        string name = model.NewGroupName(side, template);
        var group = new BattleGroup(
            model.AllocateGroupId(), side, name, template,
            targetZoneId: spawnZone.Id,
            mission: def.DefaultMission == WarGroupMission.Objective ? WarGroupMission.Reserve : def.DefaultMission,
            stance: WarGroupStance.Balanced,
            readiness: 1f,
            aliveCount: totalUnits,
            maxCount: totalUnits,
            x: spawnZone.X,
            z: spawnZone.Z,
            isAutoAdopted: false)
        {
            AssignedSectorId = sectorId > 0 ? sectorId : SectorIdOf(model, spawnZone.Id),
            SectorOrder = def.DefaultMission == WarGroupMission.Garrison ? WarSectorOrderKind.Garrison : WarSectorOrderKind.Reserve,
        };
        model.UpsertGroup(group, topologyChange: true);
        string sectorName = model.TryGetSector(group.AssignedSectorId, out Sector sec) ? sec.Name : spawnZone.Name;
        return new WarOrderResult(true, $"Deployed {name} ({def.ShortTag}) in {sectorName}");
    }

    /// <summary>
    /// Free multi-select RTS order: assigns one or more army groups to a sector with Garrison, Attack, or Reserve order.
    /// Does not charge war pool — pool pays for deployments, fortifications, and replacements, never maneuvering.
    /// </summary>
    public WarOrderResult CommandGroupsToSector(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int[] groupIds,
        int sectorId,
        WarSectorOrderKind order,
        WarGroupStance? stance = null,
        Action<int> onAccepted = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (order > WarSectorOrderKind.Reserve || stance > WarGroupStance.HoldFire)
            return new WarOrderResult(false, "Invalid army group order");
        if (!model.TryGetSector(sectorId, out Sector sector))
            return new WarOrderResult(false, "Select a valid sector");
        if (groupIds == null || groupIds.Length == 0)
            return new WarOrderResult(false, "Select one or more army groups");

        if (order == WarSectorOrderKind.Attack && !HasReachableLandRoute(model, side, sector))
            return new WarOrderResult(false, $"{sector.Name}: across water - no land route");

        if (order == WarSectorOrderKind.Garrison && !HasOwnedZoneInSector(model, side, sector))
            return new WarOrderResult(false, $"{sector.Name} is not owned - order ATTACK");

        int accepted = 0;
        string lastGroupName = string.Empty;
        for (int i = 0; i < groupIds.Length; i++)
        {
            BattleGroup g = model.FindGroup(groupIds[i]);
            if (g == null || g.Side != side || g.AliveCount <= 0) continue;
            g.AssignedSectorId = sector.Id;
            g.SectorOrder = order;
            g.IsAutoAdopted = false;
            if (stance.HasValue) g.Stance = stance.Value;
            boundAi?.ReleaseAndResolveGroup(model, g, playerOrdered: true);
            onAccepted?.Invoke(g.Id);
            lastGroupName = g.Name;
            accepted++;
        }

        if (accepted == 0)
            return new WarOrderResult(false, "Selected army groups no longer exist");

        model.SetSectorOrder(side, sector.Id, order);
        boundAi?.RequestReview(side);
        model.MarkCountersDirty();

        string verb = order switch
        {
            WarSectorOrderKind.Attack => $"attack {sector.Name}",
            WarSectorOrderKind.Reserve => $"reserve in {sector.Name}",
            _ => $"garrison {sector.Name}",
        };
        return new WarOrderResult(true, accepted == 1 ? $"{lastGroupName}: {verb}" : $"{accepted} groups: {verb}");
    }

    public WarOrderResult AdjustProduction(
        WarModel model, byte side, ulong actor, string key, int expectedCount, int delta,
        Func<byte, string, int, int, WarOrderResult> apply, bool isSingleplayer = false)
    {
        if (side == 0 || !model.HasGraph || apply == null) return new WarOrderResult(false, "Production unavailable");
        if (!CheckSeatAuthority(side, actor, isSingleplayer, out WarOrderResult denied)) return denied;
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || expectedCount < 0 ||
            (delta != -1 && delta != 1) || (delta < 0 && expectedCount == 0))
            return new WarOrderResult(false, "Invalid factory allocation");
        return apply(side, key, expectedCount, delta);
    }

    public WarOrderResult AdjustCategoryAllocation(
        WarModel model, byte side, ulong actorId, bool isSingleplayer, WarProductionCategory category, int delta)
    {
        if (model == null || !model.HasGraph || side == 0)
            return new WarOrderResult(false, "Production unavailable");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied)) return denied;
        return WarCategoryProduction.AdjustPoints(model, side, category, delta);
    }

    public WarOrderResult ApplyEconomyPreset(
        WarModel model, byte side, ulong actorId, bool isSingleplayer, WarEconomyPreset preset)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Production unavailable");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied)) return denied;
        return WarCategoryProduction.ApplyEconomyPreset(model, side, preset);
    }

    public WarOrderResult AssignGeneral(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int generalId,
        WarGeneralAttachmentKind kind,
        int targetId,
        bool requiresAirTransit = false)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied)) return denied;
        return WarTheaterRules.AssignGeneral(model, side, generalId, kind, targetId, requiresAirTransit, instant: false);
    }

    public WarOrderResult FortifySector(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int sectorId,
        Func<byte, int, WarOrderResult> apply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied)) return denied;
        if (!model.TryGetSector(sectorId, out Sector sec))
            return new WarOrderResult(false, "Select a valid sector to fortify");

        Zone target = ResolveFortifyZoneInSector(model, side, sec);
        if (target == null)
            return new WarOrderResult(false, $"No friendly zone in {sec.Name} to fortify");

        if (apply != null)
            return apply(side, target.Id);

        string src = "fortify:sector:" + sec.Id;
        model.RemoveEffectsBySource(src);
        model.AddOrUpdateEffect(new Effect(
            model.AllocateEffectId(),
            src,
            WarEffectTargetKind.Sector,
            sec.Id,
            "defense",
            WarEffectOp.Multiply,
            1.20f,
            model.GameTime + 300f,
            $"Fortified {sec.Name}"));
        return new WarOrderResult(true, $"Fortifying {sec.Name} (+20% defense)");
    }

    public WarOrderResult AcceptContract(WarModel model, byte side, int contractId, ulong playerId, string playerName)
    {
        if (model == null || side == 0) return new WarOrderResult(false, "Theater not active");
        WarContract c = model.FindContract(contractId);
        if (c == null || c.Side != side) return new WarOrderResult(false, "Contract not available");
        if (c.Status != WarContractStatus.Offered) return new WarOrderResult(false, "Contract already accepted");
        int activeCount = 0;
        for (int i = 0; i < model.Contracts.Count; i++)
            if (model.Contracts[i].Side == side && model.Contracts[i].Status == WarContractStatus.Active) activeCount++;
        if (activeCount >= 2) return new WarOrderResult(false, "Active contract limit (2) reached");
        c.Status = WarContractStatus.Active;
        c.AcceptedByPlayerId = playerId;
        c.ExpiresAt = MathF.Max(c.ExpiresAt, model.GameTime + WarTheaterRules.AcceptedContractSeconds);
        c.AcceptedByName = string.IsNullOrWhiteSpace(playerName) ? "Pilot" : playerName.Trim();
        model.MarkDirty();
        return new WarOrderResult(true, $"Contract accepted: {c.Title}");
    }

    public WarOrderResult CancelContract(WarModel model, byte side, int contractId, ulong playerId, bool isHost)
    {
        if (model == null || side == 0) return new WarOrderResult(false, "Theater not active");
        WarContract c = model.FindContract(contractId);
        if (c == null || c.Side != side) return new WarOrderResult(false, "Contract not found");
        if (c.Status != WarContractStatus.Active) return new WarOrderResult(false, "Contract not active");
        if (!isHost && c.AcceptedByPlayerId != 0UL && c.AcceptedByPlayerId != playerId)
            return new WarOrderResult(false, $"Contract held by {c.AcceptedByName}");
        c.Status = WarContractStatus.Offered;
        c.AcceptedByPlayerId = 0UL;
        c.AcceptedByName = string.Empty;
        model.MarkDirty();
        return new WarOrderResult(true, $"Contract released: {c.Title}");
    }

    internal static Zone ResolveDeployZoneInSector(WarModel model, byte side, int sectorId)
    {
        if (model.TryGetSector(sectorId, out Sector sec))
        {
            Zone best = null;
            int bestRank = int.MaxValue;
            int[] zids = sec.ZoneIds;
            for (int i = 0; i < zids.Length; i++)
            {
                if (!model.TryGetZone(zids[i], out Zone z) || z.Owner != side) continue;
                int rank = DeployPriority(z.Kind);
                if (rank < bestRank) { bestRank = rank; best = z; }
            }
            if (best != null) return best;
        }
        return null;
    }

    private static Zone ResolveFortifyZoneInSector(WarModel model, byte side, Sector sec)
    {
        Zone best = null;
        bool bestBorder = false;
        int bestRank = int.MaxValue;
        for (int i = 0; i < sec.ZoneIds.Length; i++)
        {
            if (!model.TryGetZone(sec.ZoneIds[i], out Zone z) || z.Owner != side) continue;
            bool border = false;
            for (int l = 0; l < z.LinkIds.Length; l++)
                if (model.LeadsAcross(z.LinkIds[l], side)) { border = true; break; }
            int rank = DeployPriority(z.Kind);
            if (best == null || (border && !bestBorder) || (border == bestBorder && rank < bestRank))
            {
                best = z;
                bestBorder = border;
                bestRank = rank;
            }
        }
        return best;
    }

    private static int DeployPriority(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Airbase => 0,
        WarZoneKind.Factory => 1,
        WarZoneKind.Port => 2,
        WarZoneKind.Town => 3,
        _ => 4,
    };

    private static bool HasOwnedZoneInSector(WarModel model, byte side, Sector sec)
    {
        for (int i = 0; i < sec.ZoneIds.Length; i++)
            if (model.TryGetZone(sec.ZoneIds[i], out Zone z) && z.Owner == side) return true;
        return false;
    }

    private static bool HasReachableLandRoute(WarModel model, byte side, Sector target)
    {
        if (HasOwnedZoneInSector(model, side, target)) return true;
        var visited = new HashSet<int>(16);
        var queue = new Queue<int>(16);
        for (int i = 0; i < target.ZoneIds.Length; i++)
            if (visited.Add(target.ZoneIds[i])) queue.Enqueue(target.ZoneIds[i]);
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (!model.TryGetZone(cur, out Zone z)) continue;
            for (int l = 0; l < z.LinkIds.Length; l++)
            {
                if (!model.TryGetLink(z.LinkIds[l], out Link road) || road.IsSeaOrAirFallback) continue;
                int nextId = road.ZoneA == cur ? road.ZoneB : road.ZoneA;
                if (!model.TryGetZone(nextId, out Zone next)) continue;
                if (next.Owner == side) return true;
                if (visited.Add(nextId)) queue.Enqueue(nextId);
            }
        }
        return false;
    }

    private static int SectorIdOf(WarModel model, int zoneId) =>
        model.TryGetSectorOfZone(zoneId, out Sector s) ? s.Id : 0;
}
