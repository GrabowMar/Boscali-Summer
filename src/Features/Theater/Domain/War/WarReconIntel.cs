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
            model.AssetsIntel);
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

    /// <summary>
    /// Redacts enemy Fog-of-War fields from a <see cref="WarModelSnapshot"/> before transmitting to a client on <paramref name="viewerSide"/>.
    /// </summary>
    public static WarModelSnapshot FilterSnapshotForViewer(WarModelSnapshot src, byte viewerSide)
    {
        if (src == null || viewerSide == 0) return src;

        WarReconZoneSnapshot[] filteredRecon = Array.Empty<WarReconZoneSnapshot>();
        if (src.ReconZones != null && src.ReconZones.Length > 0)
        {
            var rList = new List<WarReconZoneSnapshot>(src.ReconZones.Length);
            for (int i = 0; i < src.ReconZones.Length; i++)
                if (src.ReconZones[i].ViewerSide == viewerSide)
                    rList.Add(src.ReconZones[i]);
            if (rList.Count > 0) filteredRecon = rList.ToArray();
        }

        WarGeneralSnapshot[] filteredGenerals = Array.Empty<WarGeneralSnapshot>();
        if (src.Generals != null && src.Generals.Length > 0)
        {
            filteredGenerals = new WarGeneralSnapshot[src.Generals.Length];
            byte viewerBit = viewerSide >= 1 && viewerSide <= 8 ? (byte)(1 << (viewerSide - 1)) : (byte)0;
            for (int i = 0; i < src.Generals.Length; i++)
            {
                WarGeneralSnapshot g = src.Generals[i];
                bool friendly = g.Side == viewerSide;
                bool spotted = viewerBit != 0 && (g.SpottedByMask & viewerBit) != 0;
                if (!friendly && !spotted)
                {
                    g.X = 0f;
                    g.Z = 0f;
                    g.DestX = 0f;
                    g.DestZ = 0f;
                    g.PhysicalUnitId = 0;
                    g.AttachmentTargetId = 0;
                    g.TransitEtaS = 0f;
                }
                filteredGenerals[i] = g;
            }
        }

        return new WarModelSnapshot
        {
            Revision = src.Revision,
            GameTime = src.GameTime,
            Zones = src.Zones,
            Links = src.Links,
            Fronts = src.Fronts,
            Regiments = src.Regiments,
            Brigades = src.Brigades,
            Generals = filteredGenerals,
            ReconZones = filteredRecon,
            AssetsIntel = src.AssetsIntel,
            Offensives = src.Offensives,
            Pools = src.Pools,
            Effects = src.Effects,
            Sides = src.Sides,
            Contracts = src.Contracts,
            WorldEvent = src.WorldEvent,
            Flares = src.Flares,
        };
    }

    /// <summary>
    /// Redacts enemy Fog-of-War fields from a <see cref="WarModelDelta"/> before transmitting to a client on <paramref name="viewerSide"/>.
    /// </summary>
    public static WarModelDelta FilterDeltaForViewer(WarModelDelta src, byte viewerSide, WarModel model = null)
    {
        if (src == null || viewerSide == 0) return src;
        byte viewerBit = viewerSide >= 1 && viewerSide <= 8 ? (byte)(1 << (viewerSide - 1)) : (byte)0;

        WarGeneralDelta[] genDeltas = src.GeneralDeltas;
        if (genDeltas != null && genDeltas.Length > 0)
        {
            var copy = new WarGeneralDelta[genDeltas.Length];
            for (int i = 0; i < genDeltas.Length; i++)
            {
                WarGeneralDelta gd = genDeltas[i];
                byte gSide = model?.FindGeneral(gd.GeneralId)?.Side ?? (byte)(gd.GeneralId / 100);
                bool friendly = gSide == viewerSide;
                bool spotted = viewerBit != 0 && (gd.SpottedByMask & viewerBit) != 0;
                if (!friendly && !spotted)
                {
                    gd.X = 0f;
                    gd.Z = 0f;
                    gd.TransitEtaS = 0f;
                }
                copy[i] = gd;
            }
            genDeltas = copy;
        }

        WarGeneralSnapshot[] gens = src.Generals;
        if (src.GeneralsChanged && gens != null && gens.Length > 0)
        {
            var copy = new WarGeneralSnapshot[gens.Length];
            for (int i = 0; i < gens.Length; i++)
            {
                WarGeneralSnapshot g = gens[i];
                bool friendly = g.Side == viewerSide;
                bool spotted = viewerBit != 0 && (g.SpottedByMask & viewerBit) != 0;
                if (!friendly && !spotted)
                {
                    g.X = 0f;
                    g.Z = 0f;
                    g.DestX = 0f;
                    g.DestZ = 0f;
                    g.PhysicalUnitId = 0;
                    g.AttachmentTargetId = 0;
                    g.TransitEtaS = 0f;
                }
                copy[i] = g;
            }
            gens = copy;
        }

        WarReconZoneSnapshot[] recon = src.ReconZones;
        if (src.ReconChanged && recon != null && recon.Length > 0)
        {
            var rList = new List<WarReconZoneSnapshot>(recon.Length);
            for (int i = 0; i < recon.Length; i++)
                if (recon[i].ViewerSide == viewerSide)
                    rList.Add(recon[i]);
            recon = rList.Count > 0 ? rList.ToArray() : Array.Empty<WarReconZoneSnapshot>();
        }

        return new WarModelDelta
        {
            BaseRevision = src.BaseRevision,
            NewRevision = src.NewRevision,
            GameTime = src.GameTime,
            ZoneDeltas = src.ZoneDeltas,
            LinkDeltas = src.LinkDeltas,
            Pools = src.Pools,
            RegimentDeltas = src.RegimentDeltas,
            BrigadeDeltas = src.BrigadeDeltas,
            GeneralDeltas = genDeltas,
            OffensiveDeltas = src.OffensiveDeltas,
            EffectsChanged = src.EffectsChanged,
            FrontsChanged = src.FrontsChanged,
            SidesChanged = src.SidesChanged,
            ContractsChanged = src.ContractsChanged,
            WorldEventChanged = src.WorldEventChanged,
            FlaresChanged = src.FlaresChanged,
            BrigadesChanged = src.BrigadesChanged,
            GeneralsChanged = src.GeneralsChanged,
            ReconChanged = src.ReconChanged,
            AssetsIntelChanged = src.AssetsIntelChanged,
            Effects = src.Effects,
            Fronts = src.Fronts,
            Brigades = src.Brigades,
            Generals = gens,
            ReconZones = recon,
            AssetsIntel = src.AssetsIntel,
            Sides = src.Sides,
            Contracts = src.Contracts,
            WorldEvent = src.WorldEvent,
            Flares = src.Flares,
        };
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
