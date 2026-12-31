using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Translates the sector war model for other extensions: spotted generals for strikes, commander cards,
/// sortie contracts on the job board, neutral ops-cost stub, and sector/airbase census.
/// </summary>
internal sealed class WarStateAdapters :
    TheaterState.IHighCommandHandler,
    TheaterState.IActiveEventsHandler,
    SecondaryObjectivesState.IView
{
    private readonly WarSpineService spine;
    private readonly List<CommanderView> commanders = new List<CommanderView>(16);
    private readonly List<CommanderLogLine> commandLog = new List<CommanderLogLine>(8);
    private readonly List<SecondaryObjectiveView> objectives = new List<SecondaryObjectiveView>(16);
    private int cachedCmdRevision = -1, cachedObjRevision = -1, selectedForHud;
    private string lastActionResult = string.Empty;

    public WarStateAdapters(WarSpineService owner) => spine = owner;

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

        IReadOnlyList<WarGeneral> generals = spine.Model.Generals;
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            if (g.Side == 0 || g.Side == mySide || !g.IsAlive || !g.IsSpottedBy(mySide)) continue;
            if (skip != null && skip(g.Id)) continue;
            float dx = g.X - nearX, dz = g.Z - nearZ, d2 = dx * dx + dz * dz;
            if (d2 > maxSq || d2 >= bestD2) continue;
            bestD2 = d2;
            string postName = g.AttachmentKind == WarGeneralAttachmentKind.Sector && spine.Model.TryGetSector(g.AttachmentTargetId, out Sector sec)
                ? sec.Name
                : (g.IsInTransit ? "In Transit" : "Command Post");
            target = new CommandPostTarget(
                g.Id,
                g.AttachmentKind == WarGeneralAttachmentKind.Sector ? spine.TryGetGeneralUnit(g.Id) : null,
                g.X, 0f, g.Z, g.RankTitle, g.Name, g.Trait.ToString(), postName, 1800);
        }
        return target.Id != 0;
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
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            bool friendly = localSide != 0 && g.Side == localSide;
            if (!friendly && localSide != 0 && !g.IsSpottedBy(localSide)) continue;
            string post = g.AttachmentKind switch
            {
                WarGeneralAttachmentKind.TheaterHq => "THEATER HQ",
                WarGeneralAttachmentKind.Sector => spine.Model.TryGetSector(g.AttachmentTargetId, out Sector sec) ? sec.Name : "SECTOR",
                WarGeneralAttachmentKind.Group => spine.Model.FindGroup(g.AttachmentTargetId)?.Name ?? "ARMY GROUP",
                _ => "RESERVE",
            };
            string statusLine = g.Status switch
            {
                WarGeneralStatus.Kia => "KIA, PERMANENTLY LOST",
                WarGeneralStatus.InTransitRoad => $"IN TRANSIT (ROAD / {Mathf.CeilToInt(g.TransitEtaS)}s)",
                WarGeneralStatus.InTransitAir => $"IN TRANSIT (AIR / {Mathf.CeilToInt(g.TransitEtaS)}s)",
                _ => g.AttachmentKind == WarGeneralAttachmentKind.Unassigned ? "READY IN RESERVE" : $"COMMANDING {post}",
            };
            commanders.Add(new CommanderView(
                g.Id, 1, friendly, !g.IsAlive, g.Name, g.RankTitle, post, post,
                g.BonusSummary, statusLine, g.Id, null, 0f, g.X, g.Z, 1800, !g.IsAlive));
        }
        return commanders;
    }

    public event Action<ActiveEventView> EventStarted;
    bool TheaterState.IActiveEventsHandler.Available => WarState.Available;
    ActiveEventView TheaterState.IActiveEventsHandler.Current => null;

    float TheaterState.IActiveEventsHandler.SupportCostMultiplierFor(ulong playerId)
    {
        byte side = SideForPlayer(playerId);
        return side != 0 ? WarState.GetOpsCostFactor(side) : 1f;
    }

    float TheaterState.IActiveEventsHandler.SupportCooldownMultiplierFor(ulong playerId) => 1f;
    bool TheaterState.IActiveEventsHandler.AffectsFaction(string factionName) => false;

    string TheaterState.IActiveEventsHandler.PriceSummaryForFaction(string factionName)
    {
        byte side = SideByName(factionName);
        int pct = Mathf.RoundToInt(((side != 0 ? WarState.GetOpsCostFactor(side) : 1f) - 1f) * 100f);
        return pct == 0 ? "NO EFFECT" : $"OPS {(pct > 0 ? "+" : "")}{pct}%";
    }

    IReadOnlyList<SecondaryObjectiveView> SecondaryObjectivesState.IView.Objectives => GetObjectives();
    string SecondaryObjectivesState.IView.Status => WarState.Available ? "Contracts driven by sectors" : "Waiting for theater";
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
                WarContractKind.StrikeHq or WarContractKind.HuntOps or WarContractKind.Cas or WarContractKind.SiegeSupport or WarContractKind.VipStrike or WarContractKind.PlantStrike => ObjectiveFamily.Strike,
                _ => ObjectiveFamily.AirCover,
            };
            var tasking = new ObjectiveTasking(fam, ObjectiveAsset.Site, ObjectiveContact.Known, 0f,
                c.Detail, string.Empty, c.Detail, Array.Empty<ObjectivePhase>(),
                complete ? ObjectiveLifecycle.Completed : active ? ObjectiveLifecycle.Active : ObjectiveLifecycle.Offered);
            objectives.Add(new SecondaryObjectiveView(c.Id, c.Title, c.Detail, c.TargetName,
                c.Status.ToString().ToUpperInvariant(), $"+{c.Xp} allocation", c.Progress,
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
                ActLive = !c.IsOffered || room, Mine = mine, Pay = c.Xp, Currency = "ALLOCATION",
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

    public bool TryGetMorale(int factionId, out float morale) { morale = 50f; return false; }
    public bool TryGetContractMultiplier(int factionId, out float multiplier) { multiplier = 1f; return false; }
    public bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier) { morale = 50f; contractMultiplier = 1f; return false; }
    public void AwardMorale(int factionId, float delta) { }

    public bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census)
    {
        census = TheaterCensus.Unmeasured;
        if (hq == null || !spine.HasGraph) return false;
        byte side = spine.SideOf(hq);
        if (side == 0) return false;
        int ownBases = 0, enemyBases = 0, neutralBases = 0, ownSectors = 0, enemySectors = 0;
        bool anyContested = false;
        IReadOnlyList<Zone> zones = spine.Model.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            if (z.Kind != WarZoneKind.Airbase) continue;
            if (z.Owner == 0) neutralBases++;
            else if (z.Owner == side) ownBases++;
            else enemyBases++;
        }
        IReadOnlyList<Sector> sectors = spine.Model.Sectors;
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            if (s.Owner == side) ownSectors++;
            else if (s.Owner != 0) enemySectors++;
            if (s.IsContested) anyContested = true;
        }
        census.Known = true;
        census.BasesFriendly = (short)ownBases; census.BasesHostile = (short)enemyBases; census.BasesNeutral = (short)neutralBases;
        census.SectorsFriendly = (short)ownSectors; census.SectorsHostile = (short)enemySectors;
        census.Threat = (byte)(anyContested ? 2 : 4);
        census.ThreatWhy = anyContested ? TheaterThreatWhy.GroundContact : TheaterThreatWhy.Nominal;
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
        EventStarted = null;
        commanders.Clear();
        commandLog.Clear();
        objectives.Clear();
        cachedCmdRevision = cachedObjRevision = -1;
        lastActionResult = string.Empty;
        selectedForHud = 0;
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
