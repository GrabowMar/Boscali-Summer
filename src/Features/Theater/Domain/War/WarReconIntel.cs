using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>
/// Fog-of-War recon intelligence domain. Tracks per-side observed zone estimates,
/// decays stale observations over time, and strictly filters enemy general sightings so unspotted HQs never leak.
/// </summary>
internal static class WarReconIntel
{
    public const float ConfidenceDecayPerSecond = 0.0025f;
    public const float MinDecayedConfidence = 0.10f;

    public static void RecordObservation(
        WarModel model,
        byte viewerSide,
        int zoneId,
        int observedUnits,
        float confidence01,
        byte trenchStage = 0,
        byte urbanTier = 0,
        int intactNests = 0,
        int initialNests = 0)
    {
        if (model == null || viewerSide == 0 || zoneId <= 0) return;
        float conf = Zone.Clamp01(confidence01);
        int obs = Math.Max(0, observedUnits);
        ComputeEstimateBand(obs, conf, out int minEst, out int maxEst);

        WarReconZone existing = model.FindReconZone(viewerSide, zoneId);
        if (existing == null)
        {
            model.UpsertReconZone(new WarReconZone(
                viewerSide,
                zoneId,
                minEst,
                maxEst,
                model.GameTime,
                conf,
                trenchStage,
                urbanTier,
                Math.Max(0, intactNests),
                Math.Max(0, initialNests)));
            return;
        }

        existing.EstimatedUnitsMin = minEst;
        existing.EstimatedUnitsMax = maxEst;
        existing.LastObservedGameTime = model.GameTime;
        existing.Confidence01 = MathF.Max(existing.Confidence01, conf);
        existing.TrenchStage = trenchStage;
        existing.UrbanTier = urbanTier;
        existing.IntactNests = Math.Max(0, intactNests);
        existing.InitialNests = Math.Max(0, initialNests);
        model.MarkDirty();
    }

    public static bool DecayRecon(WarModel model, float dtSeconds)
    {
        if (model == null || dtSeconds <= 0f || !float.IsFinite(dtSeconds)) return false;
        bool changed = false;
        IReadOnlyList<WarReconZone> list = model.ReconZones;
        for (int i = 0; i < list.Count; i++)
        {
            WarReconZone rz = list[i];
            if (model.TryGetZone(rz.ZoneId, out Zone z) && z.Owner == rz.ViewerSide)
                continue;

            float nextConf = MathF.Max(MinDecayedConfidence, rz.Confidence01 - ConfidenceDecayPerSecond * dtSeconds);
            if (MathF.Abs(nextConf - rz.Confidence01) <= 1e-4f) continue;

            rz.Confidence01 = nextConf;
            int mid = (rz.EstimatedUnitsMin + rz.EstimatedUnitsMax) / 2;
            ComputeEstimateBand(mid, nextConf, out int minEst, out int maxEst);
            rz.EstimatedUnitsMin = Math.Min(rz.EstimatedUnitsMin, minEst);
            rz.EstimatedUnitsMax = Math.Max(rz.EstimatedUnitsMax, maxEst);
            changed = true;
        }
        if (changed) model.MarkDirty();
        return changed;
    }

    public static bool SetGeneralSpotted(WarModel model, int generalId, byte spotterSide, bool spotted)
    {
        if (model == null || spotterSide == 0) return false;
        WarGeneral g = model.FindGeneral(generalId);
        if (g == null || g.Side == spotterSide || !g.IsAlive) return false;
        bool was = g.IsSpottedBy(spotterSide);
        if (was == spotted)
        {
            if (spotted) g.LastSpottedGameTime = model.GameTime;
            return false;
        }
        g.SetSpottedBy(spotterSide, spotted);
        if (spotted) g.LastSpottedGameTime = model.GameTime;
        model.MarkDirty();
        return true;
    }

    public static WarIntelFowView BuildIntelFowView(WarModel model, byte viewerSide)
    {
        if (model == null || viewerSide == 0)
            return WarIntelFowView.Empty;

        var reconList = new List<WarReconZoneView>(16);
        IReadOnlyList<WarReconZone> allRecon = model.ReconZones;
        for (int i = 0; i < allRecon.Count; i++)
        {
            WarReconZone rz = allRecon[i];
            if (rz.ViewerSide == viewerSide)
                reconList.Add(rz.ToView());
        }

        var spottedList = new List<WarSpottedGeneralView>(8);
        IReadOnlyList<WarGeneral> allGenerals = model.Generals;
        for (int i = 0; i < allGenerals.Count; i++)
        {
            WarGeneral g = allGenerals[i];
            if (g.Side == viewerSide || !g.IsAlive || !g.IsSpottedBy(viewerSide)) continue;
            spottedList.Add(new WarSpottedGeneralView(
                g.Id,
                g.Side,
                g.Name,
                g.X,
                g.Z,
                g.LastSpottedGameTime,
                g.IsInTransit));
        }

        return new WarIntelFowView(
            viewerSide,
            reconList.Count > 0 ? reconList.ToArray() : Array.Empty<WarReconZoneView>(),
            spottedList.Count > 0 ? spottedList.ToArray() : Array.Empty<WarSpottedGeneralView>(),
            model.GetAssetsIntelForSide(viewerSide));
    }

    public static WarGeneralView[] BuildGeneralsView(WarModel model, byte targetSide, byte viewerSide)
    {
        if (model == null || targetSide == 0)
            return Array.Empty<WarGeneralView>();

        var list = new List<WarGeneralView>(WarGeneralCatalog.RosterSizePerSide);
        IReadOnlyList<WarGeneral> all = model.Generals;
        bool ownSide = viewerSide == 0 || viewerSide == targetSide;
        for (int i = 0; i < all.Count; i++)
        {
            WarGeneral g = all[i];
            if (g.Side != targetSide) continue;
            if (!ownSide && !g.IsSpottedBy(viewerSide)) continue;
            list.Add(g.ToView(viewerSide));
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarGeneralView>();
    }

    public const float EnemyIntelQuantizeMeters = 100f;

    /// <summary>
    /// Redacts ALL enemy Fog-of-War fields from a <see cref="WarModelSnapshot"/> before transmitting to a client on
    /// <paramref name="viewerSide"/> (or redacting all side secrets when <paramref name="viewerSide"/> == 0 for unassigned joiners).
    /// </summary>
    public static WarModelSnapshot FilterSnapshotForViewer(
        WarModelSnapshot src,
        byte viewerSide,
        WarAssetsIntelSnapshot? perViewerAssetsIntel = null)
    {
        if (src == null) return null;
        byte viewerBit = viewerSide >= 1 && viewerSide <= 8 ? (byte)(1 << (viewerSide - 1)) : (byte)0;

        WarReconZoneSnapshot[] filteredRecon = FilterReconZones(src.ReconZones, viewerSide);
        WarGeneralSnapshot[] filteredGenerals = FilterGenerals(src.Generals, viewerSide, viewerBit);
        WarGroupSnapshot[] filteredGroups = FilterGroups(src.Groups, viewerSide, viewerBit);
        WarAirPackageSnapshot[] filteredAir = FilterAirPackages(src.AirPackages, viewerSide, viewerBit);
        WarAirDoctrineSnapshot[] filteredAirDoctrines = FilterAirDoctrines(src.AirDoctrines, viewerSide);
        WarFrontSnapshot[] filteredFronts = FilterFronts(src.Fronts, viewerSide);
        WarOffensiveSnapshot[] filteredOffs = FilterOffensives(src.Offensives, viewerSide);
        WarContractSnapshot[] filteredContracts = FilterContracts(src.Contracts, viewerSide);
        WarBrigadeSnapshot[] filteredBrigades = FilterBrigades(src.Brigades, viewerSide);
        WarRegimentSnapshot[] filteredRegiments = FilterRegiments(src.Regiments, viewerSide);
        WarAssetsIntelSnapshot assets = viewerSide == 0
            ? default
            : (perViewerAssetsIntel ?? src.AssetsIntel);

        return new WarModelSnapshot
        {
            GraphId = src.GraphId,
            Revision = src.Revision,
            TopologyRevision = src.TopologyRevision,
            CountersRevision = src.CountersRevision,
            GameTime = src.GameTime,
            Zones = src.Zones,
            Links = src.Links,
            Fronts = filteredFronts,
            Regiments = filteredRegiments,
            Brigades = filteredBrigades,
            Groups = filteredGroups,
            AirPackages = filteredAir,
            AirDoctrines = filteredAirDoctrines,
            Generals = filteredGenerals,
            ReconZones = filteredRecon,
            AssetsIntel = assets,
            Offensives = filteredOffs,
            Pools = src.Pools,
            Effects = src.Effects,
            Sides = src.Sides,
            Contracts = filteredContracts,
            WorldEvent = src.WorldEvent,
            Flares = src.Flares,
        };
    }

    /// <summary>
    /// Redacts ALL enemy Fog-of-War fields from a <see cref="WarModelDelta"/> before transmitting to a client on
    /// <paramref name="viewerSide"/> (or redacting all side secrets when <paramref name="viewerSide"/> == 0 for unassigned joiners).
    /// </summary>
    public static WarModelDelta FilterDeltaForViewer(
        WarModelDelta src,
        byte viewerSide,
        WarModel model = null,
        WarAssetsIntelSnapshot? perViewerAssetsIntel = null)
    {
        if (src == null) return null;
        byte viewerBit = viewerSide >= 1 && viewerSide <= 8 ? (byte)(1 << (viewerSide - 1)) : (byte)0;

        WarGeneralDelta[] genDeltas = FilterGeneralDeltas(src.GeneralDeltas, viewerSide, viewerBit, model);
        WarGeneralSnapshot[] gens = src.GeneralsChanged ? FilterGenerals(src.Generals, viewerSide, viewerBit) : src.Generals;
        WarReconZoneSnapshot[] recon = src.ReconChanged ? FilterReconZones(src.ReconZones, viewerSide) : src.ReconZones;
        WarGroupSnapshot[] groups = src.GroupsChanged ? FilterGroups(src.Groups, viewerSide, viewerBit) : src.Groups;
        WarGroupDelta[] groupDeltas = FilterGroupDeltas(src.GroupDeltas, viewerSide, viewerBit, model);
        WarAirPackageSnapshot[] airPackages = src.AirPackagesChanged ? FilterAirPackages(src.AirPackages, viewerSide, viewerBit) : src.AirPackages;
        WarAirPackageDelta[] airDeltas = FilterAirPackageDeltas(src.AirPackageDeltas, viewerSide, viewerBit, model);
        WarAirDoctrineSnapshot[] airDoctrines = src.AirDoctrinesChanged ? FilterAirDoctrines(src.AirDoctrines, viewerSide) : src.AirDoctrines;
        WarFrontSnapshot[] fronts = src.FrontsChanged ? FilterFronts(src.Fronts, viewerSide) : src.Fronts;
        WarOffensiveDelta[] offDeltas = FilterOffensiveDeltas(src.OffensiveDeltas, viewerSide, model);
        WarContractSnapshot[] contracts = src.ContractsChanged ? FilterContracts(src.Contracts, viewerSide) : src.Contracts;
        WarBrigadeSnapshot[] brigades = src.BrigadesChanged ? FilterBrigades(src.Brigades, viewerSide) : src.Brigades;
        WarBrigadeDelta[] brigadeDeltas = FilterBrigadeDeltas(src.BrigadeDeltas, viewerSide, model);
        WarAssetsIntelSnapshot assets = src.AssetsIntelChanged
            ? (viewerSide == 0 ? default : (perViewerAssetsIntel ?? src.AssetsIntel))
            : src.AssetsIntel;

        return new WarModelDelta
        {
            GraphId = src.GraphId,
            BaseRevision = src.BaseRevision,
            NewRevision = src.NewRevision,
            TopologyRevision = src.TopologyRevision,
            CountersRevision = src.CountersRevision,
            GameTime = src.GameTime,
            ZoneDeltas = src.ZoneDeltas,
            LinkDeltas = src.LinkDeltas,
            Pools = src.Pools,
            RegimentDeltas = Array.Empty<WarRegimentDelta>(),
            BrigadeDeltas = brigadeDeltas,
            GroupDeltas = groupDeltas,
            AirPackageDeltas = airDeltas,
            GeneralDeltas = genDeltas,
            OffensiveDeltas = offDeltas,
            EffectsChanged = src.EffectsChanged,
            FrontsChanged = src.FrontsChanged,
            SidesChanged = src.SidesChanged,
            ContractsChanged = src.ContractsChanged,
            WorldEventChanged = src.WorldEventChanged,
            FlaresChanged = src.FlaresChanged,
            BrigadesChanged = src.BrigadesChanged,
            GroupsChanged = src.GroupsChanged,
            AirPackagesChanged = src.AirPackagesChanged,
            AirDoctrinesChanged = src.AirDoctrinesChanged,
            GeneralsChanged = src.GeneralsChanged,
            ReconChanged = src.ReconChanged,
            AssetsIntelChanged = src.AssetsIntelChanged,
            Effects = src.Effects,
            Fronts = fronts,
            Brigades = brigades,
            Groups = groups,
            AirPackages = airPackages,
            AirDoctrines = airDoctrines,
            Generals = gens,
            ReconZones = recon,
            AssetsIntel = assets,
            Sides = src.Sides,
            Contracts = contracts,
            WorldEvent = src.WorldEvent,
            Flares = src.Flares,
        };
    }

    internal static float QuantizeIntelCoord(float value) =>
        float.IsFinite(value) ? MathF.Round(value / EnemyIntelQuantizeMeters) * EnemyIntelQuantizeMeters : 0f;

    private static WarReconZoneSnapshot[] FilterReconZones(WarReconZoneSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarReconZoneSnapshot>();
        var list = new List<WarReconZoneSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
            if (src[i].ViewerSide == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarReconZoneSnapshot>();
    }

    private static WarGeneralSnapshot[] FilterGenerals(WarGeneralSnapshot[] src, byte viewerSide, byte viewerBit)
    {
        if (src == null || src.Length == 0) return Array.Empty<WarGeneralSnapshot>();
        if (viewerSide == 0) return Array.Empty<WarGeneralSnapshot>();
        var result = new WarGeneralSnapshot[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            WarGeneralSnapshot g = src[i];
            bool friendly = g.Side == viewerSide;
            bool spotted = viewerBit != 0 && (g.SpottedByMask & viewerBit) != 0;
            if (!friendly && !spotted)
            {
                g.X = 0f;
                g.Z = 0f;
                g.DestX = 0f;
                g.DestZ = 0f;
                g.PhysicalUnitId = 0;
                g.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
                g.AttachmentTargetId = 0;
                g.Status = WarGeneralStatus.Ready;
                g.SpottedByMask = 0;
                g.TransitEtaS = 0f;
            }
            result[i] = g;
        }
        return result;
    }

    private static WarAirDoctrineSnapshot[] FilterAirDoctrines(WarAirDoctrineSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarAirDoctrineSnapshot>();
        var list = new List<WarAirDoctrineSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
            if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarAirDoctrineSnapshot>();
    }

    private static WarGeneralDelta[] FilterGeneralDeltas(WarGeneralDelta[] src, byte viewerSide, byte viewerBit, WarModel model)
    {
        if (src == null || src.Length == 0) return Array.Empty<WarGeneralDelta>();
        if (viewerSide == 0) return Array.Empty<WarGeneralDelta>();
        var copy = new WarGeneralDelta[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            WarGeneralDelta gd = src[i];
            byte gSide = model?.FindGeneral(gd.GeneralId)?.Side ?? (byte)(gd.GeneralId / 100);
            bool friendly = gSide == viewerSide;
            bool spotted = viewerBit != 0 && (gd.SpottedByMask & viewerBit) != 0;
            if (!friendly && !spotted)
            {
                gd.Status = WarGeneralStatus.Ready;
                gd.X = 0f;
                gd.Z = 0f;
                gd.TransitEtaS = 0f;
                gd.SpottedByMask = 0;
            }
            copy[i] = gd;
        }
        return copy;
    }

    private static WarGroupSnapshot[] FilterGroups(WarGroupSnapshot[] src, byte viewerSide, byte viewerBit)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarGroupSnapshot>();
        var list = new List<WarGroupSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarGroupSnapshot g = src[i];
            if (g.Side == viewerSide)
            {
                list.Add(g);
                continue;
            }
            if (viewerBit == 0 || (g.SpottedByMask & viewerBit) == 0) continue;
            g.FrontId = 0;
            g.FrontSlotIndex = -1;
            g.TargetZoneId = 0;
            g.Mission = WarGroupMission.Frontline;
            g.Stance = WarGroupStance.Balanced;
            g.LeaderUnitId = 0;
            g.UnitIds = Array.Empty<int>();
            g.Activity = WarGroupActivity.Hold;
            g.DestX = g.DestZ = 0f;
            g.X = QuantizeIntelCoord(g.X);
            g.Z = QuantizeIntelCoord(g.Z);
            list.Add(g);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarGroupSnapshot>();
    }

    private static WarGroupDelta[] FilterGroupDeltas(WarGroupDelta[] src, byte viewerSide, byte viewerBit, WarModel model)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarGroupDelta>();
        var list = new List<WarGroupDelta>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarGroupDelta gd = src[i];
            BattleGroup g = model?.FindGroup(gd.GroupId);
            byte side = g != null ? g.Side : (byte)0;
            if (side == viewerSide)
            {
                list.Add(gd);
                continue;
            }
            if (side == 0 || viewerBit == 0 || (gd.SpottedByMask & viewerBit) == 0) continue;
            gd.Activity = WarGroupActivity.Hold;
            gd.DestX = gd.DestZ = 0f;
            gd.X = QuantizeIntelCoord(gd.X);
            gd.Z = QuantizeIntelCoord(gd.Z);
            list.Add(gd);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarGroupDelta>();
    }

    private static WarAirPackageSnapshot[] FilterAirPackages(WarAirPackageSnapshot[] src, byte viewerSide, byte viewerBit)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarAirPackageSnapshot>();
        var list = new List<WarAirPackageSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarAirPackageSnapshot p = src[i];
            if (p.Side == viewerSide)
            {
                list.Add(p);
                continue;
            }
            if (viewerBit == 0 || (p.SpottedByMask & viewerBit) == 0) continue;
            p.Callsign = "HOSTILE FLIGHT";
            p.FormationId = string.Empty;
            p.TargetFrontId = 0;
            p.TargetZoneId = 0;
            p.BaseZoneId = 0;
            p.TargetX = 0f;
            p.TargetZ = 0f;
            p.LeaderUnitId = 0;
            p.PlayerOrdered = false;
            p.X = QuantizeIntelCoord(p.X);
            p.Z = QuantizeIntelCoord(p.Z);
            list.Add(p);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarAirPackageSnapshot>();
    }

    private static WarAirPackageDelta[] FilterAirPackageDeltas(WarAirPackageDelta[] src, byte viewerSide, byte viewerBit, WarModel model)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarAirPackageDelta>();
        var list = new List<WarAirPackageDelta>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarAirPackageDelta pd = src[i];
            byte side = model != null && model.TryGetAirPackage(pd.PackageId, out WarAirPackage pkg) ? pkg.Side : (byte)0;
            if (side == viewerSide)
            {
                list.Add(pd);
                continue;
            }
            if (side == 0 || viewerBit == 0 || (pd.SpottedByMask & viewerBit) == 0) continue;
            pd.X = QuantizeIntelCoord(pd.X);
            pd.Z = QuantizeIntelCoord(pd.Z);
            list.Add(pd);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarAirPackageDelta>();
    }

    private static WarFrontSnapshot[] FilterFronts(WarFrontSnapshot[] src, byte viewerSide)
    {
        if (src == null || src.Length == 0) return Array.Empty<WarFrontSnapshot>();
        var list = new List<WarFrontSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarFrontSnapshot f = src[i];
            if (viewerSide != 0 && f.Side == viewerSide)
            {
                list.Add(f);
                continue;
            }
            // Never leak enemy player-drawn / fallback lines or command plans.
            if (f.IsPlayerDrawn || f.IsFallbackLine) continue;
            f.Directive = default;
            f.PlanSentence = string.Empty;
            f.ExecutePlan = false;
            f.AssignedGeneralId = 0;
            f.CommanderId = 0;
            f.CommanderName = string.Empty;
            f.CommanderTrait = WarCommanderTrait.None;
            f.GroupIds = Array.Empty<int>();
            f.RegimentIds = Array.Empty<int>();
            f.UnitCount = 0;
            f.Posture = WarPosture.Hold;
            list.Add(f);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarFrontSnapshot>();
    }

    private static WarOffensiveSnapshot[] FilterOffensives(WarOffensiveSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarOffensiveSnapshot>();
        var list = new List<WarOffensiveSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
            if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarOffensiveSnapshot>();
    }

    private static WarOffensiveDelta[] FilterOffensiveDeltas(WarOffensiveDelta[] src, byte viewerSide, WarModel model)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarOffensiveDelta>();
        if (model == null) return Array.Empty<WarOffensiveDelta>();
        var list = new List<WarOffensiveDelta>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            WarOffensiveDelta od = src[i];
            for (int o = 0; o < model.Offensives.Count; o++)
            {
                if (model.Offensives[o].Id == od.OffensiveId && model.Offensives[o].Side == viewerSide)
                {
                    list.Add(od);
                    break;
                }
            }
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarOffensiveDelta>();
    }

    private static WarContractSnapshot[] FilterContracts(WarContractSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarContractSnapshot>();
        var list = new List<WarContractSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
            if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarContractSnapshot>();
    }

    private static WarBrigadeSnapshot[] FilterBrigades(WarBrigadeSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarBrigadeSnapshot>();
        var list = new List<WarBrigadeSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
            if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarBrigadeSnapshot>();
    }

    private static WarBrigadeDelta[] FilterBrigadeDeltas(WarBrigadeDelta[] src, byte viewerSide, WarModel model)
    {
        if (viewerSide == 0 || src == null || src.Length == 0 || model == null) return Array.Empty<WarBrigadeDelta>();
        var list = new List<WarBrigadeDelta>(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            Brigade b = model.FindBrigade(src[i].BrigadeId);
            if (b != null && b.Side == viewerSide) list.Add(src[i]);
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarBrigadeDelta>();
    }

    private static WarRegimentSnapshot[] FilterRegiments(WarRegimentSnapshot[] src, byte viewerSide)
    {
        if (viewerSide == 0 || src == null || src.Length == 0) return Array.Empty<WarRegimentSnapshot>();
        var list = new List<WarRegimentSnapshot>(src.Length);
        for (int i = 0; i < src.Length; i++)
            if (src[i].Side == viewerSide) list.Add(src[i]);
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarRegimentSnapshot>();
    }

    internal static void ComputeEstimateBand(int observed, float confidence01, out int minEst, out int maxEst)
    {
        if (observed <= 0 && confidence01 >= 0.85f)
        {
            minEst = 0;
            maxEst = 0;
            return;
        }
        float uncertainty = 1f - Zone.Clamp01(confidence01);
        int spread = (int)MathF.Ceiling(uncertainty * MathF.Max(2f, observed * 0.55f));
        if (confidence01 >= 0.90f) spread = 0;
        minEst = Math.Max(0, observed - spread);
        maxEst = Math.Max(minEst, observed + spread);
    }
}
