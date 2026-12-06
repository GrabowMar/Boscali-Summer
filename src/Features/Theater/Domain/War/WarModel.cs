using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal sealed class WarModel
{
    private readonly Dictionary<int, Zone> zoneById = new Dictionary<int, Zone>(32);
    private readonly List<Zone> zones = new List<Zone>(32);
    private readonly Dictionary<int, Link> linkById = new Dictionary<int, Link>(64);
    private readonly List<Link> links = new List<Link>(64);
    private readonly List<FrontLineComponent> frontLines = new List<FrontLineComponent>(8);
    private readonly List<Front> fronts = new List<Front>(16);
    private readonly List<Regiment> regiments = new List<Regiment>(32);
    private readonly List<Offensive> offensives = new List<Offensive>(8);
    private readonly Dictionary<byte, Pool> pools = new Dictionary<byte, Pool>(4);
    private readonly List<Effect> effects = new List<Effect>(16);

    // Pre-allocated Core.State view caches so WarState.Snapshot reads allocate zero heap garbage.
    private readonly List<WarZoneView> zoneViews = new List<WarZoneView>(32);
    private readonly List<WarLinkView> linkViews = new List<WarLinkView>(64);
    private readonly List<WarFrontLineView> frontLineViews = new List<WarFrontLineView>(8);
    private readonly List<WarFrontView> frontViews = new List<WarFrontView>(16);
    private readonly List<WarRegimentView> regimentViews = new List<WarRegimentView>(32);
    private readonly List<WarOffensiveView> offensiveViews = new List<WarOffensiveView>(8);
    private readonly List<WarEffectView> effectViews = new List<WarEffectView>(16);
    private int cachedViewRevision = -1;
    private WarSnapshotView cachedView = WarSnapshotView.Empty;

    public int Revision { get; private set; }
    public float GameTime { get; private set; }
    public bool HasGraph => zones.Count > 0;

    public IReadOnlyList<Zone> Zones => zones;
    public IReadOnlyList<Link> Links => links;
    public IReadOnlyList<FrontLineComponent> FrontLines => frontLines;
    public IReadOnlyList<Front> Fronts => fronts;
    public IReadOnlyList<Regiment> Regiments => regiments;
    public IReadOnlyList<Offensive> Offensives => offensives;
    public IReadOnlyDictionary<byte, Pool> Pools => pools;
    public IReadOnlyList<Effect> Effects => effects;

    public void Reset()
    {
        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();
        frontLines.Clear();
        fronts.Clear();
        regiments.Clear();
        offensives.Clear();
        pools.Clear();
        effects.Clear();
        GameTime = 0f;
        Revision++;
    }

    public void SetGraph(IReadOnlyList<Zone> newZones, IReadOnlyList<Link> newLinks, float gameTime = 0f)
    {
        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();

        if (newZones != null)
        {
            for (int i = 0; i < newZones.Count; i++)
            {
                Zone z = newZones[i];
                if (z == null || zoneById.ContainsKey(z.Id)) continue;
                zoneById.Add(z.Id, z);
                zones.Add(z);
            }
            zones.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        if (newLinks != null)
        {
            for (int i = 0; i < newLinks.Count; i++)
            {
                Link l = newLinks[i];
                if (l == null || linkById.ContainsKey(l.Id)) continue;
                if (!zoneById.TryGetValue(l.ZoneA, out Zone za) || !zoneById.TryGetValue(l.ZoneB, out Zone zb)) continue;
                if (l.LengthM <= 0f)
                    l.LengthM = FrontLineGeometry.ComputePathLength(l.RoadPath, za.X, za.Z, zb.X, zb.Z);
                linkById.Add(l.Id, l);
                links.Add(l);
            }
            links.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        PopulateZoneLinkIds();
        GameTime = gameTime;
        RebuildFronts(preserveExistingFrontMeta: false);
        Revision++;
    }

    public bool TryGetZone(int zoneId, out Zone zone) => zoneById.TryGetValue(zoneId, out zone);

    public bool TryGetLink(int linkId, out Link link) => linkById.TryGetValue(linkId, out link);

    public bool TryGetPool(byte side, out Pool pool) => pools.TryGetValue(side, out pool);

    public void SetPool(byte side, Pool pool)
    {
        if (pools.TryGetValue(side, out Pool existing) &&
            MathF.Abs(existing.Balance - pool.Balance) <= 1e-4f &&
            MathF.Abs(existing.IncomePerMin - pool.IncomePerMin) <= 1e-4f &&
            MathF.Abs(existing.SpentTotal - pool.SpentTotal) <= 1e-4f)
            return;

        pools[side] = pool;
        Revision++;
    }

    public bool SetZoneOwner(int zoneId, byte newOwner)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        bool changed = zone.Owner != newOwner;
        zone.CandidateOwner = 0;
        zone.CaptureHoldSeconds = 0f;
        if (!changed) return false;

        zone.Owner = newOwner;
        RebuildFronts(preserveExistingFrontMeta: true);
        Revision++;
        return true;
    }

    public bool UpdateZoneMetrics(int zoneId, float strength, float supply)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        float clampedStrength = Zone.Clamp01(strength);
        float clampedSupply = Zone.Clamp01(supply);
        bool strengthChanged = MathF.Abs(zone.Strength - clampedStrength) > WarRules.StrengthChangeEpsilon;
        bool supplyChanged = MathF.Abs(zone.Supply - clampedSupply) > WarRules.StrengthChangeEpsilon;
        if (!strengthChanged && !supplyChanged) return false;

        zone.Strength = clampedStrength;
        zone.Supply = clampedSupply;
        if (strengthChanged)
            FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
        Revision++;
        return true;
    }

    public bool StepZoneCapture(
        int zoneId,
        byte contenderOwner,
        float contenderStrength,
        float ownerStrength,
        float dtSeconds)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        bool flipped = ZoneCaptureRules.StepCapture(zone, contenderOwner, contenderStrength, ownerStrength, dtSeconds);
        if (flipped)
        {
            RebuildFronts(preserveExistingFrontMeta: true);
            Revision++;
        }
        return flipped;
    }

    public bool UpdateLinkSupplyFlow(int linkId, float supplyFlow)
    {
        if (!linkById.TryGetValue(linkId, out Link link)) return false;
        float clamped = Zone.Clamp01(supplyFlow);
        if (MathF.Abs(link.SupplyFlow - clamped) <= WarRules.StrengthChangeEpsilon) return false;
        link.SupplyFlow = clamped;
        Revision++;
        return true;
    }

    public void UpsertRegiment(Regiment regiment)
    {
        if (regiment == null) return;
        for (int i = 0; i < regiments.Count; i++)
        {
            if (regiments[i].Id == regiment.Id)
            {
                regiments[i] = regiment;
                SyncRegimentLinksToFronts();
                Revision++;
                return;
            }
        }
        regiments.Add(regiment);
        SyncRegimentLinksToFronts();
        Revision++;
    }

    public bool RemoveRegiment(int regimentId)
    {
        for (int i = 0; i < regiments.Count; i++)
        {
            if (regiments[i].Id == regimentId)
            {
                regiments.RemoveAt(i);
                SyncRegimentLinksToFronts();
                Revision++;
                return true;
            }
        }
        return false;
    }

    public void UpsertOffensive(Offensive offensive)
    {
        if (offensive == null) return;
        for (int i = 0; i < offensives.Count; i++)
        {
            if (offensives[i].Id == offensive.Id)
            {
                offensives[i] = offensive;
                Revision++;
                return;
            }
        }
        offensives.Add(offensive);
        Revision++;
    }

    public bool RemoveOffensive(int offensiveId)
    {
        for (int i = 0; i < offensives.Count; i++)
        {
            if (offensives[i].Id == offensiveId)
            {
                offensives.RemoveAt(i);
                Revision++;
                return true;
            }
        }
        return false;
    }

    public void AddOrUpdateEffect(Effect effect)
    {
        if (effect == null) return;
        for (int i = 0; i < effects.Count; i++)
        {
            if (effects[i].Id == effect.Id)
            {
                effects[i] = effect;
                Revision++;
                return;
            }
        }
        effects.Add(effect);
        Revision++;
    }

    public bool RemoveEffect(int effectId)
    {
        for (int i = 0; i < effects.Count; i++)
        {
            if (effects[i].Id == effectId)
            {
                effects.RemoveAt(i);
                Revision++;
                return true;
            }
        }
        return false;
    }

    public int TickEffects(float gameTime)
    {
        GameTime = gameTime;
        int removed = ZoneCaptureRules.PruneExpiredEffects(effects, gameTime);
        if (removed > 0) Revision++;
        return removed;
    }

    public void SetGameTime(float gameTime) => GameTime = gameTime;

    public float EvaluateStat(WarEffectTargetKind targetKind, int targetId, string stat, float baseValue, out bool frozen) =>
        ZoneCaptureRules.EvaluateStat(effects, targetKind, targetId, stat, baseValue, GameTime, out frozen);

    public void RebuildFronts(bool preserveExistingFrontMeta = true)
    {
        FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);

        List<Front> previous = null;
        if (preserveExistingFrontMeta && fronts.Count > 0)
            previous = new List<Front>(fronts);

        fronts.Clear();
        int nextFrontId = 1;

        for (int i = 0; i < frontLines.Count; i++)
        {
            FrontLineComponent comp = frontLines[i];
            if (comp.SideA != 0)
                fronts.Add(BuildSideFront(nextFrontId++, comp.SideA, comp, previous));
            if (comp.SideB != 0 && comp.SideB != comp.SideA)
                fronts.Add(BuildSideFront(nextFrontId++, comp.SideB, comp, previous));
        }

        SyncRegimentLinksToFronts();
    }

    public WarModelSnapshot ExportSnapshot()
    {
        var snap = new WarModelSnapshot
        {
            Revision = Revision,
            GameTime = GameTime,
            Zones = new WarZoneSnapshot[zones.Count],
            Links = new WarLinkSnapshot[links.Count],
            Fronts = new WarFrontSnapshot[fronts.Count],
            Regiments = new WarRegimentSnapshot[regiments.Count],
            Offensives = new WarOffensiveSnapshot[offensives.Count],
            Pools = new WarPoolSnapshot[pools.Count],
            Effects = new WarEffectSnapshot[effects.Count],
        };

        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            snap.Zones[i] = new WarZoneSnapshot
            {
                Id = z.Id,
                Name = z.Name,
                Kind = z.Kind,
                X = z.X,
                Z = z.Z,
                RadiusM = z.RadiusM,
                Owner = z.Owner,
                Strength = z.Strength,
                Supply = z.Supply,
                CaptureHoldSeconds = z.CaptureHoldSeconds,
                CandidateOwner = z.CandidateOwner,
                LinkIds = CloneInts(z.LinkIds),
            };
        }

        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            var pts = new WarPoint[l.RoadPath.Length];
            for (int p = 0; p < pts.Length; p++)
                pts[p] = new WarPoint(l.RoadPath[p].X, l.RoadPath[p].Z);
            snap.Links[i] = new WarLinkSnapshot
            {
                Id = l.Id,
                ZoneA = l.ZoneA,
                ZoneB = l.ZoneB,
                RoadPath = pts,
                LengthM = l.LengthM,
                SupplyFlow = l.SupplyFlow,
                IsSeaOrAirFallback = l.IsSeaOrAirFallback,
            };
        }

        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            snap.Fronts[i] = new WarFrontSnapshot
            {
                Id = f.Id,
                Side = f.Side,
                ComponentId = f.ComponentId,
                LinkIds = CloneInts(f.LinkIds),
                RegimentIds = CloneInts(f.RegimentIds),
                Posture = f.Posture,
                CommanderId = f.CommanderId,
                HqZoneId = f.HqZoneId,
                Aggressiveness = f.Aggressiveness,
                PlanSentence = f.PlanSentence,
            };
        }

        for (int i = 0; i < regiments.Count; i++)
        {
            Regiment r = regiments[i];
            snap.Regiments[i] = new WarRegimentSnapshot
            {
                Id = r.Id,
                Side = r.Side,
                UnitIds = CloneInts(r.UnitIds),
                FrontId = r.FrontId,
                Role = r.Role,
                Readiness = r.Readiness,
                ZoneId = r.ZoneId,
                TargetFrontId = r.TargetFrontId,
                EtaSeconds = r.EtaSeconds,
            };
        }

        for (int i = 0; i < offensives.Count; i++)
        {
            Offensive o = offensives[i];
            snap.Offensives[i] = new WarOffensiveSnapshot
            {
                Id = o.Id,
                Side = o.Side,
                FrontId = o.FrontId,
                PathZoneIds = CloneInts(o.PathZoneIds),
                Phase = o.Phase,
                Progress = o.Progress,
                BuildUpRemainingS = o.BuildUpRemainingS,
                IsAirAssault = o.IsAirAssault,
            };
        }

        int poolIdx = 0;
        foreach (KeyValuePair<byte, Pool> kvp in pools)
        {
            snap.Pools[poolIdx++] = new WarPoolSnapshot
            {
                Side = kvp.Key,
                Balance = kvp.Value.Balance,
                IncomePerMin = kvp.Value.IncomePerMin,
                SpentTotal = kvp.Value.SpentTotal,
            };
        }

        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            snap.Effects[i] = new WarEffectSnapshot
            {
                Id = e.Id,
                SourceId = e.SourceId,
                TargetKind = e.TargetKind,
                TargetId = e.TargetId,
                Stat = e.Stat,
                Op = e.Op,
                Factor = e.Factor,
                UntilGameTime = e.UntilGameTime,
                Label = e.Label,
            };
        }

        return snap;
    }

    public void ApplySnapshot(WarModelSnapshot snap)
    {
        if (snap == null) return;

        zoneById.Clear();
        zones.Clear();
        linkById.Clear();
        links.Clear();
        fronts.Clear();
        regiments.Clear();
        offensives.Clear();
        pools.Clear();
        effects.Clear();

        if (snap.Zones != null)
        {
            for (int i = 0; i < snap.Zones.Length; i++)
            {
                WarZoneSnapshot zs = snap.Zones[i];
                var z = new Zone(
                    zs.Id, zs.Name, zs.Kind, zs.X, zs.Z, zs.Owner,
                    zs.Strength, zs.Supply, zs.RadiusM, zs.LinkIds,
                    zs.CaptureHoldSeconds, zs.CandidateOwner);
                if (!zoneById.ContainsKey(z.Id))
                {
                    zoneById.Add(z.Id, z);
                    zones.Add(z);
                }
            }
            zones.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        if (snap.Links != null)
        {
            for (int i = 0; i < snap.Links.Length; i++)
            {
                WarLinkSnapshot ls = snap.Links[i];
                int nPts = ls.RoadPath != null ? ls.RoadPath.Length : 0;
                var pts = nPts > 0 ? new (float X, float Z)[nPts] : Array.Empty<(float X, float Z)>();
                for (int p = 0; p < nPts; p++)
                    pts[p] = (ls.RoadPath[p].X, ls.RoadPath[p].Z);
                var l = new Link(ls.Id, ls.ZoneA, ls.ZoneB, pts, ls.LengthM, ls.SupplyFlow, ls.IsSeaOrAirFallback);
                if (!linkById.ContainsKey(l.Id) && zoneById.ContainsKey(l.ZoneA) && zoneById.ContainsKey(l.ZoneB))
                {
                    linkById.Add(l.Id, l);
                    links.Add(l);
                }
            }
            links.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        PopulateZoneLinkIds();

        if (snap.Regiments != null)
        {
            for (int i = 0; i < snap.Regiments.Length; i++)
            {
                WarRegimentSnapshot rs = snap.Regiments[i];
                regiments.Add(new Regiment(rs.Id, rs.Side, rs.FrontId, rs.Role, rs.Readiness, rs.ZoneId, rs.TargetFrontId, rs.EtaSeconds, CloneInts(rs.UnitIds)));
            }
        }

        if (snap.Offensives != null)
        {
            for (int i = 0; i < snap.Offensives.Length; i++)
            {
                WarOffensiveSnapshot os = snap.Offensives[i];
                offensives.Add(new Offensive(os.Id, os.Side, os.FrontId, CloneInts(os.PathZoneIds), os.Phase, os.Progress, os.BuildUpRemainingS, os.IsAirAssault));
            }
        }

        if (snap.Pools != null)
        {
            for (int i = 0; i < snap.Pools.Length; i++)
            {
                WarPoolSnapshot ps = snap.Pools[i];
                pools[ps.Side] = new Pool(ps.Balance, ps.IncomePerMin, ps.SpentTotal);
            }
        }

        if (snap.Effects != null)
        {
            for (int i = 0; i < snap.Effects.Length; i++)
            {
                WarEffectSnapshot es = snap.Effects[i];
                effects.Add(new Effect(es.Id, es.SourceId, es.TargetKind, es.TargetId, es.Stat, es.Op, es.Factor, es.UntilGameTime, es.Label));
            }
        }

        FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
        if (snap.Fronts != null && snap.Fronts.Length > 0)
        {
            for (int i = 0; i < snap.Fronts.Length; i++)
            {
                WarFrontSnapshot fs = snap.Fronts[i];
                fronts.Add(new Front(
                    fs.Id, fs.Side, fs.ComponentId, CloneInts(fs.LinkIds), CloneInts(fs.RegimentIds),
                    fs.Posture, fs.CommanderId, fs.HqZoneId, fs.Aggressiveness, fs.PlanSentence));
            }
        }
        else
        {
            RebuildFronts(preserveExistingFrontMeta: false);
        }

        GameTime = snap.GameTime;
        Revision = snap.Revision;
        cachedViewRevision = -1;
    }

    public bool ApplyDelta(WarModelDelta delta)
    {
        if (delta == null) return false;
        if (delta.BaseRevision != 0 && delta.BaseRevision != Revision)
            return false;

        bool ownerChanged = false;
        bool geometryDirty = false;

        if (delta.ZoneDeltas != null)
        {
            for (int i = 0; i < delta.ZoneDeltas.Length; i++)
            {
                WarZoneDelta zd = delta.ZoneDeltas[i];
                if (!zoneById.TryGetValue(zd.ZoneId, out Zone z)) continue;
                if (z.Owner != zd.Owner)
                {
                    z.Owner = zd.Owner;
                    ownerChanged = true;
                }
                float nextStr = Zone.Clamp01(zd.Strength);
                if (MathF.Abs(z.Strength - nextStr) > WarRules.StrengthChangeEpsilon)
                {
                    z.Strength = nextStr;
                    geometryDirty = true;
                }
                z.Supply = Zone.Clamp01(zd.Supply);
                z.CaptureHoldSeconds = zd.CaptureHoldSeconds >= 0f ? zd.CaptureHoldSeconds : 0f;
                z.CandidateOwner = zd.CandidateOwner;
            }
        }

        if (delta.LinkDeltas != null)
        {
            for (int i = 0; i < delta.LinkDeltas.Length; i++)
            {
                WarLinkDelta ld = delta.LinkDeltas[i];
                if (linkById.TryGetValue(ld.LinkId, out Link l))
                    l.SupplyFlow = Zone.Clamp01(ld.SupplyFlow);
            }
        }

        if (delta.Pools != null)
        {
            for (int i = 0; i < delta.Pools.Length; i++)
            {
                WarPoolSnapshot ps = delta.Pools[i];
                pools[ps.Side] = new Pool(ps.Balance, ps.IncomePerMin, ps.SpentTotal);
            }
        }

        if (delta.EffectsChanged)
        {
            effects.Clear();
            if (delta.Effects != null)
            {
                for (int i = 0; i < delta.Effects.Length; i++)
                {
                    WarEffectSnapshot es = delta.Effects[i];
                    effects.Add(new Effect(es.Id, es.SourceId, es.TargetKind, es.TargetId, es.Stat, es.Op, es.Factor, es.UntilGameTime, es.Label));
                }
            }
        }

        if (delta.FrontsChanged)
        {
            FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
            fronts.Clear();
            if (delta.Fronts != null)
            {
                for (int i = 0; i < delta.Fronts.Length; i++)
                {
                    WarFrontSnapshot fs = delta.Fronts[i];
                    fronts.Add(new Front(
                        fs.Id, fs.Side, fs.ComponentId, CloneInts(fs.LinkIds), CloneInts(fs.RegimentIds),
                        fs.Posture, fs.CommanderId, fs.HqZoneId, fs.Aggressiveness, fs.PlanSentence));
                }
            }
        }
        else if (ownerChanged)
        {
            RebuildFronts(preserveExistingFrontMeta: true);
        }
        else if (geometryDirty)
        {
            FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
        }

        GameTime = delta.GameTime;
        Revision = delta.NewRevision != 0 ? delta.NewRevision : Revision + 1;
        cachedViewRevision = -1;
        return true;
    }

    public WarSnapshotView ToSnapshotView()
    {
        if (cachedViewRevision == Revision)
            return cachedView;

        zoneViews.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            zoneViews.Add(new WarZoneView(
                z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM,
                z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds));
        }

        linkViews.Clear();
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            bool contested = zoneById.TryGetValue(l.ZoneA, out Zone za) &&
                             zoneById.TryGetValue(l.ZoneB, out Zone zb) &&
                             za.Owner != zb.Owner;
            int nPts = l.RoadPath.Length;
            var pts = nPts > 0 ? new WarPoint[nPts] : Array.Empty<WarPoint>();
            for (int p = 0; p < nPts; p++)
                pts[p] = new WarPoint(l.RoadPath[p].X, l.RoadPath[p].Z);
            linkViews.Add(new WarLinkView(l.Id, l.ZoneA, l.ZoneB, l.LengthM, l.SupplyFlow, l.IsSeaOrAirFallback, contested, pts));
        }

        frontLineViews.Clear();
        for (int i = 0; i < frontLines.Count; i++)
        {
            FrontLineComponent c = frontLines[i];
            var pts = new WarPoint[c.Points.Length];
            for (int p = 0; p < c.Points.Length; p++)
                pts[p] = new WarPoint(c.Points[p].X, c.Points[p].Z);
            frontLineViews.Add(new WarFrontLineView(c.ComponentId, c.SideA, c.SideB, pts, CloneInts(c.LinkIds)));
        }

        frontViews.Clear();
        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            frontViews.Add(new WarFrontView(
                f.Id, f.ComponentId, f.Side, f.Posture, f.CommanderId,
                f.HqZoneId, f.Aggressiveness, f.PlanSentence, f.LinkIds.Length, f.RegimentIds.Length));
        }

        regimentViews.Clear();
        for (int i = 0; i < regiments.Count; i++)
        {
            Regiment r = regiments[i];
            regimentViews.Add(new WarRegimentView(
                r.Id, r.Side, r.FrontId, r.Role, r.Readiness,
                r.ZoneId, r.TargetFrontId, r.EtaSeconds, r.UnitIds.Length));
        }

        offensiveViews.Clear();
        for (int i = 0; i < offensives.Count; i++)
        {
            Offensive o = offensives[i];
            offensiveViews.Add(new WarOffensiveView(
                o.Id, o.Side, o.FrontId, o.Phase, o.Progress,
                o.BuildUpRemainingS, o.IsAirAssault, CloneInts(o.PathZoneIds)));
        }

        effectViews.Clear();
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            effectViews.Add(new WarEffectView(
                e.Id, e.SourceId, e.TargetKind, e.TargetId,
                e.Stat, e.Op, e.Factor, e.UntilGameTime, e.Label));
        }

        cachedViewRevision = Revision;
        cachedView = new WarSnapshotView(
            Revision, GameTime,
            zoneViews, linkViews, frontLineViews, frontViews,
            regimentViews, offensiveViews, effectViews);
        return cachedView;
    }

    public bool TryGetZoneView(int zoneId, out WarZoneView view)
    {
        if (zoneById.TryGetValue(zoneId, out Zone z))
        {
            view = new WarZoneView(
                z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM,
                z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds);
            return true;
        }
        view = default;
        return false;
    }

    public bool TryGetPoolView(byte side, out WarPoolView view)
    {
        if (pools.TryGetValue(side, out Pool p))
        {
            view = new WarPoolView(p.Balance, p.IncomePerMin, p.SpentTotal);
            return true;
        }
        view = default;
        return false;
    }

    private void PopulateZoneLinkIds()
    {
        var temp = new List<int>(8);
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            temp.Clear();
            for (int j = 0; j < links.Count; j++)
            {
                Link l = links[j];
                if (l.ZoneA == z.Id || l.ZoneB == z.Id)
                    temp.Add(l.Id);
            }
            z.LinkIds = temp.Count > 0 ? temp.ToArray() : Array.Empty<int>();
        }
    }

    private Front BuildSideFront(int id, byte side, FrontLineComponent comp, List<Front> previous)
    {
        int hqZoneId = 0;
        for (int i = 0; i < comp.LinkIds.Length; i++)
        {
            if (!linkById.TryGetValue(comp.LinkIds[i], out Link l)) continue;
            if (zoneById.TryGetValue(l.ZoneA, out Zone za) && za.Owner == side)
            {
                if (hqZoneId == 0 || za.Kind == WarZoneKind.Airbase) hqZoneId = za.Id;
            }
            if (zoneById.TryGetValue(l.ZoneB, out Zone zb) && zb.Owner == side)
            {
                if (hqZoneId == 0 || zb.Kind == WarZoneKind.Airbase) hqZoneId = zb.Id;
            }
        }

        Front matched = FindPreviousFront(previous, side, comp.LinkIds);
        return new Front(
            id,
            side,
            comp.ComponentId,
            CloneInts(comp.LinkIds),
            Array.Empty<int>(),
            matched != null ? matched.Posture : WarPosture.Hold,
            matched != null ? matched.CommanderId : 0,
            hqZoneId,
            matched != null ? matched.Aggressiveness : WarAggressiveness.Balanced,
            matched != null ? matched.PlanSentence : string.Empty);
    }

    private static Front FindPreviousFront(List<Front> previous, byte side, int[] linkIds)
    {
        if (previous == null || previous.Count == 0) return null;
        for (int i = 0; i < previous.Count; i++)
        {
            Front f = previous[i];
            if (f.Side != side) continue;
            for (int a = 0; a < f.LinkIds.Length; a++)
            {
                for (int b = 0; b < linkIds.Length; b++)
                {
                    if (f.LinkIds[a] == linkIds[b])
                        return f;
                }
            }
        }
        return null;
    }

    private void SyncRegimentLinksToFronts()
    {
        var regIds = new List<int>(8);
        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            regIds.Clear();
            for (int r = 0; r < regiments.Count; r++)
            {
                if (regiments[r].FrontId == f.Id && regiments[r].Side == f.Side)
                    regIds.Add(regiments[r].Id);
            }
            f.RegimentIds = regIds.Count > 0 ? regIds.ToArray() : Array.Empty<int>();
        }
    }

    private static int[] CloneInts(int[] src)
    {
        if (src == null || src.Length == 0) return Array.Empty<int>();
        var copy = new int[src.Length];
        Array.Copy(src, copy, src.Length);
        return copy;
    }
}
