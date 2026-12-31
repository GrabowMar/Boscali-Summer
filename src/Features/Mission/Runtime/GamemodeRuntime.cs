using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Outcomes;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Runs the WarBox, Fuzzball or Heavyweight match on the host: teams, cargo route and deliveries, kills, round restarts and
/// victory, and feeds the score to HUD and mission page.
/// </summary>
internal sealed class GamemodeRuntime : ITickRunner, ISceneService, IDisposable
{
    private sealed class Load
    {
        public Aircraft Aircraft;
        public Player Pilot;
        public int Team, Leg;
        public Airbase Destination;
        public readonly Dictionary<UnitDefinition, int> Payloads = new Dictionary<UnitDefinition, int>();
    }

    private sealed class Delivery
    {
        public Container Unit;
        public Player Pilot;
        public int Team, Leg;
        public string Manifest;
        public Airbase Destination;
        public float Settled = -1f;
    }

    private readonly Dictionary<Aircraft, Load> loads = new Dictionary<Aircraft, Load>();
    private readonly List<Delivery> deliveries = new List<Delivery>();
    private readonly List<Aircraft> deadLoads = new List<Aircraft>();
    private readonly Dictionary<Airbase, FactionHQ> originalOwners = new Dictionary<Airbase, FactionHQ>();
    private readonly FactionHQ[] teams = new FactionHQ[2];
    private readonly Airbase[] destinations = new Airbase[2];
    private Airbase source;
    private NuclearOption.SavedMission.Mission mission;
    private GamemodeMatch match;
    private GamemodeNet network;
    private float nextTick, nextHudRefresh, nextPilotTick, clock;
    private float nextRoundAt = -1f;   // Fuzzball only: when the banner ends and the next round starts
    private string lastHudNotice;
    private int appliedLeg = -1;
    private GamemodePhase appliedPhase;
    private bool resultSent;
    private string problem;

    public static GamemodeRuntime Active { get; private set; }
    private static string kindSource;
    private static GameModeKind cachedKind;
    // Asked several times a frame and on every part hit: the description is split only when it is another string.
    public static GameModeKind Kind
    {
        get
        {
            string description = MissionManager.CurrentMission?.missionSettings?.description;
            if (!ReferenceEquals(description, kindSource))
            {
                cachedKind = GamemodeRules.DetectMode(description);
                kindSource = description;
            }
            return cachedKind;
        }
    }
    public static bool Competitive => Kind == GameModeKind.Fuzzball || Kind == GameModeKind.Heavyweight;
    // Fuzzball's banner between rounds is still flying time.
    public static bool CanFly => !Competitive || Active != null && Active.match != null &&
        (Active.match.Phase == GamemodePhase.Running || Active.match.Mode == GameModeKind.Fuzzball);
    public GamemodeStatus Current { get; private set; }
    public void Configure(GamemodeNet net) { network = net; Active = this; }
    public void Apply(GamemodeStatus status) => Current = status;

    public bool TryRead(out MissionDashboardStatus status)
    {
        status = default;
        GameModeKind kind = Kind;
        if (!MissionManager.IsRunning || kind == GameModeKind.None) return false;
        GamemodeStatus report = Current;
        bool ready = report.Mode == kind;
        bool competitive = kind != GameModeKind.WarBox;
        string phase = !ready ? "WAITING FOR HOST" : report.Phase == GamemodePhase.Finished ?
            report.Winner < 0 ? "DRAW" : (report.Winner == 0 ? "BDF" : "PALA") + " WINS" :
            report.Phase == GamemodePhase.Intermission ? "ROLE SWAP" :
            kind == GameModeKind.WarBox ? "CAMPAIGN" : kind == GameModeKind.Heavyweight ? "LEG " + report.Leg : "IN PROGRESS";
        string detail = kind == GameModeKind.WarBox ? "SUSTAINED WAR / DYNAMIC OPERATIONS" :
            kind == GameModeKind.Fuzzball ? "FIRST TO " + GamemodeRules.FuzzballKillTarget + " KILLS" : "TWO LEGS / ROLES SWAP";
        if (ready && kind == GameModeKind.Heavyweight && report.Phase == GamemodePhase.Running)
            detail = (report.TransportingTeam == 0 ? "BDF" : "PALA") + " HAUL / " + report.Cargo + " CRATES LOADED";
        status = new MissionDashboardStatus
        {
            Name = kind == GameModeKind.WarBox ? "WARBOX" : kind == GameModeKind.Fuzzball ? "FUZZBALL" : "HEAVYWEIGHT",
            Phase = phase, Ready = ready, HasScores = ready && competitive, HasTimer = ready && competitive, OwnScoreboard = kind == GameModeKind.Fuzzball,
            RemainingSeconds = ready ? report.Remaining : 0f,
            Score0 = ready ? report.Score0 : 0, Score1 = ready ? report.Score1 : 0,
            Objective = ready && kind == GameModeKind.Heavyweight && report.Phase == GamemodePhase.Running
                ? "Haul cargo from the source field to your assigned field. Release it on the ground: 1 point per crate. Interceptors deny deliveries."
                : !string.IsNullOrEmpty(report.Instruction) ? report.Instruction : "Waiting for a fresh authoritative mission report.",
            Route = ready ? report.Route ?? "" : "", Detail = detail
        };
        return true;
    }

    // Battle saves: a loaded match waits here for the next host tick, which is also where a fresh match is made.
    private double[] resume;

    internal double[] SaveMatch() => match != null && match.Mode != GameModeKind.None ? match.Save() : null;

    internal void LoadMatch(double[] saved) => resume = saved;

    public void ResetForScene()
    {
        mission = null; match = null; source = null; problem = null;
        teams[0] = teams[1] = null; destinations[0] = destinations[1] = null;
        loads.Clear(); deliveries.Clear(); originalOwners.Clear();
        containerDefs.Clear(); nonContainerDefs.Clear();
        appliedLeg = -1; resultSent = false; nextTick = 0; nextHudRefresh = 0f; lastHudNotice = null; Current = default;
        nextPilotTick = 0f; nextRoundAt = -1f;
        network?.ResetScene();
        FuzzballFlight.Reset();
    }

    public void Dispose()
    {
        ResetForScene();
        network = null;
        resume = null;
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void Tick(float dt)
    {
        network?.Tick(Time.unscaledTime);
        TickHud();
        if (!MissionManager.IsRunning || Kind == GameModeKind.None)
        {
            if (mission != null) ResetForScene();
            return;
        }
        // A pilot waits two seconds for the next plane, so look for them more often than once a second.
        if (match != null && Time.unscaledTime >= nextPilotTick && Kind == GameModeKind.Fuzzball &&
            ReferenceEquals(mission, MissionManager.CurrentMission) && GameAccess.IsServer() && MissionTimeSource.TryNow(out float time))
        {
            nextPilotTick = Time.unscaledTime + 0.25f;
            FuzzballFlight.TickPilots(time);
        }
        if (Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + 1f;
        if (!GameAccess.IsServer() || !MissionTimeSource.TryNow(out float now)) return;
        if (!ReferenceEquals(mission, MissionManager.CurrentMission))
        {
            ResetForScene();
            mission = MissionManager.CurrentMission;
        }
        if (match == null)
        {
            teams[0] = FactionRegistry.HqFromName(SideNames.Bdf);
            teams[1] = FactionRegistry.HqFromName(SideNames.Pala);
            if (teams[0] == null || teams[1] == null) return;
            if (Kind == GameModeKind.Heavyweight && !FindRoute()) return;
            match = new GamemodeMatch(Kind, now);
        }
        if (resume != null)
        {
            match.Resume(now, resume);
            resume = null;
        }
        clock = now;
        match.Tick(now);
        ApplyTransitions(now);
        if (Kind == GameModeKind.Fuzzball)
        {
            if (nextRoundAt >= 0f && now >= nextRoundAt) StartRound(now);
            FuzzballFlight.Enforce();
        }
        else if (Kind == GameModeKind.Heavyweight && match.Phase == GamemodePhase.Running)
        {
            FuzzballFlight.GrantAircraft();
            ObserveLoads();
            ObserveDeliveries(now);
        }
        if (Competitive)
            for (int i = 0; i < teams.Length; i++) if (teams[i] != null) teams[i].NetworkfactionScore = match.Score(i);
        GameManager.GetLocalPlayer<Player>(out Player local);
        Apply(Snapshot(local));
    }

    private bool FindRoute()
    {
        var bases = FactionRegistry.airbaseLookup;
        bool found = false;
        foreach (string[] route in Routes)
            if (bases.TryGetValue(route[0], out source) && bases.TryGetValue(route[1], out destinations[0]) && bases.TryGetValue(route[2], out destinations[1]))
            {
                found = true;
                break;
            }
        if (!found)
        {
            List<string> own = ModeStrips();
            found = own.Count >= 2 && bases.TryGetValue(own[0], out source) && bases.TryGetValue(own[1], out destinations[0]);
            if (found) destinations[1] = destinations[0];
        }
        if (!found)
        {
            problem = "Heavyweight route unavailable: this map has none of the mode's airfields.";
            return false;
        }
        foreach (Airbase airbase in bases.Values)
            if (airbase != null && !originalOwners.ContainsKey(airbase)) originalOwners.Add(airbase, airbase.CurrentHQ);
        problem = null;
        return true;
    }

    private static readonly string[][] Routes =
    {
        new[] { "Maris Airport", "K92 Highway Strip", "South Boscali General Aviation" },
    };

    internal static List<string> ModeStrips()
    {
        var names = new List<string>();
        List<SavedAirbase> saved = MissionManager.CurrentMission?.airbases;
        if (saved == null) return names;
        foreach (SavedAirbase airbase in saved)
            if (airbase != null && airbase.IsOverride && !airbase.Disabled && !string.IsNullOrEmpty(airbase.UniqueName)) names.Add(airbase.UniqueName);
        return names;
    }

    private int Team(FactionHQ hq) => hq == null ? -1 : hq == teams[0] ? 0 : hq == teams[1] ? 1 : -1;
    private static string Field(Airbase airbase) => airbase != null ? airbase.SavedAirbase?.UniqueName ?? "" : "";
    private static bool Near(Unit unit, Airbase airbase, float radius)
    {
        if (unit == null || airbase == null || airbase.center == null) return false;
        float dx = unit.transform.position.x - airbase.center.position.x;
        float dz = unit.transform.position.z - airbase.center.position.z;
        return dx * dx + dz * dz <= radius * radius;
    }

    private void StartRound(float now)
    {
        ClearSorties();
        match = new GamemodeMatch(Kind, now);
        appliedLeg = -1; resultSent = false; nextRoundAt = -1f;
        FuzzballFlight.NewRound();
    }

    private void ApplyTransitions(float now)
    {
        if (match == null || appliedLeg == match.Leg && appliedPhase == match.Phase) return;
        bool first = appliedLeg < 0;
        appliedLeg = match.Leg; appliedPhase = match.Phase;
        if (Kind == GameModeKind.Fuzzball && match.Phase == GamemodePhase.Finished)
            nextRoundAt = now + FuzzballRules.IntermissionSeconds;
        if (Kind == GameModeKind.Heavyweight)
        {
            if (!first) ClearSorties();
            if (match.Phase == GamemodePhase.Running)
            {
                FactionHQ transport = teams[match.TransportingTeam], attack = teams[1 - match.TransportingTeam];
                foreach (var pair in originalOwners)
                {
                    Airbase airbase = pair.Key;
                    if (airbase == null) continue;

                    FactionHQ owner = airbase == source || airbase == destinations[0] || airbase == destinations[1] ? transport :
                        pair.Value == null ? null : attack;
                    ((ICapturable)airbase).Capture.ForceCapture(owner);
                    ((ICapturable)airbase).Capture.SetCapturable(false);
                }
            }
        }
        if (match.Phase != GamemodePhase.Finished || resultSent) return;
        resultSent = true;

        // Fuzzball never ends the mission: the banner runs and the next round follows.
        if (Kind != GameModeKind.Fuzzball && match.Winner >= 0 && teams[match.Winner] != null) teams[match.Winner].DeclareEndGame(EndType.Victory);
    }

    private void ClearSorties()
    {
        loads.Clear(); deliveries.Clear();
        var spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;

        var units = new List<Unit>();
        foreach (PersistentUnit persistent in UnitRegistry.persistentUnitLookup.Values)
            if (persistent.unit != null) units.Add(persistent.unit);
        foreach (Unit unit in units)
            if (unit != null && (unit is Aircraft || unit is Missile || unit is Container || unit is PilotDismounted))
            {
                if (unit is Aircraft aircraft && aircraft.Player != null && aircraft.Player.Aircraft == aircraft)
                {
                    bool flying = !aircraft.disabled;
                    // The game's own "sortie over" clears the pilot's HUD; it removes the plane itself two seconds later.
                    if (flying) aircraft.ReturnToInventory();
                    aircraft.Player.RemoveAircraft(aircraft);
                    if (flying) continue;
                }
                spawner.ServerObjectManager.Destroy(unit.gameObject);
            }
    }

    private readonly HashSet<UnitDefinition> containerDefs = new HashSet<UnitDefinition>();
    private readonly HashSet<UnitDefinition> nonContainerDefs = new HashSet<UnitDefinition>();

    private bool IsContainerDefinition(UnitDefinition def)
    {
        if (def == null || def.unitPrefab == null) return false;
        if (containerDefs.Contains(def)) return true;
        if (nonContainerDefs.Contains(def)) return false;
        bool isContainer = def.unitPrefab.GetComponent<Container>() != null;
        if (isContainer) containerDefs.Add(def);
        else nonContainerDefs.Add(def);
        return isContainer;
    }

    private void ObserveLoads()
    {
        deadLoads.Clear();
        foreach (var pair in loads)
            if (pair.Key == null || pair.Key.disabled || pair.Value.Pilot == null ||
                pair.Key.Player != pair.Value.Pilot || Team(pair.Value.Pilot.HQ) != pair.Value.Team) deadLoads.Add(pair.Key);
        foreach (Aircraft aircraft in deadLoads) loads.Remove(aircraft);
        Airbase activeDestination = destinations[GamemodeRules.HeavyweightDestinationIndex(match.RemainingSeconds, destinations.Length)];
        foreach (Aircraft aircraft in UnitRegistry.allAircraft)
        {
            if (loads.Count >= 256) break;
            if (aircraft == null || aircraft.disabled || aircraft.Player == null ||
                Team(aircraft.NetworkHQ) != match.TransportingTeam || aircraft.Player.HQ != aircraft.NetworkHQ ||
                !aircraft.IsLanded() || !Near(aircraft, source, 2200f)) continue;
            loads.TryGetValue(aircraft, out Load existing);
            if (existing != null) existing.Payloads.Clear();
            Load load = existing;
            foreach (WeaponStation station in aircraft.weaponStations)
                foreach (Weapon weapon in station.Weapons)
                    if (weapon is UnitCargo hold && hold.GetAmmoTotal() > 0)
                        foreach (UnitDefinition carried in hold.GetCargoDefinitions())
                            if (IsContainerDefinition(carried))
                            {
                                if (load == null) load = new Load();
                                load.Payloads.TryGetValue(carried, out int count);
                                load.Payloads[carried] = count + 1;
                            }

            if (load != null && load.Payloads.Count > 0)
            {
                load.Aircraft = aircraft;
                load.Pilot = aircraft.Player;
                load.Team = match.TransportingTeam;
                load.Leg = match.Leg;
                load.Destination = activeDestination;
                loads[aircraft] = load;
            }
            else if (existing != null)
            {
                loads.Remove(aircraft);
            }
        }
    }

    public void CargoReleased(Unit cargo, Unit owner, Player pilot)
    {
        if (!GameAccess.IsServer() || Kind != GameModeKind.Heavyweight || match == null ||
            !(cargo is Container container) || !(owner is Aircraft aircraft) || deliveries.Count >= 512 ||
            !loads.TryGetValue(aircraft, out Load load) || load.Leg != match.Leg || load.Pilot != pilot ||
            pilot == null || pilot.HQ != aircraft.NetworkHQ || Team(pilot.HQ) != load.Team ||
            !load.Payloads.TryGetValue(cargo.definition, out int remaining) || remaining <= 0) return;
        load.Payloads[cargo.definition] = remaining - 1;
        string id = match.Leg + ":" + container.persistentID;
        if (!match.TryLoadCargo(MissionTimeSource.Now(), id, load.Team, Field(source), Field(load.Destination), 1)) return;
        deliveries.Add(new Delivery
        {
            Unit = container, Pilot = pilot, Team = load.Team, Leg = match.Leg,
            Manifest = id, Destination = load.Destination
        });
    }

    private void ObserveDeliveries(float now)
    {
        for (int i = deliveries.Count - 1; i >= 0; i--)
        {
            Delivery item = deliveries[i];
            Container cargo = item.Unit;
            if (cargo == null || cargo.disabled || item.Pilot == null || Team(item.Pilot.HQ) != item.Team ||
                Team(cargo.NetworkHQ) != item.Team || item.Leg != match.Leg)
            { match.DiscardCargo(now, item.Manifest); deliveries.RemoveAt(i); continue; }
            bool settled = !cargo.IsSlung() && cargo.rb != null && cargo.rb.linearVelocity.sqrMagnitude < 1f &&
                Near(cargo, item.Destination, 800f) && Physics.Raycast(cargo.transform.position + Vector3.up,
                    Vector3.down, 6f, (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            item.Settled = settled ? (item.Settled < 0 ? now : item.Settled) : -1f;
            if (item.Settled < 0 || now - item.Settled < 5f) continue;
            if (match.TryDeliverCargo(now, item.Manifest, "delivered:" + item.Manifest, item.Team, Field(item.Destination), 1))
            {
                NetworkSceneSingleton<Spawner>.i.ServerObjectManager.Destroy(cargo.gameObject);
                deliveries.RemoveAt(i);
            }
        }
    }

    public void Kill(PersistentID killer, PersistentID victim)
    {
        if (!GameAccess.IsServer() || Kind != GameModeKind.Fuzzball || match == null ||
            !UnitRegistry.TryGetPersistentUnit(killer, out PersistentUnit attacking) ||
            !UnitRegistry.TryGetPersistentUnit(victim, out PersistentUnit killed)) return;
        if (match.TryCreditKill(MissionTimeSource.Now(), victim.ToString(), Team(attacking.GetHQ()), Team(killed.GetHQ()),
            killed.definition is AircraftDefinition))
            FuzzballFlight.Credit(attacking.player, killed.player);
    }

    public bool AllowsHeavyweightSpawn(Airbase at, Player player)
    {
        if (Kind != GameModeKind.Heavyweight) return true;
        if (match == null || match.Phase != GamemodePhase.Running || player == null) return false;
        int team = Team(player.HQ);
        return team >= 0 && (team == match.TransportingTeam ? at == source : at != source && at != destinations[0] && at != destinations[1]);
    }

    public GamemodeStatus Snapshot(Player player = null)
    {
        if (!GameAccess.IsServer() || Kind == GameModeKind.None || !ReferenceEquals(mission, MissionManager.CurrentMission)) return default;
        var status = new GamemodeStatus
        {
            Winner = -1, TransportingTeam = -1,
            Instruction = problem ?? "Waiting for mission initialization."
        };
        if (match == null) return status;
        status.Mode = Kind;
        status.Phase = match.Phase; status.Leg = match.Leg; status.TransportingTeam = match.TransportingTeam;
        status.Score0 = match.Score(0); status.Score1 = match.Score(1); status.Winner = match.Winner;
        status.Remaining = double.IsInfinity(match.RemainingSeconds) ? 0 : (float)match.RemainingSeconds;
        status.Route = "";
        status.Instruction = Kind == GameModeKind.WarBox ?
            "Sustained war. Brief at MIS; choose a role, complete contracts, return and resupply. Native strategic victory." :
            Kind == GameModeKind.Fuzzball ? "Shoot down every enemy plane. First to 75, or most after 20 minutes. Lose your plane and you are flying another in seconds." :
            "Load container cargo at the source field. Fly to the assigned field and release it on the ground; 1 point per delivered crate. Interceptors score by denying deliveries.";
        if (Kind == GameModeKind.Heavyweight)
        {
            Airbase destination = destinations[GamemodeRules.HeavyweightDestinationIndex(match.RemainingSeconds, destinations.Length)];
            if (player != null && player.Aircraft != null && loads.TryGetValue(player.Aircraft, out Load load))
            {
                destination = load.Destination;
                foreach (int count in load.Payloads.Values) status.Cargo += count;
            }
            status.Route = Field(source) + " -> " + Field(destination);
            if (match.Phase == GamemodePhase.Intermission) status.Instruction = "HALFTIME. Scores retained; aircraft and cargo cleared. Roles swap for the same route and equal time.";
        }
        if (match.Phase == GamemodePhase.Finished) status.Instruction = match.Winner < 0 ? "DRAW. Match complete. Host: restart or return through the pause menu." :
            (match.Winner == 0 ? "BDF" : "PALA") + " WINS. Match complete.";
        if (Kind == GameModeKind.Fuzzball)
        {
            FuzzballFlight.Tally(player, out status.Kills, out status.Streak);
            if (match.Phase == GamemodePhase.Finished)
            {
                // The last kill ends the round between two ticks; the next tick starts the countdown.
                status.Remaining = nextRoundAt < 0f ? FuzzballRules.IntermissionSeconds : Mathf.Max(0f, nextRoundAt - clock);
                status.Instruction = (match.Winner < 0 ? "DRAW." : (match.Winner == 0 ? "BDF" : "PALA") + " WINS.") + " The next round starts in a moment.";
            }
        }
        return status;
    }

    private void TickHud()
    {
        if (Application.isBatchMode || Time.unscaledTime < nextHudRefresh) return;
        nextHudRefresh = Time.unscaledTime + 0.25f;
        if (!MissionManager.IsRunning || !HudBus.Bound || Kind == GameModeKind.None || Kind == GameModeKind.Fuzzball)
        {
            if (Kind == GameModeKind.None || !MissionManager.IsRunning) lastHudNotice = null;
            return;
        }
        if (!TryRead(out MissionDashboardStatus state))
        {
            lastHudNotice = null;
            return;
        }
        if (!state.Ready) return;
        string score = state.HasScores ? "BDF " + state.Score0 + " : " + state.Score1 + " PALA" : state.Detail;
        string detail = score + (state.HasScores && !string.IsNullOrEmpty(state.Detail) ? " / " + state.Detail : "") +
            (string.IsNullOrEmpty(state.Route) ? "" : " / " + state.Route);
        string notice = state.Name + " / " + state.Phase + " / " + detail;
        if (notice == lastHudNotice) return;
        HudBus.Notice("mission", Current.Phase == GamemodePhase.Intermission ? HudTone.Caution : HudTone.Info,
            state.Name + " / " + state.Phase, detail);
        lastHudNotice = notice;
    }
}
