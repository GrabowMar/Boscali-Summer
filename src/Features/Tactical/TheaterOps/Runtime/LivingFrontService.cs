using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.TheaterOps.Configuration;
using BoscaliSummer.Features.TheaterOps.Domain;
using BoscaliSummer.Features.TheaterOps.Networking;

namespace BoscaliSummer.Features.TheaterOps.Runtime
{
    internal readonly struct IntentActor
    {
        internal readonly ulong Id;
        internal readonly string Callsign;
        internal IntentActor(ulong id, string callsign) { Id = id; Callsign = callsign ?? ""; }
    }

    internal readonly struct IntentReply
    {
        internal readonly TheaterCommandCode Code;
        internal readonly string Detail;
        internal readonly float LockSeconds;
        internal IntentReply(TheaterCommandCode code, string detail = "", float lockSeconds = 0f) { Code = code; Detail = detail ?? ""; LockSeconds = lockSeconds; }
    }

    internal sealed partial class LivingFrontService : MonoBehaviour, ISceneService, ITheaterWarView, ITheaterAirStationView,
        ITheaterWarHost, IOperationFocusSource, IGroundWarSource
    {
        internal static LivingFrontService Active { get; private set; }
        internal bool Authoritative => settings != null && settings.Enabled.Value && GameAccess.IsServer();

        public event Action<int, float> MoraleAwarded;

        private const int MaximumFactions = 8;
        private const int MaximumUnitScan = 4096;
        private const int MaximumObjectiveScan = 128;
        private const int MaximumObjectiveFronts = 4;
        private const int MaximumRemembered = 16;

        private readonly FrontlineTracePoint[] tracePoints = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
        private readonly int[] traceLengths = new int[FrontlineTraceLimits.MaximumTraces];
        private readonly float[] tracePressure = new float[FrontlineTraceLimits.MaximumTraces];
        private readonly float[] pointDistance = new float[FrontlineTraceLimits.MaximumPoints];
        private readonly int[] pointOrder = new int[FrontlineTraceLimits.MaximumPoints];
        private readonly List<ContactFix> fixes = new List<ContactFix>(512);
        private readonly List<Vector2> ownGround = new List<Vector2>(256);
        private readonly List<FrontCandidate> seeds = new List<FrontCandidate>(LivingWarRules.MaximumFronts);
        private readonly List<WarOffer> ranked = new List<WarOffer>(LivingWarRules.MaximumFronts);
        private readonly List<DeckOffer> offers = new List<DeckOffer>(LivingWarRules.MaximumFronts);
        private readonly List<string> forgotten = new List<string>(MaximumRemembered);
        private readonly Dictionary<string, string> placeNames = new Dictionary<string, string>(64);
        private readonly Dictionary<string, FactionWar> wars = new Dictionary<string, FactionWar>(MaximumFactions);
        private readonly List<FactionHQ> hqs = new List<FactionHQ>(MaximumFactions);
        private readonly FaultLedger holdFaults = new FaultLedger();

        private static ITerritoryIngress Territory => ModuleServices.TryGet(out ITerritoryIngress s) ? s : null;
        private static IThreatPicture Picture => ModuleServices.TryGet(out IThreatPicture s) ? s : null;
        private static IAircraftTaskExclusion Excluded => ModuleServices.TryGet(out IAircraftTaskExclusion s) ? s : null;
        private static ITheaterCensusSource CensusSource => ModuleServices.TryGet(out ITheaterCensusSource s) ? s : null;
        private TheaterOpsSettings settings;
        private TheaterPriorityService priority;
        private LivingFrontNet network;
        private NavalFrontService naval;
        private PhasedGate rollGate;
        private int cursor;
        private TheaterCommandResult hostCommand;
        private float hostCommandAt;
        private FactionHQ viewHq;

        private FactionWar reviewWar, holdWar, vetoWar;
        private float reviewNow, vetoNow;
        private Action reviewBody, holdBody;
        private Func<WarFrontRead, bool> isVetoed;

        internal sealed class FrontCandidate
        {
            internal string Key, Name, PlaceId;
            internal float X, Z, TracePressure;
            internal FrontSource Source;
            internal bool Held, Live;
        }

        internal sealed class Operation
        {
            internal int Id, Revision, InitialGround;
            internal string Key, Name, PlaceId;
            internal TheaterOpKind Kind;
            internal FrontSource Source;
            internal TheaterCarrier Carrier;
            internal bool CarrierBased, HasHold;

            internal bool Drawn;
            internal float X, Z, OriginX, OriginZ, Started, InitialHold, HoldNow, PhaseSince, Progress = -1f;
            internal TheaterPhase Phase;
            internal TheaterPhaseNote PhaseNote;
            internal Sustained Gain, Loss, Clear, NotLive, NoForces;

            internal TheaterForcesView Forces = new TheaterForcesView();

            internal ulong PickedById;
            internal string PickedBy = "";
            internal bool PickedByStaff;
            internal float LockUntil;
        }

        internal struct FrontMemo { internal float Pressure; internal TheaterFrontStatus Status; }

        internal sealed class FactionWar
        {
            internal FactionHQ HQ;
            internal readonly List<FrontCandidate> Candidates = new List<FrontCandidate>(LivingWarRules.MaximumFronts);
            internal readonly List<WarFrontRead> Reads = new List<WarFrontRead>(LivingWarRules.MaximumFronts);
            internal readonly List<Place> Places = new List<Place>(32);
            internal readonly List<DeckCard> Deck = new List<DeckCard>(DeckRules.Slots);
            internal readonly List<TheaterFrontView> Fronts = new List<TheaterFrontView>(LivingWarRules.MaximumFronts);
            internal readonly VetoBook Vetoes = new VetoBook();
            internal readonly StaffLog Log = new StaffLog();
            internal readonly FaultLedger Faults = new FaultLedger();
            internal readonly Dictionary<string, FrontMemo> Baseline = new Dictionary<string, FrontMemo>(MaximumRemembered);
            internal readonly Dictionary<string, float> ObservedAt = new Dictionary<string, float>(MaximumRemembered);
            internal readonly Dictionary<string, float> PaidUntil = new Dictionary<string, float>(MaximumRemembered);
            internal TheaterWarPosture Posture = TheaterWarPosture.Steady;
            internal Operation Active;
            internal int Revision, NextId = 1, ObjectiveCursor;
            internal float NextReview, NextHold, FirstDealAt = -1f, OfferDeadline, SensedAt = -1f, LastVetoUntil;
#pragma warning disable CS0649
            internal float FrozenUntil;
#pragma warning restore CS0649
            internal bool DeadlineArmed, InReview, GroundSeen, HasObjectives;
            internal RejectTally Tally;
            internal GroundReason GroundShown = GroundReason.Unknown, GroundPending = GroundReason.Unknown;
            internal TheaterCensus Census = TheaterCensus.Unmeasured;
            internal TheaterResultView LastResult;
            internal float LastResultAt;

            internal TheaterWarSnapshot Published;

            internal float PublishedAt;

            internal int HostileFixes, PostsHit;
            internal int StaffPicks, PilotPicks, StaffOverrides, Redirects, TrendWrites, RewardPaidTotal, ResultFunds;
            internal float FirstDeckAt = -1f, StaffPickedAt = -1f, AgeAtRefreshMax = -1f;
        }

        internal void Configure(TheaterOpsSettings config, TheaterPriorityService priorityService, LivingFrontNet transport,
            NavalFrontService navalService)
        {
            settings = config;
            desk.Configure(config);
            priority = priorityService;
            network = transport;
            naval = navalService;
            reviewBody = RunFaction;
            holdBody = () => ReadHold(holdWar);
            isVetoed = front => vetoWar.Vetoes.IsVetoed(front.Key, front.X, front.Z, vetoNow, LivingWarRules.FollowRadius);
        }

        private void Awake() => Active = this;
        private void OnDestroy()
        {
            if (ReferenceEquals(Active, this)) Active = null;
            ResetForScene();
        }

        public void ResetForScene()
        {
            wars.Clear(); hqs.Clear(); placeNames.Clear(); ranked.Clear(); offers.Clear(); fixes.Clear(); seeds.Clear(); held.Clear();
            UnbindSorties();
            reviewWar = holdWar = vetoWar = null;
            scanWar = null; scanned = false;
            rollGate.Reset(); cursor = 0;
            viewHq = null; hostCommand = null;
            network?.ResetScene();
        }

        private static bool MissionOver => GameManager.gameResolution != GameResolution.Ongoing;

        private void Update()
        {
            if (!Authoritative || MissionOver) return;
            float now = Time.timeSinceLevelLoad;
            if (rollGate.Due(now, 1f, 0.625f)) RollCall();

            foreach (FactionWar running in wars.Values)
                if (running.Active != null && now >= running.NextHold)
                {
                    running.NextHold = now + LivingWarRules.HoldTickSeconds;
                    holdWar = running;
                    Guard.Run(holdFaults, now, holdBody, LogFault, "hold read");
                }

            if (scanWar != null) { FinishScanStep(now); return; }
            if (hqs.Count == 0) return;

            if (cursor >= hqs.Count) cursor = 0;
            FactionHQ hq = hqs[cursor++];
            if (hq == null || hq.faction == null) return;
            FactionWar war = StateOf(hq.faction.factionName);
            if (war == null) return;
            war.HQ = hq;
            if (now >= war.NextReview && now >= war.FrozenUntil) { BeginScan(war, now); FinishScanStep(now); }
        }

        private void FinishScanStep(float now)
        {
            if (!StepScan(ScanUnitsPerFrame)) return;
            FactionWar war = scanWar;
            scanWar = null;
            scanned = true;
            try { Review(war, now); }
            finally { scanned = false; }
        }

        private void RollCall()
        {
            hqs.Clear();
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hqs.Count >= MaximumFactions) break;
                if (hq == null || hq.faction == null || string.IsNullOrEmpty(hq.faction.factionName)) continue;
                hqs.Add(hq);
            }
        }

        private FactionWar StateOf(string faction)
        {
            if (string.IsNullOrEmpty(faction)) return null;
            if (wars.TryGetValue(faction, out FactionWar existing)) return existing;
            if (wars.Count >= MaximumFactions) return null;
            var state = new FactionWar { FirstDealAt = Time.timeSinceLevelLoad + LivingWarRules.FirstDealSeconds };
            wars.Add(faction, state);
            return state;
        }

        private FactionWar LocalState()
        {
            if (!GameAccess.TryGetLocalFaction(out FactionHQ hq) || hq?.faction == null) return null;
            return wars.TryGetValue(hq.faction.factionName, out FactionWar war) ? war : null;
        }

        internal void ClearRemoteState()
        {
            if (GameAccess.IsServer()) return;
            wars.Clear(); hostCommand = null;
        }

        private static void LogFault(string text) => Plugin.Logger?.LogWarning(text);

        private void Review(FactionWar war, float now)
        {
            reviewWar = war; reviewNow = now;
            if (Guard.Run(war.Faults, now, reviewBody, LogFault, war.HQ.faction.factionName))
            {
                war.NextReview = NextReviewAfter(war, now);
                return;
            }
            war.NextReview = now + war.Faults.NextDelay(LivingWarRules.ReviewSeconds);
            EnforceCeiling(war, now);
            if (!war.Faults.Healthy && war.SensedAt >= 0f)
                try { Publish(war, now); }
                catch (Exception) {  }
        }

        private static float NextReviewAfter(FactionWar war, float now)
        {
            float next = now + LivingWarRules.ReviewSeconds;
            if (now < war.FirstDealAt) return Math.Min(next, war.FirstDealAt);
            return war.DeadlineArmed && war.Active == null ? Math.Min(next, Math.Max(now + 1f, war.OfferDeadline)) : next;
        }

        private void RunFaction()
        {
            FactionWar war = reviewWar;
            float now = reviewNow;
            float age = SnapshotAge.Host(now, war.SensedAt);
            if (age > war.AgeAtRefreshMax) war.AgeAtRefreshMax = age;
            war.InReview = true;
            try
            {
                Collect(war, now);
                PublishFronts(war, now);
                Debounce(war);
                war.Census = CensusSource != null && CensusSource.TryMeasure(war.HQ, out TheaterCensus census) ? census : TheaterCensus.Unmeasured;
                AdvanceOperation(war, now);
                ReviewDesk(war, now);
                Maintain(war, now);
                StaffPick(war, now);
                DirectNaval(war);
                Publish(war, now);
            }
            finally { war.InReview = false; }
        }

        private void EnforceCeiling(FactionWar war, float now)
        {
            if (war.Active == null || now - war.Active.Started < LivingWarRules.OperationLimitSeconds) return;
            try { EndOperation(war, TheaterOutcome.Stalled, TheaterWhy.TimeLimit, now, ""); }
            catch (Exception) { war.Active = null; }
        }

        private void ReadHold(FactionWar war)
        {
            Operation op = war?.Active;
            if (op == null || Territory == null) return;
            op.HasHold = Territory.TryGetHoldStrength(war.HQ.GetInstanceID(), op.Drawn ? op.X : op.OriginX, op.Drawn ? op.Z : op.OriginZ, out float hold);
            if (op.HasHold) op.HoldNow = hold;
        }

        private void DirectNaval(FactionWar war)
        {
            Operation op = war.Active;
            if (op == null || naval == null) return;
            NavalRole role = op.Kind == TheaterOpKind.Defend ? NavalRole.Screen
                : op.Kind == TheaterOpKind.Recon ? NavalRole.Patrol : NavalRole.CoastalSupport;
            naval.SetObjective(war.HQ, op.Key, new GlobalPosition(op.X, 0f, op.Z), role);
        }

        private void ClearOperationDirective(FactionWar war)
        {
            if (priority != null && war.Active != null &&
                priority.TryGetDirective(war.HQ.faction.factionName, out PriorityDirective current) &&
                current.Key == war.Active.Key) priority.ClearDirective(war.HQ);
        }

        private static bool HasHuman(FactionHQ hq) => hq != null && hq.factionPlayers != null && hq.factionPlayers.Count > 0;

        internal IReadOnlyDictionary<string, FactionWar> Wars => wars;
    }
}
