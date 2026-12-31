using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Rules around sector warfare: physical named generals and KIA freeze, road entrenchment,
/// OPS cost factor, and sector-driven pilot sortie contracts (zero morale, doctrine, or world events).
/// </summary>
internal static class WarTheaterRules
{
    public const float HqFreezeSeconds = 120f;
    public const float TrenchDefenseFactor = 1.35f;
    public const float TrenchThreshold = 0.50f;
    public const float TrenchBuildPerSec = 0.025f;
    public const float TrenchDecayPerSec = 0.020f;
    public const float AcceptedContractSeconds = 480f;

    [ThreadStatic] private static Dictionary<int, string> tTrenchKeys;
    [ThreadStatic] private static Dictionary<int, string> tGeneralEffectKeys;
    [ThreadStatic] private static Dictionary<byte, uint> tSideGeneralMasks;
    [ThreadStatic] private static HashSet<string> tActiveGeneralSources;
    [ThreadStatic] private static HashSet<string> tActiveTrenchSources;
    [ThreadStatic] private static HashSet<(int RoadId, int ZoneId, byte Side)> tSettledHoldKeys;
    [ThreadStatic] private static Dictionary<long, WarModel.WarStatAccum> tTrenchSpeedIndex;
    [ThreadStatic] private static HashSet<int> tSeadIds;
    [ThreadStatic] private static HashSet<int> tCasIds;
    [ThreadStatic] private static HashSet<int> tEscortIds;
    [ThreadStatic] private static HashSet<int> tInterdictIds;
    [ThreadStatic] private static HashSet<int> tEscortSectors;
    [ThreadStatic] private static HashSet<int> tInterdictSectors;
    [ThreadStatic] private static HashSet<int> tSiegeIds;
    [ThreadStatic] private static HashSet<int> tVipIds;
    [ThreadStatic] private static HashSet<int> tPlantIds;
    [ThreadStatic] private static HashSet<int> tOpsContractZones;
    [ThreadStatic] private static HashSet<string> tHuntSuffixes;
    [ThreadStatic] private static List<byte> tSides;

    public static float GetOpsCostFactor(WarModel model, byte side)
    {
        if (model == null || side == 0) return 1f;
        float f = model.EvaluateStat(WarEffectTargetKind.Side, side, "ops_cost", 1f, out _);
        return float.IsFinite(f) ? Math.Clamp(f, 0.85f, 1f) : 1f;
    }

    public static void EnsureSideGeneralsAndEffects(WarModel model)
    {
        if (model == null) return;
        List<byte> sides = tSides ??= new List<byte>(4);
        model.CollectOwnersInto(sides);
        Dictionary<byte, uint> masks = tSideGeneralMasks ??= new Dictionary<byte, uint>(4);
        masks.Clear();

        IReadOnlyList<WarGeneral> allGenerals = model.Generals;
        for (int i = 0; i < allGenerals.Count; i++)
        {
            WarGeneral g = allGenerals[i];
            int slot = g.Id - g.Side * 100;
            if ((uint)(slot - 1) < WarGeneralCatalog.RosterSizePerSide)
                masks[g.Side] = (masks.TryGetValue(g.Side, out uint m) ? m : 0u) | (1u << (slot - 1));
        }

        const uint fullRosterMask = (1u << WarGeneralCatalog.RosterSizePerSide) - 1u;
        for (int s = 0; s < sides.Count; s++)
        {
            byte side = sides[s];
            if (!masks.TryGetValue(side, out uint m) || m != fullRosterMask)
                WarGeneralCatalog.EnsureSideGenerals(model, side);
        }

        HashSet<string> activeSources = tActiveGeneralSources ??= new HashSet<string>(16, StringComparer.Ordinal);
        activeSources.Clear();
        IReadOnlyList<Effect> effects = model.Effects;
        for (int i = 0; i < effects.Count; i++)
        {
            string effSrc = effects[i]?.SourceId;
            if (!string.IsNullOrEmpty(effSrc) && effSrc.StartsWith("cmd:gen:", StringComparison.Ordinal))
                activeSources.Add(effSrc);
        }

        for (int i = 0; i < allGenerals.Count; i++)
        {
            WarGeneral g = allGenerals[i];
            string src = GetGeneralEffectSourceKey(g.Id);

            if (!g.IsAlive || g.AttachmentKind == WarGeneralAttachmentKind.Unassigned)
            {
                if (activeSources.Remove(src)) model.RemoveEffectsBySource(src);
                continue;
            }

            if (!ValidateGeneralTarget(model, g, out WarEffectTargetKind effKind, out int effTargetId, out bool matchesSpecialty))
            {
                g.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
                g.AttachmentTargetId = 0;
                if (g.IsInTransit)
                {
                    g.Status = WarGeneralStatus.Ready;
                    g.TransitEtaS = 0f;
                }
                if (activeSources.Remove(src)) model.RemoveEffectsBySource(src);
                model.MarkDirty();
                continue;
            }

            if (g.Status != WarGeneralStatus.Ready)
            {
                if (activeSources.Remove(src)) model.RemoveEffectsBySource(src);
                continue;
            }

            if (!activeSources.Contains(src))
            {
                WarGeneralEffectSpec[] specs = WarGeneralCatalog.GetActiveEffects(g, matchesSpecialty);
                for (int e = 0; e < specs.Length; e++)
                {
                    WarGeneralEffectSpec sp = specs[e];
                    WarEffectTargetKind scope = sp.ForceSideScope ? WarEffectTargetKind.Side : effKind;
                    int scopeId = sp.ForceSideScope ? g.Side : effTargetId;
                    AddEff(model, src, scope, scopeId, sp.Stat, sp.Op, sp.Factor, float.PositiveInfinity, sp.Label);
                }
                if (specs.Length > 0) activeSources.Add(src);
            }
        }
    }

    public static WarOrderResult AssignGeneral(
        WarModel model,
        byte side,
        int generalId,
        WarGeneralAttachmentKind kind,
        int targetId,
        bool requiresAirTransit = false,
        bool instant = false)
    {
        if (model == null || !model.HasGraph || side == 0)
            return new WarOrderResult(false, "Theater not active");

        WarGeneralCatalog.EnsureSideGenerals(model, side);
        WarGeneral g = model.FindGeneral(generalId);
        if (g == null || g.Side != side)
            return new WarOrderResult(false, "General not found");
        if (!g.IsAlive)
            return new WarOrderResult(false, $"{g.RankTitle} {g.Name} is KIA");
        if (kind > WarGeneralAttachmentKind.TheaterHq)
            return new WarOrderResult(false, "Invalid assignment post");

        int resolvedTargetId = targetId;
        float destX = g.X;
        float destZ = g.Z;
        string targetLabel = "Reserve";

        if (kind == WarGeneralAttachmentKind.Unassigned)
        {
            resolvedTargetId = 0;
        }
        else if (kind == WarGeneralAttachmentKind.TheaterHq)
        {
            Zone hqZone = ResolveTheaterHqZone(model, side, targetId);
            if (hqZone == null)
                return new WarOrderResult(false, "No owned base for Theater HQ");
            resolvedTargetId = hqZone.Id;
            destX = hqZone.X;
            destZ = hqZone.Z;
            targetLabel = $"Theater HQ ({hqZone.Name})";
        }
        else if (kind == WarGeneralAttachmentKind.Sector)
        {
            if (!model.TryGetSector(targetId, out Sector sec))
                return new WarOrderResult(false, "Select a valid sector");
            Zone post = ResolveSectorPost(model, side, sec);
            if (post == null)
                return new WarOrderResult(false, $"No command post reachable for {sec.Name}");
            resolvedTargetId = sec.Id;
            destX = post.X;
            destZ = post.Z;
            targetLabel = sec.Name;
        }
        else if (kind == WarGeneralAttachmentKind.Group)
        {
            BattleGroup grp = model.FindGroup(targetId);
            if (grp == null || grp.Side != side || grp.AliveCount <= 0)
                return new WarOrderResult(false, "Select a friendly army group");
            resolvedTargetId = grp.Id;
            destX = grp.X;
            destZ = grp.Z;
            targetLabel = grp.Name;
        }

        // Single general per target post.
        if (kind != WarGeneralAttachmentKind.Unassigned)
        {
            for (int i = 0; i < model.Generals.Count; i++)
            {
                WarGeneral other = model.Generals[i];
                if (other.Id == g.Id || other.Side != side || !other.IsAlive) continue;
                bool samePost = other.AttachmentKind == kind &&
                    (kind == WarGeneralAttachmentKind.TheaterHq || other.AttachmentTargetId == resolvedTargetId);
                if (!samePost) continue;
                other.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
                other.AttachmentTargetId = 0;
                if (other.IsInTransit) { other.Status = WarGeneralStatus.Ready; other.TransitEtaS = 0f; }
                model.RemoveEffectsBySource(WarGeneralCatalog.EffectSourceKey(other.Id));
            }
        }

        model.RemoveEffectsBySource(WarGeneralCatalog.EffectSourceKey(g.Id));
        g.AttachmentKind = kind;
        g.AttachmentTargetId = resolvedTargetId;
        g.DestX = destX;
        g.DestZ = destZ;

        if (kind == WarGeneralAttachmentKind.Unassigned)
        {
            g.Status = WarGeneralStatus.Ready;
            g.TransitEtaS = 0f;
            EnsureSideGeneralsAndEffects(model);
            model.MarkTopologyDirty();
            return new WarOrderResult(true, $"{g.RankTitle} {g.Name} returned to reserve");
        }

        float eta = instant
            ? 0f
            : MathF.Max(
                requiresAirTransit ? WarGeneralCatalog.MinAirTransitSeconds : WarGeneralCatalog.MinRoadTransitSeconds,
                WarGeneralCatalog.ComputeTransitSeconds(g.X, g.Z, destX, destZ, requiresAirTransit));
        if (eta <= 0f)
        {
            g.Status = WarGeneralStatus.Ready;
            g.X = destX;
            g.Z = destZ;
            g.TransitEtaS = 0f;
            EnsureSideGeneralsAndEffects(model);
            model.MarkTopologyDirty();
            return new WarOrderResult(true, $"{g.RankTitle} {g.Name} assumed command of {targetLabel}");
        }

        g.Status = requiresAirTransit ? WarGeneralStatus.InTransitAir : WarGeneralStatus.InTransitRoad;
        g.TransitEtaS = eta;
        EnsureSideGeneralsAndEffects(model);
        model.MarkTopologyDirty();
        return new WarOrderResult(true, $"{g.RankTitle} {g.Name} en route to {targetLabel} ({(requiresAirTransit ? "airlift" : "convoy")})");
    }

    public static bool TickGeneralTransits(WarModel model, float dt)
    {
        if (model == null || dt <= 0f || !float.IsFinite(dt)) return false;
        bool changed = false;
        IReadOnlyList<WarGeneral> all = model.Generals;
        for (int i = 0; i < all.Count; i++)
        {
            WarGeneral g = all[i];
            if (!g.IsInTransit) continue;
            float prevEta = g.TransitEtaS;
            float nextEta = MathF.Max(0f, prevEta - dt);
            if (g.PhysicalUnitId == 0 && prevEta > 1e-3f)
            {
                float frac = Math.Clamp(dt / prevEta, 0f, 1f);
                g.X += (g.DestX - g.X) * frac;
                g.Z += (g.DestZ - g.Z) * frac;
            }
            g.TransitEtaS = nextEta;
            changed = true;
            if (nextEta <= 0f)
                CompleteGeneralTransit(model, g.Id);
        }
        if (changed) model.MarkDirty();
        return changed;
    }

    public static bool CompleteGeneralTransit(WarModel model, int generalId)
    {
        if (model == null) return false;
        WarGeneral g = model.FindGeneral(generalId);
        if (g == null || !g.IsAlive) return false;
        g.Status = WarGeneralStatus.Ready;
        g.X = g.DestX;
        g.Z = g.DestZ;
        g.TransitEtaS = 0f;
        EnsureSideGeneralsAndEffects(model);
        model.MarkTopologyDirty();
        return true;
    }

    public static bool MarkGeneralKia(WarModel model, int generalId, byte killerSide = 0)
    {
        if (model == null) return false;
        WarGeneral g = model.FindGeneral(generalId);
        if (g == null || !g.IsAlive) return false;

        int frozenSectorId = g.AttachmentKind == WarGeneralAttachmentKind.Sector
            ? g.AttachmentTargetId
            : g.AttachmentKind == WarGeneralAttachmentKind.Group && model.TryGetGroup(g.AttachmentTargetId, out BattleGroup grp)
                ? grp.AssignedSectorId
                : 0;

        model.RemoveEffectsBySource(WarGeneralCatalog.EffectSourceKey(g.Id));
        g.Status = WarGeneralStatus.Kia;
        g.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
        g.AttachmentTargetId = 0;
        g.TransitEtaS = 0f;
        g.PhysicalUnitId = 0;
        g.SpottedByMask = 0;

        if (frozenSectorId > 0)
            model.FreezeSector(g.Side, frozenSectorId, HqFreezeSeconds);

        string vipTag = "vip:" + g.Id;
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Status == WarContractStatus.Completed) continue;
            if (c.Kind == WarContractKind.VipStrike && string.Equals(c.SourceTag, vipTag, StringComparison.Ordinal))
            {
                c.Status = WarContractStatus.Completed;
                c.Progress = 1f;
                c.ExpiresAt = MathF.Min(c.ExpiresAt, model.GameTime + 20f);
            }
        }

        model.MarkTopologyDirty();
        return true;
    }

    public static bool IsFrozen(WarModel model, byte side, int sectorId) =>
        model != null && side != 0 && sectorId > 0 && model.IsSectorFrozen(side, sectorId);

    private static bool ValidateGeneralTarget(
        WarModel model, WarGeneral g, out WarEffectTargetKind effKind, out int effTargetId, out bool matchesSpecialty)
    {
        effKind = WarEffectTargetKind.Side;
        effTargetId = g.Side;
        matchesSpecialty = true;
        switch (g.AttachmentKind)
        {
            case WarGeneralAttachmentKind.TheaterHq:
                return ResolveTheaterHqZone(model, g.Side, g.AttachmentTargetId) != null;
            case WarGeneralAttachmentKind.Sector:
                if (!model.TryGetSector(g.AttachmentTargetId, out Sector sec)) return false;
                bool hasFactoryOrPlant = sec.FactoryCount > 0 || sec.PlantStandingMask != 0;
                bool hasUrbanOrHub = sec.AirbaseCount > 0 || sec.PortCount > 0 || sec.UrbanTier > 0;
                matchesSpecialty = WarGeneralCatalog.MatchesSectorSpecialty(g.Id, hasFactoryOrPlant, hasUrbanOrHub);
                effKind = WarEffectTargetKind.Sector;
                effTargetId = sec.Id;
                return true;
            case WarGeneralAttachmentKind.Group:
                BattleGroup grp = model.FindGroup(g.AttachmentTargetId);
                if (grp == null || grp.Side != g.Side || grp.AliveCount <= 0) return false;
                effKind = WarEffectTargetKind.Group;
                effTargetId = grp.Id;
                return true;
            default:
                return false;
        }
    }

    private static Zone ResolveSectorPost(WarModel model, byte side, Sector sec)
    {
        Zone best = null;
        for (int i = 0; i < sec.ZoneIds.Length; i++)
        {
            if (!model.TryGetZone(sec.ZoneIds[i], out Zone z) || z.Owner != side) continue;
            if (best == null || z.Strength > best.Strength) best = z;
        }
        return best ?? CommandPost(model, side, sec.AnchorZoneId);
    }

    private static Zone ResolveTheaterHqZone(WarModel model, byte side, int preferredZoneId)
    {
        if (preferredZoneId > 0 && model.TryGetZone(preferredZoneId, out Zone pref) && pref.Owner == side)
            return pref;
        Zone fallback = null;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            if (z.Kind == WarZoneKind.Airbase) return z;
            fallback ??= z;
        }
        return fallback;
    }

    public static Zone CommandPost(WarModel model, byte side, int zoneId)
    {
        if (!model.TryGetZone(zoneId, out Zone town) || town.Owner == side) return town;
        Zone post = null;
        for (int i = 0; i < town.LinkIds.Length; i++)
            if (model.LeadsAcross(town.LinkIds[i], side) && model.TryGetLink(town.LinkIds[i], out Link road) &&
                model.TryGetZone(road.ZoneA == zoneId ? road.ZoneB : road.ZoneA, out Zone from) &&
                (post == null || from.Strength > post.Strength)) post = from;
        return post ?? model.NearestOwnTown(side, town.X, town.Z);
    }

    public static void TickTrenches(WarModel model, float dt)
    {
        if (model == null || dt <= 0f) return;
        bool holdKeysBuilt = false;
        bool speedIndexBuilt = false;
        bool activeTrenchesBuilt = false;
        HashSet<(int RoadId, int ZoneId, byte Side)> holdKeys = null;
        Dictionary<long, WarModel.WarStatAccum> speedIndex = null;
        HashSet<string> activeTrenches = null;

        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (l.IsSeaOrAirFallback || !model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
            float holdSpeed = 0f;
            if (za.Owner != 0 && zb.Owner != 0 && za.Owner != zb.Owner)
            {
                if (!holdKeysBuilt)
                {
                    holdKeysBuilt = true;
                    holdKeys = tSettledHoldKeys ??= new HashSet<(int RoadId, int ZoneId, byte Side)>(32);
                    holdKeys.Clear();
                    for (int gIdx = 0; gIdx < model.Groups.Count; gIdx++)
                    {
                        BattleGroup g = model.Groups[gIdx];
                        if (g.IsSettledHold && g.AliveCount > 0 && g.RoadId != 0)
                            holdKeys.Add((g.RoadId, g.TargetZoneId, g.Side));
                    }
                }
                if (holdKeys.Count > 0)
                {
                    bool digA = holdKeys.Contains((l.Id, za.Id, za.Owner));
                    bool digB = holdKeys.Contains((l.Id, zb.Id, zb.Owner));
                    if (digA || digB)
                    {
                        if (!speedIndexBuilt)
                        {
                            speedIndexBuilt = true;
                            speedIndex = tTrenchSpeedIndex ??= new Dictionary<long, WarModel.WarStatAccum>(16);
                            model.IndexEffectStat("trench_speed", speedIndex);
                        }
                        float speedA = digA ? DigSpeed(model, za, speedIndex) : 0f;
                        float speedB = digB ? DigSpeed(model, zb, speedIndex) : 0f;
                        holdSpeed = MathF.Max(speedA, speedB);
                    }
                }
            }
            float prev = l.EntrenchProgress;
            float next = Zone.Clamp01(prev + (holdSpeed > 0f ? TrenchBuildPerSec * holdSpeed : -TrenchDecayPerSec) * dt);
            model.UpdateLinkEntrench(l.Id, next);
            if (next >= TrenchThreshold)
            {
                if (!activeTrenchesBuilt) { activeTrenchesBuilt = true; activeTrenches = BuildActiveTrenchSources(model); }
                string src = GetTrenchSourceKey(l.Id);
                if (activeTrenches.Add(src))
                    AddEff(model, src, WarEffectTargetKind.Link, l.Id, "defense", WarEffectOp.Multiply, TrenchDefenseFactor, float.PositiveInfinity, "Entrenched Hold");
            }
            else if (prev >= TrenchThreshold)
            {
                if (!activeTrenchesBuilt) { activeTrenchesBuilt = true; activeTrenches = BuildActiveTrenchSources(model); }
                string src = GetTrenchSourceKey(l.Id);
                if (activeTrenches.Remove(src))
                    model.RemoveEffectsBySource(src);
            }
        }
    }

    private static HashSet<string> BuildActiveTrenchSources(WarModel model)
    {
        HashSet<string> set = tActiveTrenchSources ??= new HashSet<string>(32, StringComparer.Ordinal);
        set.Clear();
        for (int i = 0; i < model.Effects.Count; i++)
        {
            string src = model.Effects[i]?.SourceId;
            if (!string.IsNullOrEmpty(src) && src.StartsWith("trench:link:", StringComparison.Ordinal))
                set.Add(src);
        }
        return set;
    }

    private static float DigSpeed(WarModel model, Zone town, Dictionary<long, WarModel.WarStatAccum> speedIndex)
    {
        int secId = model.TryGetSectorOfZone(town.Id, out Sector sec) ? sec.Id : 0;
        if (secId > 0 && IsFrozen(model, town.Owner, secId)) return 0f;
        float sideSpeed = WarModel.EvalIndexed(speedIndex, WarEffectTargetKind.Side, town.Owner, 1f, out _);
        float secSpeed = secId > 0 ? WarModel.EvalIndexed(speedIndex, WarEffectTargetKind.Sector, secId, 1f, out _) : 1f;
        return Math.Clamp(sideSpeed * secSpeed, 0.5f, 4f);
    }

    private static string GetGeneralEffectSourceKey(int generalId)
    {
        Dictionary<int, string> cache = tGeneralEffectKeys ??= new Dictionary<int, string>(16);
        if (!cache.TryGetValue(generalId, out string key))
            cache[generalId] = key = WarGeneralCatalog.EffectSourceKey(generalId);
        return key;
    }

    private static string GetTrenchSourceKey(int linkId)
    {
        Dictionary<int, string> cache = tTrenchKeys ??= new Dictionary<int, string>(64);
        if (!cache.TryGetValue(linkId, out string key))
            cache[linkId] = key = "trench:link:" + linkId;
        return key;
    }

    public static bool IsEscortEarned(WarModel m, WarContract c) =>
        c.Escorted && m.TryGetLink(c.TargetLinkId, out Link l) &&
        m.TryGetZone(l.ZoneA, out Zone a) && a.Owner == c.Side &&
        m.TryGetZone(l.ZoneB, out Zone b) && b.Owner == c.Side;

    /// <summary>
    /// Sector-driven pilot sortie contracts (flat payouts, zero morale multiplier, live ZoneGarrisonManager siege check).
    /// </summary>
    public static void TickContracts(WarModel model, Func<int, bool> hasLiveUrbanNests = null)
    {
        if (model == null || !model.HasGraph) return;
        for (int i = model.Contracts.Count - 1; i >= 0; i--)
        {
            WarContract c = model.Contracts[i];
            if (model.GameTime < c.ExpiresAt) continue;
            if (c.Status == WarContractStatus.Active) model.LapsedContracts.Add(c);
            model.RemoveContract(c.Id);
        }

        List<byte> sides = tSides ??= new List<byte>(4);
        model.CollectOwnersInto(sides);
        HashSet<int> seadIds = tSeadIds ??= new HashSet<int>(8);
        HashSet<int> casIds = tCasIds ??= new HashSet<int>(8);
        HashSet<int> escortIds = tEscortIds ??= new HashSet<int>(8);
        HashSet<int> interdictIds = tInterdictIds ??= new HashSet<int>(8);
        HashSet<int> escortSectors = tEscortSectors ??= new HashSet<int>(8);
        HashSet<int> interdictSectors = tInterdictSectors ??= new HashSet<int>(8);
        HashSet<int> siegeIds = tSiegeIds ??= new HashSet<int>(8);
        HashSet<int> vipIds = tVipIds ??= new HashSet<int>(8);
        HashSet<int> plantIds = tPlantIds ??= new HashSet<int>(8);
        HashSet<int> opsZones = tOpsContractZones ??= new HashSet<int>(8);
        HashSet<string> huntSuffixes = tHuntSuffixes ??= new HashSet<string>(8, StringComparer.Ordinal);

        for (int sIdx = 0; sIdx < sides.Count; sIdx++)
        {
            byte side = sides[sIdx];
            int count = 0;
            for (int i = 0; i < model.Contracts.Count; i++)
                if (model.Contracts[i].Side == side && model.Contracts[i].Status != WarContractStatus.Completed) count++;
            if (count >= 6) continue;

            seadIds.Clear(); casIds.Clear(); escortIds.Clear(); interdictIds.Clear();
            escortSectors.Clear(); interdictSectors.Clear();
            siegeIds.Clear(); vipIds.Clear(); plantIds.Clear(); opsZones.Clear(); huntSuffixes.Clear();

            for (int i = 0; i < model.Contracts.Count; i++)
            {
                WarContract c = model.Contracts[i];
                if (c.Side != side) continue;
                if (c.Status != WarContractStatus.Completed)
                {
                    if (c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof)
                        opsZones.Add(c.TargetZoneId);
                    else if (c.Kind == WarContractKind.ConvoyEscort && c.SectorId > 0)
                        escortSectors.Add(c.SectorId);
                    else if (c.Kind == WarContractKind.ConvoyInterdict && c.SectorId > 0)
                        interdictSectors.Add(c.SectorId);
                }
                string tag = c.SourceTag;
                if (string.IsNullOrEmpty(tag)) continue;
                if (TryParseTagId(tag, "sead:", out int id)) seadIds.Add(id);
                else if (TryParseTagId(tag, "cas:", out id)) casIds.Add(id);
                else if (TryParseTagId(tag, "escort:", out id)) escortIds.Add(id);
                else if (TryParseTagId(tag, "interdict:", out id)) interdictIds.Add(id);
                else if (TryParseTagId(tag, "siege:", out id)) siegeIds.Add(id);
                else if (TryParseTagId(tag, "vip:", out id)) vipIds.Add(id);
                else if (TryParseTagId(tag, "plant:", out id)) plantIds.Add(id);
                else if (tag.StartsWith("hunt:", StringComparison.Ordinal)) huntSuffixes.Add(tag.Substring(5));
            }

            // 1. Contested or attacked sectors -> SEAD & CAS.
            for (int i = 0; i < model.Sectors.Count && count < 6; i++)
            {
                Sector sec = model.Sectors[i];
                bool friendlyAttack = HasGroupOrderInSector(model, side, sec.Id, WarSectorOrderKind.Attack);
                if (!sec.IsContested && !friendlyAttack) continue;
                Zone target = FirstEnemyZone(model, side, sec) ?? (model.TryGetZone(sec.AnchorZoneId, out Zone az) ? az : null);
                if (target == null) continue;
                if (seadIds.Add(sec.Id) && target.Owner != side)
                {
                    AddContract(model, side, WarContractKind.Sead, target.Id, 0, sec.Id, $"sead:{sec.Id}",
                        $"SEAD {sec.Name}", $"Suppress defenses in {sec.Name}.", target.Name, target.X, target.Z,
                        Math.Max(2500f, target.RadiusM), 75, 75, model.GameTime + 600f);
                    count++;
                }
                if (count < 6 && casIds.Add(sec.Id))
                {
                    AddContract(model, side, WarContractKind.Cas, target.Id, 0, sec.Id, $"cas:{sec.Id}",
                        $"CAS {sec.Name}", $"Close air support for army groups in {sec.Name}.", target.Name, target.X, target.Z,
                        Math.Max(2500f, target.RadiusM), 85, 85, model.GameTime + 480f);
                    count++;
                }
            }

            // 2. Enemy standing resource plants inside hostile sectors -> PlantStrike (Kind=9).
            for (int i = 0; i < model.Sectors.Count && count < 6; i++)
            {
                Sector sec = model.Sectors[i];
                if (sec.Owner == 0 || sec.Owner == side || sec.PlantStandingMask == 0 || !plantIds.Add(sec.Id)) continue;
                string plantLabel = FirstStandingPlantLabel(sec.PlantStandingMask);
                AddContract(model, side, WarContractKind.PlantStrike, sec.AnchorZoneId, 0, sec.Id, $"plant:{sec.Id}",
                    $"Strike {plantLabel} ({sec.Name})", $"Destroy enemy {plantLabel} in {sec.Name}.",
                    sec.Name, sec.CenterX, sec.CenterZ, 3500f, 140, 140, model.GameTime + 600f);
                count++;
            }

            // 3. Exposed inter-sector feeding links -> ConvoyEscort / ConvoyInterdict (deduped by sector & link).
            for (int i = 0; i < model.SectorLinks.Count && count < 6; i++)
            {
                SectorLink sl = model.SectorLinks[i];
                if (sl.IsSeaOrAirOnly || sl.ZoneLinkIds.Length == 0) continue;
                if (!model.TryGetSector(sl.SectorA, out Sector sa) || !model.TryGetSector(sl.SectorB, out Sector sb)) continue;
                bool bothOurs = sa.Owner == side && sb.Owner == side && (sa.IsContested || sb.IsContested);
                bool bothEnemy = sa.Owner != 0 && sb.Owner != 0 && sa.Owner == sb.Owner && sa.Owner != side;
                if (!bothOurs && !bothEnemy) continue;
                int linkId = sl.ZoneLinkIds[0];
                if (!model.TryGetLink(linkId, out Link l) || !model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
                int targetSec = bothOurs ? (sa.IsContested ? sa.Id : sb.Id) : sa.Id;
                if (!(bothOurs ? escortSectors : interdictSectors).Add(targetSec)) continue;
                if (!(bothOurs ? escortIds : interdictIds).Add(linkId)) continue;
                AddContract(model, side, bothOurs ? WarContractKind.ConvoyEscort : WarContractKind.ConvoyInterdict,
                    za.Id, linkId, targetSec, (bothOurs ? "escort:" : "interdict:") + linkId,
                    $"{(bothOurs ? "Escort" : "Interdict")} {sa.Code}-{sb.Code}",
                    $"{(bothOurs ? "Protect" : "Cut")} convoy between {sa.Name} and {sb.Name}.",
                    sa.Name, (za.X + zb.X) * 0.5f, (za.Z + zb.Z) * 0.5f, 3500f,
                    bothOurs ? 60 : 90, bothOurs ? 60 : 90, model.GameTime + 480f);
                count++;
            }

            // 4. Besieged urban zones (live ZoneGarrisonManager check) and frontline intact enemy Fortresses.
            if (hasLiveUrbanNests != null)
            {
                for (int i = 0; i < model.Zones.Count && count < 6; i++)
                {
                    Zone uz = model.Zones[i];
                    if (uz.Owner == 0 || uz.Owner == side || !hasLiveUrbanNests(uz.Id) || !siegeIds.Add(uz.Id)) continue;
                    int secId = model.TryGetSectorOfZone(uz.Id, out Sector us) ? us.Id : 0;
                    AddContract(model, side, WarContractKind.SiegeSupport, uz.Id, 0, secId, $"siege:{uz.Id}",
                        $"Siege {uz.Name}", $"Destroy urban strongpoints at {uz.Name}.",
                        uz.Name, uz.X, uz.Z, Math.Max(2200f, uz.RadiusM), 120, 120, model.GameTime + 540f);
                    count++;
                }
            }
            for (int i = 0; i < model.Sectors.Count && count < 6; i++)
            {
                Sector sec = model.Sectors[i];
                if (sec.Owner == 0 || sec.Owner == side || sec.AnchorKind != WarSectorAnchorKind.Fortress || !sec.FortressIntact) continue;
                if (!IsFrontlineOrAttacked(model, side, sec) || !siegeIds.Add(sec.AnchorZoneId)) continue;
                float fx = sec.FortressX != 0f || sec.FortressZ != 0f ? sec.FortressX : sec.CenterX;
                float fz = sec.FortressX != 0f || sec.FortressZ != 0f ? sec.FortressZ : sec.CenterZ;
                AddContract(model, side, WarContractKind.SiegeSupport, sec.AnchorZoneId, 0, sec.Id, $"siege:{sec.AnchorZoneId}",
                    $"Breach {sec.Name} Fortress", $"Destroy the Fortress anchor defending {sec.Name}.",
                    sec.Name, fx, fz, 2500f, 120, 120, model.GameTime + 540f);
                count++;
            }

            // 5. FOW-strict VIP Strike on spotted enemy generals.
            for (int i = 0; i < model.Generals.Count && count < 6; i++)
            {
                WarGeneral eg = model.Generals[i];
                if (eg.Side == side || !eg.IsAlive || !eg.IsSpottedBy(side) || !vipIds.Add(eg.Id)) continue;
                int secId = eg.AttachmentKind == WarGeneralAttachmentKind.Sector ? eg.AttachmentTargetId : 0;
                AddContract(model, side, WarContractKind.VipStrike, eg.AttachmentTargetId, 0, secId, $"vip:{eg.Id}",
                    $"VIP: {eg.RankTitle} {eg.Name}",
                    $"Eliminate spotted enemy commander {eg.Name} ({(eg.IsInTransit ? "in transit" : "at HQ")}).",
                    eg.Name, eg.X, eg.Z, 2200f, 180, 180, model.GameTime + 540f);
                count++;
            }

            // 6. Active hostile OPS sites targeting owned zones.
            for (int i = 0; i < model.Effects.Count && count < 6; i++)
            {
                Effect eff = model.Effects[i];
                if (string.IsNullOrEmpty(eff.SourceId) || !eff.SourceId.StartsWith("ops:", StringComparison.Ordinal) ||
                    eff.TargetKind != WarEffectTargetKind.Zone || !model.TryGetZone(eff.TargetId, out Zone ez) || ez.Owner != side) continue;
                if (TryParseOpsEmitterSide(eff.SourceId, out byte emitterSide) && emitterSide == side) continue;
                if (huntSuffixes.Contains(eff.SourceId) || opsZones.Contains(ez.Id)) continue;
                huntSuffixes.Add(eff.SourceId);
                opsZones.Add(ez.Id);
                bool space = IsSpaceOrSof(eff.SourceId);
                int secId = model.TryGetSectorOfZone(ez.Id, out Sector es) ? es.Id : 0;
                AddContract(model, side, space ? WarContractKind.InterceptAsatSof : WarContractKind.HuntOps, ez.Id, 0, secId,
                    "hunt:" + eff.SourceId,
                    space ? $"Intercept ASAT/SOF ({ez.Name})" : $"Hunt OPS Site ({ez.Name})",
                    $"Neutralize hostile {eff.Label} near {ez.Name}.", ez.Name, ez.X, ez.Z, 3500f,
                    110, 110, MathF.Min(eff.UntilGameTime, model.GameTime + 420f));
                count++;
            }
        }
    }

    public static void EmitOpsContract(WarModel model, byte emitterSide, int zoneId, string sourceLabel, float launcherX = float.NaN, float launcherZ = float.NaN)
    {
        if (model == null || !model.HasGraph || !model.TryGetZone(zoneId, out Zone z)) return;
        string lbl = string.IsNullOrWhiteSpace(sourceLabel) ? "EW Site" : sourceLabel;
        bool space = IsSpaceOrSof(lbl);
        bool located = float.IsFinite(launcherX) && float.IsFinite(launcherZ);
        int secId = model.TryGetSectorOfZone(zoneId, out Sector sec) ? sec.Id : 0;
        List<byte> sides = tSides ??= new List<byte>(4);
        model.CollectOwnersInto(sides);
        for (int sIdx = 0; sIdx < sides.Count; sIdx++)
        {
            byte s = sides[sIdx];
            if (s == emitterSide) continue;
            string tag = $"ops_alert:{emitterSide}:{zoneId}:{lbl}";
            if (!HasTag(model, s, tag) && !HasOpsContractForZone(model, s, zoneId))
                AddContract(model, s, space ? WarContractKind.InterceptAsatSof : WarContractKind.HuntOps, zoneId, 0, secId, tag,
                    space ? $"Intercept {lbl} ({z.Name})" : $"Hunt {lbl} ({z.Name})",
                    located ? $"Hostile {lbl} striking {z.Name}. Kill it at its firing point." : $"Hostile {lbl} active near {z.Name}.",
                    z.Name, located ? launcherX : z.X, located ? launcherZ : z.Z, 3500f, 100, 100, model.GameTime + 360f);
        }
    }

    internal static bool TryParseOpsEmitterSide(string sourceId, out byte emitterSide)
    {
        emitterSide = 0;
        if (string.IsNullOrEmpty(sourceId) || !sourceId.StartsWith("ops:", StringComparison.Ordinal)) return false;
        int secondColon = sourceId.IndexOf(':', 4);
        if (secondColon <= 4) return false;
        return byte.TryParse(sourceId.Substring(4, secondColon - 4), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out emitterSide) && emitterSide > 0;
    }

    internal static WarContract NearestHunt(WarModel m, byte side, float x, float z, bool offeredToo)
    {
        WarContract best = null;
        float nearest = float.MaxValue;
        for (int i = 0; i < m.Contracts.Count; i++)
        {
            WarContract c = m.Contracts[i];
            if (c.Side != side || c.Status == WarContractStatus.Completed ||
                (!offeredToo && c.Status != WarContractStatus.Active) ||
                (c.Kind != WarContractKind.HuntOps && c.Kind != WarContractKind.InterceptAsatSof)) continue;
            float dx = c.X - x, dz = c.Z - z, d = dx * dx + dz * dz;
            if (d < nearest) { nearest = d; best = c; }
        }
        return best;
    }

    private static bool IsFrontlineOrAttacked(WarModel model, byte side, Sector sec)
    {
        if (sec.IsContested || HasGroupOrderInSector(model, side, sec.Id, WarSectorOrderKind.Attack)) return true;
        for (int i = 0; i < sec.NeighborSectorIds.Length; i++)
            if (model.TryGetSector(sec.NeighborSectorIds[i], out Sector nb) && nb.Owner == side) return true;
        return false;
    }

    private static bool HasGroupOrderInSector(WarModel model, byte side, int sectorId, WarSectorOrderKind order)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side == side && g.AliveCount > 0 && g.AssignedSectorId == sectorId && g.SectorOrder == order)
                return true;
        }
        return false;
    }

    private static Zone FirstEnemyZone(WarModel model, byte side, Sector sec)
    {
        for (int i = 0; i < sec.ZoneIds.Length; i++)
            if (model.TryGetZone(sec.ZoneIds[i], out Zone z) && z.Owner != side) return z;
        return null;
    }

    private static string FirstStandingPlantLabel(byte mask)
    {
        for (int r = 0; r < 4; r++)
            if ((mask & (1 << r)) != 0)
                return WarResources.PlantName((WarResource)r);
        return "Plant";
    }

    private static void AddEff(WarModel m, string src, WarEffectTargetKind k, int tid, string stat, WarEffectOp op, float f, float until, string lbl) =>
        m.AddOrUpdateEffect(new Effect(m.AllocateEffectId(), src, k, tid, stat, op, f, until, lbl));

    private static bool IsSpaceOrSof(string text) =>
        text.IndexOf("sat", StringComparison.OrdinalIgnoreCase) >= 0 ||
        text.IndexOf("sof", StringComparison.OrdinalIgnoreCase) >= 0 ||
        text.IndexOf("pad", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool HasOpsContractForZone(WarModel m, byte side, int zoneId)
    {
        for (int i = 0; i < m.Contracts.Count; i++)
        {
            WarContract c = m.Contracts[i];
            if (c.Side == side && c.TargetZoneId == zoneId && c.Status != WarContractStatus.Completed &&
                (c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof))
                return true;
        }
        return false;
    }

    private static void AddContract(
        WarModel m, byte side, WarContractKind kind, int zid, int lid, int secId, string tag,
        string title, string detail, string tname, float x, float z, float rad, int money, int xp, float exp) =>
        m.UpsertContract(new WarContract(m.AllocateContractId(), side, kind, zid, lid, tag, title, detail, tname,
            x, z, rad, Math.Max(10, money), xp, exp, sectorId: secId));

    private static bool HasTag(WarModel m, byte side, string tag)
    {
        for (int i = 0; i < m.Contracts.Count; i++)
            if (m.Contracts[i].Side == side && string.Equals(m.Contracts[i].SourceTag, tag, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool TryParseTagId(string tag, string prefix, out int id)
    {
        if (tag.StartsWith(prefix, StringComparison.Ordinal))
            return int.TryParse(tag.AsSpan(prefix.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out id);
        id = 0;
        return false;
    }
}
