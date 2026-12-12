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
    private readonly Dictionary<byte, WarSideState> sideStates = new Dictionary<byte, WarSideState>(4);
    private readonly List<WarContract> contracts = new List<WarContract>(16);
    private readonly List<WarBattleFlare> flares = new List<WarBattleFlare>(16);
    private WarWorldEvent activeWorldEvent = new WarWorldEvent();

    // Pre-allocated Core.State view caches so WarState.Snapshot reads allocate zero heap garbage.
    private readonly List<WarZoneView> zoneViews = new List<WarZoneView>(32);
    private readonly List<WarLinkView> linkViews = new List<WarLinkView>(64);
    private readonly List<WarFrontLineView> frontLineViews = new List<WarFrontLineView>(8);
    private readonly List<WarFrontView> frontViews = new List<WarFrontView>(16);
    private readonly List<WarRegimentView> regimentViews = new List<WarRegimentView>(32);
    private readonly List<WarOffensiveView> offensiveViews = new List<WarOffensiveView>(8);
    private readonly List<WarEffectView> effectViews = new List<WarEffectView>(16);
    private readonly List<WarContractView> contractViews = new List<WarContractView>(16);
    private readonly List<WarBattleFlareView> flareViews = new List<WarBattleFlareView>(16);
    private int cachedViewRevision = -1;
    private WarSnapshotView cachedView = WarSnapshotView.Empty;
    private int nextCardSerial = 1;
    private int nextFrontId = 1;
    private int nextContractId = 1;
    private int nextInternalEffectId = 500000;
    internal float WorldEventCooldownUntil = -1f;
    internal int WorldEventSequence;

    public int Revision { get; private set; }
    public int GeometryRevision { get; private set; }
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
    public IReadOnlyDictionary<byte, WarSideState> SideStates => sideStates;
    public IReadOnlyList<WarContract> Contracts => contracts;
    public IReadOnlyList<WarBattleFlare> Flares => flares;
    public WarWorldEvent ActiveWorldEvent => activeWorldEvent;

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
        sideStates.Clear();
        contracts.Clear();
        flares.Clear();
        activeWorldEvent = new WarWorldEvent();
        nextCardSerial = 1;
        nextFrontId = 1;
        nextContractId = 1;
        nextInternalEffectId = 500000;
        WorldEventCooldownUntil = -1f;
        WorldEventSequence = 0;
        GameTime = 0f;
        GeometryRevision++;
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
        GeometryRevision++;
        Revision++;
    }

    public bool TryGetZone(int zoneId, out Zone zone) => zoneById.TryGetValue(zoneId, out zone);
    public bool TryGetLink(int linkId, out Link link) => linkById.TryGetValue(linkId, out link);
    public bool TryGetPool(byte side, out Pool pool) => pools.TryGetValue(side, out pool);

    public void SetPool(byte side, Pool pool)
    {
        if (pools.TryGetValue(side, out Pool e) && MathF.Abs(e.Balance - pool.Balance) <= 1e-4f &&
            MathF.Abs(e.IncomePerMin - pool.IncomePerMin) <= 1e-4f && MathF.Abs(e.SpentTotal - pool.SpentTotal) <= 1e-4f) return;
        pools[side] = pool; Revision++;
    }

    public bool SetZoneOwner(int zoneId, byte newOwner)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        bool changed = zone.Owner != newOwner;
        zone.CandidateOwner = 0; zone.CaptureHoldSeconds = 0f;
        if (!changed) return false;
        zone.Owner = newOwner; RebuildFronts(preserveExistingFrontMeta: true); GeometryRevision++; Revision++;
        return true;
    }

    public bool UpdateZoneMetrics(int zoneId, float strength, float supply)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        float cs = Zone.Clamp01(strength), cp = Zone.Clamp01(supply);
        bool sc = MathF.Abs(zone.Strength - cs) > WarRules.StrengthChangeEpsilon;
        bool pc = MathF.Abs(zone.Supply - cp) > WarRules.StrengthChangeEpsilon;
        if (!sc && !pc) return false;
        zone.Strength = cs; zone.Supply = cp;
        if (sc) FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
        GeometryRevision++; Revision++; return true;
    }

    public bool StepZoneCapture(int zoneId, byte contenderOwner, float contenderStrength, float ownerStrength, float dtSeconds)
    {
        if (!zoneById.TryGetValue(zoneId, out Zone zone)) return false;
        byte prevCand = zone.CandidateOwner;
        bool wasContested = prevCand != zone.Owner && zone.CaptureHoldSeconds > 0f;
        bool flipped = ZoneCaptureRules.StepCapture(zone, contenderOwner, contenderStrength, ownerStrength, dtSeconds);
        if (flipped) { RebuildFronts(preserveExistingFrontMeta: true); GeometryRevision++; Revision++; }
        else
        {
            bool nowContested = zone.CandidateOwner != zone.Owner && zone.CaptureHoldSeconds > 0f;
            if (nowContested != wasContested || (nowContested && zone.CandidateOwner != prevCand))
            {
                GeometryRevision++; Revision++;
            }
        }
        return flipped;
    }

    public bool UpdateLinkSupplyFlow(int linkId, float supplyFlow)
    {
        if (!linkById.TryGetValue(linkId, out Link link)) return false;
        float clamped = Zone.Clamp01(supplyFlow);
        if (MathF.Abs(link.SupplyFlow - clamped) <= WarRules.StrengthChangeEpsilon) return false;
        link.SupplyFlow = clamped; GeometryRevision++; Revision++; return true;
    }

    public void UpsertRegiment(Regiment regiment)
    {
        if (regiment == null) return;
        bool found = false;
        for (int i = 0; i < regiments.Count; i++) if (regiments[i].Id == regiment.Id) { regiments[i] = regiment; found = true; break; }
        if (!found) regiments.Add(regiment);
        SyncRegimentLinksToFronts(); GeometryRevision++; Revision++;
    }

    public bool RemoveRegiment(int regimentId)
    {
        for (int i = 0; i < regiments.Count; i++)
            if (regiments[i].Id == regimentId) { regiments.RemoveAt(i); SyncRegimentLinksToFronts(); GeometryRevision++; Revision++; return true; }
        return false;
    }

    public void UpsertOffensive(Offensive offensive)
    {
        if (offensive == null) return;
        for (int i = 0; i < offensives.Count; i++) if (offensives[i].Id == offensive.Id) { offensives[i] = offensive; GeometryRevision++; Revision++; return; }
        offensives.Add(offensive); GeometryRevision++; Revision++;
    }

    public bool RemoveOffensive(int offensiveId)
    {
        for (int i = 0; i < offensives.Count; i++) if (offensives[i].Id == offensiveId) { offensives.RemoveAt(i); GeometryRevision++; Revision++; return true; }
        return false;
    }

    public void AddOrUpdateEffect(Effect effect)
    {
        if (effect == null) return;
        for (int i = 0; i < effects.Count; i++) if (effects[i].Id == effect.Id) { effects[i] = effect; Revision++; return; }
        effects.Add(effect); Revision++;
    }

    public bool RemoveEffect(int effectId)
    {
        for (int i = 0; i < effects.Count; i++) if (effects[i].Id == effectId) { effects.RemoveAt(i); Revision++; return true; }
        return false;
    }

    public int RemoveEffectsBySource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId)) return 0;
        int removed = 0;
        for (int i = effects.Count - 1; i >= 0; i--)
            if (string.Equals(effects[i].SourceId, sourceId, StringComparison.Ordinal)) { effects.RemoveAt(i); removed++; }
        if (removed > 0) Revision++;
        return removed;
    }

    public int TickEffects(float gameTime)
    {
        GameTime = gameTime;
        int removed = ZoneCaptureRules.PruneExpiredEffects(effects, gameTime), flaresRemoved = PruneFlares(gameTime);
        if (removed > 0 || flaresRemoved > 0) Revision++;
        return removed;
    }

    public int AllocateEffectId() => nextInternalEffectId++;
    public int AllocateCardSerial() => nextCardSerial++;
    public int AllocateContractId() => nextContractId++;

    public WarSideState GetOrCreateSideState(byte side)
    {
        if (side == 0) return null;
        if (!sideStates.TryGetValue(side, out WarSideState st)) { st = new WarSideState(side); sideStates[side] = st; }
        return st;
    }

    public float GetMorale(byte side) => side != 0 && sideStates.TryGetValue(side, out WarSideState st) ? st.Morale : 50f;
    public WarDoctrine GetDoctrine(byte side) => side != 0 && sideStates.TryGetValue(side, out WarSideState st) ? st.Doctrine : WarDoctrine.None;
    public WarCabinetCardView GetCabinetCardView(byte side) => side != 0 && sideStates.TryGetValue(side, out WarSideState st) && st.ActiveCard != null ? st.ActiveCard.ToView() : default;

    public void SetMorale(byte side, float morale)
    {
        if (side == 0 || !float.IsFinite(morale)) return;
        WarSideState st = GetOrCreateSideState(side);
        float clamped = Math.Clamp(morale, 0f, 100f);
        if (MathF.Abs(st.Morale - clamped) <= 1e-3f) return;
        st.Morale = clamped; Revision++;
    }

    public void SetDoctrineState(byte side, WarDoctrine doctrine)
    {
        if (side == 0) return;
        WarSideState st = GetOrCreateSideState(side);
        if (st.Doctrine == doctrine) return;
        st.Doctrine = doctrine; Revision++;
    }

    public void UpsertContract(WarContract contract)
    {
        if (contract == null) return;
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == contract.Id) { contracts[i] = contract; Revision++; return; }
        contracts.Add(contract); Revision++;
    }

    public bool RemoveContract(int id)
    {
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == id) { contracts.RemoveAt(i); Revision++; return true; }
        return false;
    }

    public WarContract FindContract(int id)
    {
        for (int i = 0; i < contracts.Count; i++) if (contracts[i].Id == id) return contracts[i];
        return null;
    }

    public void SetWorldEvent(WarWorldEvent ev) { activeWorldEvent = ev ?? new WarWorldEvent(); Revision++; }

    public void EmitBattleFlare(float x, float z, int zoneId, byte side, float durationS = 20f)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        if (flares.Count >= 16) flares.RemoveAt(0);
        flares.Add(new WarBattleFlare { X = x, Z = z, ZoneId = zoneId, Side = side, UntilGameTime = GameTime + MathF.Max(1f, durationS) });
        Revision++;
    }

    public int PruneFlares(float gameTime)
    {
        int removed = 0;
        for (int i = flares.Count - 1; i >= 0; i--) if (gameTime >= flares[i].UntilGameTime) { flares.RemoveAt(i); removed++; }
        return removed;
    }

    public bool UpdateLinkEntrench(int linkId, float entrench)
    {
        if (!linkById.TryGetValue(linkId, out Link link)) return false;
        float clamped = Zone.Clamp01(entrench);
        if (MathF.Abs(link.EntrenchProgress - clamped) <= WarRules.StrengthChangeEpsilon) return false;
        link.EntrenchProgress = clamped; GeometryRevision++; Revision++; return true;
    }

    public void SetGameTime(float gameTime) => GameTime = gameTime;
    public void MarkDirty() => Revision++;
    public void MarkGeometryDirty() { GeometryRevision++; Revision++; }

    public void RebuildFrontGeometry() => FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);

    public float EvaluateStat(WarEffectTargetKind targetKind, int targetId, string stat, float baseValue, out bool frozen) =>
        ZoneCaptureRules.EvaluateStat(effects, targetKind, targetId, stat, baseValue, GameTime, out frozen);

    public void RebuildFronts(bool preserveExistingFrontMeta = true)
    {
        FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);

        List<Front> previous = null;
        if (preserveExistingFrontMeta && fronts.Count > 0)
            previous = new List<Front>(fronts);

        fronts.Clear();
        if (!preserveExistingFrontMeta) nextFrontId = 1;
        else if (previous != null)
            for (int i = 0; i < previous.Count; i++)
                nextFrontId = Math.Max(nextFrontId, previous[i].Id + 1);

        for (int i = 0; i < frontLines.Count; i++)
        {
            FrontLineComponent comp = frontLines[i];
            if (comp.SideA != 0)
                fronts.Add(BuildSideFront(comp.SideA, comp, previous));
            if (comp.SideB != 0 && comp.SideB != comp.SideA)
                fronts.Add(BuildSideFront(comp.SideB, comp, previous));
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
            Sides = new WarSideSnapshot[sideStates.Count],
            Contracts = new WarContractSnapshot[contracts.Count],
            WorldEvent = ExportWorldEvent(),
            Flares = flares.Count > 0 ? flares.ToArray() : Array.Empty<WarBattleFlare>(),
        };

        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            snap.Zones[i] = new WarZoneSnapshot
            {
                Id = z.Id, Name = z.Name, Kind = z.Kind, X = z.X, Z = z.Z, RadiusM = z.RadiusM,
                Owner = z.Owner, Strength = z.Strength, Supply = z.Supply,
                CaptureHoldSeconds = z.CaptureHoldSeconds, CandidateOwner = z.CandidateOwner, LinkIds = CloneInts(z.LinkIds),
            };
        }

        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            var pts = new WarPoint[l.RoadPath.Length];
            for (int p = 0; p < pts.Length; p++) pts[p] = new WarPoint(l.RoadPath[p].X, l.RoadPath[p].Z);
            snap.Links[i] = new WarLinkSnapshot
            {
                Id = l.Id, ZoneA = l.ZoneA, ZoneB = l.ZoneB, RoadPath = pts, LengthM = l.LengthM,
                SupplyFlow = l.SupplyFlow, IsSeaOrAirFallback = l.IsSeaOrAirFallback, EntrenchProgress = l.EntrenchProgress,
            };
        }

        for (int i = 0; i < fronts.Count; i++) snap.Fronts[i] = ExportFront(fronts[i]);

        for (int i = 0; i < regiments.Count; i++)
        {
            Regiment r = regiments[i];
            snap.Regiments[i] = new WarRegimentSnapshot
            {
                Id = r.Id, Side = r.Side, UnitIds = CloneInts(r.UnitIds), FrontId = r.FrontId, Role = r.Role,
                Readiness = r.Readiness, ZoneId = r.ZoneId, TargetFrontId = r.TargetFrontId, EtaSeconds = r.EtaSeconds,
            };
        }

        for (int i = 0; i < offensives.Count; i++)
        {
            Offensive o = offensives[i];
            snap.Offensives[i] = new WarOffensiveSnapshot
            {
                Id = o.Id, Side = o.Side, FrontId = o.FrontId, PathZoneIds = CloneInts(o.PathZoneIds),
                Phase = o.Phase, Progress = o.Progress, BuildUpRemainingS = o.BuildUpRemainingS, IsAirAssault = o.IsAirAssault,
            };
        }

        int poolIdx = 0;
        foreach (KeyValuePair<byte, Pool> kvp in pools)
            snap.Pools[poolIdx++] = new WarPoolSnapshot { Side = kvp.Key, Balance = kvp.Value.Balance, IncomePerMin = kvp.Value.IncomePerMin, SpentTotal = kvp.Value.SpentTotal };

        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            snap.Effects[i] = new WarEffectSnapshot
            {
                Id = e.Id, SourceId = e.SourceId, TargetKind = e.TargetKind, TargetId = e.TargetId,
                Stat = e.Stat, Op = e.Op, Factor = e.Factor, UntilGameTime = e.UntilGameTime, Label = e.Label,
            };
        }

        snap.Sides = ExportSides();
        snap.Contracts = ExportContracts();
        return snap;
    }

    internal static WarFrontSnapshot ExportFront(Front f) => new()
    {
        Directive = f.Directive,
        Id = f.Id, Side = f.Side, ComponentId = f.ComponentId, LinkIds = CloneInts(f.LinkIds), RegimentIds = CloneInts(f.RegimentIds),
        Posture = f.Posture, CommanderId = f.CommanderId, HqZoneId = f.HqZoneId, Aggressiveness = f.Aggressiveness, PlanSentence = f.PlanSentence,
        CommanderName = f.CommanderName, CommanderTrait = f.CommanderTrait, HqAlive = f.HqAlive, FrozenUntilGameTime = f.FrozenUntilGameTime,
    };

    private static Front ImportFront(WarFrontSnapshot fs) => new(
        fs.Id, fs.Side, fs.ComponentId, CloneInts(fs.LinkIds), CloneInts(fs.RegimentIds), fs.Posture, fs.CommanderId, fs.HqZoneId,
        fs.Aggressiveness, fs.PlanSentence, fs.CommanderName, fs.CommanderTrait, fs.HqAlive, fs.FrozenUntilGameTime)
        { Directive = fs.Directive };

    internal WarSideSnapshot[] ExportSides()
    {
        if (sideStates.Count == 0) return Array.Empty<WarSideSnapshot>();
        var list = new WarSideSnapshot[sideStates.Count];
        int idx = 0;
        foreach (WarSideState st in sideStates.Values)
            list[idx++] = ExportSide(st);
        return list;
    }

    internal WarContractSnapshot[] ExportContracts()
    {
        if (contracts.Count == 0) return Array.Empty<WarContractSnapshot>();
        var list = new WarContractSnapshot[contracts.Count];
        for (int i = 0; i < contracts.Count; i++)
        {
            WarContract c = contracts[i];
            list[i] = new WarContractSnapshot
            {
                Id = c.Id, Side = c.Side, Kind = c.Kind, TargetZoneId = c.TargetZoneId,
                TargetFrontId = c.TargetFrontId, TargetLinkId = c.TargetLinkId, SourceTag = c.SourceTag,
                Title = c.Title, Detail = c.Detail, TargetName = c.TargetName,
                X = c.X, Z = c.Z, RadiusM = c.RadiusM, Money = c.Money, Xp = c.Xp,
                Progress = c.Progress, ExpiresAt = c.ExpiresAt, Status = c.Status,
                AcceptedByPlayerId = c.AcceptedByPlayerId, AcceptedByName = c.AcceptedByName,
            };
        }
        return list;
    }

    internal WarWorldEventSnapshot ExportWorldEvent() => new WarWorldEventSnapshot
    {
        Id = activeWorldEvent.Id,
        Title = activeWorldEvent.Title,
        Summary = activeWorldEvent.Summary,
        PosterId = activeWorldEvent.PosterId,
        TargetSide = activeWorldEvent.TargetSide,
        StartedAt = activeWorldEvent.StartedAt,
        EndsAt = activeWorldEvent.EndsAt,
    };

    private static WarSideSnapshot ExportSide(WarSideState st)
    {
        WarCabinetCardSnapshot cardSnap = default;
        if (st.ActiveCard != null)
        {
            WarCabinetCard c = st.ActiveCard;
            var choices = new WarCabinetChoiceSnapshot[c.Choices.Length];
            for (int i = 0; i < choices.Length; i++)
                choices[i] = new WarCabinetChoiceSnapshot { Label = c.Choices[i].Label, Summary = c.Choices[i].Summary };
            cardSnap = new WarCabinetCardSnapshot
            {
                Serial = c.Serial, Kind = c.Kind, Side = c.Side, Title = c.Title, Prompt = c.Prompt,
                ArtKey = c.ArtKey, ExpiresAt = c.ExpiresAt, DefaultChoice = c.DefaultChoice,
                ChosenIndex = c.ChosenIndex, ChosenBy = c.ChosenBy, Choices = choices,
            };
        }
        return new WarSideSnapshot { Side = st.Side, Morale = st.Morale, Doctrine = st.Doctrine, Card = cardSnap };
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
        sideStates.Clear();
        contracts.Clear();
        flares.Clear();
        activeWorldEvent = new WarWorldEvent();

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
                var l = new Link(ls.Id, ls.ZoneA, ls.ZoneB, pts, ls.LengthM, ls.SupplyFlow, ls.IsSeaOrAirFallback, ls.EntrenchProgress);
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
            for (int i = 0; i < snap.Regiments.Length; i++)
            {
                WarRegimentSnapshot rs = snap.Regiments[i];
                regiments.Add(new Regiment(rs.Id, rs.Side, rs.FrontId, rs.Role, rs.Readiness, rs.ZoneId, rs.TargetFrontId, rs.EtaSeconds, CloneInts(rs.UnitIds)));
            }

        if (snap.Offensives != null)
            for (int i = 0; i < snap.Offensives.Length; i++)
            {
                WarOffensiveSnapshot os = snap.Offensives[i];
                offensives.Add(new Offensive(os.Id, os.Side, os.FrontId, CloneInts(os.PathZoneIds), os.Phase, os.Progress, os.BuildUpRemainingS, os.IsAirAssault));
            }

        if (snap.Pools != null)
            for (int i = 0; i < snap.Pools.Length; i++)
            {
                WarPoolSnapshot ps = snap.Pools[i];
                pools[ps.Side] = new Pool(ps.Balance, ps.IncomePerMin, ps.SpentTotal);
            }

        if (snap.Effects != null)
            for (int i = 0; i < snap.Effects.Length; i++)
            {
                WarEffectSnapshot es = snap.Effects[i];
                effects.Add(new Effect(es.Id, es.SourceId, es.TargetKind, es.TargetId, es.Stat, es.Op, es.Factor, es.UntilGameTime, es.Label));
            }

        ApplySideSnapshots(snap.Sides);
        ApplyContractSnapshots(snap.Contracts);
        ApplyWorldEventSnapshot(snap.WorldEvent);
        flares.Clear();
        if (snap.Flares != null)
            for (int i = 0; i < snap.Flares.Length; i++) flares.Add(snap.Flares[i]);

        FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
        if (snap.Fronts != null && snap.Fronts.Length > 0)
            for (int i = 0; i < snap.Fronts.Length; i++) fronts.Add(ImportFront(snap.Fronts[i]));
        else
            RebuildFronts(preserveExistingFrontMeta: false);

        GameTime = snap.GameTime;
        GeometryRevision++;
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
        bool mapStaticDirty = delta.FrontsChanged;

        if (delta.ZoneDeltas != null)
        {
            for (int i = 0; i < delta.ZoneDeltas.Length; i++)
            {
                WarZoneDelta zd = delta.ZoneDeltas[i];
                if (!zoneById.TryGetValue(zd.ZoneId, out Zone z)) continue;
                bool wasContested = z.CandidateOwner != z.Owner && z.CaptureHoldSeconds > 0f;
                byte prevCandidate = z.CandidateOwner;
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
                float nextSup = Zone.Clamp01(zd.Supply);
                if (MathF.Abs(z.Supply - nextSup) > WarRules.StrengthChangeEpsilon)
                    mapStaticDirty = true;
                z.Supply = nextSup;
                z.CaptureHoldSeconds = zd.CaptureHoldSeconds >= 0f ? zd.CaptureHoldSeconds : 0f;
                z.CandidateOwner = zd.CandidateOwner;
                bool nowContested = z.CandidateOwner != z.Owner && z.CaptureHoldSeconds > 0f;
                if (nowContested != wasContested || (nowContested && z.CandidateOwner != prevCandidate))
                    mapStaticDirty = true;
            }
        }

        if (delta.LinkDeltas != null)
        {
            for (int i = 0; i < delta.LinkDeltas.Length; i++)
            {
                WarLinkDelta ld = delta.LinkDeltas[i];
                if (linkById.TryGetValue(ld.LinkId, out Link l))
                {
                    float nextFlow = Zone.Clamp01(ld.SupplyFlow);
                    float nextEntrench = Zone.Clamp01(ld.EntrenchProgress);
                    if (MathF.Abs(l.SupplyFlow - nextFlow) > WarRules.StrengthChangeEpsilon ||
                        MathF.Abs(l.EntrenchProgress - nextEntrench) > WarRules.StrengthChangeEpsilon)
                        mapStaticDirty = true;
                    l.SupplyFlow = nextFlow;
                    l.EntrenchProgress = nextEntrench;
                }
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

        if (delta.RegimentDeltas != null && delta.RegimentDeltas.Length > 0)
        {
            for (int i = 0; i < delta.RegimentDeltas.Length; i++)
            {
                WarRegimentDelta rd = delta.RegimentDeltas[i];
                for (int r = 0; r < regiments.Count; r++)
                {
                    if (regiments[r].Id == rd.RegimentId)
                    {
                        float nextReady = Zone.Clamp01(rd.Readiness);
                        if (MathF.Abs(regiments[r].Readiness - nextReady) > WarRules.StrengthChangeEpsilon)
                            mapStaticDirty = true;
                        regiments[r].Readiness = nextReady;
                        regiments[r].EtaSeconds = rd.EtaSeconds >= 0f ? rd.EtaSeconds : 0f;
                        break;
                    }
                }
            }
        }

        if (delta.OffensiveDeltas != null && delta.OffensiveDeltas.Length > 0)
        {
            for (int i = 0; i < delta.OffensiveDeltas.Length; i++)
            {
                WarOffensiveDelta od = delta.OffensiveDeltas[i];
                for (int o = 0; o < offensives.Count; o++)
                {
                    if (offensives[o].Id == od.OffensiveId)
                    {
                        float nextProg = Zone.Clamp01(od.Progress);
                        if (offensives[o].Phase != od.Phase || MathF.Abs(offensives[o].Progress - nextProg) > WarRules.StrengthChangeEpsilon)
                            mapStaticDirty = true;
                        offensives[o].Phase = od.Phase;
                        offensives[o].Progress = nextProg;
                        offensives[o].BuildUpRemainingS = od.BuildUpRemainingS >= 0f ? od.BuildUpRemainingS : 0f;
                        break;
                    }
                }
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
                for (int i = 0; i < delta.Fronts.Length; i++) fronts.Add(ImportFront(delta.Fronts[i]));
        }
        else if (ownerChanged)
        {
            RebuildFronts(preserveExistingFrontMeta: true);
        }
        else if (geometryDirty)
        {
            FrontLineGeometry.BuildFrontComponents(zoneById, links, frontLines);
        }

        if (delta.SidesChanged) ApplySideSnapshots(delta.Sides);
        if (delta.ContractsChanged) ApplyContractSnapshots(delta.Contracts);
        if (delta.WorldEventChanged) ApplyWorldEventSnapshot(delta.WorldEvent);
        if (delta.FlaresChanged)
        {
            flares.Clear();
            if (delta.Flares != null)
                for (int i = 0; i < delta.Flares.Length; i++) flares.Add(delta.Flares[i]);
        }

        GameTime = delta.GameTime;
        if (mapStaticDirty || ownerChanged || geometryDirty)
            GeometryRevision++;
        Revision = delta.NewRevision != 0 ? delta.NewRevision : Revision + 1;
        cachedViewRevision = -1;
        return true;
    }

    private void ApplySideSnapshots(WarSideSnapshot[] list)
    {
        sideStates.Clear();
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarSideSnapshot ss = list[i];
            if (ss.Side == 0) continue;
            WarSideState st = GetOrCreateSideState(ss.Side);
            st.Morale = Math.Clamp(ss.Morale, 0f, 100f);
            st.Doctrine = ss.Doctrine;
            if (ss.Card.Serial > 0)
            {
                WarCabinetChoiceSnapshot[] src = ss.Card.Choices;
                var choices = src != null ? new WarCabinetChoice[src.Length] : Array.Empty<WarCabinetChoice>();
                for (int c = 0; c < choices.Length; c++)
                    choices[c] = new WarCabinetChoice(src[c].Label, src[c].Summary);
                st.ActiveCard = new WarCabinetCard
                {
                    Serial = ss.Card.Serial, Kind = ss.Card.Kind, Side = ss.Card.Side,
                    Title = ss.Card.Title, Prompt = ss.Card.Prompt, ArtKey = ss.Card.ArtKey,
                    ExpiresAt = ss.Card.ExpiresAt, DefaultChoice = ss.Card.DefaultChoice,
                    ChosenIndex = ss.Card.ChosenIndex, ChosenBy = ss.Card.ChosenBy, Choices = choices,
                };
            }
        }
    }

    private void ApplyContractSnapshots(WarContractSnapshot[] list)
    {
        contracts.Clear();
        if (list == null) return;
        for (int i = 0; i < list.Length; i++)
        {
            WarContractSnapshot cs = list[i];
            contracts.Add(new WarContract(
                cs.Id, cs.Side, cs.Kind, cs.TargetZoneId, cs.TargetFrontId, cs.TargetLinkId,
                cs.SourceTag, cs.Title, cs.Detail, cs.TargetName, cs.X, cs.Z, cs.RadiusM,
                cs.Money, cs.Xp, cs.ExpiresAt, cs.Status, cs.Progress, cs.AcceptedByPlayerId, cs.AcceptedByName));
        }
    }

    private void ApplyWorldEventSnapshot(WarWorldEventSnapshot ws)
    {
        activeWorldEvent = new WarWorldEvent
        {
            Id = ws.Id ?? string.Empty,
            Title = ws.Title ?? string.Empty,
            Summary = ws.Summary ?? string.Empty,
            PosterId = ws.PosterId ?? string.Empty,
            TargetSide = ws.TargetSide,
            StartedAt = ws.StartedAt,
            EndsAt = ws.EndsAt,
        };
    }

    public WarSnapshotView ToSnapshotView()
    {
        if (cachedViewRevision == Revision)
            return cachedView;

        zoneViews.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            zoneViews.Add(new WarZoneView(z.Id, z.Name, z.Kind, z.X, z.Z, z.RadiusM, z.Owner, z.CandidateOwner, z.Strength, z.Supply, z.CaptureHoldSeconds));
        }

        linkViews.Clear();
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            bool contested = zoneById.TryGetValue(l.ZoneA, out Zone za) && zoneById.TryGetValue(l.ZoneB, out Zone zb) && za.Owner != zb.Owner;
            linkViews.Add(new WarLinkView(l.Id, l.ZoneA, l.ZoneB, l.LengthM, l.SupplyFlow, l.IsSeaOrAirFallback, contested, l.GetSnapshotRoadPoints(), l.EntrenchProgress));
        }

        frontLineViews.Clear();
        for (int i = 0; i < frontLines.Count; i++)
        {
            FrontLineComponent c = frontLines[i];
            frontLineViews.Add(new WarFrontLineView(c.ComponentId, c.SideA, c.SideB, c.GetSnapshotPoints(), c.GetSnapshotLinkIds()));
        }

        frontViews.Clear();
        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            frontViews.Add(new WarFrontView(f.Id, f.ComponentId, f.Side, f.Posture, f.CommanderId, f.HqZoneId, f.Aggressiveness,
                f.PlanSentence, f.LinkIds.Length, f.RegimentIds.Length, f.CommanderName, f.CommanderTrait, f.HqAlive, f.FrozenUntilGameTime, f.Directive));
        }

        regimentViews.Clear();
        for (int i = 0; i < regiments.Count; i++)
        {
            Regiment r = regiments[i];
            regimentViews.Add(new WarRegimentView(r.Id, r.Side, r.FrontId, r.Role, r.Readiness, r.ZoneId, r.TargetFrontId, r.EtaSeconds, r.UnitIds.Length));
        }

        offensiveViews.Clear();
        for (int i = 0; i < offensives.Count; i++)
        {
            Offensive o = offensives[i];
            offensiveViews.Add(new WarOffensiveView(o.Id, o.Side, o.FrontId, o.Phase, o.Progress, o.BuildUpRemainingS, o.IsAirAssault, o.GetSnapshotPathZoneIds()));
        }

        effectViews.Clear();
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            effectViews.Add(new WarEffectView(e.Id, e.SourceId, e.TargetKind, e.TargetId, e.Stat, e.Op, e.Factor, e.UntilGameTime, e.Label));
        }

        contractViews.Clear();
        for (int i = 0; i < contracts.Count; i++) contractViews.Add(contracts[i].ToView());

        flareViews.Clear();
        for (int i = 0; i < flares.Count; i++)
        {
            WarBattleFlare fl = flares[i];
            if (GameTime < fl.UntilGameTime) flareViews.Add(new WarBattleFlareView(fl.X, fl.Z, fl.ZoneId, fl.Side, fl.UntilGameTime));
        }

        cachedViewRevision = Revision;
        cachedView = new WarSnapshotView(Revision, GameTime, zoneViews, linkViews, frontLineViews, frontViews,
            regimentViews, offensiveViews, effectViews, contractViews, flareViews, activeWorldEvent.ToView());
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

    private Front BuildSideFront(byte side, FrontLineComponent comp, List<Front> previous)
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
            matched?.Id ?? nextFrontId++,
            side,
            comp.ComponentId,
            CloneInts(comp.LinkIds),
            Array.Empty<int>(),
            matched != null ? matched.Posture : WarPosture.Hold,
            matched != null ? matched.CommanderId : 0,
            hqZoneId,
            matched != null ? matched.Aggressiveness : WarAggressiveness.Balanced,
            matched != null ? matched.PlanSentence : string.Empty,
            matched != null ? matched.CommanderName : string.Empty,
            matched != null ? matched.CommanderTrait : WarCommanderTrait.None,
            matched == null || matched.HqAlive,
            matched != null ? matched.FrozenUntilGameTime : 0f)
        { Directive = matched?.Directive ?? default };
    }

    private Front FindPreviousFront(List<Front> previous, byte side, int[] linkIds)
    {
        if (previous == null || previous.Count == 0) return null;
        // A capture can move every link on a front. Match shared endpoints as well as
        // shared links, and consume the match so a split cannot duplicate a main effort.
        int best = -1, bestScore = 0;
        for (int i = 0; i < previous.Count; i++)
        {
            Front f = previous[i];
            if (f.Side != side) continue;
            int score = 0;
            for (int a = 0; a < f.LinkIds.Length; a++)
            {
                if (!TryGetLink(f.LinkIds[a], out Link old)) continue;
                for (int b = 0; b < linkIds.Length; b++)
                {
                    if (!TryGetLink(linkIds[b], out Link current)) continue;
                    if (old.Id == current.Id) score += 100;
                    else if (old.ZoneA == current.ZoneA || old.ZoneA == current.ZoneB ||
                             old.ZoneB == current.ZoneA || old.ZoneB == current.ZoneB) score++;
                }
            }
            if (score == 0) continue;
            if (f.Directive.Priority == WarPriority.Main) score += 10000;
            if (score > bestScore) { bestScore = score; best = i; }
        }
        if (best < 0) return null;
        Front match = previous[best];
        previous.RemoveAt(best);
        return match;
    }

    internal void SyncRegimentLinksToFronts()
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
