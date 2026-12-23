using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed class WarStateAdapters :
    TheaterState.IHighCommandHandler,
    TheaterState.IActiveEventsHandler,
    SecondaryObjectivesState.IView
{
    private readonly WarSpineService spine;
    private readonly List<CommanderView> commanders = new List<CommanderView>(16);
    private readonly List<CommanderLogLine> commandLog = new List<CommanderLogLine>(8);
    private readonly List<SecondaryObjectiveView> objectives = new List<SecondaryObjectiveView>(16);
    private readonly List<WarEventHistoryEntry> eventHistory = new List<WarEventHistoryEntry>(16);
    private readonly HashSet<string> seenEventIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private int cachedCmdRevision = -1, cachedObjRevision = -1, selectedForHud, historyRevision;
    private string lastEventKey = string.Empty, lastActionResult = string.Empty;
    private ActiveEventView cachedEvent;
    private WarEventHistoryEntry? activeHistoryCandidate;

    internal IReadOnlyList<WarEventHistoryEntry> EventHistory => eventHistory;
    internal int HistoryRevision => historyRevision;
    internal bool HasEventOccurred(string id) => !string.IsNullOrEmpty(id) && seenEventIds.Contains(id);

    public WarStateAdapters(WarSpineService owner) => spine = owner;

    internal void BindCategoryAndFocus()
    {
        WarState.BindCategoryAndFocus(
            spine.ReadCategoryProductionView,
            spine.AdjustCategoryAllocationLocal,
            spine.ReadEconomyTelemetryView,
            spine.ReadFocusTreeView,
            spine.StartFocusLocal);
    }

    bool TheaterState.IHighCommandHandler.Available => WarState.Available;
    string TheaterState.IHighCommandHandler.Status => WarState.Available ? "Live via War Spine" : "Theater inactive";
    float TheaterState.IHighCommandHandler.AgeSeconds => 0f;
    IReadOnlyList<CommanderView> TheaterState.IHighCommandHandler.Commanders => GetCommanders();
    IReadOnlyList<CommanderLogLine> TheaterState.IHighCommandHandler.Log => commandLog;

    bool TheaterState.IHighCommandHandler.TryPickStrikePost(
        FactionHQ attacker, float nearX, float nearZ, float maxMetres, Predicate<int> skip, out CommandPostTarget target)
    {
        target = default;
        if (!WarState.Available || attacker == null) return false;
        byte mySide = spine.SideOf(attacker);
        float maxSq = maxMetres > 0f ? maxMetres * maxMetres : float.MaxValue, bestD2 = float.MaxValue;

        // Strictly Fog-of-War gated: only spotted enemy generals can be tasked as strike posts.
        IReadOnlyList<WarGeneral> generals = spine.Model.Generals;
        if (generals.Count > 0)
        {
            for (int i = 0; i < generals.Count; i++)
            {
                WarGeneral g = generals[i];
                if (g.Side == 0 || g.Side == mySide || !g.IsAlive || !g.IsSpottedBy(mySide)) continue;
                if (skip != null && skip(g.Id)) continue;
                float dx = g.X - nearX, dz = g.Z - nearZ, d2 = dx * dx + dz * dz;
                if (d2 > maxSq || d2 >= bestD2) continue;
                bestD2 = d2;
                int frontId = g.AttachmentKind == WarGeneralAttachmentKind.Front ? g.AttachmentTargetId : 0;
                string zoneName = spine.Model.TryGetZone(g.AttachmentTargetId, out Zone gz) && !string.IsNullOrEmpty(gz.Name)
                    ? gz.Name
                    : (g.IsInTransit ? "In Transit" : "Command Post");
                target = new CommandPostTarget(
                    g.Id,
                    frontId != 0 ? spine.TryGetFrontHqUnit(frontId) : null,
                    g.X, 0f, g.Z,
                    g.RankTitle,
                    g.Name,
                    g.Trait.ToString(),
                    zoneName,
                    1800);
            }
            return target.Id != 0;
        }

        return false;
    }

    private IReadOnlyList<CommanderView> GetCommanders()
    {
        if (!WarState.Available) return Array.Empty<CommanderView>();
        int rev = spine.Model.Revision;
        if (cachedCmdRevision == rev) return commanders;
        cachedCmdRevision = rev;
        commanders.Clear();
        byte localSide = WarState.LocalSide;

        IReadOnlyList<WarGeneral> generals = spine.Model.Generals;
        if (generals.Count > 0)
        {
            for (int i = 0; i < generals.Count; i++)
            {
                WarGeneral g = generals[i];
                bool friendly = localSide != 0 && g.Side == localSide;
                if (!friendly && localSide != 0 && !g.IsSpottedBy(localSide))
                    continue;
                string post = g.AttachmentKind switch
                {
                    WarGeneralAttachmentKind.TheaterHq => "THEATER HQ",
                    WarGeneralAttachmentKind.Front => $"FRONT #{g.AttachmentTargetId}",
                    WarGeneralAttachmentKind.Factory => spine.Model.TryGetZone(g.AttachmentTargetId, out Zone fz) ? $"FACTORY {fz.Name}" : "FACTORY",
                    WarGeneralAttachmentKind.City => spine.Model.TryGetZone(g.AttachmentTargetId, out Zone cz) ? $"CITY {cz.Name}" : "CITY",
                    _ => "RESERVE",
                };
                string statusLine = g.Status switch
                {
                    WarGeneralStatus.Kia => "KIA, PERMANENTLY LOST",
                    WarGeneralStatus.InTransitRoad => $"IN TRANSIT (ROAD · {WarGeneralAi.FormatEta(g.TransitEtaS)})",
                    WarGeneralStatus.InTransitAir => $"IN TRANSIT (AIR · {WarGeneralAi.FormatEta(g.TransitEtaS)})",
                    _ => g.AttachmentKind == WarGeneralAttachmentKind.Unassigned ? "READY IN RESERVE" : $"COMMANDING {post}",
                };
                commanders.Add(new CommanderView(
                    g.Id, 1, friendly, !g.IsAlive,
                    g.Name, g.RankTitle, post, post,
                    g.BonusSummary, statusLine, g.Id, null, 0f, g.X, g.Z, 1800, !g.IsAlive));
            }
            return commanders;
        }

        IReadOnlyList<Front> fronts = spine.Model.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            if (localSide != 0 && f.Side != localSide) continue;
            spine.Model.TryGetZone(f.HqZoneId, out Zone hq);
            string trait = f.CommanderTrait switch
            {
                WarCommanderTrait.Spearhead => "SPEARHEAD (+20% ATTACK)",
                WarCommanderTrait.Engineer => "ENGINEER (+25% TRENCH, +15% DEF)",
                WarCommanderTrait.Signal => "SIGNAL (+15% SUPPLY)",
                WarCommanderTrait.Quartermaster => "QUARTERMASTER (+15% READINESS)",
                _ => "NO TRAIT",
            };
            commanders.Add(new CommanderView(f.CommanderId, 1, localSide != 0 && f.Side == localSide, !f.HqAlive,
                f.CommanderName, "GEN", "FRONT COMMANDER", hq != null ? hq.Name : $"Front {f.Id}",
                trait, f.PlanSentence, f.CommanderId, null, 0f, hq != null ? hq.X : 0f, hq != null ? hq.Z : 0f, 1500, !f.HqAlive));
        }
        return commanders;
    }

    public event Action<ActiveEventView> EventStarted;
    bool TheaterState.IActiveEventsHandler.Available => WarState.Available;
    ActiveEventView TheaterState.IActiveEventsHandler.Current => GetCurrentEventView();

    internal void NotifyEventTick()
    {
        ActiveEventView view = GetCurrentEventView();
        string key = view != null ? $"{view.Id}:{view.StartedAtMissionTime:0.0}" : string.Empty;
        if (!string.Equals(key, lastEventKey, StringComparison.Ordinal))
        {
            if (activeHistoryCandidate.HasValue)
            {
                RecordHistory(activeHistoryCandidate.Value);
                activeHistoryCandidate = null;
            }
            lastEventKey = key;
            if (view != null)
            {
                WarWorldEvent raw = spine.Model.ActiveWorldEvent;
                WarEventDef def = WarEventCatalog.Find(raw.Id);
                activeHistoryCandidate = new WarEventHistoryEntry(
                    raw.Id,
                    raw.Title,
                    raw.Summary,
                    raw.PosterId,
                    raw.TargetSide,
                    raw.StartedAt,
                    raw.EndsAt,
                    def != null ? def.Tier : WarEventTier.Medium,
                    def != null ? def.Category : WarEventCategory.Economic);
                seenEventIds.Add(raw.Id);
                historyRevision++;
                EventStarted?.Invoke(view);
            }
        }
    }

    private void RecordHistory(WarEventHistoryEntry entry)
    {
        int cap = spine.EventSettings != null ? Math.Clamp(spine.EventSettings.HistoryLength.Value, 0, 16) : 16;
        if (cap <= 0) return;
        eventHistory.Insert(0, entry);
        while (eventHistory.Count > cap) eventHistory.RemoveAt(eventHistory.Count - 1);
        historyRevision++;
    }

    private ActiveEventView GetCurrentEventView()
    {
        WarWorldEvent ev = spine.Model.ActiveWorldEvent;
        if (ev == null || string.IsNullOrEmpty(ev.Id)) { cachedEvent = null; return null; }
        if (cachedEvent != null && string.Equals(cachedEvent.Id, ev.Id, StringComparison.Ordinal) &&
            MathF.Abs(cachedEvent.StartedAtMissionTime - ev.StartedAt) < 0.1f) return cachedEvent;
        WarEventDef def = WarEventCatalog.Find(ev.Id);
        string category = def != null ? WarEventCatalog.CategoryLabel(def.Category) : "STRATEGIC";
        string tier = def != null ? WarEventCatalog.TierLabel(def.Tier) : "WORLD";
        bool isSuper = def != null && def.Tier == WarEventTier.Super;
        string flavor = def != null && !string.IsNullOrEmpty(def.Briefing) ? def.Briefing : ev.Summary;
        string target = spine.SideDisplayName(ev.TargetSide);
        cachedEvent = new ActiveEventView(ev.Id, ev.Title, flavor, category, tier, target, isSuper,
            ev.PosterId, ev.Summary, Array.Empty<ActiveEventStep>(), ev.StartedAt, ev.EndsAt);
        return cachedEvent;
    }

    float TheaterState.IActiveEventsHandler.SupportCostMultiplierFor(ulong playerId)
    {
        byte side = SideForPlayer(playerId);
        return side != 0 ? WarState.GetOpsCostFactor(side) : 1f;
    }

    float TheaterState.IActiveEventsHandler.SupportCooldownMultiplierFor(ulong playerId) => 1f;

    bool TheaterState.IActiveEventsHandler.AffectsFaction(string factionName)
    {
        WarWorldEvent ev = spine.Model.ActiveWorldEvent;
        if (ev == null || string.IsNullOrEmpty(ev.Id)) return false;
        return ev.TargetSide == 0 || SideByName(factionName) == ev.TargetSide;
    }

    string TheaterState.IActiveEventsHandler.PriceSummaryForFaction(string factionName)
    {
        byte side = SideByName(factionName);
        int pct = Mathf.RoundToInt(((side != 0 ? WarState.GetOpsCostFactor(side) : 1f) - 1f) * 100f);
        return pct == 0 ? "NO EFFECT" : $"OPS {(pct > 0 ? "+" : "")}{pct}%";
    }

    IReadOnlyList<SecondaryObjectiveView> SecondaryObjectivesState.IView.Objectives => GetObjectives();
    string SecondaryObjectivesState.IView.Status => WarState.Available ? "Contracts driven by War Spine" : "Waiting for theater";
    int SecondaryObjectivesState.IView.ActiveLimit => 2;
    bool SecondaryObjectivesState.IView.IsFresh => WarState.Available;
    float SecondaryObjectivesState.IView.SnapshotAgeSeconds => WarState.Available ? 0f : float.MaxValue;
    int SecondaryObjectivesState.IView.SelectedForHud => selectedForHud;
    bool SecondaryObjectivesState.IView.IsActionPending => false;
    string SecondaryObjectivesState.IView.ActionResult => lastActionResult;
    void SecondaryObjectivesState.IView.Refresh() { }
    void SecondaryObjectivesState.IView.SelectForHud(int id) => selectedForHud = id;

    void SecondaryObjectivesState.IView.RequestAccept(int id)
    {
        WarOrderResult res = WarState.AcceptContract(id);
        lastActionResult = res.CausalSentence;
        if (res.Accepted) selectedForHud = id;
    }

    void SecondaryObjectivesState.IView.RequestCancel(int id)
    {
        WarOrderResult res = WarState.CancelContract(id);
        lastActionResult = res.CausalSentence;
        if (res.Accepted && selectedForHud == id) selectedForHud = 0;
    }

    private IReadOnlyList<SecondaryObjectiveView> GetObjectives()
    {
        if (!WarState.Available) return Array.Empty<SecondaryObjectiveView>();
        int rev = spine.Model.Revision;
        if (cachedObjRevision == rev) return objectives;
        cachedObjRevision = rev;
        objectives.Clear();
        byte side = WarState.LocalSide;
        float now = spine.Model.GameTime;
        IReadOnlyList<WarContract> list = spine.Model.Contracts;
        for (int i = 0; i < list.Count; i++)
        {
            WarContract c = list[i];
            if (side != 0 && c.Side != side) continue;
            bool offered = c.Status == WarContractStatus.Offered, active = c.Status == WarContractStatus.Active,
                complete = c.Status == WarContractStatus.Completed;
            ObjectiveFamily fam = c.Kind switch
            {
                WarContractKind.Sead => ObjectiveFamily.Electronic,
                WarContractKind.ConvoyEscort or WarContractKind.ConvoyInterdict => ObjectiveFamily.Logistics,
                WarContractKind.StrikeHq or WarContractKind.HuntOps or WarContractKind.Cas or WarContractKind.SiegeSupport or WarContractKind.VipStrike => ObjectiveFamily.Strike,
                _ => ObjectiveFamily.AirCover,
            };
            var tasking = new ObjectiveTasking(fam, ObjectiveAsset.Site, ObjectiveContact.Known, 0f,
                c.Detail, string.Empty, c.Detail, Array.Empty<ObjectivePhase>(),
                complete ? ObjectiveLifecycle.Completed : active ? ObjectiveLifecycle.Active : ObjectiveLifecycle.Offered);
            objectives.Add(new SecondaryObjectiveView(c.Id, c.Title, c.Detail, c.TargetName,
                c.Status.ToString().ToUpperInvariant(), $"+{c.Money} / +{c.Xp} XP", c.Progress,
                Math.Max(0f, c.ExpiresAt - now), c.Money, c.Xp, complete, offered, active, true,
                c.X, c.Z, c.RadiusM, c.AcceptedByName, tasking));
        }
        return objectives;
    }

    public JobBoardState.Source CreateJobBoardSource() => new JobBoardState.Source("operations", CopyJobs, ActJob, ReleaseJob);

    private void CopyJobs(List<JobRow> into)
    {
        IReadOnlyList<SecondaryObjectiveView> cards = GetObjectives();
        int active = 0;
        for (int i = 0; i < cards.Count; i++) if (cards[i].IsActive) active++;
        bool room = active < 2;
        for (int i = 0; i < cards.Count; i++)
        {
            SecondaryObjectiveView c = cards[i];
            if (!c.IsActive && !c.IsOffered) continue;
            bool mine = c.IsActive && c.Id == selectedForHud;
            string clock = c.SecondsRemaining > 0f ? AvNum.Clock((int)c.SecondsRemaining) : "";
            into.Add(new JobRow
            {
                Kind = JobKind.Contract, Id = c.Id, Title = c.Title, Detail = c.Target,
                State = c.IsOffered ? "OFFER " + clock : "ACTIVE " + clock,
                Act = c.IsOffered ? "ACCEPT" : mine ? "" : "SELECT",
                ActLive = !c.IsOffered || room, Mine = mine, Pay = c.Money, Currency = "ALLOCATION",
                HasSite = c.HasMarker, X = c.X, Z = c.Z,
            });
        }
    }

    private void ActJob(int id)
    {
        IReadOnlyList<SecondaryObjectiveView> cards = GetObjectives();
        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i].Id != id) continue;
            if (cards[i].IsOffered) ((SecondaryObjectivesState.IView)this).RequestAccept(id);
            else if (cards[i].IsActive) selectedForHud = id;
            break;
        }
    }

    private void ReleaseJob(int id) { if (selectedForHud == id) selectedForHud = 0; }

    public bool TryGetMorale(int factionId, out float morale)
    {
        morale = 50f;
        byte side = SideForId(factionId);
        if (side == 0) return false;
        morale = spine.Model.GetMorale(side);
        return true;
    }

    public bool TryGetContractMultiplier(int factionId, out float multiplier)
    {
        multiplier = 1f;
        if (!TryGetMorale(factionId, out float morale)) return false;
        multiplier = WarTheaterRules.ContractMultiplier(morale);
        return true;
    }

    public bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier)
    {
        contractMultiplier = 1f;
        if (!TryGetMorale(factionId, out morale)) return false;
        contractMultiplier = WarTheaterRules.ContractMultiplier(morale);
        return true;
    }

    public void AwardMorale(int factionId, float delta)
    {
        if (!GameAccess.IsServer()) return;
        byte side = SideForId(factionId);
        if (side != 0) WarTheaterRules.AdjustMorale(spine.Model, side, delta);
    }

    public bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census)
    {
        census = TheaterCensus.Unmeasured;
        if (hq == null || !spine.HasGraph) return false;
        byte side = spine.SideOf(hq);
        if (side == 0) return false;
        int ownBases = 0, enemyBases = 0, neutralBases = 0, ownSectors = 0, enemySectors = 0;
        IReadOnlyList<Zone> zones = spine.Model.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            if (z.Kind == WarZoneKind.Airbase)
            {
                if (z.Owner == 0) neutralBases++;
                else if (z.Owner == side) ownBases++;
                else enemyBases++;
            }
            if (z.Owner == side) ownSectors++;
            else if (z.Owner != 0) enemySectors++;
        }
        census.Known = true;
        census.BasesFriendly = (short)ownBases; census.BasesHostile = (short)enemyBases; census.BasesNeutral = (short)neutralBases;
        census.SectorsFriendly = (short)ownSectors; census.SectorsHostile = (short)enemySectors;
        bool activeAir = spine.Model.AirPackages.Count > 0;
        // A spent or resting attack stays on the books for minutes; it is no ground contact.
        bool activeOps = false;
        for (int i = 0; i < spine.Model.Offensives.Count; i++)
            activeOps |= spine.Model.Offensives[i].Phase is WarOffensivePhase.BuildUp or WarOffensivePhase.Attack;
        census.Threat = (byte)(activeOps ? 2 : activeAir ? 3 : 4);
        census.ThreatWhy = activeOps ? TheaterThreatWhy.GroundContact : TheaterThreatWhy.Nominal;
        return true;
    }

    public bool TryGetLatestCensus(out TheaterCensus census, out float appliedAtUnscaled)
    {
        appliedAtUnscaled = Time.unscaledTime;
        if (GameAccess.TryGetLocalFaction(out FactionHQ hq) && TryMeasureCensus(hq, out census)) return true;
        census = TheaterCensus.Unmeasured; appliedAtUnscaled = -1f; return false;
    }

    public void Reset()
    {
        EventStarted = null; commanders.Clear(); commandLog.Clear(); objectives.Clear();
        eventHistory.Clear(); seenEventIds.Clear(); activeHistoryCandidate = null; historyRevision = 0;
        cachedCmdRevision = cachedObjRevision = -1; lastEventKey = lastActionResult = string.Empty;
        cachedEvent = null; selectedForHud = 0;
    }

    private byte SideForId(int factionId)
    {
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
            foreach (FactionHQ hq in hqs)
                if (hq != null && hq.GetInstanceID() == factionId) return spine.SideOf(hq);
        return 0;
    }

    private byte SideByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
            foreach (FactionHQ hq in hqs)
                if (hq != null && hq.faction != null && string.Equals(hq.faction.factionName, name, StringComparison.OrdinalIgnoreCase))
                    return spine.SideOf(hq);
        return 0;
    }

    private byte SideForPlayer(ulong playerId)
    {
        if (playerId == PlayerIdentity.None) return WarState.LocalSide;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq.factionPlayers == null) continue;
                for (int i = 0; i < hq.factionPlayers.Count; i++)
                {
                    Player p = hq.factionPlayers[i].Player;
                    if (p != null && PlayerIdentity.Of(p) == playerId) return spine.SideOf(hq);
                }
            }
        return 0;
    }
}
