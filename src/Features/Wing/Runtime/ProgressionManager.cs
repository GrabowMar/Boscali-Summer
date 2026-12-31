using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Skill points and authorisation picks per player: the host turns score into points and approves unlocks, and a client
/// polls for its own snapshot while the SQD page is open.
/// </summary>
internal sealed class ProgressionManager : ITickRunner, ISceneService
{
    private const float PollInterval = 2f, ReplyTimeout = 5f;
    private static readonly AuthorizationState NoPicks = new AuthorizationState();

    private readonly Dictionary<ulong, AuthorizationState> states = new Dictionary<ulong, AuthorizationState>();
    private readonly Dictionary<ulong, int> generations = new Dictionary<ulong, int>();
    private SquadManager squad;
    private WingSettings settings;
    private ManualLogSource logger;
    private ProgressionNet network;
    private ConfigEntry<bool> bypassRequirements;
    private AuthorizationState localState = new AuthorizationState();
    private int localRank, localScore, localEarnedPoints, localMaximumPoints, localScorePerPoint, openViews, localGeneration = 1;
    private float nextPoll, unlockPendingSince;
    private bool unlockPending, wasActive;

    private bool cachedProgressionEnabled, cachedModuleAllowed, cachedBypassRequirements;
    private bool moduleHooked;

    internal bool IsActive => cachedProgressionEnabled && cachedModuleAllowed;
    public string LastResult { get; private set; } = string.Empty;
    public int Rank => localRank;
    public int Score => localScore;
    public int EarnedPoints => localEarnedPoints;
    public int AvailablePoints => localState.AvailablePoints(localEarnedPoints);
    public int MaximumPoints => localMaximumPoints;
    public int ScorePerPoint => localScorePerPoint;
    public bool UnlockPending => unlockPending;
    public bool BypassRequirements => cachedBypassRequirements;

    public void Configure(WingSettings wingSettings, ManualLogSource log, ProgressionNet net, SquadManager squadView)
    {
        UnhookSettings();
        settings = wingSettings; logger = log; network = net; squad = squadView;
        if (settings != null) settings.ProgressionEnabled.SettingChanged += OnSettingsChanged;
        if (!moduleHooked) { MissionProfile.Changed += OnProfileChanged; moduleHooked = true; }
        RefreshCache();
        ProgressionRuntime.Active = this;
    }

    internal void ConfigureBypass(ConfigEntry<bool> bypass)
    {
        if (bypassRequirements != null) bypassRequirements.SettingChanged -= OnSettingsChanged;
        bypassRequirements = bypass;
        if (bypassRequirements != null) bypassRequirements.SettingChanged += OnSettingsChanged;
        RefreshCache();
    }

    private void OnSettingsChanged(object sender, EventArgs e) => RefreshCache();
    private void OnProfileChanged() => RefreshCache();

    private void RefreshCache()
    {
        cachedProgressionEnabled = settings != null && settings.ProgressionEnabled.Value;
        cachedModuleAllowed = MissionProfile.AllowsModule("progression");
        cachedBypassRequirements = bypassRequirements != null && bypassRequirements.Value;
    }

    private void UnhookSettings()
    {
        if (settings != null) settings.ProgressionEnabled.SettingChanged -= OnSettingsChanged;
        if (bypassRequirements != null) bypassRequirements.SettingChanged -= OnSettingsChanged;
        if (moduleHooked) { MissionProfile.Changed -= OnProfileChanged; moduleHooked = false; }
    }

    internal void ReleaseInstance()
    {
        UnhookSettings();
        ResetForScene();
        if (ReferenceEquals(ProgressionRuntime.Active, this)) ProgressionRuntime.Active = null;
    }

    internal void ReportOffline() { unlockPending = false; LastResult = "No host connection."; }
    internal void RequestTune(Aircraft aircraft, int index) { if (IsActive && network != null) network.RequestPlaneTune(aircraft, index); }
    internal bool HasTunes => IsActive && network != null && network.HasTunes;
    internal byte TuneFor(Aircraft aircraft) => IsActive && network != null ? network.TuneFor(aircraft) : PlaneEngineMap.Stock;
    internal string TuneFeedback { get; private set; }
    internal uint TuneFeedbackAircraft { get; private set; }
    internal float TuneFeedbackUntil { get; private set; }

    internal void ReportTune(bool accepted, uint aircraftId)
    {
        TuneFeedback = accepted ? "ENGINE MAP SET FOR THIS AIRCRAFT" : "HOST REFUSED · LAND TO CHANGE ENGINE MAP";
        TuneFeedbackAircraft = aircraftId;
        TuneFeedbackUntil = Time.unscaledTime + 4f;
    }

    public void ResetForScene()
    {
        states.Clear(); generations.Clear(); openViews = 0; localGeneration = 1;
        if (network != null) network.ResetScene();
        localState = new AuthorizationState();
        localRank = localScore = localEarnedPoints = 0;
        localMaximumPoints = settings != null ? settings.MaximumPoints.Value : 7;
        localScorePerPoint = settings != null ? settings.ScorePerPoint.Value : 250;
        nextPoll = 0f; unlockPending = false; unlockPendingSince = 0f;
        LastResult = string.Empty;
        TuneFeedback = null; TuneFeedbackAircraft = 0; TuneFeedbackUntil = 0f;
    }

    public void Tick(float dt)
    {
        if (!IsActive)
        {
            if (wasActive)
            {
                wasActive = false;
                int views = openViews;
                ResetForScene();
                openViews = views;
            }
            return;
        }
        wasActive = true;
        if (unlockPending && Time.unscaledTime - unlockPendingSince > ReplyTimeout)
        { unlockPending = false; LastResult = "No response from host."; }
        if (unlockPending || openViews == 0 || Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + PollInterval;
        if (network != null) network.Submit(ProgressionNet.QueryOnly);
    }

    public void SetViewOpen(bool open)
    {
        openViews = Mathf.Max(0, openViews + (open ? 1 : -1));
        if (open) nextPoll = 0f;
    }

    public AuthorizationView[] GetAuthorizations()
    {
        bool bypass = BypassRequirements;
        var result = new AuthorizationView[AuthorizationCatalog.All.Length];
        for (int i = 0; i < AuthorizationCatalog.All.Length; i++)
        {
            AuthorizationDef definition = AuthorizationCatalog.All[i];
            bool unlocked = localState.Has(definition.Id);
            byte block = unlocked || bypass ? AuthorizationView.BlockNone : localState.BlockOf(definition.Id, localEarnedPoints);
            bool affordable = !unlocked && block == AuthorizationView.BlockNone;
            result[i] = new AuthorizationView(definition.Id, AuthorizationCatalog.Group, definition.Lane, definition.Name,
                definition.Description, definition.Cost, AuthorizationCatalog.PrerequisiteOf(definition.Id),
                block, unlocked, !unlockPending && affordable);
        }
        return result;
    }

    public void RequestUnlock(byte authorizationId)
    {
        if (!IsActive || unlockPending || !AuthorizationCatalog.IsDefined(authorizationId)) return;
        unlockPending = true;
        unlockPendingSince = Time.unscaledTime;
        LastResult = "Unlock request sent.";
        if (network != null) network.Submit(authorizationId);
    }

    internal ProgressionSnapshot Handle(Player player, byte authorizationId)
    {
        if (!IsActive) return new ProgressionSnapshot { Protocol = ProgressionNet.ProtocolVersion, Result = ProgressionSnapshot.Denied };
        ulong id = PlayerIdentity.Of(player);
        AuthorizationState state = GetOrCreate(id);
        byte result = ProgressionSnapshot.Snapshot;
        if (authorizationId != ProgressionNet.QueryOnly)
        {
            bool accepted = BypassRequirements ? state.ForceUnlock(authorizationId) : state.TryUnlock(authorizationId, EarnedPointsFor(player));
            result = accepted ? ProgressionSnapshot.Unlocked : ProgressionSnapshot.Denied;
            if (accepted) logger?.LogInfo("[Progression] " + player + " took authorization " + AuthorizationCatalog.Get(authorizationId).Name + ".");
        }
        return new ProgressionSnapshot
        {
            Protocol = ProgressionNet.ProtocolVersion, PerkMask = state.Mask,
            Score = Mathf.Max(0, Mathf.RoundToInt(ScoreOf(player))), EarnedPoints = (byte)EarnedPointsFor(player),
            Rank = (byte)Mathf.Clamp(player == null ? 0 : player.PlayerRank, 0, byte.MaxValue),
            Result = result, Generation = GetGeneration(id),
            MaximumPoints = (byte)Math.Min(20, settings.MaximumPoints.Value + (squad != null ? squad.GetBonusPoints(id) : 0)),
            ScorePerPoint = settings.ScorePerPoint.Value,
            PlaneId = player != null && player.Aircraft != null ? player.Aircraft.persistentID.Id : 0,
            EngineMap = network.TuneFor(player != null ? player.Aircraft : null),
        };
    }

    private int EarnedPointsFor(Player player) => AuthorizationPoints.EarnedForPilot(Mathf.RoundToInt(ScoreOf(player)),
        squad != null ? squad.GetScoreOrigin(PlayerIdentity.Of(player)) : 0, settings.ScorePerPoint.Value,
        settings.MaximumPoints.Value, (squad != null ? squad.GetBonusPoints(PlayerIdentity.Of(player)) : 0) + GrantedRanks(player));

    private static float ScoreOf(Player player) => player == null ? 0f : player.PlayerScore;

    private static int GrantedRanks(Player player)
    {
        if (player == null || !(player.rankThresholds is float[] thresholds) || thresholds.Length == 0 ||
            MissionManager.CurrentMission?.missionSettings == null) return 0;
        int start = Mathf.Clamp(MissionManager.CurrentMission.missionSettings.playerStartingRank, 0, thresholds.Length - 1);
        float rankScore = (player.PlayerScore + thresholds[start]) * MissionHelper.RankMultiplier;
        int earned = start;
        for (int i = 0; i < thresholds.Length && thresholds[i] <= rankScore; i++) earned = Mathf.Max(earned, i);
        return Mathf.Max(0, player.PlayerRank - earned);
    }

    internal int Generation(Player player) => GetGeneration(PlayerIdentity.Of(player));

    internal void Apply(ProgressionSnapshot snapshot, ulong localPlayerId)
    {
        if (!GameAccess.IsServer() && snapshot.Generation < Mathf.Max(localGeneration, GetGeneration(localPlayerId))) return;
        localGeneration = snapshot.Generation;
        if (snapshot.Result != ProgressionSnapshot.Snapshot) unlockPending = false;
        localState = new AuthorizationState(snapshot.PerkMask);
        localRank = snapshot.Rank; localScore = snapshot.Score; localEarnedPoints = snapshot.EarnedPoints;
        localMaximumPoints = snapshot.MaximumPoints; localScorePerPoint = snapshot.ScorePerPoint;
        if (network != null) network.AcceptSnapshotTune(snapshot.PlaneId, snapshot.EngineMap);
        if (localPlayerId != PlayerIdentity.None) { states[localPlayerId] = localState; generations[localPlayerId] = snapshot.Generation; }
        if (snapshot.Result == ProgressionSnapshot.Unlocked) LastResult = "Authorization earned.";
        else if (snapshot.Result == ProgressionSnapshot.Denied) LastResult = "Pick refused. Check grade order and your picks in hand.";
        else LastResult = string.Empty;
    }

    public int Grade(ulong playerId, string lane)
    {
        RefreshGeneration(playerId);
        return (states.TryGetValue(playerId, out AuthorizationState state) ? state : NoPicks).GradeOf(lane);
    }

    internal Dictionary<ulong, uint> SavePicks()
    {
        var saved = new Dictionary<ulong, uint>(states.Count);
        foreach (KeyValuePair<ulong, AuthorizationState> pair in states) saved[pair.Key] = pair.Value.Mask;
        return saved;
    }

    internal void LoadPicks(Dictionary<ulong, uint> saved)
    {
        if (saved == null) return;
        foreach (KeyValuePair<ulong, uint> pair in saved)
        {
            if (states.Count >= 64 && !states.ContainsKey(pair.Key)) continue;
            RefreshGeneration(pair.Key);
            states[pair.Key] = new AuthorizationState(pair.Value);
        }
        nextPoll = 0f;
    }

    // A restored battle brings back pilot generations; the picks loaded for them stay with their pilot.
    internal void KeepPicks()
    {
        foreach (ulong id in new List<ulong>(generations.Keys)) generations[id] = GetGeneration(id);
    }

    private AuthorizationState GetOrCreate(ulong id)
    {
        RefreshGeneration(id);
        if (!states.TryGetValue(id, out AuthorizationState state))
        {
            state = new AuthorizationState();
            if (states.Count < 64) states.Add(id, state);
        }
        return state;
    }

    private int GetGeneration(ulong id) => squad != null ? squad.GetPilotGeneration(id) : 1;

    private void RefreshGeneration(ulong id)
    {
        int generation = GetGeneration(id);
        if (generations.TryGetValue(id, out int previous))
        {
            if (generation < previous) return;
            if (previous != generation) states.Remove(id);
        }
        if (generations.Count < 64 || generations.ContainsKey(id)) generations[id] = generation;
    }
}

internal static class ProgressionRuntime
{
    public static ProgressionManager Active;
}
