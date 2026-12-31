using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Enemy ace hunts and player pilot careers: kills and being seen raise HEAT, HEAT draws enemy fire and then ace wings,
/// and a dead pilot may be replaced; the host decides.
/// </summary>
internal sealed class SquadManager : ITickRunner, ISceneService, WingRosterState.ISquadRosterView
{
    private sealed class Career : PilotSeat
    {
        public readonly AceCareer Rules;
        public Career(int generation = 1, int scoreOrigin = 0) => Rules = new AceCareer(generation, scoreOrigin);
        public Player Player;
        public FactionHQ Hq, ProvokedHq;
        public Pilot Seat;
        public int SeatInstanceId;
        public PersistentID SeatId;
        public bool SeatDeathObserved;
        public bool Restored; // a battle-save career no player object has claimed yet
        public float SeatedAt = -1f; // mission time of the war's first flight
        public uint Event;
        public string Notice = "Kills and being seen raise enemy HEAT.", Speaker = "SQUAD", Chatter = "";
        public float NextSpawnAttempt, NextReport, ReportedUntil;
        public int Level;
    }

    private sealed class Hunt
    {
        public Career Owner;
        public FactionHQ EnemyHq;
        public Aircraft Target;
        public Aircraft[] Aircraft;
        public PersistentID AceId;
        public string Name, Callsign, Symbol, Wing, AceName;
        public int Id, Seed, Tier, Returns, Generation, Alive, SpawnedCount;
        public float Began, Ended, NextChatter;
        public int ChatterCount;
        public bool PlayerHitAce, KillReported, ReturnCandidate, Returned, Released, EjectionAnnounced, DebugSpawn;
        public HuntOutcome Outcome;
    }

    private sealed class RivalRecord
    {
        public int Seed, Tier, Returns;
        public string Name, Callsign, Symbol, Wing;
        public PersistentID AceId;
        public FactionHQ EnemyHq;
    }

    private const float PickGraceSeconds = 10f;
    private static readonly List<RivalRecord> survivingRivals = new List<RivalRecord>(16);
    private readonly Dictionary<ulong, Career> careers = new Dictionary<ulong, Career>();
    private readonly List<Hunt> hunts = new List<Hunt>(AceCareer.MaximumHistory);
    private readonly HashSet<Player> connected = new HashSet<Player>();
    private WingSettings settings;
    private bool cachedEnemyAceHunts;
    private PilotLifeMode cachedPilotLives;
    private float cachedHeatThreshold = 100f;
    private float cachedHuntCooldown = 60f;
    private SquadNet network;
    private object missionIdentity;
    private float nextTick, lastTime;
    private int sequence;
    private uint lastEvent;
    private ulong localIdentity;
    private int localBonus, localOrigin;
    // This war's id (host), and what this machine's player has flown with the pilot on screen.
    private int war, pilotWar, flownGeneration, flownSorties, flownKills, creditedSorties, creditedKills;
    private Aircraft flownAircraft;
    private float pendingChatterRelease;
    private string pendingChatterSpeaker, pendingChatterStatus, pendingChatterMessage;
    private int lastChatterHuntId;
    private EnemyWingView[] enemies = Array.Empty<EnemyWingView>();
    private readonly List<EnemyWingView> rows = new List<EnemyWingView>(8);
    private readonly List<RivalRecord> rivalCandidates = new List<RivalRecord>(16);
    private PilotView pilot;
    private string status = "Waiting for mission and Wing Command.";
    private float lastBoardRead = -10f;
    private static readonly string[] Symbols = { "<>", "[+]", "/\\", "[X]", "><", "||" };
    private static readonly string[] Wings = { "LANCE", "CROWN", "TALON", "WRAITH", "VIPER", "REVENANT" };

    public PilotView Pilot { get { lastBoardRead = Time.unscaledTime; return pilot; } }
    public string Status { get { lastBoardRead = Time.unscaledTime; return status; } }
    public bool HuntActive { get; private set; }
    public float Heat { get; private set; } = float.NaN;
    internal uint AppliedRevision { get; private set; }
    public string LastChatter { get; private set; } = string.Empty;
    public int EnemyWingCount => enemies.Length;
    public int ActiveEnemyWingIndex { get; private set; } = -1;
    public int ActiveHuntId { get; private set; }
    public EnemyWingView GetEnemyWing(int index) => index >= 0 && index < enemies.Length ? enemies[index] : default;

    public bool IsExcluded(int persistentIdHash)
    {
        if (!MissionProfile.AllowsModule("squad")) return false;
        for (int i = 0; i < hunts.Count; i++)
        {
            Aircraft[] wing = hunts[i].Aircraft;
            if (wing == null) continue;
            for (int j = 0; j < wing.Length; j++)
                if (wing[j] != null && wing[j].persistentID.GetHashCode() == persistentIdHash) return true;
        }
        return false;
    }

    // A joined player has no hunt list; the host tells their machine which aircraft fly the aces.
    private AceMark[] marks = Array.Empty<AceMark>();
    private string markedCallsign;

    internal void ApplyMarks(AceMarksMessage message)
    {
        marks = message.Marks ?? Array.Empty<AceMark>();
        markedCallsign = message.Callsign;
    }

    internal AceMarksMessage MarksFor(Player player)
    {
        Career career = GetCareer(player);
        var found = new List<AceMark>(8);
        string callsign = null;
        for (int i = hunts.Count - 1; i >= 0; i--)
        {
            Hunt hunt = hunts[i];
            if (hunt.Aircraft == null || !Hostile(hunt.EnemyHq, player.HQ)) continue;
            bool yours = career != null && hunt.Owner == career && hunt.Outcome == HuntOutcome.Hunting;
            if (yours) callsign = hunt.Callsign;
            foreach (Aircraft aircraft in hunt.Aircraft)
                if (aircraft != null && !aircraft.disabled && found.Count < AceMarkNet.MaxMarks)
                    found.Add(new AceMark { Identity = Identity(hunt), Aircraft = aircraft.persistentID.Id, HuntsYou = yours });
        }
        return new AceMarksMessage { Protocol = AceMarkNet.ProtocolVersion, Callsign = callsign, Marks = found.ToArray() };
    }

    private static string Identity(Hunt hunt) => (hunt.Symbol ?? string.Empty) + "|" + (hunt.Wing ?? string.Empty);

    private static bool Marked(AceMark mark, out Aircraft aircraft)
    {
        aircraft = new PersistentID { Id = mark.Aircraft }.TryGetUnit(out Unit unit) ? unit as Aircraft : null;
        return aircraft != null && !aircraft.disabled;
    }

    public void CopyAceAircraft(List<KeyValuePair<string, Aircraft>> destination)
    {
        if (destination == null || !MissionProfile.AllowsModule("squad")) return;
        if (!GameAccess.IsServer())
        {
            for (int i = 0; i < marks.Length; i++)
                if (Marked(marks[i], out Aircraft marked)) destination.Add(new KeyValuePair<string, Aircraft>(marks[i].Identity, marked));
            return;
        }
        for (int i = 0; i < hunts.Count; i++)
        {
            Aircraft[] wing = hunts[i].Aircraft;
            if (wing == null) continue;
            string identity = Identity(hunts[i]);
            for (int j = 0; j < wing.Length; j++)
                if (wing[j] != null && !wing[j].disabled) destination.Add(new KeyValuePair<string, Aircraft>(identity, wing[j]));
        }
    }

    public bool TryAce(out Aircraft ace, out string callsign)
    {
        ace = null; callsign = null;
        if (!MissionProfile.AllowsModule("squad")) return false;
        if (!GameAccess.IsServer())
        {
            for (int i = 0; i < marks.Length; i++)
                if (marks[i].HuntsYou && Marked(marks[i], out ace)) { callsign = markedCallsign; return true; }
            ace = null;
            return false;
        }
        if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return false;
        for (int i = 0; i < hunts.Count; i++)
        {
            Hunt hunt = hunts[i];
            if (hunt.Outcome != HuntOutcome.Hunting || hunt.Aircraft == null || hunt.Owner == null || hunt.Owner.Player != local) continue;
            for (int j = 0; j < hunt.Aircraft.Length; j++)
            {
                Aircraft a = hunt.Aircraft[j];
                if (a == null || a.disabled) continue;
                ace = a; callsign = hunt.Callsign; return true;
            }
        }
        return false;
    }

    public int GetBonusPoints(ulong id) => GameAccess.IsServer()
        ? careers.TryGetValue(id, out Career c) ? c.Rules.BonusPoints : 0 : id == localIdentity ? localBonus : 0;

    public int GetPilotGeneration(ulong id) => GameAccess.IsServer()
        ? careers.TryGetValue(id, out Career c) ? c.Rules.Generation : 1 : id == localIdentity ? Math.Max(1, pilot.Generation) : 1;

    public int GetScoreOrigin(ulong id) => GameAccess.IsServer()
        ? careers.TryGetValue(id, out Career c) ? c.Rules.ScoreOrigin : 0 : id == localIdentity ? localOrigin : 0;

    internal void Configure(WingSettings config, SquadNet transport)
    {
        UnhookSettings();
        settings = config;
        if (settings != null)
        {
            settings.EnemyAceHunts.SettingChanged += OnSettingsChanged;
            settings.PilotLives.SettingChanged += OnSettingsChanged;
            settings.HeatThreshold.SettingChanged += OnSettingsChanged;
            settings.HuntCooldown.SettingChanged += OnSettingsChanged;
        }
        RefreshSettingsCache();
        network = transport;
        SquadRuntime.Active = this;
        // The local pilot too: a joined player's machine holds no careers.
        WingPilotRoster.PlayerTaken = callsign => PlayerCallsign(callsign, null) || string.Equals(pilot.Callsign, callsign, StringComparison.OrdinalIgnoreCase);
    }

    private void OnSettingsChanged(object sender, EventArgs e) => RefreshSettingsCache();

    private void RefreshSettingsCache()
    {
        if (settings == null)
        {
            cachedEnemyAceHunts = false;
            cachedPilotLives = PilotLifeMode.Respawning;
            cachedHeatThreshold = 100f;
            cachedHuntCooldown = 60f;
            return;
        }
        cachedEnemyAceHunts = settings.EnemyAceHunts.Value;
        cachedPilotLives = settings.PilotLives.Value;
        cachedHeatThreshold = settings.HeatThreshold.Value;
        cachedHuntCooldown = settings.HuntCooldown.Value;
    }

    private void UnhookSettings()
    {
        if (settings == null) return;
        settings.EnemyAceHunts.SettingChanged -= OnSettingsChanged;
        settings.PilotLives.SettingChanged -= OnSettingsChanged;
        settings.HeatThreshold.SettingChanged -= OnSettingsChanged;
        settings.HuntCooldown.SettingChanged -= OnSettingsChanged;
    }

    public void ResetForScene()
    {
        for (int i = 0; i < hunts.Count; i++) Release(hunts[i], true);
        hunts.Clear(); careers.Clear(); connected.Clear(); survivingRivals.Clear(); missionIdentity = null;
        HeatFocus.Clear();
        nextTick = lastTime = 0; sequence = 0; lastEvent = 0;
        localIdentity = 0; localBonus = localOrigin = 0;
        war = pilotWar = flownGeneration = flownSorties = flownKills = creditedSorties = creditedKills = 0;
        flownAircraft = null;
        pendingChatterRelease = 0f;
        pendingChatterSpeaker = pendingChatterStatus = pendingChatterMessage = null;
        lastChatterHuntId = 0;
        ClearLocal("Waiting for a running mission.");
        if (network != null) network.ResetScene();
    }

    internal void ReleaseInstance()
    {
        UnhookSettings();
        ResetForScene();
        if (!ReferenceEquals(SquadRuntime.Active, this)) return;
        SquadRuntime.Active = null;
        WingPilotRoster.PlayerTaken = null;
    }

    internal string DebugSpawnWing(int tier)
    {
        if (!MissionProfile.AllowsModule("squad")) return "Squad / ace hunts is switched off for this mission.";
        if (tier < 1 || tier > 5) return "Select a tier from 1 to 5.";
        if (!GameAccess.IsServer()) return "Host only. Remote clients cannot spawn hunting wings.";
        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (!MissionManager.IsRunning || mission == null || !ReferenceEquals(missionIdentity, MissionManager.CurrentMission))
            return "Wait for a running mission.";
        if (!settings.HeatSystem.Value || !cachedEnemyAceHunts) return "Enable Squad / HeatSystem and EnemyAceHunts first.";
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || !Flyable(player.Aircraft))
            return "Enter an aircraft with a living pilot first.";
        FactionHQ enemy = null;
        int inspected = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (++inspected > 8) break;
            if (Hostile(hq, player.HQ)) { enemy = hq; break; }
        }
        if (enemy == null) return "This mission has no hostile faction.";
        Career career = GetCareer(player);
        if (career == null) return "Squad player capacity reached.";
        int otherOwned = 0;
        for (int i = 0; i < hunts.Count; i++)
        {
            Hunt hunt = hunts[i];
            if (hunt.Owner == career && !hunt.DebugSpawn && hunt.Outcome == HuntOutcome.Hunting) return "Finish the current normal hunt first.";
            if (hunt.Aircraft != null && !(hunt.Owner == career && hunt.DebugSpawn)) otherOwned++;
        }
        if (otherOwned >= AceCareer.MaximumWings) return "Four wings are already deployed. Wait for capacity.";
        ClearDebugWings(career, mission.MissionTime);
        GatherPlayers();
        TickCareer(career, mission.MissionTime, allowSpawn: false);
        if (career.Rules.Hunting || career.Rules.ReplacementPending) return "Wait for the current pilot/hunt transition.";
        career.ProvokedHq = enemy;
        bool spawned = Spawn(career, player.Aircraft, Time.unscaledTime, HeatLevels.AceWing, tier);
        if (spawned) Apply(Snapshot(player), PlayerIdentity.Of(player));
        return spawned ? "Spawned tier " + tier + " adversary wing." : "Wing Command rejected adversary spawn.";
    }

    internal string DebugClearWings()
    {
        if (!MissionProfile.AllowsModule("squad")) return "Squad / ace hunts is switched off for this mission.";
        if (!GameAccess.IsServer()) return "Host only.";
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null) return "No local player found.";
        if (!careers.TryGetValue(PlayerIdentity.Of(player), out Career career)) return "No local pilot career.";
        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        int count = ClearDebugWings(career, mission != null ? mission.MissionTime : 0);
        if (count > 0)
        {
            Apply(Snapshot(player), PlayerIdentity.Of(player));
            WingLog.Logger?.LogInfo("[Squad] Cleared " + count + " debug adversary wings for local player.");
        }
        return count > 0 ? "Cleared " + count + " debug wings." : "No active debug wings owned by this player.";
    }

    private int ClearDebugWings(Career career, float now)
    {
        int count = 0;
        for (int i = hunts.Count - 1; i >= 0; i--)
        {
            Hunt hunt = hunts[i];
            if (!hunt.DebugSpawn || hunt.Owner != career) continue;
            if (hunt.Outcome == HuntOutcome.Hunting) End(hunt, HuntOutcome.Expired, now, false);
            Release(hunt, true); hunts.RemoveAt(i); count++;
        }
        return count;
    }

    public void Tick(float dt)
    {
        if (!MissionProfile.AllowsModule("squad"))
        {
            if (careers.Count > 0 || hunts.Count > 0 || HuntActive || enemies.Length > 0) ResetForScene();
            pendingChatterRelease = 0f;
            return;
        }
        if (pendingChatterRelease > 0f && Time.unscaledTime >= pendingChatterRelease)
        {
            pendingChatterRelease = 0f;
            if (!string.IsNullOrEmpty(pendingChatterMessage) && !Application.isBatchMode)
                WingSquad.Chatter(pendingChatterSpeaker, pendingChatterStatus, pendingChatterMessage);
        }
        if (settings == null || Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + 1f;
        var current = MissionManager.CurrentMission;
        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (!ReferenceEquals(current, missionIdentity)) { ResetForScene(); missionIdentity = current; }
        if (current == null || mission == null || !MissionManager.IsRunning)
        {
            if (careers.Count > 0 || hunts.Count > 0) ResetForScene();
            ClearLocal("Waiting for a running mission.");
            return;
        }
        float now = mission.MissionTime;
        if (!float.IsFinite(now)) return;
        if (now < lastTime) { ResetForScene(); missionIdentity = current; }
        lastTime = now;
        if (GameAccess.IsServer())
        {
            GatherPlayers();
            HeatFocus.Clear();
            for (int i = 0; i < hunts.Count; i++) TickHunt(hunts[i], now);
            foreach (Career career in careers.Values) TickCareer(career, now);
        }
        if (network != null) network.Request(HuntActive || Time.unscaledTime - lastBoardRead < 2f);
        TrackOwnPilot();
    }

    internal void NotePlayerKill() => flownKills++;

    // This machine's own player, host or joined: their flights and kills go into the saved pilot they fly.
    // shortcut: a loaded battle save counts the restored flight as one more sortie; keep counts per war if that matters.
    private void TrackOwnPilot()
    {
        if (string.IsNullOrEmpty(pilot.Callsign)) return;
        if (pilot.Generation != flownGeneration)
        { flownGeneration = pilot.Generation; flownSorties = flownKills = creditedSorties = creditedKills = 0; }
        // "ACTIVE" is the host's word for this aircraft, so a successor's first flight is not counted for the pilot before.
        if (pilot.Status == "ACTIVE" && GameManager.GetLocalAircraft(out Aircraft mine) && mine != flownAircraft && Flyable(mine))
        { flownAircraft = mine; flownSorties++; }
        int sorties = flownSorties - creditedSorties, kills = flownKills - creditedKills;
        if ((sorties == 0 && kills == 0) || !WingSavedPilots.Credit(pilot, pilotWar, sorties, kills,
                kills * WingTuning.XpPerKill + sorties * WingTuning.XpPerSortie)) return;
        creditedSorties = flownSorties;
        creditedKills = flownKills;
    }

    private void GatherPlayers()
    {
        connected.Clear();
        int factionCount = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (++factionCount > 8) break;
            if (hq == null) continue;
            for (int i = 0; i < Math.Min(64, hq.factionPlayers.Count) && connected.Count < 64; i++)
            {
                Player player = hq.factionPlayers[i].Player;
                if (player == null || player.HQ != hq) continue;
                connected.Add(player);
                GetCareer(player);
            }
        }
    }

    private Career GetCareer(Player player)
    {
        if (player == null) return null;
        ulong id = PlayerIdentity.Of(player);
        int generation = 1, origin = 0;
        if (careers.TryGetValue(id, out Career career))
        {
            if (player.SteamID == 0 && !career.Restored && !ReferenceEquals(career.Player, player))
            {
                for (int i = 0; i < hunts.Count; i++)
                    if (hunts[i].Owner == career && hunts[i].Outcome == HuntOutcome.Hunting) End(hunts[i], HuntOutcome.TargetLost, lastTime, false);
                careers.Remove(id);
                generation = career.Rules.Generation + 1;
                origin = Mathf.RoundToInt(player.PlayerScore);
            }
            else { career.Player = player; career.Restored = false; return career; }
        }
        if (careers.Count >= AceCareer.MaximumPlayers) return null;
        if (war == 0) war = FreshSeed();
        career = new Career(generation, origin) { Player = player, Hq = player.HQ };
        GeneratePilot(career);
        careers.Add(id, career);
        // The host's own pick, at the war's first look at them (a joined player's comes with their first query).
        if (GameManager.GetLocalPlayer<Player>(out Player local) && local == player) Declare(player, WingSavedPilots.Picked());
        return career;
    }

    private static int FreshSeed() => (Guid.NewGuid().GetHashCode() & int.MaxValue) | 1;

    // A new random pilot, everything from one fresh seed, under a callsign nobody else flies or has saved here.
    private void GeneratePilot(Career career)
    {
        career.Saved = false;
        for (int attempt = 0; attempt < 16; attempt++)
        {
            if (!WingRosterState.TryCreatePilot(FreshSeed(), out career.Name, out career.Callsign,
                out career.Background, out career.Persona))
            { career.Name = "Pilot generator unavailable"; career.Callsign = "--"; career.Background = WingRosterState.SquadUnavailableReason; return; }
            if (!PlayerCallsign(career.Callsign, career) && !WingPilotRoster.ContainsCallsign(career.Callsign) &&
                !WingSavedPilots.IsSaved(career.Callsign) && !AceCallsign(career.Callsign)) return;
        }
    }

    /// <summary>The saved pilot a player picked for this war (already checked for a joined player). Wingmen and aces keep
    /// their callsigns.</summary>
    internal void Declare(Player player, CustomPilotRecord saved)
    {
        Career career = saved == null ? null : GetCareer(player);
        career?.Declare(saved, c => PlayerCallsign(c, career) || WingPilotRoster.ContainsCallsign(c) || AceCallsign(c));
    }

    private bool PlayerCallsign(string callsign, Career except)
    {
        foreach (KeyValuePair<ulong, Career> pair in careers)
        {
            Career career = pair.Value;
            // A player without a Steam ID who left can't be recognised again, so their callsign is free for the return.
            if (career == except || (career.Player == null && !career.Restored && PlayerIdentity.SeatOnly(pair.Key))) continue;
            if (string.Equals(career.Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private bool AceCallsign(string callsign)
    {
        for (int i = 0; i < hunts.Count; i++)
            if (string.Equals(hunts[i].Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return true;
        for (int i = 0; i < survivingRivals.Count; i++)
            if (string.Equals(survivingRivals[i].Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The players' pilots for a battle save: each comes back as the same person in the loaded war.</summary>
    internal JToken SaveCareers()
    {
        if (careers.Count == 0) return null;
        var pilots = new JArray();
        foreach (KeyValuePair<ulong, Career> pair in careers)
        {
            Career c = pair.Value;
            pilots.Add(new JObject
            {
                ["id"] = pair.Key.ToString(), ["name"] = c.Name, ["callsign"] = c.Callsign, ["background"] = c.Background, ["persona"] = c.Persona,
                ["generation"] = c.Rules.Generation, ["origin"] = c.Rules.ScoreOrigin, ["deaths"] = c.Rules.Deaths,
                ["pending"] = c.Rules.ReplacementPending, ["saved"] = c.Saved, ["flown"] = c.Flown,
            });
        }
        return new JObject { ["war"] = war, ["pilots"] = pilots };
    }

    internal void LoadCareers(JToken token)
    {
        if (!(token is JObject root) || !(root["pilots"] is JArray pilots)) return;
        // Claim the loaded mission, or the next tick would take it for a new one and start the pilots over.
        if (!ReferenceEquals(missionIdentity, MissionManager.CurrentMission)) { ResetForScene(); missionIdentity = MissionManager.CurrentMission; }
        war = (int?)root["war"] ?? 0;
        foreach (JObject entry in pilots.Children<JObject>())
        {
            ulong id = ulong.Parse((string)entry["id"]);
            if (!careers.TryGetValue(id, out Career career))
            {
                if (careers.Count >= AceCareer.MaximumPlayers) break;
                careers.Add(id, career = new Career { Restored = true });
            }
            career.Rules.Restore((int)entry["generation"], (int)entry["origin"], (int)entry["deaths"], (bool)entry["pending"]);
            career.Name = (string)entry["name"]; career.Callsign = (string)entry["callsign"];
            career.Background = (string)entry["background"]; career.Persona = (int)entry["persona"];
            career.Saved = (bool)entry["saved"]; career.Flown = (bool)entry["flown"];
            career.Declared = true; // the loaded battle's pilot stays, whatever is picked now
            // The wing was enlisted before this restore, so it may hold the pilot you fly.
            if (WingPilotRoster.FindByCallsign(career.Callsign) is WingPilot twin) WingPilotRoster.RemoveFromSquadron(twin);
        }
    }

    private void TickCareer(Career career, float now, bool allowSpawn = true)
    {
        Player player = career.Player;
        if (player == null || !connected.Contains(player)) return;
        Aircraft aircraft = player.Aircraft;
        Pilot seat = AircraftReadout.PrimaryPilot(aircraft);
        if (career.Seat != null && career.Seat.dead) RecordPilotDeath(player, career.Seat);
        if (career.SeatId.IsValid && !career.SeatDeathObserved && WingSquad.SurvivorStatus(career.SeatId) == 3)
        {
            career.SeatDeathObserved = true;
            career.Rules.RecordDeath(career.SeatInstanceId, cachedPilotLives == PilotLifeMode.OneLife);
        }
        if (seat != null && seat != career.Seat)
        {
            if (!seat.dead && career.Rules.Replace(Mathf.RoundToInt(player.PlayerScore)))
            {
                string kept = career.Saved ? career.Callsign : null;
                GeneratePilot(career);
                Notice(career, kept == null ? "New pilot reporting for duty. Previous pilot's career retired."
                    : "New pilot reporting for duty. " + kept + " is out of this war and stays saved.", "SQUAD", "");
            }
            if (!seat.dead && career.SeatedAt < 0f) career.SeatedAt = now;
            career.Seat = seat;
            career.SeatId = aircraft.persistentID;
            career.SeatInstanceId = seat.GetInstanceID();
            career.SeatDeathObserved = career.Rules.HasObservedDeath(career.SeatInstanceId);
            WingSquad.SurvivorStatus(career.SeatId);
        }
        if (seat != null && seat.dead) RecordPilotDeath(player, seat);
        // A joined player's pick may land just after a quick first spawn; from then on the pilot stays.
        if (career.SeatedAt >= 0f && now - career.SeatedAt > PickGraceSeconds) career.Flown = true;
        if (career.Hq != player.HQ) { career.Hq = player.HQ; career.ProvokedHq = null; }
        if (!HeatOn) return;
        float threshold = career.Rules.Threshold(cachedHeatThreshold);
        TickHeat(career, aircraft, now, threshold);
        if (!allowSpawn || !cachedEnemyAceHunts || !Flyable(aircraft) || !Hostile(career.ProvokedHq, player.HQ) ||
            now < career.NextSpawnAttempt) return;
        int due = career.Rules.WingDue(now, threshold), owned = 0;
        if (due == 0) return;
        for (int i = 0; i < hunts.Count; i++) if (hunts[i].Aircraft != null) owned++;
        if (owned >= AceCareer.MaximumWings) return;
        career.NextSpawnAttempt = now + 15f;
        Spawn(career, aircraft, now, due);
    }

    private bool HeatOn => settings.HeatSystem.Value && MissionProfile.AllowsModule("squad");

    private void TickHeat(Career career, Aircraft aircraft, float now, float threshold)
    {
        FactionHQ seenBy = null;
        if (Flyable(aircraft))
        {
            seenBy = SeenBy(aircraft);
            if (seenBy != null && now >= career.ReportedUntil)
            {
                if (!Hostile(career.ProvokedHq, aircraft.NetworkHQ)) career.ProvokedHq = seenBy;
                career.Rules.Spotted(now, threshold, AceCareer.SizeFactor(aircraft.definition.mass));
            }
        }
        career.Rules.Cool(now, threshold);
        int before = career.Level;
        career.Level = HeatLevels.LevelFor(career.Rules.Heat / threshold, before);
        if (career.Level > before && career.Level >= 2)
            Notice(career, "HEAT " + career.Level + ". " + HeatNotices[career.Level - 2], "INTEL",
                career.Level == 3 ? "They know your aircraft now. Break contact for a while or expect company." : "");
        if (!Flyable(aircraft)) return;
        HeatFocus.Set(aircraft.persistentID, HeatLevels.Focus(career.Level));
        if (career.Level < HeatLevels.AcePair || now < career.NextReport || !Hostile(career.ProvokedHq, aircraft.NetworkHQ)) return;
        career.NextReport = now + (career.Level == HeatLevels.AceWing ? 15f : 30f);
        if (seenBy != null) return;
        // Their own report must not count as a sighting, or heat could never cool: a sighting is fresh for 4 s.
        career.ReportedUntil = now + 6f;
        career.ProvokedHq.RpcUpdateTrackingInfo(aircraft.persistentID);
    }

    private static readonly string[] HeatNotices =
    {
        "Enemy crews pick you out first.",
        "Every enemy gunner wants you.",
        "Enemy command calls out your position. Aces may come.",
        "They send everything they have after you.",
    };

    // The enemy side with fresh sight of this aircraft, by radar or eye. One lookup per side and second.
    private static FactionHQ SeenBy(Aircraft aircraft)
    {
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            if (Hostile(hq, aircraft.NetworkHQ) && hq.trackingDatabase.TryGetValue(aircraft.persistentID, out TrackingInfo track) && track.Observed())
                return hq;
        return null;
    }

    internal void RecordDamage(Unit victim, PersistentID dealer, float amount)
    {
        if (!MissionProfile.AllowsModule("squad") || !GameAccess.IsServer() || !MissionManager.IsRunning || victim == null || victim.disabled ||
            victim is Missile || victim is Scenery || !float.IsFinite(amount) || amount <= 0f) return;
        Hunt aceHunt = null;
        for (int i = 0; i < hunts.Count; i++)
        {
            Hunt h = hunts[i];
            if (h.Aircraft != null && h.Aircraft.Length > 0 && h.Aircraft[0] == victim && h.Outcome == HuntOutcome.Hunting)
            { aceHunt = h; break; }
        }
        if (!UnitRegistry.TryGetPersistentUnit(dealer, out PersistentUnit source)) return;
        Player player = source.player;
        if (aceHunt != null && player != null && aceHunt.Owner != null && player == aceHunt.Owner.Player)
            aceHunt.PlayerHitAce = true;
        if (player == null || !connected.Contains(player) || !Hostile(victim.NetworkHQ, player.HQ) || source.GetHQ() != player.HQ) return;
        Career career = GetCareer(player);
        if (career == null) return;
        for (int i = 0; i < hunts.Count; i++)
        {
            Hunt hunt = hunts[i];
            if (hunt.Owner == career && hunt.Generation == career.Rules.Generation && hunt.Aircraft != null &&
                hunt.Aircraft.Length > 0 && hunt.Aircraft[0] == victim) hunt.PlayerHitAce = true;
        }
    }

    internal void RecordKill(Unit victim)
    {
        if (!MissionProfile.AllowsModule("squad") || victim == null || !victim.disabled) return;
        for (int i = 0; i < hunts.Count; i++)
        {
            Hunt hunt = hunts[i];
            if (hunt.Aircraft != null && hunt.Aircraft.Length > 0 && hunt.Aircraft[0] == victim) hunt.KillReported = true;
        }
        if (GameAccess.IsServer() && MissionManager.IsRunning && HeatOn && !(victim is Missile)) AddKillHeat(victim);
    }

    private void AddKillHeat(Unit victim)
    {
        Dictionary<PersistentID, float> credit = victim.damageCredit;
        if (credit == null || credit.Count == 0 || !UnitRegistry.TryGetPersistentUnit(victim.persistentID, out PersistentUnit dead)) return;
        float worth = Mathf.Sqrt(Mathf.Max(0f, dead.definition != null ? dead.definition.value : 0f)), total = 0f;
        if (worth <= 0f) return;
        foreach (float share in credit.Values) total += share;
        if (!(total > 0f)) return;
        FactionHQ victimHq = dead.GetHQ();
        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        float now = mission != null ? mission.MissionTime : 0;
        foreach (KeyValuePair<PersistentID, float> entry in credit)
        {
            if (!UnitRegistry.TryGetPersistentUnit(entry.Key, out PersistentUnit source) || source.player == null || SupportFrontState.IsOpsUnit(source.unit)) continue;
            Player player = source.player;
            if (!connected.Contains(player) || !Hostile(victimHq, player.HQ) || source.GetHQ() != player.HQ || !Flyable(player.Aircraft)) continue;
            Career career = GetCareer(player);
            if (career == null) continue;
            career.Rules.AddHeat(worth * entry.Value / total, now, career.Rules.Threshold(cachedHeatThreshold),
                AceCareer.SizeFactor(player.Aircraft.definition.mass));
            career.ProvokedHq = victimHq;
        }
    }

    internal void RecordPilotDeath(Player player, Pilot seat)
    {
        if (!MissionProfile.AllowsModule("squad") || !GameAccess.IsServer() || seat == null || !seat.dead) return;
        Career career = GetCareer(player);
        if (career == null || (ReferenceEquals(career.Seat, seat) && career.SeatDeathObserved) ||
            !career.Rules.RecordDeath(seat.GetInstanceID(), cachedPilotLives == PilotLifeMode.OneLife)) return;
        if (ReferenceEquals(career.Seat, seat)) career.SeatDeathObserved = true;
    }

    private static bool IsTooCloseToFriendlies(FactionHQ playerHq, float x, float z, float minDistance)
    {
        if (playerHq == null || FactionRegistry.airbaseLookup == null) return false;
        float minSqr = minDistance * minDistance;
        foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
        {
            if (ab == null || ab.CurrentHQ != playerHq || ab.UnitDestroyed()) continue;
            GlobalPosition pos = ab.transform.position.ToGlobalPosition();
            float dx = x - pos.x, dz = z - pos.z;
            if (dx * dx + dz * dz < minSqr) return true;
        }
        return false;
    }

    private static bool TryCalculateEnemyIngress(Aircraft target, FactionHQ enemyHq, out float ingressX, out float ingressZ)
    {
        ingressX = ingressZ = 0f;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        var map = level != null ? level.LoadedMapSettings : null;
        if (map == null || target == null || enemyHq == null) return false;
        GlobalPosition player = target.GlobalPosition();
        Vector2 enemyCenter = Vector2.zero;
        int count = 0;
        if (FactionRegistry.airbaseLookup != null)
        {
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.CurrentHQ != enemyHq || ab.UnitDestroyed()) continue;
                GlobalPosition pos = ab.transform.position.ToGlobalPosition();
                enemyCenter += new Vector2(pos.x, pos.z);
                count++;
            }
        }
        if (count > 0) enemyCenter /= count;
        else { GlobalPosition hqPos = enemyHq.transform.position.ToGlobalPosition(); enemyCenter = new Vector2(hqPos.x, hqPos.z); }
        Vector2 dir = enemyCenter - new Vector2(player.x, player.z);
        if (dir.sqrMagnitude < 100f) dir = Vector2.up;
        else dir.Normalize();
        float halfX = map.MapSize.x * 0.5f - 1200f, halfZ = map.MapSize.y * 0.5f - 1200f;
        ingressX = Mathf.Clamp(player.x + dir.x * 22000f, -halfX, halfX);
        ingressZ = Mathf.Clamp(player.z + dir.y * 22000f, -halfZ, halfZ);
        return true;
    }

    private bool Spawn(Career career, Aircraft target, float now, int level, int debugTier = 0)
    {
        RivalRecord chosenRival = null;
        rivalCandidates.Clear();
        for (int i = 0; debugTier == 0 && i < survivingRivals.Count; i++)
        {
            RivalRecord r = survivingRivals[i];
            if (r.EnemyHq == career.ProvokedHq && Survived(r.AceId) && !PlayerCallsign(r.Callsign, null)) rivalCandidates.Add(r);
        }
        if (rivalCandidates.Count > 0 && UnityEngine.Random.value < 0.30f)
            chosenRival = rivalCandidates[UnityEngine.Random.Range(0, rivalCandidates.Count)];

        int id = ++sequence;
        int seed = chosenRival != null ? chosenRival.Seed : UnityEngine.Random.Range(1, int.MaxValue);
        int returns = chosenRival != null ? chosenRival.Returns + 1 : 0;
        int careerTier = level == HeatLevels.AcePair ? Math.Max(1, career.Rules.Tier - 1) : career.Rules.Tier;
        int tier = AceCareer.SpawnTier(careerTier, chosenRival?.Tier ?? 0, debugTier);
        int size = debugTier != 0 ? AceCareer.WingSize(tier) : AceCareer.WingSize(tier, level);
        if (!WingRosterState.TryCreatePilot(seed, out string name, out string callsign, out _, out _)) return false;
        // An ace never flies under a player's callsign.
        for (int attempt = 0; chosenRival == null && attempt < 16 && PlayerCallsign(callsign, null); attempt++)
            if (!WingRosterState.TryCreatePilot(seed = UnityEngine.Random.Range(1, int.MaxValue), out name, out callsign, out _, out _)) return false;
        if (chosenRival != null) { name = chosenRival.Name; callsign = chosenRival.Callsign; }

        GlobalPosition playerPosition = target.GlobalPosition();
        float ingressX = 0f, ingressZ = 0f;
        bool validIngress = false;
        if (TheaterState.TryNearestControlledEdge(career.ProvokedHq.GetInstanceID(), playerPosition.x, playerPosition.z, out ingressX, out ingressZ))
            validIngress = !IsTooCloseToFriendlies(career.Player != null ? career.Player.HQ : null, ingressX, ingressZ, 15000f);
        if (!validIngress && !TryCalculateEnemyIngress(target, career.ProvokedHq, out ingressX, out ingressZ)) return false;

        Aircraft[] aircraft = WingSquad.SpawnWingAt(target, career.ProvokedHq, seed, tier, size, callsign, ingressX, ingressZ);
        if (aircraft == null || aircraft.Length != size)
        { if (aircraft != null) WingSquad.ReleaseWing(aircraft, true); return false; }

        if (chosenRival != null)
        {
            if (WingSquad.SurvivorStatus(chosenRival.AceId) == 1) WingSquad.RecoverSurvivor(chosenRival.AceId);
            chosenRival.Returns = returns; chosenRival.Tier = tier; chosenRival.AceId = aircraft[0].persistentID;
        }
        while (hunts.Count >= AceCareer.MaximumHistory)
        {
            int oldest = hunts.FindIndex(h => h.Aircraft == null);
            if (oldest < 0) { WingSquad.ReleaseWing(aircraft, true); return false; }
            hunts.RemoveAt(oldest);
        }
        int emblem = (seed & int.MaxValue) % Wings.Length;
        var hunt = new Hunt
        {
            Id = id, Owner = career, EnemyHq = career.ProvokedHq, Target = target,
            Aircraft = aircraft, AceId = aircraft[0].persistentID, Name = name, Callsign = callsign, AceName = name + " / " + callsign,
            Symbol = chosenRival?.Symbol ?? Symbols[emblem], Wing = chosenRival?.Wing ?? (Wings[emblem] + " " + (sequence % 100).ToString("00")),
            Seed = seed, Tier = tier, Returns = returns, Returned = chosenRival != null, Generation = career.Rules.Generation,
            Began = now, NextChatter = now + 35f, Alive = aircraft.Length, SpawnedCount = aircraft.Length,
            Outcome = HuntOutcome.Hunting, DebugSpawn = debugTier != 0,
        };
        hunts.Add(hunt); career.Rules.Begin(level);
        Notice(career, hunt.Symbol + " " + hunt.Wing + " / " + callsign + ". HUNT ACTIVE. Tier " + tier + ", " + aircraft.Length + " aircraft.",
            callsign, returns > 0 ? "Same aircraft signature. We finish the intercept this time. Stay together." : "Priority aircraft assigned. Flight, maintain pursuit. Do not split the formation.");
        WingLog.Logger?.LogInfo("[Squad] Ace hunt spawned: " + hunt.Wing + ", tier " + tier + ", members " + aircraft.Length + ".");
        return true;
    }

    private void TickHunt(Hunt hunt, float now)
    {
        if (hunt.Aircraft == null) return;
        hunt.Alive = 0;
        for (int i = 0; i < hunt.Aircraft.Length; i++) if (Flyable(hunt.Aircraft[i])) hunt.Alive++;
        Aircraft leader = hunt.Aircraft[0];

        if (hunt.KillReported && hunt.Outcome != HuntOutcome.Defeated)
        {
            bool credit = hunt.PlayerHitAce && hunt.Generation == hunt.Owner.Rules.Generation;
            int previousBonus = hunt.Owner.Rules.BonusPoints;
            if (hunt.Outcome == HuntOutcome.Hunting) End(hunt, HuntOutcome.Defeated, now, credit);
            else { hunt.Outcome = HuntOutcome.Defeated; hunt.Ended = now; if (credit) hunt.Owner.Rules.CreditVictory(); }
            hunt.ReturnCandidate = !hunt.DebugSpawn && hunt.Returns < 3;
            Notice(hunt.Owner, hunt.Symbol + " " + hunt.Wing + " ace defeated." +
                (hunt.Owner.Rules.BonusPoints > previousBonus ? " +1 bonus perk point." : credit ? " Bonus budget complete." : " No player damage credit."),
                hunt.Wing, hunt.Alive > 0 ? "Lead is down. Remaining aircraft, break off and regroup." : "");
        }
        if (hunt.Outcome == HuntOutcome.Hunting)
        {
            if (!HeatOn || !cachedEnemyAceHunts || !Flyable(hunt.Target) || hunt.Owner.Player == null ||
                !connected.Contains(hunt.Owner.Player) || hunt.Owner.Player.Aircraft != hunt.Target ||
                !Hostile(hunt.EnemyHq, hunt.Owner.Player.HQ))
            {
                End(hunt, HuntOutcome.TargetLost, now, false);
                Notice(hunt.Owner, hunt.Wing + " hunt ended. Survivors resume normal operations.", hunt.Callsign,
                    "Priority aircraft no longer available. End pursuit. Resume assigned tasking.");
            }
            else if (!Flyable(leader) || now - hunt.Began >= AceCareer.LifetimeSeconds)
            {
                End(hunt, HuntOutcome.Expired, now, false);
                Notice(hunt.Owner, hunt.Wing + " disengaged. No ace kill confirmed.", hunt.Wing, "Intercept terminated. Break off. Resume assigned tasking.");
            }
            else
            {
                WingSquad.SetTarget(hunt.Aircraft, hunt.Target);
                if (hunt.ChatterCount < 2 && now >= hunt.NextChatter)
                {
                    hunt.NextChatter = now + 60f; hunt.ChatterCount++;
                    Notice(hunt.Owner, hunt.Symbol + " " + hunt.Wing + ". HUNT ACTIVE. " + hunt.Alive + " aircraft remaining.",
                        hunt.Callsign, hunt.ChatterCount == 1 ? "Maintain pursuit on the priority aircraft. Keep mutual support." :
                        hunt.Alive < hunt.SpawnedCount ? "We have lost an aircraft. Close the formation. Maintain pursuit." : "Priority remains unchanged. Continue the intercept. Stay together.");
                }
            }
        }
        if (hunt.ReturnCandidate && Survived(hunt.AceId))
        {
            if (!hunt.EjectionAnnounced)
            {
                hunt.EjectionAnnounced = true;
                Notice(hunt.Owner, hunt.Symbol + " " + hunt.Wing + " ace ejected. MIA, may return stronger.",
                    hunt.Callsign, "Punching out. We are not finished.");
            }
            int rIdx = -1;
            for (int r = 0; r < survivingRivals.Count; r++)
                if (survivingRivals[r].Seed == hunt.Seed) { rIdx = r; break; }
            if (rIdx >= 0) { survivingRivals[rIdx].Returns = hunt.Returns; survivingRivals[rIdx].Tier = hunt.Tier; survivingRivals[rIdx].AceId = hunt.AceId; }
            else if (survivingRivals.Count < 16)
            {
                survivingRivals.Add(new RivalRecord
                {
                    Seed = hunt.Seed, Name = hunt.Name, Callsign = hunt.Callsign,
                    Symbol = hunt.Symbol, Wing = hunt.Wing, Tier = hunt.Tier,
                    Returns = hunt.Returns, AceId = hunt.AceId, EnemyHq = hunt.EnemyHq,
                });
            }
        }
        else if (hunt.KillReported && !Survived(hunt.AceId))
        {
            for (int r = survivingRivals.Count - 1; r >= 0; r--)
                if (survivingRivals[r].Seed == hunt.Seed || survivingRivals[r].AceId == hunt.AceId)
                    survivingRivals.RemoveAt(r);
        }

        if ((hunt.Alive == 0 && hunt.Outcome != HuntOutcome.Hunting && now - hunt.Ended >= 30f) || now - hunt.Began >= AceCareer.LifetimeSeconds)
        { Release(hunt, true); hunt.Aircraft = null; }
    }

    private void End(Hunt hunt, HuntOutcome outcome, float now, bool credit)
    {
        hunt.Outcome = outcome; hunt.Ended = now;
        // With a second wing still on the player, the hunt goes on.
        if (hunts.Exists(h => h.Owner == hunt.Owner && h.Outcome == HuntOutcome.Hunting)) { if (credit) hunt.Owner.Rules.CreditVictory(); }
        else hunt.Owner.Rules.Finish(now, cachedHuntCooldown, credit);
        Release(hunt, false);
    }

    private static void Release(Hunt hunt, bool destroy)
    {
        if (hunt.Aircraft == null || (!destroy && hunt.Released)) return;
        WingSquad.ReleaseWing(hunt.Aircraft, destroy);
        hunt.Released = true;
    }

    private void Notice(Career career, string text, string speaker, string chatter)
    {
        career.Event++; career.Notice = text; career.Speaker = speaker; career.Chatter = chatter;
        if (!string.IsNullOrEmpty(chatter))
            LastChatter = string.IsNullOrEmpty(speaker) ? chatter : speaker + ": " + chatter;
    }

    internal SquadSnapshot Snapshot(Player player)
    {
        var result = new SquadSnapshot { Protocol = SquadNet.ProtocolVersion, ActiveIndex = -1, Wings = Array.Empty<EnemyWingView>(), Status = status };
        Career career = GetCareer(player);
        if (career == null) { result.Revision = Revision(result); return result; }
        Pilot seat = AircraftReadout.PrimaryPilot(player.Aircraft);
        result.Pilot = new PilotView(career.Name, career.Callsign,
            career.Rules.ReplacementPending ? "KIA, successor on next sortie" : seat == null ? "Awaiting aircraft" :
            seat.dead ? "KIA, respawn available" : seat.ejected ? "EJECTED" : "ACTIVE",
            cachedPilotLives == PilotLifeMode.Respawning, career.Rules.Deaths, career.Rules.Generation, career.Background,
            career.Persona);
        result.War = war;
        result.Hunt = career.Rules.Hunting;
        result.Heat = !HeatOn ? SquadSnapshot.NoHeat
            : (byte)Mathf.Clamp(Mathf.FloorToInt(100f * career.Rules.Heat / career.Rules.Threshold(cachedHeatThreshold)), 0, 100);
        result.Bonus = career.Rules.BonusPoints;
        result.Origin = career.Rules.ScoreOrigin;
        result.Status = HeatOn ? career.Notice : "Enemy heat is off.";
        result.Event = career.Event; result.Speaker = career.Speaker; result.Chatter = career.Chatter;
        rows.Clear();
        for (int pass = 0; pass < 2; pass++)
        for (int i = hunts.Count - 1; i >= 0 && rows.Count < 8; i--)
        {
            Hunt h = hunts[i];
            if (!Hostile(h.EnemyHq, player.HQ)) continue;
            bool localActive = h.Owner == career && h.Outcome == HuntOutcome.Hunting;
            if ((pass == 0) != localActive) continue;
            string state = h.Outcome == HuntOutcome.Hunting ? "HUNTING" : h.Outcome == HuntOutcome.Defeated
                ? h.Returned ? "RETURNED" : h.ReturnCandidate && Survived(h.AceId) ? "ACE MIA, MAY RETURN" : "ACE DEFEATED"
                : h.Outcome == HuntOutcome.TargetLost ? "NORMAL OPERATIONS" : "DISENGAGED";
            if (h.Owner == career && h.Outcome == HuntOutcome.Hunting) { result.ActiveIndex = rows.Count; result.HuntId = h.Id; }
            rows.Add(new EnemyWingView(h.Symbol, h.Wing, h.AceName, h.Tier,
                PilotTiers.Name(PilotTiers.Of(h.Tier - 1)), state, h.Alive,
                h.SpawnedCount, h.Outcome == HuntOutcome.Hunting ? h.Owner == career ? "YOU" : h.Owner.Callsign : "", h.Returns,
                h.Aircraft != null && h.Aircraft.Length > 0 ? WingSurvivalPerks.AceAbilityMask(h.Aircraft[0]) : 0));
        }
        if (rows.Count > 0) result.Wings = rows.ToArray();
        result.Revision = Revision(result);
        return result;
    }

    private static uint Revision(SquadSnapshot s)
    {
        var revision = new SnapshotRevision();
        revision.Add(s.Event);
        revision.Add(s.Pilot.Name); revision.Add(s.Pilot.Callsign); revision.Add(s.Pilot.Status);
        revision.Add(s.Pilot.Background); revision.Add(s.Pilot.Respawns);
        revision.Add(s.Pilot.Deaths); revision.Add(s.Pilot.Generation); revision.Add(s.Pilot.Persona); revision.Add(s.War);
        revision.Add(s.Hunt); revision.Add(s.Heat); revision.Add(s.Bonus); revision.Add(s.Origin);
        revision.Add(s.ActiveIndex); revision.Add(s.HuntId);
        revision.Add(s.Status); revision.Add(s.Speaker); revision.Add(s.Chatter);
        int count = s.Wings?.Length ?? 0;
        revision.Add(count);
        for (int i = 0; i < count; i++)
        {
            EnemyWingView wing = s.Wings[i];
            revision.Add(wing.Symbol); revision.Add(wing.WingName); revision.Add(wing.AceName);
            revision.Add(wing.Tier); revision.Add(wing.Skill); revision.Add(wing.Status);
            revision.Add(wing.MembersAlive); revision.Add(wing.MemberCount);
            revision.Add(wing.TargetName); revision.Add(wing.Returns); revision.Add(wing.AbilityMask);
        }
        return revision.Value;
    }

    internal void Apply(SquadSnapshot snapshot, ulong id)
    {
        pilot = snapshot.Pilot; pilotWar = snapshot.War; HuntActive = snapshot.Hunt;
        Heat = snapshot.Heat > 100 ? float.NaN : snapshot.Heat / 100f;
        status = snapshot.Status; AppliedRevision = snapshot.Revision;
        localIdentity = id; localBonus = snapshot.Bonus; localOrigin = snapshot.Origin;
        enemies = snapshot.Wings ?? Array.Empty<EnemyWingView>();
        ActiveEnemyWingIndex = snapshot.ActiveIndex;
        ActiveHuntId = snapshot.HuntId;
        if (snapshot.Event != lastEvent)
        {
            lastEvent = snapshot.Event;
            if (snapshot.Event != 0 && !string.IsNullOrEmpty(snapshot.Chatter))
                LastChatter = string.IsNullOrEmpty(snapshot.Speaker) ? snapshot.Chatter : snapshot.Speaker + ": " + snapshot.Chatter;
            if (snapshot.Event != 0 && !Application.isBatchMode && !string.IsNullOrEmpty(snapshot.Chatter))
            {
                if (snapshot.ActiveIndex >= 0 && ActiveHuntId != lastChatterHuntId)
                {
                    lastChatterHuntId = ActiveHuntId;
                    pendingChatterSpeaker = snapshot.Speaker;
                    pendingChatterStatus = snapshot.Status;
                    pendingChatterMessage = snapshot.Chatter;
                    pendingChatterRelease = Time.unscaledTime + 10.4f;
                }
                else WingSquad.Chatter(snapshot.Speaker, snapshot.Status, snapshot.Chatter);
            }
        }
    }

    internal void ClearLocal(string reason)
    {
        pilot = default; HuntActive = false; Heat = float.NaN; ActiveEnemyWingIndex = -1; ActiveHuntId = 0;
        enemies = Array.Empty<EnemyWingView>(); status = reason; LastChatter = string.Empty; AppliedRevision = 0;
        marks = Array.Empty<AceMark>();
    }

    private static bool Survived(PersistentID id) { int s = WingSquad.SurvivorStatus(id); return s == 1 || s == 2; }

    private static bool Flyable(Aircraft aircraft)
    {
        Pilot seat = AircraftReadout.PrimaryPilot(aircraft);
        return aircraft != null && !aircraft.disabled && seat != null && !seat.dead && !seat.ejected;
    }

    private static bool Hostile(FactionHQ a, FactionHQ b) => a != null && b != null && a != b &&
        a.faction != null && b.faction != null &&
        !FactionHelper.EmptyOrNoFactionOrNeutral(a.faction.factionName) &&
        !FactionHelper.EmptyOrNoFactionOrNeutral(b.faction.factionName);
}

internal static class SquadRuntime { internal static SquadManager Active; }

internal sealed class AceScopeGauge
{
    private const float CautionM = 8000f;
    private readonly SquadManager manager;
    private readonly char[] scratch = new char[24];
    private string distance;
    private int distanceKey = int.MinValue;

    public AceScopeGauge(SquadManager manager) => this.manager = manager;
    public void Register() => ScopeBus.RegisterGauge("ace", Read);
    public void Unregister() => ScopeBus.UnregisterGauge("ace", Read);

    public bool Read(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("squad") || manager == null || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled || !manager.TryAce(out Aircraft ace, out string callsign)) return false;
        Vector3 offset = ace.transform.position - me.transform.position, forward = me.transform.forward;
        float bearing = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg, heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        float metres = offset.magnitude;
        AvUnits units = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? AvUnits.Metric : AvUnits.Imperial;
        int key = (int)(metres / 100f) * 2 + (units == AvUnits.Imperial ? 1 : 0);
        if (key != distanceKey)
        {
            distanceKey = key;
            distance = new string(scratch, 0, AvUnitTable.DistanceReading(scratch, 0, metres, units)).ToUpperInvariant();
        }
        gauge = new GaugeSpec
        {
            Id = "ace", Label = "ACE HUNT", Kind = GaugeKind.Needle, Angle = ((bearing - heading) % 360f + 360f) % 360f,
            Text = callsign, Sub = distance, Tone = metres <= CautionM ? ScopeTone.Amber : ScopeTone.Ink, Rank = 100,
        };
        return true;
    }
}
