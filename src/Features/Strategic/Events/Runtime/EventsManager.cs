using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Events.Configuration;
using BoscaliSummer.Features.Events.Domain;
using BoscaliSummer.Features.Events.Networking;

namespace BoscaliSummer.Features.Events.Runtime
{
    internal sealed class EventsManager : MonoBehaviour, ISceneService, IActiveEventsView
    {
        private const float TickSeconds = 1f;
        private const float HeartbeatSeconds = 15f;
        private const int MaximumFactions = 8;
        private const int MaximumFactionPlayers = 64;

        private static readonly ActiveEventStep[] NoSteps = Array.Empty<ActiveEventStep>();

        private EventsSettings settings;
        private EventsNet network;

        private readonly List<ActiveEventView> history = new List<ActiveEventView>(16);
        private readonly List<int> recent = new List<int>(EventSelector.RecentWindow);
        private readonly HashSet<int> usedSupers = new HashSet<int>();

        private readonly List<FactionHQ> factions = new List<FactionHQ>(MaximumFactions);
        private readonly List<int> factionBases = new List<int>(MaximumFactions);
        private readonly Dictionary<ulong, int> playerFactions = new Dictionary<ulong, int>(64);

        private ActiveEventView current;
        private object missionIdentity;
        private int missionGeneration;
        private int rotationCounter;

        private int processSalt;
        private int currentIndex = -1;
        private int targetHash;
        private string targetName;
        private FactionHQ targetFaction;
        private int firedSteps;
        private int supersFired;
        private float lastSuperAt = float.NegativeInfinity;
        private float currentStart;
        private float currentEnd;
        private float viewedStrength = float.NaN;
        private float replicatedStrength = 1f;
        private float nextRotation;
        private float nextHeartbeat;
        private PhasedGate tickGate;
        private float nextBalance;
        private float lastMissionTime;
        private bool wasEnabled;
        private TheaterBalance balance = TheaterBalance.Unknown;

        public bool Available { get; private set; }
        public ActiveEventView Current => current;
        public event Action<ActiveEventView> EventStarted;
        public IReadOnlyList<ActiveEventView> History => history;

        internal TheaterBalance Balance => balance;

        internal int SupersFired => supersFired;

        internal int SuperSerial { get; private set; }

        internal bool LocalTargeted
        {
            get
            {
                EventDefinition definition = EventCatalog.At(currentIndex);
                if (definition == null || definition.Target == EventTarget.All) return false;
                ulong id = LocalPlayerId();
                return id != PlayerIdentity.None && playerFactions.TryGetValue(id, out int hash) &&
                       hash == targetHash && targetHash != 0;
            }
        }

        public float SupportCostMultiplier => SupportCostMultiplierFor(LocalPlayerId());

        public bool AffectsFaction(string factionName)
        {
            EventDefinition definition = EventCatalog.At(currentIndex);
            if (definition == null || string.IsNullOrEmpty(factionName)) return false;
            if (definition.Target == EventTarget.All) return true;
            int hash = unchecked((int)Deterministic.HashString(factionName));
            return targetHash != 0 && (hash == 0 ? 1 : hash) == targetHash;
        }

        public string PriceSummaryForFaction(string factionName)
        {
            EventDefinition definition = EventCatalog.At(currentIndex);
            if (definition == null) return "NO EFFECT";
            if (GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.HQ != null && local.HQ.faction != null &&
                string.Equals(local.HQ.faction.factionName, factionName, StringComparison.Ordinal))
                return EventSelector.EffectSummary(SupportCostMultiplier);
            return EventSelector.EffectSummary(AffectsFaction(factionName) ? Effective(definition) : 1f);
        }

        public float SupportCooldownMultiplierFor(ulong playerId)
        {
            EventDefinition definition = EventCatalog.At(currentIndex);
            if (definition == null || settings == null) return 1f;
            if (definition.Target != EventTarget.All &&
                (playerId == PlayerIdentity.None || !playerFactions.TryGetValue(playerId, out int hash) ||
                 hash == 0 || hash != targetHash)) return 1f;
            return EventSelector.EffectiveSupportMultiplier(definition.SupportCooldownMultiplier,
                GameAccess.IsServer() ? settings.EffectStrength.Value : replicatedStrength);
        }

        internal float LocalSupportCooldownMultiplier => SupportCooldownMultiplierFor(LocalPlayerId());

        public float SupportCostMultiplierFor(ulong playerId)
        {
            EventDefinition definition = EventCatalog.At(currentIndex);
            if (definition == null || settings == null) return 1f;
            if (definition.Target == EventTarget.All) return Effective(definition);
            int hash = playerId != PlayerIdentity.None && playerFactions.TryGetValue(playerId, out int value)
                ? value
                : 0;
            return hash != 0 && hash == targetHash ? Effective(definition) : 1f;
        }

        private float Effective(EventDefinition definition) =>
            EventSelector.EffectiveSupportMultiplier(
                definition.SupportCostMultiplier, GameAccess.IsServer()
                    ? settings.EffectStrength.Value : replicatedStrength);

        public void Configure(EventsSettings configuration, EventsNet transport)
        {
            settings = configuration;
            network = transport;
            wasEnabled = settings.Enabled.Value;
        }

        public void ResetForScene()
        {
            history.Clear();
            recent.Clear();
            usedSupers.Clear();
            factions.Clear();
            factionBases.Clear();
            playerFactions.Clear();
            current = null;
            currentIndex = -1;
            targetHash = 0;
            targetName = null;
            targetFaction = null;
            firedSteps = 0;
            supersFired = 0;
            lastSuperAt = float.NegativeInfinity;
            currentStart = currentEnd = 0f;
            viewedStrength = float.NaN;
            replicatedStrength = 1f;
            nextRotation = nextHeartbeat = nextBalance = 0f;
            tickGate.Reset();
            lastMissionTime = 0f;
            rotationCounter = 0;
            missionIdentity = null;
            balance = TheaterBalance.Unknown;
            Available = false;
            SuperSerial = 0;
            if (network != null) network.ResetScene();
        }

        // Battle saves: what keeps the rotation from repeating itself. The running event is not kept; the rotation picks a
        // fresh one. Order: recent event indices, a -1, used superevent indices, a -1, supers fired, rotation counter.
        internal List<int> SaveRotation()
        {
            var saved = new List<int>(recent) { -1 };
            saved.AddRange(usedSupers);
            saved.Add(-1);
            saved.Add(supersFired);
            saved.Add(rotationCounter);
            return saved;
        }

        internal void LoadRotation(IReadOnlyList<int> saved)
        {
            int i = 0;
            recent.Clear();
            usedSupers.Clear();
            for (; i < saved.Count && saved[i] >= 0; i++) recent.Add(saved[i]);
            for (i++; i < saved.Count && saved[i] >= 0; i++) usedSupers.Add(saved[i]);
            if (i + 2 >= saved.Count) return;
            supersFired = saved[i + 1];
            rotationCounter = saved[i + 2];
        }

        private void Awake() => processSalt =UnityEngine.Random.Range(int.MinValue, int.MaxValue);

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            if (settings == null) return;

            if (!settings.Enabled.Value && GameAccess.IsServer())
            {
                if (wasEnabled) ResetForScene();
                wasEnabled = false;
                return;
            }
            wasEnabled = settings.Enabled.Value;

            object missionId = MissionManager.CurrentMission;
            MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
            EnsureMission(missionId);
            if (missionId == null || mission == null || !MissionManager.IsRunning)
            {
                if (Available || history.Count > 0) ResetForScene();
                return;
            }

            float now = mission.MissionTime;
            if (!float.IsFinite(now)) return;

            if (now + 0.001f < lastMissionTime)
            {
                ResetForScene();
                missionIdentity = missionId;
                missionGeneration++;
                lastMissionTime = now;
                return;
            }
            lastMissionTime = now;
            Available = true;
            RefreshBalance();
            AnnounceBeats(now);

            if (GameAccess.IsServer())
            {
                if (!tickGate.Due(now, TickSeconds, 0.875f)) return;
                TickHost(now);
            }
            else if (current != null && now >= currentEnd)
            {
                Retire();
            }
        }

        private void EnsureMission(object missionId)
        {
            if (ReferenceEquals(missionIdentity, missionId)) return;
            ResetForScene();
            missionIdentity = missionId;
            missionGeneration++;
        }

        private string beatsEvent;
        private float beatsStart;
        private int beatsAnnounced;

        private void AnnounceBeats(float now)
        {
            ActiveEventView view = current;
            if (view == null || !view.IsSuper || view.Steps.Count == 0) { beatsEvent = null; return; }
            if (beatsEvent != view.Id || beatsStart != view.StartedAtMissionTime)
            {
                beatsEvent = view.Id;
                beatsStart = view.StartedAtMissionTime;
                beatsAnnounced = 0;
                while (beatsAnnounced < view.Steps.Count && now >= beatsStart + view.Steps[beatsAnnounced].AtSeconds) beatsAnnounced++;
            }
            if (beatsAnnounced >= view.Steps.Count || now < beatsStart + view.Steps[beatsAnnounced].AtSeconds) return;
            ActiveEventStep step = view.Steps[beatsAnnounced++];
            if (ModuleServices.TryGet(out IHudBoard board) && !string.IsNullOrEmpty(step.Label))
                board.Notice("events", HudTone.Caution, "SUPEREVENT · " + view.Title.ToUpperInvariant(), step.Label.ToUpperInvariant());
        }

        private void RefreshBalance()
        {
            if (Time.unscaledTime < nextBalance) return;
            nextBalance = Time.unscaledTime + 1f;

            factions.Clear();
            factionBases.Clear();
            playerFactions.Clear();
            int neutral = 0;

            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || factions.Count >= MaximumFactions) continue;
                factions.Add(hq);
                factionBases.Add(0);
            }

            var lookup = FactionRegistry.airbaseLookup;
            if (lookup != null)
            {
                foreach (Airbase airbase in lookup.Values)
                {
                    if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
                    FactionHQ owner = airbase.CurrentHQ;
                    if (owner == null)
                    {
                        neutral++;
                        continue;
                    }
                    int slot = IndexOf(owner);
                    if (slot >= 0) factionBases[slot]++;
                }
            }

            int leader = -1, loser = -1, holding = 0;
            for (int i = 0; i < factions.Count; i++)
            {
                int count = factionBases[i];
                if (count > 0) holding++;
                if (leader < 0 || count > factionBases[leader]) leader = i;
                if (loser < 0 || count < factionBases[loser]) loser = i;
            }

            int leaderBases = leader < 0 ? 0 : factionBases[leader];
            int loserBases = loser < 0 ? 0 : factionBases[loser];
            balance = new TheaterBalance(
                holding, leaderBases, loserBases,
                HashOf(leader < 0 ? null : factions[leader]),
                HashOf(loser < 0 ? null : factions[loser]),
                neutral);

            targetName = null;
            for (int i = 0; i < factions.Count; i++)
            {
                int hash = HashOf(factions[i]);
                if (hash == 0) continue;
                if (targetHash != 0 && hash == targetHash)
                    targetName = factions[i].faction != null ? factions[i].faction.factionName : null;

                var players = factions[i].factionPlayers;
                if (players == null) continue;
                int count = Mathf.Min(players.Count, MaximumFactionPlayers);
                for (int p = 0; p < count; p++)
                {
                    Player player = players[p].Player;
                    if (player == null) continue;
                    ulong id = PlayerIdentity.Of(player);
                    if (id != PlayerIdentity.None) playerFactions[id] = hash;
                }
            }
        }

        private int IndexOf(FactionHQ hq)
        {
            for (int i = 0; i < factions.Count; i++)
                if (ReferenceEquals(factions[i], hq)) return i;
            return -1;
        }

        private static int HashOf(FactionHQ hq)
        {
            string name = hq != null && hq.faction != null ? hq.faction.factionName : null;
            if (string.IsNullOrEmpty(name)) return 0;
            int hash = unchecked((int)Deterministic.HashString(name));
            return hash == 0 ? 1 : hash;
        }

        private void TickHost(float now)
        {
            if (current == null)
            {
                if (now < nextRotation) return;
                StartNext(now);
                return;
            }
            if (Mathf.Abs(settings.EffectStrength.Value - viewedStrength) > 0.0001f)
            {
                current = View(EventCatalog.At(currentIndex), currentStart, currentEnd);
                if (network != null) network.Broadcast((sbyte)currentIndex, targetHash, currentStart, currentEnd,
                    settings.EffectStrength.Value);
                nextHeartbeat = now + HeartbeatSeconds;
            }
            RunScript(now);
            if (now >= currentEnd)
            {
                Retire();
                nextRotation = now + RollGap();
                if (network != null) network.Broadcast(-1, 0, 0f, 0f, settings.EffectStrength.Value);
                return;
            }
            if (now >= nextHeartbeat)
            {
                nextHeartbeat = now + HeartbeatSeconds;
                if (network != null) network.Broadcast((sbyte)currentIndex, targetHash, currentStart, currentEnd,
                    settings.EffectStrength.Value);
            }
        }

        private void StartNext(float now)
        {
            uint seed = Deterministic.Hash(missionGeneration, ++rotationCounter, 0x4556, processSalt);
            var state = new DirectorState(now, supersFired, lastSuperAt, balance,
                openingRoll: rotationCounter == 1);
            int index = EventDirector.Select(seed, EventCatalog.All, recent, usedSupers,
                settings.SuperEventsEnabled.Value, state);
            EventDefinition definition = EventCatalog.At(index);
            if (definition == null) return;

            int duration = EventSelector.RollDuration(
                Deterministic.Hash(unchecked((int)seed), 0x4455, 0x5555),
                definition.DurationMinSeconds, definition.DurationMaxSeconds);

            currentIndex = index;
            currentStart = now;
            currentEnd = now + duration;
            firedSteps = 0;
            targetHash = definition.Target == EventTarget.All ? 0 : balance.HashFor(definition.Target);
            targetFaction = ResolveTarget();
            targetName = targetFaction != null && targetFaction.faction != null ? targetFaction.faction.factionName : targetName;
            if (definition.Target != EventTarget.All && targetFaction == null)
            {
                targetHash = 0;
            }
            current = View(definition, currentStart, currentEnd);
            NotifyStarted();
            recent.Add(index);
            while (recent.Count > EventSelector.RecentWindow) recent.RemoveAt(0);
            nextHeartbeat = now + HeartbeatSeconds;

            if (definition.Tier == EventTier.Super)
            {
                supersFired++;
                lastSuperAt = now;
                usedSupers.Add(index);
                SuperSerial++;
                Announce(definition);
            }

            Plugin.Logger?.LogInfo("[Events] " + definition.Title + " (" + EventCatalog.TierLabel(definition.Tier) +
                            ", " + EventCatalog.TargetLabel(definition.Target) + ") active for " + duration +
                            "s (" + current.EffectSummary + ").");
            if (network != null) network.Broadcast((sbyte)index, targetHash, currentStart, currentEnd,
                settings.EffectStrength.Value);
        }

        private FactionHQ ResolveTarget()
        {
            if (targetHash == 0) return null;
            for (int i = 0; i < factions.Count; i++)
                if (HashOf(factions[i]) == targetHash) return factions[i];
            return null;
        }

        private float RollGap()
        {
            int min = settings.RotationGapMinSeconds.Value;
            int max = Mathf.Max(min, settings.RotationGapMaxSeconds.Value);
            return EventSelector.RollDuration(
                Deterministic.Hash(missionGeneration, ++rotationCounter, 0x4741, processSalt), min, max);
        }

        private void Retire()
        {
            if (current != null)
            {
                history.Add(current);
                int keep = Mathf.Max(0, settings.HistoryLength.Value);
                while (history.Count > keep) history.RemoveAt(0);
            }
            current = null;
            currentIndex = -1;
            firedSteps = 0;
            targetHash = 0;
            targetName = null;
            targetFaction = null;
        }

        private void RunScript(float now)
        {
            EventDefinition definition = EventCatalog.At(currentIndex);
            if (definition == null || definition.Script.Length == 0) return;

            EventStep[] script = definition.Script;
            while (firedSteps < script.Length && now >= currentStart + script[firedSteps].AtSeconds)
            {
                FireStep(definition, script[firedSteps]);
                firedSteps++;
            }
        }

        private void FireStep(EventDefinition definition, EventStep step)
        {
            if (step == null || step.Effect == EventEffect.None || settings == null) return;
            float strength = Mathf.Clamp(settings.EffectStrength.Value, 0f, 2f);
            if (strength <= 0.001f) return;

            if (definition.Target == EventTarget.All)
            {
                for (int i = 0; i < factions.Count; i++) Apply(step, factions[i], strength);
                Plugin.Logger?.LogInfo("[Events] " + definition.Title + " beat: " + step.Label + " (all factions).");
                return;
            }

            if (targetFaction == null) return;
            Apply(step, targetFaction, strength);
            Plugin.Logger?.LogInfo("[Events] " + definition.Title + " beat: " + step.Label + " (" +
                            (targetName ?? "target") + ").");
        }

        private void Apply(EventStep step, FactionHQ hq, float strength)
        {
            if (hq == null || hq.faction == null) return;
            switch (step.Effect)
            {
                case EventEffect.Funds:
                {
                    float amount = step.Amount * strength;
                    if (amount < 0f)
                        amount = -Mathf.Min(-amount, Mathf.Max(0f, hq.factionFunds));
                    if (Mathf.Abs(amount) <= 0.001f) return;
                    if (amount > 0f) TreasuryCredit.Add(hq, amount);
                    else hq.AddFunds(amount);
                    break;
                }
                case EventEffect.Allocation:
                {
                    float amount = step.Amount * strength;
                    if (amount <= 0f) return;
                    var players = hq.factionPlayers;
                    if (players == null) return;
                    int count = Mathf.Min(players.Count, MaximumFactionPlayers);
                    for (int i = 0; i < count; i++)
                    {
                        Player player = players[i].Player;
                        if (player != null) player.AddAllocation(amount);
                    }
                    break;
                }
                case EventEffect.Convoy:
                    FundConvoy(hq, step.Amount * strength);
                    break;
                case EventEffect.Morale:
                    if (ModuleServices.TryGet(out IFactionMoraleView morale)) morale.Award(hq.GetInstanceID(), step.Amount * strength);
                    break;
            }
        }

        private void FundConvoy(FactionHQ hq, float subsidy)
        {
            if (hq == null || hq.faction == null) return;

            if (!ModuleServices.TryGet(out IConvoyPurchase purchase))
            {
                Plugin.Logger?.LogInfo("[Events] Convoy beat skipped: no reinforcement desk.");
                return;
            }
            if (purchase.TryBuyCheapest(hq.GetInstanceID(), subsidy, "EVENT", out string group, out int cost, out string why))
                Plugin.Logger?.LogInfo("[Events] Convoy " + group + " queued for " + hq.faction.factionName + " at " + cost + ".");
            else
                Plugin.Logger?.LogInfo("[Events] Convoy beat skipped for " + hq.faction.factionName + ": " + why + ".");
        }

        internal void ApplyRemote(sbyte catalogIndex, int remoteTargetHash, float start, float end,
            float effectStrength)
        {
            if (!float.IsFinite(start) || !float.IsFinite(end) || !float.IsFinite(effectStrength) ||
                effectStrength < 0f || effectStrength > 2f) return;

            if (MissionManager.CurrentMission != null) EnsureMission(MissionManager.CurrentMission);
            replicatedStrength = effectStrength;
            if (catalogIndex < 0)
            {
                if (current != null) Retire();
                return;
            }
            if (catalogIndex >= EventCatalog.Count) return;

            EventDefinition applied = EventCatalog.At(catalogIndex);
            bool changed = currentIndex != catalogIndex || currentStart != start;
            if (changed)
            {
                if (current != null) Retire();
                currentIndex = catalogIndex;
            }

            targetHash = remoteTargetHash;
            if (changed && applied != null && applied.Tier == EventTier.Super)
            {
                supersFired++;
                SuperSerial++;
                Announce(applied);
            }
            currentStart = start;
            currentEnd = end;
            current = View(applied, start, end);
            if (changed) NotifyStarted();
        }

        private void NotifyStarted()
        {
            if (EventStarted == null) return;
            foreach (Action<ActiveEventView> observer in EventStarted.GetInvocationList())
                try { observer(current); }
                catch (Exception error) { Plugin.Logger?.LogWarning("[Events] event observer failed: " + error.Message); }
        }

        private void Announce(EventDefinition definition)
        {
            if (!ModuleServices.TryGet(out IHudBoard board) || settings == null) return;
            string aim = definition.Target == EventTarget.All
                ? "ALL THEATER"
                : NameOfHash(targetHash) ?? "A SIDE";
            float multiplier = Effective(definition);
            board.Notice("events", HudTone.Warning,
                "SUPEREVENT · " + definition.Title.ToUpperInvariant(),
                aim + " · " + EventSelector.EffectSummary(multiplier));
        }

        private static string NameOfHash(int factionHash)
        {
            if (factionHash == 0) return null;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                string name = hq != null && hq.faction != null ? hq.faction.factionName : null;
                if (string.IsNullOrEmpty(name)) continue;
                if (unchecked((int)Deterministic.HashString(name)) == factionHash)
                    return name.ToUpperInvariant();
            }
            return null;
        }

        private ActiveEventView View(EventDefinition definition, float start, float end)
        {
            if (definition == null) return null;
            viewedStrength = GameAccess.IsServer() ? settings.EffectStrength.Value : replicatedStrength;
            float multiplier = Effective(definition);
            return new ActiveEventView(
                definition.Id, definition.Title, definition.FlavorText,
                EventCatalog.CategoryLabel(definition.Category),
                EventCatalog.TierLabel(definition.Tier),
                EventCatalog.TargetLabel(definition.Target),
                definition.IsSuper,
                definition.IconKey,
                EventSelector.EffectSummary(multiplier),
                StepsOf(definition), start, end,
                definition.Target == EventTarget.All || targetHash != 0,
                TempoSummary(EventSelector.EffectiveSupportMultiplier(definition.SupportCooldownMultiplier,
                    GameAccess.IsServer() ? settings.EffectStrength.Value : replicatedStrength)));
        }

        private static string TempoSummary(float multiplier)
        {
            int percent = Mathf.RoundToInt((multiplier - 1f) * 100f);
            return percent == 0 ? "" : "SUPPORT RESET " + (percent > 0 ? "+" : "") + percent + "%";
        }

        private static IReadOnlyList<ActiveEventStep> StepsOf(EventDefinition definition)
        {
            if (definition.Script.Length == 0) return NoSteps;
            var steps = new ActiveEventStep[definition.Script.Length];
            for (int i = 0; i < steps.Length; i++)
                steps[i] = new ActiveEventStep(definition.Script[i].Label, definition.Script[i].AtSeconds);
            return steps;
        }

        private static ulong LocalPlayerId() =>
            GameManager.GetLocalPlayer<Player>(out Player player) && player != null
                ? PlayerIdentity.Of(player)
                : PlayerIdentity.None;
    }
}
