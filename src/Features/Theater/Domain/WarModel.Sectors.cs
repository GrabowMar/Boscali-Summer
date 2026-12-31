using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Sector partitioning, lookup, order, and client-side border geometry state for <see cref="WarModel"/>.
/// </summary>
internal sealed partial class WarModel
{
    private readonly List<Sector> sectors = new List<Sector>(16);
    private readonly Dictionary<int, Sector> sectorById = new Dictionary<int, Sector>(16);
    private readonly Dictionary<int, int> zoneToSectorId = new Dictionary<int, int>(64);
    private readonly List<SectorLink> sectorLinks = new List<SectorLink>(48);
    private readonly Dictionary<long, SectorLink> sectorLinkByPair = new Dictionary<long, SectorLink>(48);
    private readonly List<SectorSideOrder> sectorOrders = new List<SectorSideOrder>(32);
    private readonly Dictionary<int, WarSectorOrderKind> sectorOrderByKey = new Dictionary<int, WarSectorOrderKind>(32);
    private readonly Dictionary<int, float> sectorFrozenUntil = new Dictionary<int, float>(8);
    private readonly List<WarSectorView> sectorViews = new List<WarSectorView>(16);
    private readonly List<WarSectorLinkView> sectorLinkViews = new List<WarSectorLinkView>(48);
    private WarSectorBorderEdge[] cachedSectorBorders = Array.Empty<WarSectorBorderEdge>();
    private int cachedBorderGraphId = -1;
    private ControlTiles cachedBorderTiles;

    public IReadOnlyList<Sector> Sectors => sectors;
    public IReadOnlyList<SectorLink> SectorLinks => sectorLinks;
    public IReadOnlyList<SectorSideOrder> SectorOrders => sectorOrders;
    public IReadOnlyList<WarSectorBorderEdge> SectorBorders => cachedSectorBorders;

    public bool TryGetSector(int sectorId, out Sector sector) => sectorById.TryGetValue(sectorId, out sector);

    public bool TryGetSectorOfZone(int zoneId, out Sector sector)
    {
        if (zoneToSectorId.TryGetValue(zoneId, out int sid))
            return sectorById.TryGetValue(sid, out sector);
        sector = null;
        return false;
    }

    public int GetSectorIdOfZone(int zoneId) =>
        zoneToSectorId.TryGetValue(zoneId, out int sid) ? sid : 0;

    public bool TryGetSectorLink(int sectorA, int sectorB, out SectorLink link)
    {
        int lo = Math.Min(sectorA, sectorB), hi = Math.Max(sectorA, sectorB);
        return sectorLinkByPair.TryGetValue(((long)lo << 32) | (uint)hi, out link);
    }

    public WarSectorOrderKind GetSectorOrder(byte side, int sectorId) =>
        side != 0 && sectorId > 0 && sectorOrderByKey.TryGetValue(SectorOrderKey(side, sectorId), out WarSectorOrderKind kind)
            ? kind
            : WarSectorOrderKind.Garrison;

    public void SetSectorOrder(byte side, int sectorId, WarSectorOrderKind kind)
    {
        if (side == 0 || sectorId <= 0 || !sectorById.ContainsKey(sectorId)) return;
        int key = SectorOrderKey(side, sectorId);
        if (sectorOrderByKey.TryGetValue(key, out WarSectorOrderKind prev) && prev == kind) return;
        sectorOrderByKey[key] = kind;
        for (int i = 0; i < sectorOrders.Count; i++)
        {
            if (sectorOrders[i].Side == side && sectorOrders[i].SectorId == sectorId)
            {
                sectorOrders[i] = new SectorSideOrder(side, sectorId, kind);
                BumpRevision(topology: true);
                return;
            }
        }
        sectorOrders.Add(new SectorSideOrder(side, sectorId, kind));
        BumpRevision(topology: true);
    }

    internal static int SectorOrderKey(byte side, int sectorId) => sectorId * 16 + side;

    public bool IsSectorFrozen(byte side, int sectorId) =>
        side != 0 && sectorId > 0 &&
        sectorFrozenUntil.TryGetValue(SectorOrderKey(side, sectorId), out float until) &&
        GameTime < until;

    public void FreezeSector(byte side, int sectorId, float seconds)
    {
        if (side == 0 || sectorId <= 0 || seconds <= 0f || !float.IsFinite(seconds)) return;
        sectorFrozenUntil[SectorOrderKey(side, sectorId)] = MathF.Max(
            sectorFrozenUntil.TryGetValue(SectorOrderKey(side, sectorId), out float prev) ? prev : 0f,
            GameTime + seconds);
        BumpRevision(topology: true);
    }

    private void ClearSectors()
    {
        sectors.Clear();
        sectorById.Clear();
        zoneToSectorId.Clear();
        sectorLinks.Clear();
        sectorLinkByPair.Clear();
        sectorOrders.Clear();
        sectorOrderByKey.Clear();
        sectorFrozenUntil.Clear();
        sectorViews.Clear();
        sectorLinkViews.Clear();
        cachedSectorBorders = Array.Empty<WarSectorBorderEdge>();
        cachedBorderGraphId = -1;
        cachedBorderTiles = null;
    }

    private void RebuildSectorsFromGraph()
    {
        ApplyPartitionResult(WarSectorPartitioner.Partition(zones, links));
    }

    internal void ApplyPartitionResult(WarSectorPartitioner.PartitionResult part)
    {
        sectors.Clear();
        sectorById.Clear();
        zoneToSectorId.Clear();
        sectorLinks.Clear();
        sectorLinkByPair.Clear();
        sectorOrders.Clear();
        sectorOrderByKey.Clear();
        cachedSectorBorders = Array.Empty<WarSectorBorderEdge>();
        cachedBorderGraphId = -1;
        cachedBorderTiles = null;

        if (part == null) return;
        for (int i = 0; i < part.Sectors.Count; i++)
        {
            Sector s = part.Sectors[i];
            if (s == null || sectorById.ContainsKey(s.Id)) continue;
            sectors.Add(s);
            sectorById.Add(s.Id, s);
            for (int j = 0; j < s.ZoneIds.Length; j++)
                zoneToSectorId[s.ZoneIds[j]] = s.Id;
        }
        sectors.Sort((a, b) => a.Id.CompareTo(b.Id));

        for (int i = 0; i < part.SectorLinks.Count; i++)
        {
            SectorLink sl = part.SectorLinks[i];
            if (sl == null) continue;
            int lo = Math.Min(sl.SectorA, sl.SectorB), hi = Math.Max(sl.SectorA, sl.SectorB);
            long key = ((long)lo << 32) | (uint)hi;
            if (sectorLinkByPair.ContainsKey(key)) continue;
            sectorLinks.Add(sl);
            sectorLinkByPair.Add(key, sl);
        }
        sectorLinks.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    /// <summary>
    /// Refreshes derived sector supply, strength, contestation, link flows, and entrench progress.
    /// Does NOT flip ownership - call <see cref="StepSectorCaptures"/> for hysteresis flips.
    /// </summary>
    public void RefreshSectorRollups()
    {
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            float supSum = 0f, strSum = 0f;
            int ownedCount = 0;
            int distinctOwners = 0;
            byte firstOwner = 0;
            bool anyZoneBeingTaken = false;

            for (int j = 0; j < s.ZoneIds.Length; j++)
            {
                if (!zoneById.TryGetValue(s.ZoneIds[j], out Zone z)) continue;
                if (z.IsBeingTaken) anyZoneBeingTaken = true;
                if (z.Owner != 0)
                {
                    if (firstOwner == 0) { firstOwner = z.Owner; distinctOwners = 1; }
                    else if (z.Owner != firstOwner) distinctOwners = 2;
                }
                if (s.Owner != 0 && z.Owner == s.Owner)
                {
                    supSum += z.Supply;
                    strSum += z.Strength;
                    ownedCount++;
                }
                else if (s.Owner == 0)
                {
                    supSum += z.Supply;
                    strSum += z.Strength;
                    ownedCount++;
                }
            }

            s.Supply = ownedCount > 0 ? Zone.Clamp01(supSum / ownedCount) : 0f;
            s.Strength = ownedCount > 0 ? Zone.Clamp01(strSum / ownedCount) : 0f;
            s.IsContested = distinctOwners >= 2
                || (s.ContenderOwner != 0 && s.ContenderOwner != s.Owner && s.CaptureProgress01 > 0f)
                || anyZoneBeingTaken;
        }

        for (int i = 0; i < sectorLinks.Count; i++)
        {
            SectorLink sl = sectorLinks[i];
            float bestLandFlow = -1f, bestAnyFlow = 0f, maxEntrench = 0f;
            for (int j = 0; j < sl.ZoneLinkIds.Length; j++)
            {
                if (!linkById.TryGetValue(sl.ZoneLinkIds[j], out Link l)) continue;
                if (l.SupplyFlow > bestAnyFlow) bestAnyFlow = l.SupplyFlow;
                if (!l.IsSeaOrAirFallback && l.SupplyFlow > bestLandFlow) bestLandFlow = l.SupplyFlow;
                if (l.EntrenchProgress > maxEntrench) maxEntrench = l.EntrenchProgress;
            }
            sl.SupplyFlow = Zone.Clamp01(bestLandFlow >= 0f ? bestLandFlow : bestAnyFlow);
            sl.EntrenchProgress = Zone.Clamp01(maxEntrench);
        }
    }

    public bool StepSectorCaptures(float dtSeconds, float gameTime, List<(Sector Sector, byte PrevOwner, byte NewOwner)> flipsOut)
    {
        bool anyFlipped = false;
        flipsOut?.Clear();
        var memberZones = new List<Zone>(8);

        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            memberZones.Clear();
            for (int j = 0; j < s.ZoneIds.Length; j++)
                if (zoneById.TryGetValue(s.ZoneIds[j], out Zone z)) memberZones.Add(z);

            byte prevOwner = s.Owner;
            byte prevCand = s.ContenderOwner;
            float prevProg = s.CaptureProgress01;
            bool wasContested = s.IsContested;

            byte targetOwner = ZoneCaptureRules.EvaluateSectorTargetOwner(
                memberZones, s.AnchorZoneId, out bool allOwnedByTarget,
                s.AnchorKind == WarSectorAnchorKind.Fortress && s.FortressIntact, s.Owner);
            bool flipped = ZoneCaptureRules.StepSectorCapture(
                s, targetOwner, allOwnedByTarget, memberZones.Count, dtSeconds, gameTime);

            if (flipped)
            {
                anyFlipped = true;
                flipsOut?.Add((s, prevOwner, s.Owner));
                OnSectorOwnerChanged(s, prevOwner);
            }
            else if (s.ContenderOwner != prevCand || MathF.Abs(s.CaptureProgress01 - prevProg) >= 0.04f || s.IsContested != wasContested)
            {
                BumpRevision(topology: s.IsContested != wasContested || s.ContenderOwner != prevCand);
            }
        }
        return anyFlipped;
    }

    private void OnSectorOwnerChanged(Sector sector, byte lostBy)
    {
        // Reset stale sector orders for the two sides involved.
        if (lostBy != 0) RemoveSectorOrder(lostBy, sector.Id);
        if (sector.Owner != 0) RemoveSectorOrder(sector.Owner, sector.Id);

        // Retarget any non-attacking group whose sector just flipped away, or promote attackers to Garrison.
        for (int i = 0; i < groups.Count; i++)
        {
            BattleGroup g = groups[i];
            if (g.AssignedSectorId != sector.Id) continue;
            if (g.Side == sector.Owner && g.SectorOrder == WarSectorOrderKind.Attack)
            {
                g.SectorOrder = WarSectorOrderKind.Garrison;
                BumpRevision(counters: true);
            }
            else if (g.Side == lostBy && g.SectorOrder == WarSectorOrderKind.Reserve)
            {
                Sector fallback = NearestOwnSector(lostBy, g.X, g.Z);
                g.AssignedSectorId = fallback != null ? fallback.Id : 0;
                BumpRevision(counters: true);
            }
        }

        // Detach any general assigned to the lost sector (stays alive in reserve unless physically killed).
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral gen = generals[i];
            if (gen.Side == lostBy && gen.AttachmentKind == WarGeneralAttachmentKind.Sector && gen.AttachmentTargetId == sector.Id)
            {
                gen.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
                gen.AttachmentTargetId = 0;
                RemoveEffectsBySource(WarGeneralCatalog.EffectSourceKey(gen.Id));
            }
        }

        BumpRevision(topology: true, counters: true);
    }

    private void RemoveSectorOrder(byte side, int sectorId)
    {
        int key = SectorOrderKey(side, sectorId);
        if (!sectorOrderByKey.Remove(key)) return;
        for (int i = sectorOrders.Count - 1; i >= 0; i--)
        {
            if (sectorOrders[i].Side == side && sectorOrders[i].SectorId == sectorId)
                sectorOrders.RemoveAt(i);
        }
    }

    public Sector NearestOwnSector(byte side, float x, float z)
    {
        Sector best = null;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            if (s.Owner != side) continue;
            float dx = s.CenterX - x, dz = s.CenterZ - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; best = s; }
        }
        return best;
    }

    public void SyncSectorBorders(ControlTiles tiles)
    {
        if (tiles == null || sectors.Count == 0 || zones.Count == 0) return;
        if (ReferenceEquals(cachedBorderTiles, tiles) && cachedBorderGraphId == GraphId && cachedSectorBorders.Length > 0)
            return;

        int townCount = tiles.TownCount;
        if (townCount != zones.Count) return;

        var townSectors = new int[townCount];
        for (int i = 0; i < townCount; i++)
            townSectors[i] = GetSectorIdOfZone(zones[i].Id);

        int[] tileSectors = BoscaliSummer.Core.Ai.Strategic.SectorBorders.MapTilesToSectors(tiles, townSectors);
        cachedSectorBorders = BoscaliSummer.Core.Ai.Strategic.SectorBorders.Extract(tiles, tileSectors, smoothChaikin: true, includeCoast: false);
        cachedBorderTiles = tiles;
        cachedBorderGraphId = GraphId;
        cachedViewRevision = -1;
        cachedViewerRevision = -1;
    }

    public bool TryGetSectorView(int sectorId, out WarSectorView view)
    {
        PopulateSectorViews(localViewerSide);
        for (int i = 0; i < sectorViews.Count; i++)
        {
            if (sectorViews[i].Id == sectorId) { view = sectorViews[i]; return true; }
        }
        view = default;
        return false;
    }

    public bool TryGetSectorOfZoneView(int zoneId, out WarSectorView view)
    {
        int sid = GetSectorIdOfZone(zoneId);
        if (sid > 0) return TryGetSectorView(sid, out view);
        view = default;
        return false;
    }

    private void PopulateSectorViews(byte viewerSide)
    {
        sectorViews.Clear();
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            int friendlyZones = 0;
            for (int j = 0; j < s.ZoneIds.Length; j++)
            {
                if (viewerSide != 0 && zoneById.TryGetValue(s.ZoneIds[j], out Zone z) && z.Owner == viewerSide)
                    friendlyZones++;
            }

            int friendlyGroups = 0, friendlyUnits = 0, enemyGroups = 0;
            for (int g = 0; g < groups.Count; g++)
            {
                BattleGroup bg = groups[g];
                if (bg.AliveCount <= 0) continue;
                int bgSector = bg.AssignedSectorId > 0 ? bg.AssignedSectorId : GetSectorIdOfZone(bg.TargetZoneId);
                if (bgSector != s.Id) continue;
                if (viewerSide == 0 || bg.Side == viewerSide)
                {
                    friendlyGroups++;
                    friendlyUnits += bg.AliveCount;
                }
                else if (bg.IsSpottedBy(viewerSide))
                {
                    enemyGroups++;
                }
            }

            int assignedGenId = 0;
            for (int gi = 0; gi < generals.Count; gi++)
            {
                WarGeneral gen = generals[gi];
                if (!gen.IsAlive || gen.AttachmentKind != WarGeneralAttachmentKind.Sector || gen.AttachmentTargetId != s.Id)
                    continue;
                if (viewerSide == 0 || gen.Side == viewerSide || gen.IsSpottedBy(viewerSide))
                {
                    assignedGenId = gen.Id;
                    break;
                }
            }

            WarSectorOrderKind order = viewerSide != 0 ? GetSectorOrder(viewerSide, s.Id) : WarSectorOrderKind.Garrison;

            sectorViews.Add(new WarSectorView(
                s.Id,
                s.Code,
                s.Name,
                s.Archetype,
                s.BonusTag,
                s.ResourceMask,
                s.Owner,
                s.ContenderOwner,
                s.CaptureProgress01,
                s.IsContested,
                s.AnchorZoneId,
                CloneInts(s.ZoneIds),
                CloneInts(s.NeighborSectorIds),
                s.CenterX,
                s.CenterZ,
                s.Supply,
                s.Strength,
                friendlyZones,
                s.ZoneIds.Length,
                s.AirbaseCount,
                s.FactoryCount,
                s.PortCount,
                friendlyGroups,
                friendlyUnits,
                enemyGroups,
                assignedGenId,
                order,
                s.UrbanTier,
                s.HasTrenchLine,
                s.PlantMask,
                s.PlantStandingMask,
                s.PlantRebuildSec,
                s.Fuel,
                s.Munitions,
                s.Components,
                s.Nuclear,
                s.GdpMillions,
                s.ManpowerPerMin,
                s.FactoryIntact,
                s.FactoryDamaged,
                s.EconEfficiency01,
                s.UnderInterdiction,
                s.CashPerMin,
                s.AnchorKind,
                s.FortressIntact,
                s.FortressX,
                s.FortressZ,
                s.FortressRebuildSec));
        }

        sectorLinkViews.Clear();
        for (int i = 0; i < sectorLinks.Count; i++)
        {
            SectorLink sl = sectorLinks[i];
            sectorById.TryGetValue(sl.SectorA, out Sector sa);
            sectorById.TryGetValue(sl.SectorB, out Sector sb);
            bool frontline = sa != null && sb != null && sa.Owner != 0 && sb.Owner != 0 && sa.Owner != sb.Owner;
            bool showConvoy = sl.HasActiveConvoy && (viewerSide == 0 || sl.ActiveConvoySide == viewerSide);
            sectorLinkViews.Add(new WarSectorLinkView(
                sl.Id, sl.SectorA, sl.SectorB, sl.ShortestLengthM, sl.SupplyFlow,
                sl.IsSeaOrAirOnly, frontline, sl.EntrenchProgress, CloneInts(sl.ZoneLinkIds),
                sl.InterdictedUntil, showConvoy, showConvoy ? sl.ActiveConvoySide : (byte)0));
        }
    }

    internal SectorStaticSnapshot[] ExportStaticSectors()
    {
        if (sectors.Count == 0) return Array.Empty<SectorStaticSnapshot>();
        var list = new SectorStaticSnapshot[sectors.Count];
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            list[i] = new SectorStaticSnapshot
            {
                Id = s.Id,
                Code = s.Code,
                Name = s.Name,
                StructuralArchetype = s.StructuralArchetype,
                AnchorZoneId = s.AnchorZoneId,
                AnchorKind = s.AnchorKind,
                ZoneIds = CloneInts(s.ZoneIds),
                NeighborSectorIds = CloneInts(s.NeighborSectorIds),
                CenterX = s.CenterX,
                CenterZ = s.CenterZ,
                AirbaseCount = s.AirbaseCount,
                FactoryCount = s.FactoryCount,
                PortCount = s.PortCount,
            };
        }
        return list;
    }

    internal SectorLinkStaticSnapshot[] ExportStaticSectorLinks()
    {
        if (sectorLinks.Count == 0) return Array.Empty<SectorLinkStaticSnapshot>();
        var list = new SectorLinkStaticSnapshot[sectorLinks.Count];
        for (int i = 0; i < sectorLinks.Count; i++)
        {
            SectorLink sl = sectorLinks[i];
            list[i] = new SectorLinkStaticSnapshot
            {
                Id = sl.Id,
                SectorA = sl.SectorA,
                SectorB = sl.SectorB,
                ShortestLengthM = sl.ShortestLengthM,
                IsSeaOrAirOnly = sl.IsSeaOrAirOnly,
                ZoneLinkIds = CloneInts(sl.ZoneLinkIds),
            };
        }
        return list;
    }

    internal WarSectorSnapshot[] ExportDynamicSectors(byte viewerSide = 0)
    {
        if (sectors.Count == 0) return Array.Empty<WarSectorSnapshot>();
        var list = new WarSectorSnapshot[sectors.Count];
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            list[i] = new WarSectorSnapshot
            {
                Id = s.Id,
                Archetype = s.Archetype,
                BonusTag = s.BonusTag,
                Owner = s.Owner,
                ContenderOwner = s.ContenderOwner,
                CaptureProgress01 = s.CaptureProgress01,
                IsContested = s.IsContested,
                Supply01 = s.Supply,
                Strength01 = s.Strength,
                UrbanTier = s.UrbanTier,
                HasTrenchLine = s.HasTrenchLine,
                ResourceMask = s.ResourceMask,
                PlantMask = s.PlantMask,
                PlantStandingMask = s.PlantStandingMask,
                PlantRebuildSec = s.PlantRebuildSec,
                Fuel = s.Fuel,
                Munitions = s.Munitions,
                Components = s.Components,
                Nuclear = s.Nuclear,
                GdpMillions = s.GdpMillions,
                ManpowerPerMin = s.ManpowerPerMin,
                CashPerMin = s.CashPerMin,
                FactoryIntact = s.FactoryIntact,
                FactoryDamaged = s.FactoryDamaged,
                EconEfficiency01 = s.EconEfficiency01,
                UnderInterdiction = s.UnderInterdiction,
                FortressIntact = s.FortressIntact,
                FortressX = s.FortressX,
                FortressZ = s.FortressZ,
                FortressRebuildSec = s.FortressRebuildSec,
            };
        }
        return list;
    }

    internal WarSectorOrderSnapshot[] ExportSectorOrders()
    {
        if (sectorOrders.Count == 0) return Array.Empty<WarSectorOrderSnapshot>();
        var list = new WarSectorOrderSnapshot[sectorOrders.Count];
        for (int i = 0; i < sectorOrders.Count; i++)
        {
            SectorSideOrder o = sectorOrders[i];
            list[i] = new WarSectorOrderSnapshot { Side = o.Side, SectorId = o.SectorId, Order = o.Kind };
        }
        return list;
    }

    internal void ApplyDynamicSectors(WarSectorSnapshot[] list)
    {
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarSectorSnapshot ss = list[i];
            if (!sectorById.TryGetValue(ss.Id, out Sector s)) continue;
            s.Archetype = ss.Archetype;
            s.BonusTag = ss.BonusTag ?? string.Empty;
            s.Owner = ss.Owner;
            s.ContenderOwner = ss.ContenderOwner;
            s.CaptureProgress01 = Zone.Clamp01(ss.CaptureProgress01);
            s.IsContested = ss.IsContested;
            s.Supply = Zone.Clamp01(ss.Supply01);
            s.Strength = Zone.Clamp01(ss.Strength01);
            s.UrbanTier = ss.UrbanTier;
            s.HasTrenchLine = ss.HasTrenchLine;
            s.ResourceMask = ss.ResourceMask;
            s.PlantMask = ss.PlantMask;
            s.PlantStandingMask = ss.PlantStandingMask;
            s.PlantRebuildSec = ss.PlantRebuildSec;
            s.Fuel = ss.Fuel;
            s.Munitions = ss.Munitions;
            s.Components = ss.Components;
            s.Nuclear = ss.Nuclear;
            s.GdpMillions = ss.GdpMillions;
            s.ManpowerPerMin = ss.ManpowerPerMin;
            s.CashPerMin = ss.CashPerMin;
            s.FactoryIntact = ss.FactoryIntact;
            s.FactoryDamaged = ss.FactoryDamaged;
            s.EconEfficiency01 = ss.EconEfficiency01 > 0f ? ss.EconEfficiency01 : 1f;
            s.UnderInterdiction = ss.UnderInterdiction;
            s.FortressIntact = ss.FortressIntact;
            if (float.IsFinite(ss.FortressX)) s.FortressX = ss.FortressX;
            if (float.IsFinite(ss.FortressZ)) s.FortressZ = ss.FortressZ;
            s.FortressRebuildSec = ss.FortressRebuildSec;
        }
        RefreshSectorRollups();
    }

    internal void ApplySectorOrders(WarSectorOrderSnapshot[] list)
    {
        sectorOrders.Clear();
        sectorOrderByKey.Clear();
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarSectorOrderSnapshot os = list[i];
            if (os.Side == 0 || !sectorById.ContainsKey(os.SectorId)) continue;
            sectorOrders.Add(new SectorSideOrder(os.Side, os.SectorId, os.Order));
            sectorOrderByKey[SectorOrderKey(os.Side, os.SectorId)] = os.Order;
        }
    }
}
