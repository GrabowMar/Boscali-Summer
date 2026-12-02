using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Progression.Configuration;
using BoscaliSummer.Features.Progression.Domain;
using BoscaliSummer.Features.Progression.Networking;

namespace BoscaliSummer.Features.Progression.Runtime
{
    internal sealed class ProgressionManager : MonoBehaviour, ISceneService, IPlayerPerks,
        IProgressionView
    {
        private const float PollInterval = 2f;
        private const float ReplyTimeout = 5f;
        private const string LadderComplete = "Grade ladder complete. Defeat enemy aces for bonus picks.";

        private readonly Dictionary<ulong, PerkState> states = new Dictionary<ulong, PerkState>();
        private readonly Dictionary<ulong, int> generations = new Dictionary<ulong, int>();
        private ISquadView squad;
        private ProgressionSettings settings;
        private ManualLogSource logger;
        private ProgressionNet network;
        private ConfigEntry<bool> bypassRequirements;

        private PerkState localState = new PerkState();
        private int localRank;
        private int localScore;
        private int localEarnedPoints;
        private int localMaximumPoints, localScorePerPoint;
        private float nextPoll;
        private int openViews;
        private int localGeneration = 1;
        private bool unlockPending;
        private float unlockPendingSince;

        public string LastResult { get; private set; } = "Fly to earn an OPS skill pick.";

        int IProgressionView.Rank => localRank;
        int IProgressionView.Score => localScore;
        int IProgressionView.EarnedPoints => localEarnedPoints;
        int IProgressionView.AvailablePoints => localState.AvailablePoints(localEarnedPoints);
        int IProgressionView.MaximumPoints => localMaximumPoints;
        int IProgressionView.ScorePerPoint => localScorePerPoint;
        bool IProgressionView.UnlockPending => unlockPending;

        public bool BypassRequirements => bypassRequirements != null && bypassRequirements.Value;

        public void Configure(ProgressionSettings progressionSettings, ManualLogSource log, ProgressionNet net, ISquadView squadView)
        {
            settings = progressionSettings;
            logger = log;
            network = net;
            squad = squadView;
            ProgressionRuntime.Active = this;
        }

        internal void ConfigureBypass(ConfigEntry<bool> bypass) => bypassRequirements = bypass;

        private void OnDestroy()
        {
            if (ProgressionRuntime.Active == this) ProgressionRuntime.Active = null;
        }

        internal void ReportOffline()
        {
            unlockPending = false;
            LastResult = "No host connection.";
        }

        internal void RequestTune(Aircraft aircraft, int index)
        { if (network != null) network.RequestPlaneTune(aircraft, index); }

        internal bool HasTunes => network != null && network.HasTunes;

        internal byte TuneFor(Aircraft aircraft) => network != null ? network.TuneFor(aircraft) : PlaneEngineMap.Stock;

        internal string TuneFeedback { get; private set; }
        internal uint TuneFeedbackAircraft { get; private set; }
        internal float TuneFeedbackUntil { get; private set; }
        internal void ReportTune(bool accepted, uint aircraftId)
        {
            TuneFeedback = accepted ? "ENGINE MAP SET FOR THIS AIRCRAFT" :
                "HOST REFUSED · LAND TO CHANGE ENGINE MAP";
            TuneFeedbackAircraft = aircraftId;
            TuneFeedbackUntil = Time.unscaledTime + 4f;
        }

        public void ResetForScene()
        {
            states.Clear();
            generations.Clear(); openViews = 0; localGeneration = 1;
            if (network != null) network.ResetScene();
            localState = new PerkState();
            localRank = 0;
            localScore = 0;
            localEarnedPoints = 0;
            localMaximumPoints = settings.MaximumPoints.Value; localScorePerPoint = settings.ScorePerPoint.Value;
            nextPoll = 0f;
            unlockPending = false;
            unlockPendingSince = 0f;
            LastResult = "Fly to earn an OPS skill pick.";
            TuneFeedback = null;
            TuneFeedbackAircraft = 0;
            TuneFeedbackUntil = 0f;
        }

        private void Update()
        {
            if (unlockPending && Time.unscaledTime - unlockPendingSince > ReplyTimeout)
            {
                unlockPending = false;
                LastResult = "No response from host.";
            }
            if (unlockPending) return;
            if (openViews == 0 || Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + PollInterval;
            network.Submit(ProgressionNet.QueryOnly);
        }

        void IProgressionView.SetViewOpen(bool open)
        {
            openViews = Mathf.Max(0, openViews + (open ? 1 : -1));
            if (open) nextPoll = 0f;
        }

        PerkView[] IProgressionView.GetPerks()
        {
            bool bypass = BypassRequirements;
            var result = new PerkView[PerkCatalog.All.Length];
            for (int i = 0; i < PerkCatalog.All.Length; i++)
            {
                PerkDefinition definition = PerkCatalog.All[i];
                bool unlocked = localState.Has(definition.Id);

                byte block = unlocked || bypass
                    ? PerkView.BlockNone
                    : localState.BlockOf(definition.Id, localEarnedPoints);
                bool affordable = !unlocked && block == PerkView.BlockNone;
                result[i] = new PerkView(
                    definition.Id, PerkCatalog.Qualifications, definition.Lane, definition.Name,
                    definition.Description, definition.Cost, PerkCatalog.PrerequisiteOf(definition.Id),
                    block, unlocked, !unlockPending && affordable);
            }
            return result;
        }

        void IProgressionView.RequestUnlock(byte perkId)
        {
            if (unlockPending || !PerkCatalog.IsDefined(perkId)) return;
            unlockPending = true;
            unlockPendingSince = Time.unscaledTime;
            LastResult = "Unlock request sent.";
            network.Submit(perkId);
        }

        internal ProgressionSnapshot Handle(Player player, byte perkId)
        {
            ulong id = PlayerIdentity.Of(player);
            PerkState state = GetOrCreate(id);
            byte result = ProgressionSnapshot.Snapshot;
            if (perkId != ProgressionNet.QueryOnly)
            {
                bool accepted = BypassRequirements
                    ? state.ForceUnlock(perkId)
                    : state.TryUnlock(perkId, EarnedPoints(player));
                result = accepted ? ProgressionSnapshot.Unlocked : ProgressionSnapshot.Denied;
                if (accepted)
                    logger.LogInfo("[Progression] " + player + " took perk " +
                        PerkCatalog.Get(perkId).Name + ".");
            }
            return new ProgressionSnapshot
            {
                Protocol = ProgressionNet.ProtocolVersion,
                PerkMask = state.Mask,
                Score = Mathf.Max(0, Mathf.RoundToInt(Score(player))),
                EarnedPoints = (byte)EarnedPoints(player),
                Rank = (byte)Mathf.Clamp(player == null ? 0 : player.PlayerRank, 0, byte.MaxValue),
                Result = result,
                Generation = GetGeneration(id),
                MaximumPoints = (byte)Mathf.Min(20, settings.MaximumPoints.Value + squad.GetBonusPoints(id)),
                ScorePerPoint = settings.ScorePerPoint.Value,
                PlaneId = player != null && player.Aircraft != null ? player.Aircraft.persistentID.Id : 0,
                EngineMap = network.TuneFor(player != null ? player.Aircraft : null)
            };
        }

        internal int EarnedPoints(Player player) => PerkPoints.EarnedForPilot(Mathf.RoundToInt(Score(player)),
            squad.GetScoreOrigin(PlayerIdentity.Of(player)), settings.ScorePerPoint.Value,
            settings.MaximumPoints.Value, squad.GetBonusPoints(PlayerIdentity.Of(player)) + GrantedRanks(player));

        private static float Score(Player player) => player == null ? 0f : player.PlayerScore;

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
            localState = new PerkState(snapshot.PerkMask);
            localRank = snapshot.Rank;
            localScore = snapshot.Score;
            localEarnedPoints = snapshot.EarnedPoints;
            localMaximumPoints = snapshot.MaximumPoints; localScorePerPoint = snapshot.ScorePerPoint;
            network.AcceptSnapshotTune(snapshot.PlaneId, snapshot.EngineMap);

            if (localPlayerId != PlayerIdentity.None)
            { states[localPlayerId] = localState; generations[localPlayerId] = snapshot.Generation; }

            if (snapshot.Result == ProgressionSnapshot.Unlocked) LastResult = "OPS skill grade earned.";
            else if (snapshot.Result == ProgressionSnapshot.Denied)
                LastResult = "Pick refused. Check grade order and your picks in hand.";
            else LastResult = NextPointHint();
        }

        private string NextPointHint()
        {
            if (localEarnedPoints >= 20) return "Pilot pick budget complete.";
            if (localEarnedPoints >= localMaximumPoints) return LadderComplete;
            int origin = GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? squad.GetScoreOrigin(PlayerIdentity.Of(player)) : 0;
            int remaining = PerkPoints.RemainingToNext(Math.Max(0, localScore - origin), localScorePerPoint);
            return remaining < 0
                ? LadderComplete
                : remaining + " more score for the next skill pick.";
        }

        private static readonly PerkState NoPicks = new PerkState();

        public int Grade(ulong playerId, string lane)
        {
            RefreshGeneration(playerId);
            return (states.TryGetValue(playerId, out PerkState state) ? state : NoPicks).GradeOf(lane);
        }

        int IProgressionView.Grade(string lane) =>
            GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? Grade(PlayerIdentity.Of(player), lane) : localState.GradeOf(lane);

        // Battle saves: each pilot's picks. The points behind them come from the player's score, which the save restores itself.
        internal Dictionary<ulong, uint> SavePicks()
        {
            var saved = new Dictionary<ulong, uint>(states.Count);
            foreach (KeyValuePair<ulong, PerkState> pair in states) saved[pair.Key] = pair.Value.Mask;
            return saved;
        }

        internal void LoadPicks(Dictionary<ulong, uint> saved)
        {
            foreach (KeyValuePair<ulong, uint> pair in saved)
            {
                if (states.Count >= 64 && !states.ContainsKey(pair.Key)) continue;
                RefreshGeneration(pair.Key);
                states[pair.Key] = new PerkState(pair.Value);
            }
            nextPoll = 0f;
        }

        private PerkState GetOrCreate(ulong id)
        {
            RefreshGeneration(id);
            if (!states.TryGetValue(id, out PerkState state))
            {
                state = new PerkState();
                if (states.Count < 64) states.Add(id, state);
            }
            return state;
        }

        private int GetGeneration(ulong id) => squad?.GetPilotGeneration(id) ?? 1;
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
}
