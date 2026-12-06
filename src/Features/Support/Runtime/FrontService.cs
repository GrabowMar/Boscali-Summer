using System.Collections.Generic;
using System;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Support.Runtime;

internal readonly struct FrontResult
{
    public readonly FrontOutcome Outcome;
    public readonly int Detail, Charged;
    public readonly string By;
    public FrontResult(FrontOutcome outcome, int detail = 0, int charged = 0, string by = "") { Outcome = outcome; Detail = detail; Charged = charged; By = by ?? ""; }
    public bool Ok => FrontWords.Good(Outcome);
}

internal sealed partial class FrontService : MonoBehaviour, ISceneService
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
        public readonly CollectionOrder[] Collections = new CollectionOrder[SpaceProgression.SlotCount];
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

    private bool Enabled => manager != null && manager.Settings != null && manager.Settings.Enabled.Value;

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
                float taken = f.Book.ShareTick(f.Owner.factionFunds, share, manager.Settings.FrontShareCap.Value);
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
        w.FleetLaunches = true;
        if (space != null && space.TryGetStateCoarse(hq, out SpaceState state))
        {
            w.BirdsUp = (byte)(~state.DownMask & ((1 << SpaceRules.BirdCount) - 1));
            for (int i = 0; i < SpaceRules.BirdCount; i++) if ((w.BirdsUp & (1 << i)) != 0) s.BirdsUp++;
        }
        if (space != null && space.TryGetFleet(hq, out SpaceFleet fleet))
        {
            w.PadsLive = s.UplinksLive = fleet.LivePads;
            s.UplinksTotal = fleet.PadCap;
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
            ProgrammeId id = ProgrammeId.Readiness;
            byte kind = 0;
            bool next = front == Front.Space
                ? space != null && space.TryGetFleet(f.Owner, out SpaceFleet fleet) && FrontLadder.NextSpace(fleet, f.Book.Side(front).Budget, humans, out id, out kind, now < f.BlockedUntil[i, (int)ProgrammeId.UplinkSite])
                : FrontLadder.Next(front, f.World, queued, out id, out kind);
            if (next && now >= f.BlockedUntil[i, (int)id] &&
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
                    if (space != null && GeoSpace.TryUnpackLaunch(e.Kind, out bird, out _))
                    {
                        failure = space.BeginLaunch(owner, e.Slot, e.HasPoint, e.X, e.Z, e.Cost);
                        ok = failure == FrontOutcome.None;
                    }
                    break;
                case ProgrammeId.UplinkSite:
                    ok = space != null && (e.Upgrade
                        ? space.TryUpgradePad(owner, e.Slot, out failure)
                        : space.TryBuildPad(owner, e.Slot, e.HasPoint, e.X, e.Z, out failure));
                    break;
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
                    failure = ops != null ? ops.RunAsatProgramme(owner, e.TargetTrack, e.Kind) : FrontOutcome.Unavailable;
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
        // Release after the catch too, so a throwing BeginLaunch/TryBuildPad does not leak the reserved slot or pad (both no-op once state moved on).
        if (!ok && space != null && e.Id == ProgrammeId.LaunchSatellite) space.ReleaseLaunch(owner, e.Slot);
        if (!ok && space != null && e.Id == ProgrammeId.UplinkSite) space.ReleasePad(owner, e.Slot, e.Upgrade);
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
            case SpaceCommandKind.Deorbit: result = Deorbit(f, c.Target, name); break;
            case SpaceCommandKind.SetAutoEvade: result = SetAutoEvade(f, c.Ids); break;
            case SpaceCommandKind.Rehome: result = Rehome(f, c.Ids, name); break;
            case SpaceCommandKind.SetAutoRebuild: result = SetAutoRebuild(f, c.Ids); break;
            case SpaceCommandKind.AirIntercept: result = AirIntercept(f, player, c.Target, now); break;
            default: result = new FrontResult(FrontOutcome.Unavailable); break;
        }
        if (result.Ok) f.CacheAt = float.NegativeInfinity;
        return result;
    }

    private FrontResult AirIntercept(FactionFront f, Player player, int track, float now)
    {
        Aircraft craft = player.Aircraft;
        if (craft == null || craft.disabled || craft.NetworkHQ != f.Owner ||
            !AircraftCapabilityState.IsOrbitalBoosterFitted(craft))
            return new FrontResult(FrontOutcome.AirLaunchUnavailable);
        GlobalPosition position = craft.GlobalPosition();
        if (!(position.y >= AsatRules.AirLaunchFloorMetres)) return new FrontResult(FrontOutcome.AirLaunchUnavailable);
        if (track <= 0 || ops == null) return new FrontResult(FrontOutcome.NoEnemyTrack);
        Sample(f);
        FrontOutcome refusal = f.Book.RefusalCode(Front.Space, ProgrammeId.Asat, 0, f.World);
        if (refusal != FrontOutcome.None) return new FrontResult(refusal);
        FrontSide side = f.Book.Side(Front.Space);
        foreach (FrontProgrammeEntry row in side.Queue)
            if (row.Id == ProgrammeId.Asat) return new FrontResult(FrontOutcome.AlreadyQueued);
        float cost = FrontRules.Cost(ProgrammeId.Asat, f.Book.CostScale);
        if (side.Budget < cost) return new FrontResult(FrontOutcome.SpaceFundsLow);
        FrontOutcome outcome = ops.LaunchFromAircraft(f.Owner, track, position, now);
        if (outcome != FrontOutcome.Ok) return new FrontResult(outcome);
        side.Budget -= cost;
        return new FrontResult(FrontOutcome.Ok);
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

    private static bool IsSlot(int slot) => slot >= 0 && slot < SpaceProgression.SlotCount;

    private static bool IsPad(int pad) => pad >= 0 && pad < SpaceProgression.MaxPads;

    // SpaceService returns None for success; a reply needs a good outcome.
    private static FrontResult Done(FrontOutcome o, int detail = 0) => new FrontResult(o == FrontOutcome.None ? FrontOutcome.Ok : o, detail);

    private FrontResult Relocate(FactionFront f, int[] ids, float now)
    {
        if (ids == null || ids.Length != 2 || !IsSlot(ids[0]) || !GeoSpace.TryUnpack(ids[1], out float u, out float v)) return new FrontResult(FrontOutcome.BadAmount);
        if (space == null || !space.TryGetStateCoarse(f.Owner, out SpaceState state)) return new FrontResult(FrontOutcome.Unavailable);
        GeoBird before = state.SlotGeo(ids[0]);
        switch (space.TryRelocate(f.Owner, ids[0], u, v, now, out GeoBird after, holdStation: true))
        {
            case GeoSpace.Refusal.None: return new FrontResult(FrontOutcome.Relocated, Mathf.CeilToInt(after.Duration), Mathf.RoundToInt(before.Fuel - after.Fuel));
            case GeoSpace.Refusal.Moving: return new FrontResult(FrontOutcome.Burning);
            case GeoSpace.Refusal.NoMove: return new FrontResult(FrontOutcome.NoMove);
            case GeoSpace.Refusal.NoFuel: return new FrontResult(FrontOutcome.NoFuel, Mathf.CeilToInt(GeoSpace.BurnFuelCost(before, u, v)));
            case GeoSpace.Refusal.Dark: return new FrontResult(FrontOutcome.SatDark);
            case GeoSpace.Refusal.Handover: return new FrontResult(FrontOutcome.Unavailable);
            default: return new FrontResult(FrontOutcome.BirdLost);
        }
    }

    // Open point (design §7): any teammate may DEORBIT or RE-HOME; the name is logged.
    private FrontResult Deorbit(FactionFront f, int slot, string by)
    {
        if (!IsSlot(slot)) return new FrontResult(FrontOutcome.BadAmount);
        if (space == null) return new FrontResult(FrontOutcome.Unavailable);
        FrontOutcome o = space.Deorbit(f.Owner, slot, ops != null && ops.AsatThreatens(f.Owner, slot));
        if (o == FrontOutcome.None)
        {
            f.Collections[slot] = null;
            Plugin.Logger?.LogInfo("[Support.Fronts] " + f.Owner.name + " " + by + " ordered DEORBIT of slot " + slot + ".");
        }
        return Done(o);
    }

    private FrontResult SetAutoEvade(FactionFront f, int[] ids)
    {
        if (ids == null || ids.Length != 2 || !IsSlot(ids[0]) || (uint)ids[1] > 1) return new FrontResult(FrontOutcome.BadAmount);
        return Done(space != null ? space.SetAutoEvade(f.Owner, ids[0], ids[1] != 0) : FrontOutcome.Unavailable);
    }

    private FrontResult Rehome(FactionFront f, int[] ids, string by)
    {
        if (ids == null || ids.Length != 2 || !IsSlot(ids[0]) || !IsPad(ids[1])) return new FrontResult(FrontOutcome.BadAmount);
        if (space == null) return new FrontResult(FrontOutcome.Unavailable);
        int from = ids[0];
        FrontOutcome o = space.Rehome(f.Owner, from, ids[1], out int to);
        if (o != FrontOutcome.None) return new FrontResult(o);
        if (to != from && IsSlot(to))
        {
            f.Book.Reslot(Front.Space, ProgrammeId.LaunchSatellite, from, to);
            f.Collections[to] = f.Collections[from];
            f.Collections[from] = null;
            Plugin.Logger?.LogInfo("[Support.Fronts] " + f.Owner.name + " " + by + " ordered RE-HOME of slot " + from + " to " + SpaceProgression.PadName(ids[1]) + " (slot " + to + ").");
        }
        return new FrontResult(FrontOutcome.Ok, to);
    }

    private FrontResult SetAutoRebuild(FactionFront f, int[] ids)
    {
        if (ids == null || ids.Length != 2 || !IsPad(ids[0]) || (uint)ids[1] > 1) return new FrontResult(FrontOutcome.BadAmount);
        return Done(space != null ? space.SetAutoRebuild(f.Owner, ids[0], ids[1] != 0) : FrontOutcome.Unavailable);
    }

    /// <summary>SpaceService refunds (scrub, cancelled rows) land in the SPACE budget; overflow above the cap goes back to the faction.</summary>
    internal void RefundSpace(FactionHQ owner, float amount, string why)
    {
        if (owner == null || !float.IsFinite(amount) || amount <= 0f || !factions.TryGetValue(owner, out FactionFront f)) return;
        f.Book.Side(Front.Space).Budget += amount;
        Trim(f);
        f.CacheAt = float.NegativeInfinity;
        Plugin.Logger?.LogInfo("[Support.Fronts] " + owner.name + " SPACE refund " + Mathf.RoundToInt(amount) + " (" + (why ?? "") + ").");
    }

    /// <summary>The fleet dropped queued slots (300 s on a DOWN pad): their launch rows go and the funded part comes back.</summary>
    internal void OnSlotsCancelled(FactionHQ owner, int slotMask)
    {
        if (owner == null || slotMask == 0 || !factions.TryGetValue(owner, out FactionFront f)) return;
        for (int slot = 0; slot < SpaceProgression.SlotCount; slot++)
            if ((slotMask & (1 << slot)) != 0) f.Book.CancelSlot(Front.Space, ProgrammeId.LaunchSatellite, slot, FrontOutcome.NoPad, out _);
        Trim(f);
        f.CacheAt = float.NegativeInfinity;
    }

    /// <summary>AUTO-REBUILD: a priority row once the SPACE budget covers the rebuild; None (retry next tick) until then.</summary>
    internal FrontOutcome QueueRebuild(FactionHQ owner, int pad, float now)
    {
        if (owner == null || space == null || !IsPad(pad) || !factions.TryGetValue(owner, out FactionFront f)) return FrontOutcome.Unavailable;
        if (f.Book.HasSlotRow(Front.Space, ProgrammeId.UplinkSite, pad)) return FrontOutcome.None;
        FrontOutcome r = space.CheckPad(owner, pad + 1, false, 0f, 0f, out int at, out bool rebuild);
        if (r != FrontOutcome.None) return r;
        if (!rebuild) return FrontOutcome.NoPad;
        float price = SpaceProgression.RebuildPrice(at, f.Book.CostScale);
        if (f.Book.Side(Front.Space).Budget < price) return FrontOutcome.None;
        r = space.ReservePad(owner, at, true);
        if (r != FrontOutcome.None) return r;
        r = f.Book.Enqueue(Front.Space, ProgrammeId.UplinkSite, (byte)(at + 1), false, 0f, 0f, 0, false, f.World, now, 0, at, price, SpaceProgression.RebuildSeconds, true);
        if (r != FrontOutcome.None) space.ReleasePad(owner, at);
        else f.CacheAt = float.NegativeInfinity;
        return r;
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
        if ((id == ProgrammeId.UplinkSite || id == ProgrammeId.Asat) && loadout > SpaceProgression.MaxPads) return new FrontResult(FrontOutcome.BadAmount);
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
        if (id != ProgrammeId.LaunchSatellite && id != ProgrammeId.UplinkSite && id != ProgrammeId.Asat) kind = 0;

        if (human && hasPoint && id != ProgrammeId.LaunchSatellite && id != ProgrammeId.UplinkSite &&
            Placement(f.Owner, f.Book.Side(front), id, true, x, z) == FrontOutcome.None && f.Book.AdoptPick(front, id, x, z, now))
            return FrontOutcome.Queued;
        FrontOutcome r;
        int targetTrack = 0, slot = -1;
        float cost = float.NaN, build = float.NaN;
        bool rebuild = false, upgrade = false;
        switch (id)
        {
            // The fleet decides launches and pads at queue time (design check order), then reserves the slot or pad for the row.
            case ProgrammeId.LaunchSatellite:
                r = space != null ? space.CheckLaunch(f.Owner, kind) : FrontOutcome.Unavailable;
                if (r == FrontOutcome.None) r = f.Book.RefusalCode(front, id, kind, world);
                if (r == FrontOutcome.None) r = space.ReserveLaunch(f.Owner, kind, out slot);
                if (r == FrontOutcome.None && GeoSpace.TryUnpackLaunch(kind, out BirdKind bird, out SatelliteBus bus))
                {
                    cost = SpaceProgression.Cost(bird, bus, f.Book.CostScale);
                    build = SpaceProgression.BuildSeconds(bird, bus);
                }
                break;
            case ProgrammeId.UplinkSite:
                // A rebuild or upgrade is a priority row or in-place action.
                r = space != null ? space.CheckPad(f.Owner, kind, hasPoint, x, z, out slot, out rebuild, out upgrade) : FrontOutcome.Unavailable;
                if (r == FrontOutcome.None && !rebuild && !upgrade) r = f.Book.RefusalCode(front, id, kind, world);
                SpaceFleet fleet = null;
                if (r == FrontOutcome.None && !space.TryGetFleet(f.Owner, out fleet)) r = FrontOutcome.Unavailable;
                if (r == FrontOutcome.None)
                {
                    if (upgrade)
                    {
                        int nextTier = Math.Min(SpaceProgression.MaxPadTier, Math.Max(1, fleet.PadTier(slot)) + 1);
                        cost = SpaceProgression.PadUpgradePrice(nextTier, f.Book.CostScale);
                        build = SpaceProgression.PadUpgradeSeconds(nextTier);
                    }
                    else
                    {
                        cost = rebuild ? SpaceProgression.RebuildPrice(slot, f.Book.CostScale) : fleet.PadPrice(slot, f.Book.CostScale);
                        build = rebuild ? SpaceProgression.RebuildSeconds : SpaceProgression.PadSeconds(slot);
                    }
                    r = space.ReservePad(f.Owner, slot, rebuild, upgrade);
                }
                break;
            default:
                r = f.Book.RefusalCode(front, id, kind, world);
                if (r == FrontOutcome.None && id == ProgrammeId.Asat) r = ops != null ? ops.CheckAsatQueue(f.Owner, requestedTrack, out targetTrack, kind) : FrontOutcome.Unavailable;
                if (r == FrontOutcome.None) r = Placement(f.Owner, f.Book.Side(front), id, hasPoint, x, z);
                break;
        }
        bool reserved = r == FrontOutcome.None && (id == ProgrammeId.LaunchSatellite || id == ProgrammeId.UplinkSite);
        if (r == FrontOutcome.None) r = f.Book.Enqueue(front, id, kind, hasPoint, x, z, 0, human, world, now, targetTrack, slot, cost, build, rebuild, upgrade);
        if (reserved && r != FrontOutcome.None)
        {
            if (id == ProgrammeId.LaunchSatellite) space.ReleaseLaunch(f.Owner, slot);
            else space.ReleasePad(f.Owner, slot, upgrade);
        }
        if (!human && (r == FrontOutcome.NoSpot || r == FrontOutcome.NoSite || r == FrontOutcome.NotHeld)) f.BlockedUntil[(int)front, (int)id] = now + BlockedSeconds;
        if (hasPoint && r != FrontOutcome.None)
            Plugin.Logger?.LogInfo("[Support.Fronts] " + f.Owner.name + " " + FrontWords.Programme(id) + " at " + Mathf.RoundToInt(x) + ", " + Mathf.RoundToInt(z) + " refused: " + r + ".");
        return r == FrontOutcome.None ? FrontOutcome.Queued : r;
    }

    private FrontOutcome Placement(FactionHQ owner, FrontSide side, ProgrammeId id, bool hasPoint, float x, float z)
    {
        switch (id)
        {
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

internal sealed partial class FrontService
{
    private const float CollectionTickSeconds = 0.25f;
    private const double CollectionSliceMilliseconds = 1.5;

    private sealed class CollectionOrder
    {
        public FactionHQ Owner;
        public OrbitCollection View;
        public BirdKind Kind;
        public int Satellite, Revision;
        public float LossAt;
        public SpaceObservations.OpenWalk Walk;
    }

    private CollectionOrder runningCollection;
    private float nextCollectionTick;

    /// <summary>NEXT PASS bookings, one per slot, into the wire rows' Pass field.</summary>
    internal void FillPasses(FactionHQ owner, OpsSlotRow[] into)
    {
        if (owner == null || !factions.TryGetValue(owner, out FactionFront f)) return;
        for (int i = 0; i < into.Length && i < f.Collections.Length; i++) into[i].Pass = f.Collections[i]?.View ?? default;
    }

    internal bool CollectionImminent(FactionHQ owner, int slot, float now)
    {
        if ((uint)slot >= SpaceProgression.SlotCount || owner == null || !factions.TryGetValue(owner, out FactionFront f)) return false;
        CollectionOrder order = f.Collections[slot];
        return order != null && order.View.Status == OrbitCollection.Queued &&
            order.View.At <= now + SpaceProgression.Payload(order.Kind).Recharge * 1.5f;
    }

    private FrontResult BookCollection(FactionFront f, int[] ids, float now)
    {
        if (ids == null || ids.Length != 2 || (uint)ids[0] >= SpaceProgression.SlotCount ||
            !GeoSpace.TryUnpack(ids[1], out float u, out float v)) return new FrontResult(FrontOutcome.BadAmount);

        int slot = ids[0];
        if (f.Collections[slot]?.Walk != null || space == null || !space.TryGetStateCoarse(f.Owner, out SpaceState state))
            return new FrontResult(FrontOutcome.Unavailable);
        int instance = state.SlotInstance(slot);
        if (instance == 0) return new FrontResult(FrontOutcome.BirdLost);
        FleetSat sat = state.Fleet.Sat(slot);
        if (!SpaceProgression.Sensor(sat.Kind) || !manager.ActionEnabled(CollectionAction(sat.Kind))) return new FrontResult(FrontOutcome.Unavailable);
        if (!state.Linked(slot, now)) return new FrontResult(FrontOutcome.SatDark);
        var booking = new CollectionOrder { Owner = f.Owner, Kind = sat.Kind, Satellite = instance, View = new OrbitCollection { U = u, V = v, Status = OrbitCollection.Queued } };
        float soonest = Math.Max(now, Math.Max(sat.RechargeEnd, sat.BusyUntil));
        if (!Forecast(booking, state.SlotGeo(slot), soonest)) return new FrontResult(FrontOutcome.NoPass);
        f.Collections[slot] = booking;
        return new FrontResult(FrontOutcome.PassBooked, Mathf.CeilToInt(booking.View.At - now));
    }

    private static FrontResult CancelCollection(FactionFront f, int slot)
    {
        if ((uint)slot >= SpaceProgression.SlotCount) return new FrontResult(FrontOutcome.BadAmount);
        CollectionOrder booking = f.Collections[slot];
        if (booking == null || booking.Walk != null || booking.View.Status != OrbitCollection.Queued)
            return new FrontResult(FrontOutcome.NoPass);
        f.Collections[slot] = null;
        return new FrontResult(FrontOutcome.PassCancelled);
    }

    private static bool Forecast(CollectionOrder booking, in GeoBird bird, float soonest)
    {
        if (!bird.NextPass(soonest, booking.View.U, booking.View.V, GeoSpace.Footprint(booking.Kind, bird.Bus), out OrbitPass pass)) return false;
        booking.View.At = Math.Max(soonest, pass.PeakAt);
        booking.LossAt = pass.EndAt;
        booking.Revision = bird.OrbitRevision;
        return true;
    }

    private void TickCollections(float now)
    {
        if (runningCollection != null)
        {
            CollectionOrder booking = runningCollection;
            try
            {
                if (booking.Walk.Step(CollectionSliceMilliseconds)) return;
                RodGuard.Tell(booking.Owner, "ORBIT WATCH · COLLECTION COMPLETE · " + booking.Walk.Admitted + " CONTACTS RETURNED · REVIEW OPERATE");
                CompleteCollection(booking, OrbitCollection.Collected, now);
            }
            catch (Exception e)
            {
                CompleteCollection(booking, OrbitCollection.Missed, now);
                PatchGuard.Report("Support orbital collection", e);
            }
            finally
            {
                if (booking.Walk == null) runningCollection = null;
            }
        }

        if (space == null || now < nextCollectionTick) return;
        nextCollectionTick = now + CollectionTickSeconds;
        foreach (FactionFront f in order)
        for (int i = 0; i < f.Collections.Length; i++)
        {
            CollectionOrder booking = f.Collections[i];
            if (booking == null) continue;
            if (booking.View.Status != OrbitCollection.Queued)
            {
                if (now - booking.View.At >= OrbitCollection.RetainSeconds) f.Collections[i] = null;
                continue;
            }
            if (TryStartCollection(f, booking, i, now)) return;
        }
    }

    private bool TryStartCollection(FactionFront f, CollectionOrder booking, int index, float now)
    {
        FactionHQ owner = f.Owner;
        BirdTask task = CollectionTask(booking.Kind);
        SupportActionId action = CollectionAction(booking.Kind);
        int slot = space.TryGetStateCoarse(owner, out SpaceState state) ? state.SlotOfInstance(booking.Satellite) : -1;
        if (!manager.ActionEnabled(action) || slot < 0)
        {
            CompleteCollection(booking, OrbitCollection.Missed, now);
            return false;
        }
        // A re-homed satellite keeps its booking: follow it to its new slot when that slot is free.
        if (slot != index && f.Collections[slot] == null) { f.Collections[slot] = booking; f.Collections[index] = null; }

        GeoBird bird = state.SlotGeo(slot);
        if ((booking.Revision != bird.OrbitRevision && !Forecast(booking, bird, now)) || now > booking.LossAt)
        {
            CompleteCollection(booking, OrbitCollection.Missed, now);
            return false;
        }
        if (now < booking.View.At || !state.Linked(slot, now) ||
            !bird.Covers(now, booking.View.U, booking.View.V, GeoSpace.Footprint(booking.Kind, bird.Bus)) ||
            // shortcut: any ready covering satellite of the kind takes the pass, not only the booked one; pin the slot if recharge spread matters.
            !state.TryReserve(task, now, booking.View.U, booking.View.V, out SpaceTaskReservation receipt)) return false;

        var transaction = new SpaceActionTransaction(space, owner, state, receipt, manager.TaskSecondsOf(action));
        Vector2 span = TheaterFrame.Resolve();
        var point = new GlobalPosition((booking.View.U - 0.5f) * span.x, 0f, (0.5f - booking.View.V) * span.y);
        bool radar = booking.Kind == BirdKind.Radar;
        float radius = radar ? manager.Settings.SarSceneRadius.Value : manager.Settings.OpticalSceneRadius.Value;
        try { booking.Walk = space.BeginScan(owner, point, radius, radar, transaction.Commit, booked: true); }
        finally { transaction.Cancel(); }
        if (booking.Walk == null)
        {
            CompleteCollection(booking, OrbitCollection.Missed, now);
            return false;
        }
        runningCollection = booking;
        return true;
    }

    private static void CompleteCollection(CollectionOrder booking, byte status, float now)
    {
        booking.View.Status = status;
        booking.View.At = now;
        booking.Walk = null;
    }

    private static BirdTask CollectionTask(BirdKind kind) => kind == BirdKind.Radar ? BirdTask.Scan : BirdTask.Camera;
    private static SupportActionId CollectionAction(BirdKind kind) => kind == BirdKind.Radar ? SupportActionId.Recon : SupportActionId.SatCamera;
}
