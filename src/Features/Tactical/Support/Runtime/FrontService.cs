using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal readonly struct FrontResult
    {
        public readonly FrontOutcome Outcome;
        public readonly int Detail, Charged;
        public readonly string By;
        public FrontResult(FrontOutcome outcome, int detail = 0, int charged = 0, string by = "") { Outcome = outcome; Detail = detail; Charged = charged; By = by ?? ""; }
        public bool Ok => FrontWords.Good(Outcome);
    }

    internal sealed partial class FrontService : MonoBehaviour, ISceneService, IFrontPower
    {
        private const int MaximumFactions = 8;
        private const float WorldSeconds = 5f, SnapshotSeconds = 1f;

        private sealed class FactionFront
        {
            public FactionHQ Owner;
            public FrontBook Book;
            public FrontWorld World;
            public FrontSides Own;
            public readonly bool[] CounterOn = new bool[FrontRules.FrontCount];
            public CounterPressure Pressure = CounterPressure.None;
            public FrontStateData Cache;
            public readonly CollectionOrder[] Collections = new CollectionOrder[OrbitCollection.SensorCount];
            public float CacheAt = float.NegativeInfinity;

            public float NextAiAsat;

            public readonly float[,] BlockedUntil = new float[FrontRules.FrontCount, FrontRules.Programmes.Length];

            public float NextWarning;
        }

        private const float AiAsatSpacingSeconds = 1200f;

        private const float BlockedSeconds = 600f;

        private readonly Dictionary<FactionHQ, FactionFront> factions = new Dictionary<FactionHQ, FactionFront>();
        private readonly List<FactionFront> order = new List<FactionFront>(MaximumFactions);

        private readonly List<(float X, float Z)> queuedCenters = new List<(float X, float Z)>(FrontRules.MaxQueue);
        private SupportManager manager;
        private SpaceService space;
        private CyberService cyber;
        private SofService sof;
        private OpsService ops;
        private PhasedGate worldGate;
        private float nextShare = -1f, nextWarning;

        private readonly Queue<(FactionFront Side, FrontEvent Event)> pending = new Queue<(FactionFront Side, FrontEvent Event)>();

        internal static FrontService Active { get; private set; }

        internal bool Running { get; private set; }

        public void Configure(SupportManager support, SpaceService spaceService, CyberService cyberService, SofService sofService, OpsService opsService)
        {
            manager = support; space = spaceService; cyber = cyberService; sof = sofService; ops = opsService;
            Active = this;
            manager.ConfigureFronts(this);
            manager.AttachFronts(this);
        }

        public void ResetForScene()
        {
            ClearPressure();
            pending.Clear();
            factions.Clear();
            order.Clear();
            Running = false;
            nextShare = -1f;
            runningCollection = null;
            nextCollectionTick = 0f;
            worldGate.Reset();
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
            ResetForScene();
        }

        internal bool HasProgramme(FactionHQ owner, ProgrammeId id)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionFront f)) return false;
            for (int i = 0; i < FrontRules.FrontCount; i++) if (f.Book.Side((Front)i).Has(id)) return true;
            return false;
        }

        internal float SpaceCooldownFactor(FactionHQ owner) => owner != null && factions.TryGetValue(owner, out FactionFront f) ? f.Pressure.SpaceCooldown : 1f;

        public float Power(FactionHQ hq, Front front)
        {
            if (hq == null) return 1f;
            if (GameAccess.IsServer()) return factions.TryGetValue(hq, out FactionFront f) ? FrontSuperiority.Power(f.Book.Side(front).Superiority) : 1f;
            return IsLocalFaction(hq) ? manager.FrontMirror.Power(front) : 1f;
        }

        public FrontSides Facts(FactionHQ hq) => GameAccess.IsServer() && hq != null && factions.TryGetValue(hq, out FactionFront f) ? f.Own : default;

        private static bool IsLocalFaction(FactionHQ hq) => GameManager.GetLocalPlayer<Player>(out Player local) && local != null && ReferenceEquals(local.HQ, hq);

        internal DirectorBias BiasFor(FactionHQ owner, Front front)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionFront f)) return DirectorBias.Neutral(front);
            FrontSide s = f.Book.Side(front);
            return new DirectorBias(s.Directive, s.HasFocus, s.FocusX, s.FocusZ);
        }

        internal bool FillState(Player viewer, FrontStateData into)
        {
            if (viewer == null || viewer.HQ == null || !Running || !factions.TryGetValue(viewer.HQ, out FactionFront f)) { into.Protocol = 0; return false; }
            float now = SupportManager.MissionNow();
            if (f.Cache == null || now - f.CacheAt >= SnapshotSeconds || now < f.CacheAt)
            {
                f.Cache = f.Book.Snapshot(into.Protocol, 0, now);
                f.CacheAt = now;
            }
            for (int i = 0; i < into.Fronts.Length; i++) into.Fronts[i] = f.Cache.Fronts[i];
            into.PriorityLockUntil = f.Cache.PriorityLockUntil;
            into.PriorityBy = f.Cache.PriorityBy;
            return true;
        }

        internal bool EnemyReadout(FactionHQ viewer, out int queued, out int superioritySum, out float hostBudget)
        {
            queued = superioritySum = 0; hostBudget = 0f;
            if (viewer != null && factions.TryGetValue(viewer, out FactionFront mine))
                for (int i = 0; i < FrontRules.FrontCount; i++) hostBudget += mine.Book.Side((Front)i).Budget;
            foreach (FactionFront f in order)
            {
                if (f.Owner == viewer) continue;
                for (int i = 0; i < FrontRules.FrontCount; i++)
                {
                    FrontSide side = f.Book.Side((Front)i);
                    queued += side.Queue.Count; superioritySum += side.Superiority;
                }
                return true;
            }
            return false;
        }

        private bool Enabled => manager?.Settings != null && manager.Settings.Enabled.Value;

        private void Update()
        {
            if (!Enabled)
            {
                if (factions.Count > 0 || Running) ResetForScene();
                return;
            }
            if (!GameAccess.IsServer() || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)) { Running = false; return; }
            float now = SupportManager.MissionNow();
            if (!SpaceRules.MissionTime(now)) return;
            try
            {
                TickCollections(now);
                if (pending.Count > 0) { ApplyPending(now); return; }
                if (!worldGate.Due(now, WorldSeconds, 0.1875f, 1f)) return;
                Tick(now);
                Running = true;
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextWarning) { nextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Fronts] Tick failed: " + e.Message); }
            }
        }

        private void Tick(float now)
        {
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || factions.ContainsKey(hq) || factions.Count >= MaximumFactions) continue;
                var made = new FactionFront { Owner = hq, Book = new FrontBook(manager.Settings.FrontSeed.Value) };
                factions.Add(hq, made);
                order.Add(made);
            }
            if (nextShare < 0f) nextShare = now + FrontRules.ShareIntervalSeconds;
            float scale = manager.Settings.ProgrammeCostScale.Value;
            foreach (FactionFront f in order) f.Book.CostScale = scale;

            if (now >= nextShare)
            {
                nextShare = now + FrontRules.ShareIntervalSeconds;
                float share = manager.Settings.FrontShare.Value;
                foreach (FactionFront f in order)
                {
                    if (f.Owner == null) continue;
                    float taken = f.Book.ShareTick(f.Owner.factionFunds, share, now, manager.Settings.FrontShareCap.Value);
                    if (taken > 0f) f.Owner.AddFunds(-taken);
                }
            }

            foreach (FactionFront f in order) Sample(f);
            JamFlags();
            foreach (FactionFront f in order)
            {
                if (f.Owner == null) continue;

                try
                {
                    Quartermaster(f, now);
                    foreach (FrontEvent e in f.Book.Tick(now, f.World)) pending.Enqueue((f, e));
                    Trim(f);
                }
                catch (Exception ex)
                {
                    if (Time.unscaledTime >= f.NextWarning) { f.NextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Fronts] " + f.Owner.name + " tick failed: " + ex.Message); }
                }
            }
            Superiority(now);
        }

        private static void Trim(FactionFront f)
        {
            float excess = f.Book.TrimToCap();
            if (excess > 0f && f.Owner != null) f.Owner.AddFunds(excess);
        }

        private void ApplyPending(float now)
        {
            (FactionFront f, FrontEvent e) = pending.Dequeue();
            if (f.Owner == null) return;
            try
            {
                Apply(f, e, now);
                Trim(f);
                Sample(f);
                f.CacheAt = float.NegativeInfinity;
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= f.NextWarning) { f.NextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Fronts] " + f.Owner.name + " effect failed: " + ex.Message); }
            }
        }

        private void Sample(FactionFront f)
        {
            FactionHQ hq = f.Owner;
            var w = new FrontWorld();
            var s = new FrontSides();
            s.UplinksTotal = FrontRules.PadCap;
            if (space != null && space.TryGetStateCoarse(hq, out SpaceState state))
            {
                w.BirdsUp = (byte)(~state.DownMask & ((1 << SpaceRules.BirdCount) - 1));
                for (int i = 0; i < SpaceRules.BirdCount; i++) if ((w.BirdsUp & (1 << i)) != 0) s.BirdsUp++;
                w.PadsLive = s.UplinksLive = state.LiveUplinkCount;
            }
            if (cyber != null && cyber.TryDesk(hq, out CyberDesk cd))
            {
                int trucks = cd.Anchors.LiveCount(AnchorKind.EwTruck);
                w.DataCentersLive = cd.Anchors.LiveCount(AnchorKind.DataCenter);
                w.TrucksLive = trucks + cyber.PackingTrucks(hq);
                s.AnchorsLive = w.DataCentersLive + trucks;
                int held = 0; float trace = 0f;
                foreach (CyberIntrusion x in cd.Network.Active) { held += x.HeldCount; trace = Mathf.Max(trace, x.Trace); }
                s.HeldEnemyNodes = held; s.Trace = Mathf.Clamp01(trace / CyberRules.TraceMax);
            }
            if (sof != null && sof.TryDesk(hq, out SofDesk sd))
            {
                w.CampsLive = s.CampsLive = sd.Camps.LiveCount();
                w.Teams = sd.ActiveCount; w.HasHeldBuilding = sd.Held.Count > 0; w.FobUp = sd.FobActive;
                s.HeldBuildings = sd.Held.Count;
                int afield = 0;
                foreach (SofTeam t in sd.Teams)
                    if (t.Active && (t.State == TeamState.Moving || t.State == TeamState.OnSite || t.State == TeamState.Returning || t.State == TeamState.Pinned)) afield++;
                s.TeamsAfield = afield;
            }
            f.World = w;
            f.Own = s;
        }

        private void JamFlags()
        {
            if (cyber == null) return;
            foreach (FactionFront f in order)
            {
                bool jams = false;
                foreach (FactionFront other in order)
                    if (other != f && other.Owner != null && cyber.BirdCooldownFactor(other.Owner) > 1.001f) { jams = true; break; }
                f.Own.JamsOpponent = jams;
            }
        }

        private bool EnemyBirdUp(FactionHQ owner)
        {
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null || space == null) return false;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq == owner || !space.TryGetStateCoarse(hq, out SpaceState s)) continue;
                for (int b = 0; b < SpaceRules.BirdCount; b++) if (s.HasBird((BirdKind)b)) return true;
            }
            return false;
        }

        private void Quartermaster(FactionFront f, float now)
        {
            bool humans = manager.HumanCount(f.Owner) > 0;
            for (int i = 0; i < FrontRules.FrontCount; i++)
            {
                var front = (Front)i;
                if (!f.Book.QuartermasterDue(front, now, humans)) continue;
                QueuedCounts queued = f.Book.Queued(front);
                if (FrontLadder.Next(front, f.World, queued, out ProgrammeId id, out byte kind) && now >= f.BlockedUntil[i, (int)id] &&
                    Queue(f, front, id, kind, false, 0f, 0f, false, now) == FrontOutcome.Queued) continue;
                if (humans) continue;
                bool sam = front == Front.Cyber && cyber != null && cyber.TryBestSamNode(f.Owner, out _);
                bool asat = front == Front.Space && now >= f.NextAiAsat && EnemyBirdUp(f.Owner);
                if (FrontAi.Doctrine(front, f.World, queued, sam, asat, out id) && now >= f.BlockedUntil[i, (int)id] &&
                    Queue(f, front, id, 0, false, 0f, 0f, false, now) == FrontOutcome.Queued && id == ProgrammeId.Asat)
                    f.NextAiAsat = now + AiAsatSpacingSeconds;
            }
        }

        private void Apply(FactionFront f, FrontEvent e, float now)
        {
            FactionHQ owner = f.Owner;
            bool ok = false;
            string why = null;
            FrontOutcome failure = FrontOutcome.Unavailable;
            BirdKind bird = default;
            try
            {
                switch (e.Id)
                {
                    case ProgrammeId.LaunchSatellite:
                        if (space != null && GeoSpace.TryUnpackLaunch(e.Kind, out bird, out SatelliteBus bus))
                        {
                            ok = space.TryLaunchBird(owner, bird, bus, e.HasPoint, e.X, e.Z);
                            if (!ok) failure = space.CheckLaunch(owner, bird);
                        }
                        break;
                    case ProgrammeId.UplinkSite: ok = space != null && space.TryBuildPad(owner, e.HasPoint, e.X, e.Z, out failure); break;
                    case ProgrammeId.DataCenter: ok = cyber != null && cyber.TryBuildDataCenter(owner, e.HasPoint, e.X, e.Z, out failure); break;
                    case ProgrammeId.EwTruck: ok = cyber != null && cyber.TryDeployTruck(owner, e.HasPoint, e.X, e.Z, out failure); break;
                    case ProgrammeId.Camp: ok = sof != null && sof.TryBuildCamp(owner, e.HasPoint, e.X, e.Z, out failure); break;
                    case ProgrammeId.TrainTeam:
                        SofResult r = sof != null ? sof.TrainTeam(owner) : new SofResult(SofOutcome.Unavailable);
                        ok = r.Ok; why = r.Words;
                        failure = r.Outcome == SofOutcome.TeamCap ? FrontOutcome.TeamCap : r.Outcome == SofOutcome.CampFull ? FrontOutcome.CampFull :
                            r.Outcome == SofOutcome.NoCamp || r.Outcome == SofOutcome.CampDown ? FrontOutcome.NoCamp : FrontOutcome.Unavailable;
                        break;
                    case ProgrammeId.ZeroDay: ok = ops != null && ops.RunProgramme(owner, e.Id); failure = FrontOutcome.NoSamNet; break;
                    case ProgrammeId.Fob:

                        ok = ops != null && ops.RunProgramme(owner, ProgrammeId.Fob, e.HasPoint && sof != null ? sof.HeldNear(owner, e.X, e.Z, FrontRules.FobPickMetres) : 0);
                        failure = FrontOutcome.NoHeldBuilding;
                        break;
                    case ProgrammeId.Asat:
                        failure = ops != null ? ops.RunAsatProgramme(owner, e.TargetTrack) : FrontOutcome.Unavailable;
                        ok = failure == FrontOutcome.None;
                        break;
                }
            }
            catch (Exception ex)
            {
                ok = false; why = ex.Message; failure = FrontOutcome.Unavailable;
                Plugin.Logger?.LogWarning("[Support.Fronts] " + owner.name + " " + FrontWords.Programme(e.Id) + " effect threw: " + ex.Message);
            }
            if (!ok && failure == FrontOutcome.None) failure = FrontOutcome.Unavailable;
            f.Book.Settle(e, ok ? FrontOutcome.None : failure, now);

            if (!ok && !e.HasPoint && e.Owner == 0 && (failure == FrontOutcome.NoSpot || failure == FrontOutcome.NoSite || failure == FrontOutcome.NotHeld))
                f.BlockedUntil[(int)e.Front, (int)e.Id] = now + BlockedSeconds;
            if (ok)
            {
                if (e.Id == ProgrammeId.LaunchSatellite) f.Book.NoteLog(Front.Space, FrontLogCode.Effect, (int)e.Id, (int)bird, now);
                Plugin.Logger?.LogInfo("[Support.Fronts] " + owner.name + " " + FrontRules.Name(e.Front) + " " + FrontWords.Programme(e.Id) + " complete" +
                    (e.HasPoint ? " (picked " + Mathf.RoundToInt(e.X) + ", " + Mathf.RoundToInt(e.Z) + ")." : "."));
                return;
            }
            if (string.IsNullOrEmpty(why)) why = FrontWords.Refusal(failure, e.Front);
            Plugin.Logger?.LogInfo("[Support.Fronts] " + owner.name + " " + FrontRules.Name(e.Front) + " " + FrontWords.Programme(e.Id) + " had no effect (" +
                (why.Length > 0 ? why : "nothing to do") + "); " + (int)e.Cost + " returned to the front budget.");
        }

        private void Superiority(float now)
        {
            foreach (FactionFront a in order)
            {
                for (int i = 0; i < FrontRules.FrontCount; i++)
                {
                    var front = (Front)i;
                    FrontSides enemy = default;
                    float best = float.NegativeInfinity;
                    foreach (FactionFront b in order)
                    {
                        if (b == a) continue;
                        float strength = FrontSuperiority.Strength(front, b.Own);
                        if (strength > best) { best = strength; enemy = b.Own; }
                    }
                    int s = FrontSuperiority.Compute(front, a.Own, enemy);
                    a.Book.SetSuperiority(front, s);
                    a.Book.SetTerms(front, FrontSuperiority.Terms(front, a.Own, enemy));
                    bool on = FrontSuperiority.CounterActive(s);
                    if (on != a.CounterOn[i]) { a.CounterOn[i] = on; a.Book.NoteLog(front, FrontLogCode.Counter, on ? 1 : 0, 0, now); }
                }
            }
            foreach (FactionFront x in order)
            {
                bool space = false, cyberLead = false, sofLead = false;
                foreach (FactionFront y in order)
                {
                    if (y == x) continue;
                    space |= y.CounterOn[(int)Front.Space]; cyberLead |= y.CounterOn[(int)Front.Cyber]; sofLead |= y.CounterOn[(int)Front.Sof];
                }
                x.Pressure = FrontCounters.Against(space, cyberLead, sofLead);
                if (sof != null && sof.TryDesk(x.Owner, out SofDesk sd)) sd.ExposureScale = x.Pressure.SofExposure;
                if (cyber != null && cyber.TryDesk(x.Owner, out CyberDesk cd)) cd.CounterTrace = x.Pressure.CyberTrace;
            }
        }

        private void ClearPressure()
        {
            foreach (FactionFront x in order)
            {
                if (sof != null && sof.TryDesk(x.Owner, out SofDesk sd)) sd.ExposureScale = 1f;
                if (cyber != null && cyber.TryDesk(x.Owner, out CyberDesk cd)) cd.CounterTrace = 1f;
            }
        }

        internal SupportResult Siphon(FactionHQ owner, float power, out int taken)
        {
            taken = 0;
            if (!GameAccess.IsServer() || owner == null || !Running || !factions.TryGetValue(owner, out FactionFront caster)) return SupportResult.NothingToSiphon;
            FactionFront foe = null;
            float best = float.NegativeInfinity;
            foreach (FactionFront b in order)
            {
                if (b == caster || b.Owner == null) continue;
                float strength = FrontSuperiority.Strength(Front.Cyber, b.Own);
                if (strength > best) { best = strength; foe = b; }
            }
            if (foe == null) return SupportResult.NothingToSiphon;
            var budgets = new float[FrontRules.FrontCount];
            var takes = new float[FrontRules.FrontCount];
            for (int i = 0; i < budgets.Length; i++) budgets[i] = Domain.Fronts.Siphon.Available(foe.Book.Side((Front)i));
            float total = Domain.Fronts.Siphon.Plan(Domain.Fronts.Siphon.Wanted(caster.Own.HeldEnemyNodes, power), budgets, takes);
            if (total <= 0f) return SupportResult.NothingToSiphon;
            float now = SupportManager.MissionNow();
            for (int i = 0; i < takes.Length; i++)
            {
                if (takes[i] <= 0f) continue;
                Domain.Fronts.Siphon.Drain(foe.Book.Side((Front)i), takes[i]);
                foe.Book.NoteLog((Front)i, FrontLogCode.Siphoned, (int)takes[i], 0, now);
            }
            caster.Book.Side(Front.Cyber).Budget += total;
            caster.Book.NoteLog(Front.Cyber, FrontLogCode.Siphon, (int)total, 0, now);
            caster.CacheAt = foe.CacheAt = float.NegativeInfinity;
            taken = (int)total;
            Plugin.Logger?.LogInfo("[Support.Fronts] " + owner.name + " SIPHON took " + taken + " funds from " + foe.Owner.name + ".");
            return SupportResult.Accepted;
        }

        private static bool Unpack(int packed, out Front front, out int value)
        {
            front = (Front)(packed & 3); value = packed >> 2;
            return packed >= 0 && (packed & 3) < FrontRules.FrontCount;
        }

        internal FrontResult Verb(Player player, in SpaceCommand c)
        {
            if (!GameAccess.IsServer() || player == null || player.HQ == null || !Enabled || !Running) return new FrontResult(FrontOutcome.Unavailable);
            ulong key = PlayerIdentity.Of(player);
            if (key == PlayerIdentity.None) return new FrontResult(FrontOutcome.Unavailable);
            if (!factions.TryGetValue(player.HQ, out FactionFront f)) return new FrontResult(FrontOutcome.Offline);
            float now = SupportManager.MissionNow();
            string name = manager.PlayerLabel(player.HQ, key);
            FrontResult result;
            switch (c.Kind)
            {
                case SpaceCommandKind.FrontDirective: result = SetDirective(f, c.Target, key, name, now); break;
                case SpaceCommandKind.FrontPriority: result = SetPriority(f, c.Ids, key, name, now); break;
                case SpaceCommandKind.FrontFocus: result = SetFocus(f, c.Ids, now); break;
                case SpaceCommandKind.FrontQueue: result = Queue(f, c.Ids, true, now); break;
                case SpaceCommandKind.FrontDonate: result = Donate(f, player, c.Ids); break;
                case SpaceCommandKind.RelocateBird: result = Relocate(f, c.Ids, now); break;
                case SpaceCommandKind.RephaseBird: result = ops != null ? ops.Rephase(f.Owner, c.Ids, now) : new FrontResult(FrontOutcome.Unavailable); break;
                case SpaceCommandKind.BookPass: result = BookCollection(f, c.Ids, now); break;
                case SpaceCommandKind.CancelPass: result = CancelCollection(f, c.Target); break;
                case SpaceCommandKind.TruckMove: result = MoveTruck(f, c.Ids); break;
                default: result = new FrontResult(FrontOutcome.Unavailable); break;
            }
            if (result.Ok) f.CacheAt = float.NegativeInfinity;
            return result;
        }

        private FrontResult SetDirective(FactionFront f, int target, ulong key, string name, float now)
        {
            if (!Unpack(target, out Front front, out int value)) return new FrontResult(FrontOutcome.BadFront);
            var directive = (FrontDirective)Mathf.Clamp(value, 0, 255);
            if (value > (int)FrontDirective.Hold || !FrontRules.IsValid(front, directive)) return new FrontResult(FrontOutcome.BadPosture);
            if (f.Book.SetDirective(front, directive, key, name, now, out _)) return new FrontResult(FrontOutcome.DirectiveSet);
            FrontSide s = f.Book.Side(front);
            return new FrontResult(FrontOutcome.Locked, Mathf.CeilToInt(Mathf.Max(0f, s.DirectiveLockUntil - now)), 0, s.DirectiveByName);
        }

        private FrontResult SetPriority(FactionFront f, int[] ids, ulong key, string name, float now)
        {
            if (ids == null || ids.Length != FrontRules.FrontCount) return new FrontResult(FrontOutcome.BadWeights);
            var weights = new float[FrontRules.FrontCount];
            for (int i = 0; i < weights.Length; i++) weights[i] = Mathf.Clamp(ids[i], 0, 1000);
            if (f.Book.SetPriority(weights, key, name, now, out _)) return new FrontResult(FrontOutcome.PrioritySet);
            if (weights[0] + weights[1] + weights[2] <= 0f) return new FrontResult(FrontOutcome.BadWeights);
            return new FrontResult(FrontOutcome.Locked, Mathf.CeilToInt(Mathf.Max(0f, f.Book.PriorityLockUntil - now)), 0, f.Book.PriorityByName);
        }

        private FrontResult SetFocus(FactionFront f, int[] ids, float now)
        {
            if (ids == null || ids.Length != 2 || !Unpack(ids[0], out Front front, out int clear)) return new FrontResult(FrontOutcome.BadFront);
            if (clear != 0) { f.Book.ClearFocus(front); return new FrontResult(FrontOutcome.FocusCleared); }
            if (!SofCodes.TryUnpackPoint(ids[1], out float x, out float z)) return new FrontResult(FrontOutcome.BadAmount);
            f.Book.SetFocus(front, x, z, now);
            return new FrontResult(FrontOutcome.FocusSet);
        }

        private FrontResult Relocate(FactionFront f, int[] ids, float now)
        {
            if (ids == null || ids.Length != 2 || ids[0] < 0 || ids[0] >= SpaceRules.BirdCount || !GeoSpace.TryUnpack(ids[1], out float u, out float v)) return new FrontResult(FrontOutcome.BadAmount);
            if (space == null) return new FrontResult(FrontOutcome.Unavailable);
            var before = space.TryGetStateCoarse(f.Owner, out SpaceState state) ? state.Geo((BirdKind)ids[0]) : default;
            switch (space.TryRelocate(f.Owner, ids[0], u, v, now, out GeoBird after, holdStation: true))
            {
                case GeoSpace.Refusal.None: return new FrontResult(FrontOutcome.Relocated, Mathf.CeilToInt(after.Duration), Mathf.RoundToInt(before.Fuel - after.Fuel));
                case GeoSpace.Refusal.Moving: return new FrontResult(FrontOutcome.Burning);
                case GeoSpace.Refusal.NoMove: return new FrontResult(FrontOutcome.NoMove);
                case GeoSpace.Refusal.NoFuel: return new FrontResult(FrontOutcome.NoFuel, Mathf.CeilToInt(GeoSpace.BurnFuelCost(before, u, v)));
                default: return new FrontResult(FrontOutcome.BirdLost);
            }
        }

        private FrontResult Queue(FactionFront f, int[] ids, bool human, float now)
        {
            if (ids == null || ids.Length < 2 || ids.Length > 3 || !Unpack(ids[0], out Front front, out int packed)) return new FrontResult(FrontOutcome.BadFront);
            var id = (ProgrammeId)(packed & 15);
            if (!FrontRules.BelongsTo(front, id)) return new FrontResult(FrontOutcome.NotAProgramme);
            if ((ids.Length == 3 && (id != ProgrammeId.Asat || ids[2] <= 0)) || (id == ProgrammeId.Asat && ids[1] != 0)) return new FrontResult(FrontOutcome.BadAmount);
            int loadout = packed >> 4;
            if (id == ProgrammeId.LaunchSatellite && (loadout > byte.MaxValue || !GeoSpace.TryUnpackLaunch((byte)loadout, out _, out _)))
                return new FrontResult(FrontOutcome.KindUp);
            float px = 0f, pz = 0f;
            bool hasPoint = ids[1] != 0;
            if (hasPoint && !SofCodes.TryUnpackPoint(ids[1], out px, out pz)) return new FrontResult(FrontOutcome.NoSpot);
            return new FrontResult(Queue(f, front, id, (byte)loadout, hasPoint, px, pz, human, now, ids.Length == 3 ? ids[2] : 0));
        }

        private FrontOutcome Queue(FactionFront f, Front front, ProgrammeId id, byte kind, bool hasPoint, float x, float z, bool human, float now, int requestedTrack = 0)
        {
            if (human)
            {
                if (front == Front.Space && space != null) space.TryGetState(f.Owner, out _);
                Sample(f);
            }

            FrontWorld world = f.World;
            if (front == Front.Space)
                foreach (var item in pending)
                {
                    if (item.Side != f) continue;
                    if (item.Event.Id == ProgrammeId.LaunchSatellite && GeoSpace.TryUnpackLaunch(item.Event.Kind, out BirdKind bird, out _)) world.BirdsUp |= (byte)(1 << (int)bird);
                    else if (item.Event.Id == ProgrammeId.UplinkSite) world.PadsLive++;
                }
            if (id != ProgrammeId.LaunchSatellite) kind = 0;

            if (human && hasPoint && id != ProgrammeId.LaunchSatellite && Placement(f.Owner, f.Book.Side(front), id, true, x, z) == FrontOutcome.None && f.Book.AdoptPick(front, id, x, z, now))
                return FrontOutcome.Queued;
            FrontOutcome r = f.Book.RefusalCode(front, id, kind, world);
            int targetTrack = 0;
            if (r == FrontOutcome.None && id == ProgrammeId.Asat && (ops == null || !ops.TryResolveAsatQueueTrack(f.Owner, requestedTrack, out targetTrack)))
                r = FrontOutcome.NoEnemyTrack;
            if (r == FrontOutcome.None) r = Placement(f.Owner, f.Book.Side(front), id, hasPoint, x, z);
            if (r == FrontOutcome.None) r = f.Book.Enqueue(front, id, kind, hasPoint, x, z, 0, human, world, now, targetTrack);
            if (!human && (r == FrontOutcome.NoSpot || r == FrontOutcome.NoSite || r == FrontOutcome.NotHeld)) f.BlockedUntil[(int)front, (int)id] = now + BlockedSeconds;
            if (hasPoint && r != FrontOutcome.None)
                Plugin.Logger?.LogInfo("[Support.Fronts] " + f.Owner.name + " " + FrontWords.Programme(id) + " at " + Mathf.RoundToInt(x) + ", " + Mathf.RoundToInt(z) + " refused: " + r + ".");
            return r == FrontOutcome.None ? FrontOutcome.Queued : r;
        }

        private FrontOutcome Placement(FactionHQ owner, FrontSide side, ProgrammeId id, bool hasPoint, float x, float z)
        {
            switch (id)
            {
                case ProgrammeId.UplinkSite: return space != null ? space.CheckPad(owner, hasPoint, x, z) : FrontOutcome.Unavailable;
                case ProgrammeId.DataCenter: return cyber != null ? cyber.CheckDataCenter(owner, hasPoint, x, z) : FrontOutcome.Unavailable;
                case ProgrammeId.EwTruck:
                    if (cyber == null) return FrontOutcome.Unavailable;

                    queuedCenters.Clear();
                    foreach (FrontProgrammeEntry e in side.Queue) if (e.Id == ProgrammeId.DataCenter && (e.HasPoint || !hasPoint)) queuedCenters.Add((e.X, e.Z));
                    return cyber.CheckTruck(owner, hasPoint, x, z, queuedCenters);
                case ProgrammeId.Camp: return sof != null ? sof.CheckCamp(owner, hasPoint, x, z) : FrontOutcome.Unavailable;
                case ProgrammeId.Fob: return sof != null ? sof.CheckFob(owner, hasPoint, x, z) : FrontOutcome.Unavailable;
                case ProgrammeId.ZeroDay: return cyber != null && cyber.TryBestSamNode(owner, out _) ? FrontOutcome.None : FrontOutcome.NoSamNet;
                default: return FrontOutcome.None;
            }
        }

        private FrontResult MoveTruck(FactionFront f, int[] ids)
        {
            if (ids == null || ids.Length != 2) return new FrontResult(FrontOutcome.BadAmount);
            if (!SofCodes.TryUnpackPoint(ids[1], out float x, out float z)) return new FrontResult(FrontOutcome.NoSpot);
            return new FrontResult(cyber != null ? cyber.MoveTruck(f.Owner, ids[0], x, z) : FrontOutcome.Unavailable);
        }

        private FrontResult Donate(FactionFront f, Player player, int[] ids)
        {
            if (ids == null || ids.Length != 2 || !Unpack(ids[0], out Front front, out int row) || row > ushort.MaxValue) return new FrontResult(FrontOutcome.BadFront);
            if (player.HQ.preventDonation && GameManager.gameState == GameState.Multiplayer) return new FrontResult(FrontOutcome.NoDonations);
            FrontProgrammeEntry entry = null;
            foreach (FrontProgrammeEntry e in f.Book.Side(front).Queue) if (e.Row == row) { entry = e; break; }
            if (entry == null) return new FrontResult(FrontOutcome.NotQueued);
            int wanted = Mathf.Min(Mathf.Max(0, ids[1]), Mathf.CeilToInt(entry.Remaining / FrontRules.DonateRate));
            if (wanted <= 0) return new FrontResult(FrontOutcome.BadAmount);
            bool free = manager.BypassRequirements;
            int give = free ? wanted : Mathf.Min(wanted, Mathf.FloorToInt(Mathf.Max(0f, player.Allocation)));
            if (give <= 0) return new FrontResult(FrontOutcome.LowAllocation, 1);
            if (!free && !manager.TrySpendAllocation(player, give)) return new FrontResult(FrontOutcome.LowAllocation, give);
            DonateResult r = f.Book.Donate(front, (ushort)row, give * FrontRules.DonateRate);
            if (r.Status != DonateStatus.Ok) { if (!free) manager.RefundAllocation(player, give); return new FrontResult(FrontOutcome.NotQueued); }
            int used = Mathf.Min(give, Mathf.CeilToInt(r.Accepted / FrontRules.DonateRate));
            if (!free && used < give) manager.RefundAllocation(player, give - used);
            return new FrontResult(FrontOutcome.Donated, 0, used);
        }
    }
}
