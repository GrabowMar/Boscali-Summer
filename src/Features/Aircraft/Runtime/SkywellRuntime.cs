using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed partial class SkywellService : MonoBehaviour, ISceneService, AircraftCapabilityState.Skywell.IWingService
{
    public const float FuelStockKg = 8000f;

    // What a full kit hands out: the CB-43 is a tanker by build, everyone else has only the pallet's own tank.
    public static float StockKg(Aircraft tanker) => Cb43Template.Is(tanker) ? Cb43Domain.TankerStockKg : FuelStockKg;

    public const float AiEngageRange = 1500f;
    private const float TickInterval = 0.1f;
    private const float ScanInterval = 2f;
    private const float AiMinAltitude = 150f;
    private const float ReceiverCooldown = 30f;
    private const float CappedCooldown = 5f;
    private const float AbortCooldown = 5f;
    internal const float HotBreakCooldown = 8f;
    private const float EngageTimeout = 75f;
    private const float StrikeCooldown = 30f;
    private const float MaxStrikeCooldown = 120f;
    private const float LostFlagSeconds = 3f;
    private const float RefusedFlagSeconds = 3f;
    private const float RestockRadius = 3000f;
    private const float FuelPublishInterval = 0.5f;

    private sealed class Kit
    {
        public Aircraft Tanker;
        public TenderState State;
        public float StateStart, StateEnd;
        public Aircraft Receiver;
        public Aircraft ReservedFor;
        public float RendezvousUntil;
        public Aircraft Caller;
        public float CallEnd;
        public float FuelKg = FuelStockKg;
        public int Rounds = SkywellMagazine.Rounds;
        public float LastToggle = -10f;
        public bool StowRequested, OverSpeed, Reeling;
        public ZoneExit Exit;
        public readonly Dictionary<Aircraft, ZoneHold> InZone = new Dictionary<Aircraft, ZoneHold>();
        public Vector3 TenderAt = SkywellZone.Tow;
        public float TenderSince = -100f;
        public int NextLane;
        public uint ReleasedId;
        public byte ReleaseKind;
        public float ReleasedUntil;
        public PitJob Preview;

        public readonly List<PitJob> Jobs = new List<PitJob>();
        public int JobIndex;
        public float JobStart, JobEnd, TransferStart, HotUntil, LostUntil, RefusedUntil, NextHotCheck;
        public bool Replan, JobCommitted;
        public ushort Flags;
        public ushort PitTenths;
        // Fuel due and delivered in the current job; delivered in this stop, planned for it, and last sent to clients.
        public float JobFuel, JobGiven, FuelGiven, FuelWant, FuelShown, FuelPublishAt;
    }

    private struct BreakOrder
    {
        public Aircraft Tanker;
        public Vector3 Offset;
        public float Until;
    }

    private static SkywellService instance;
    private readonly Dictionary<Aircraft, Kit> kits = new Dictionary<Aircraft, Kit>();
    private readonly Dictionary<Aircraft, float> cooldown = new Dictionary<Aircraft, float>();
    private readonly Dictionary<Aircraft, float> lockout = new Dictionary<Aircraft, float>();
    private readonly Dictionary<Aircraft, int> strikes = new Dictionary<Aircraft, int>();
    private readonly Dictionary<Aircraft, BreakOrder> breaks = new Dictionary<Aircraft, BreakOrder>();
    private readonly List<Aircraft> drop = new List<Aircraft>();
    private float nextTick, nextScan;

    private void Awake() => instance = this;

    public void ResetForScene()
    {
        kits.Clear();
        cooldown.Clear();
        lockout.Clear();
        strikes.Clear();
        breaks.Clear();
        prefs.Clear();
        fuelReports.Clear();
        nextTick = nextScan = 0f;
        SkywellBoard.Clear();
        SkywellStations.Clear();
    }

    public static void Toggle(Aircraft tanker)
    {
        if (!GameAccess.IsServer() || instance == null || tanker == null || tanker.disabled || SkywellBoard.KitStation(tanker) == null) return;
        Kit kit = instance.KitOf(tanker);
        float now = Time.timeSinceLevelLoad;
        if (now - kit.LastToggle < 0.75f) return;
        kit.LastToggle = now;
        if (kit.State == TenderState.Stowed) instance.TryDeploy(kit, now, true);
        else if (!SkywellTender.Moving(kit.State)) instance.RequestStow(kit);
    }

    public static float FuelKg(Aircraft tanker) =>
        instance != null && tanker != null && instance.kits.TryGetValue(tanker, out Kit k) ? k.FuelKg : -1f;

    public static int Rounds(Aircraft tanker) =>
        instance != null && tanker != null && instance.kits.TryGetValue(tanker, out Kit k) ? k.Rounds : -1;

    internal static void CollectSlots(Dictionary<Aircraft, SkywellSlot> into)
    {
        if (instance == null) return;
        float now = Time.timeSinceLevelLoad;
        foreach (Kit kit in instance.kits.Values)
        {
            if (kit.Tanker == null || kit.Tanker.disabled || !SkywellTender.Flying(kit.State)) continue;
            if (kit.Receiver != null) into[kit.Receiver] = new SkywellSlot(kit.Tanker, SkywellZone.HoldSlot);
            else if (kit.Caller != null) into[kit.Caller] = new SkywellSlot(kit.Tanker, SkywellZone.HoldSlot);
        }
        foreach (KeyValuePair<Aircraft, BreakOrder> pair in instance.breaks)
            if (pair.Key != null && !pair.Key.disabled && now < pair.Value.Until && pair.Value.Tanker != null && !pair.Value.Tanker.disabled && !into.ContainsKey(pair.Key))
                into[pair.Key] = new SkywellSlot(pair.Value.Tanker, pair.Value.Offset);
    }

    private Kit KitOf(Aircraft tanker)
    {
        if (!kits.TryGetValue(tanker, out Kit kit)) kits[tanker] = kit = new Kit { Tanker = tanker, FuelKg = StockKg(tanker) };
        return kit;
    }

    private void FixedUpdate()
    {
        if (!MissionProfile.AllowsModule("vanguard")) return;
        float now = Time.timeSinceLevelLoad;
        if (now < nextTick || !GameAccess.IsServer()) return;
        nextTick = now + TickInterval;
        bool scan = now >= nextScan;
        if (scan)
        {
            nextScan = now + ScanInterval;
            PruneState();
            DeployAiTankers(now);
        }

        drop.Clear();
        foreach (Kit kit in kits.Values)
        {
            if (kit.Tanker == null || kit.Tanker.disabled || SkywellBoard.KitStation(kit.Tanker) == null)
            {
                drop.Add(kit.Tanker);
                continue;
            }
            if ((kit.HotUntil > 0f && now >= kit.HotUntil) || (kit.LostUntil > 0f && now >= kit.LostUntil) || (kit.RefusedUntil > 0f && now >= kit.RefusedUntil))
            {
                if (now >= kit.HotUntil) kit.HotUntil = 0f;
                if (now >= kit.LostUntil) kit.LostUntil = 0f;
                if (now >= kit.RefusedUntil) kit.RefusedUntil = 0f;
                Publish(kit);
            }
            CheckReservation(kit, now);
            Limits(kit);
            Tick(kit, now, scan);
        }
        for (int i = 0; i < drop.Count; i++)
        {
            Aircraft t = drop[i];
            if (t != null) SkywellBoard.Set(new SkywellView { Tanker = t.persistentID.Id });
            kits.Remove(t);
        }
    }

    private void Tick(Kit kit, float now, bool scan)
    {
        switch (kit.State)
        {
            case TenderState.Stowed:
                if (scan) Restock(kit);
                break;
            case TenderState.Deploying:
                if (now >= kit.StateEnd) Enter(kit, TenderState.Tow, 0f, now);
                break;
            case TenderState.Tow:
                if (kit.StowRequested) Enter(kit, TenderState.Stowing, now + SkywellTender.DeploySeconds, now);
                else ScanForReceiver(kit, now, scan);
                break;
            case TenderState.Return:
                if (now >= kit.StateEnd)
                {
                    kit.TenderAt = SkywellZone.Tow;
                    Enter(kit, TenderState.Tow, 0f, now);
                }
                else if (!kit.StowRequested) ScanForReceiver(kit, now, scan);
                break;
            case TenderState.Approach:
            case TenderState.Station:
            case TenderState.Service:
                if (!HotBreakCheck(kit, now)) AdvanceServing(kit, now);
                break;
            case TenderState.Stowing:
                if (now >= kit.StateEnd)
                {
                    kit.StowRequested = kit.Reeling = false;
                    kit.TenderAt = SkywellZone.Tow;
                    kit.TenderSince = -100f;
                    Enter(kit, TenderState.Stowed, 0f, now);
                }
                break;
        }
    }

    private void TryDeploy(Kit kit, float now, bool announce)
    {
        Aircraft t = kit.Tanker;
        if (t.radarAlt < SkywellZone.DeployAltitude || SkywellBoard.TankerVelocity(t).magnitude > SkywellZone.AutoReelSpeed + SkywellBoard.SpeedMargin(t) ||
            SkywellCargo.RampBlocked(t))
        {
            if (announce)
            {
                kit.RefusedUntil = now + RefusedFlagSeconds;
                Publish(kit);
            }
            return;
        }
        kit.StowRequested = kit.Reeling = false;
        Enter(kit, TenderState.Deploying, now + SkywellTender.DeploySeconds, now);
    }

    private void RequestStow(Kit kit)
    {
        if (kit.State == TenderState.Stowed || kit.State == TenderState.Stowing) return;
        kit.StowRequested = true;
        if (kit.Receiver != null) Drop(kit, PitRelease.Aborted);
        else Publish(kit);
    }

    private void Limits(Kit kit)
    {
        if (kit.State == TenderState.Stowed || kit.State == TenderState.Stowing)
        {
            if (kit.OverSpeed)
            {
                kit.OverSpeed = false;
                Publish(kit);
            }
            return;
        }
        float speed = SkywellBoard.TankerVelocity(kit.Tanker).magnitude - SkywellBoard.SpeedMargin(kit.Tanker);
        bool over = speed > SkywellZone.MaxTankerSpeed;
        if (over != kit.OverSpeed)
        {
            kit.OverSpeed = over;
            Publish(kit);
        }
        if (!kit.StowRequested && (speed > SkywellZone.AutoReelSpeed || kit.Tanker.radarAlt < SkywellZone.StowAltitude))
        {
            kit.Reeling = true;
            RequestStow(kit);
        }
    }

    private void DeployAiTankers(float now)
    {
        IReadOnlyList<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft a = all[i];
            if (a == null || a.disabled || a.Player != null || SkywellBoard.KitStation(a) == null) continue;
            Kit kit = KitOf(a);
            if (kit.State == TenderState.Stowed && a.radarAlt >= SkywellZone.DeployAltitude && SkywellBoard.TankerVelocity(a).magnitude <= SkywellZone.MaxTankerSpeed + SkywellBoard.SpeedMargin(a))
                TryDeploy(kit, now, false);
        }
    }

    private void Restock(Kit kit)
    {
        if (kit.FuelKg >= StockKg(kit.Tanker) - 1f && kit.Rounds >= SkywellMagazine.Rounds) return;
        Aircraft t = kit.Tanker;
        if (t.radarAlt > 5f || SkywellBoard.TankerVelocity(t).sqrMagnitude > 25f || t.NetworkHQ == null) return;
        Airbase field = t.NetworkHQ.GetNearestAirbase(t.transform.position, new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = 0f, LandingSpeed = 0f, TailHook = false });
        if (field == null) return;
        Vector3 centre = field.center != null ? field.center.position : field.transform.position;
        if ((centre - t.transform.position).sqrMagnitude > RestockRadius * RestockRadius) return;
        kit.FuelKg = StockKg(t);
        kit.Rounds = SkywellMagazine.Rounds;
        Publish(kit);
    }

    internal static bool AiFlyable(Aircraft r)
    {
        if (r == null || r.disabled || r.Player != null || !(r.autopilot is AutopilotPlane)) return false;
        if (r.radarAlt < AiMinAltitude || r.gearState == LandingGear.GearState.LockedExtended || r.gearState == LandingGear.GearState.Extending) return false;
        Pilot pilot = r.pilots != null && r.pilots.Length > 0 ? r.pilots[0] : null;
        if (pilot == null) return true;
        PilotBaseState state = pilot.currentState;
        return !ReferenceEquals(state, pilot.AITaxiState) && !ReferenceEquals(state, pilot.AITakeoffState) &&
               !ReferenceEquals(state, pilot.AILandingState) && !ReferenceEquals(state, pilot.parkedState);
    }

    private static bool SlotBusy(Kit kit, Aircraft except)
    {
        Vector3 slot = new SkywellSlot(kit.Tanker, SkywellZone.HoldSlot).World;
        float clear = SkywellZone.SlotClearance * SkywellZone.SlotClearance;
        IReadOnlyList<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft a = all[i];
            if (a == null || a.disabled || a == kit.Tanker || a == except) continue;
            if ((a.transform.position - slot).sqrMagnitude < clear) return true;
        }
        return false;
    }

    private void ScanForReceiver(Kit kit, float now, bool scan)
    {
        if (kit.OverSpeed || now < kit.HotUntil)
        {
            kit.InZone.Clear();
            kit.Caller = null;
            return;
        }
        Aircraft tanker = kit.Tanker;
        IReadOnlyList<Aircraft> all = UnitRegistry.allAircraft;
        Aircraft best = null, caller = null;
        float bestDist = float.MaxValue, callDist = AiEngageRange;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft r = all[i];
            if (r == null || r == tanker || r.disabled || r.NetworkHQ != tanker.NetworkHQ ||
                (kit.ReservedFor != null && kit.ReservedFor != r)) continue;
            if (Busy(r, kit) || (cooldown.TryGetValue(r, out float coolUntil) && now < coolUntil) ||
                (lockout.TryGetValue(r, out float lockUntil) && now < lockUntil))
            {
                kit.InZone.Remove(r);
                continue;
            }
            SkywellBoard.Rel(tanker, r, out Vector3 rel, out float relSpeed, out _, out float roll);
            bool inside = SkywellZone.Contains(rel, relSpeed, roll);
            kit.InZone.TryGetValue(r, out ZoneHold hold);
            bool held = hold.Update(inside, now);
            if (hold.Active) kit.InZone[r] = hold;
            else kit.InZone.Remove(r);
            if (held)
            {
                float d = (rel - SkywellZone.Tow).sqrMagnitude;
                if (d < bestDist && Needs(kit, r))
                {
                    bestDist = d;
                    best = r;
                }
                continue;
            }
            if (inside || hold.Active) continue;
            float range = (rel - SkywellZone.HoldSlot).magnitude;
            if (scan && kit.Caller == null && rel.z < -10f && range < callDist && AiFlyable(r) && Needs(kit, r))
            {
                callDist = range;
                caller = r;
            }
        }
        if (best != null) BeginApproach(kit, best, now);
        else if (caller != null && !SlotBusy(kit, caller))
        {
            kit.Caller = caller;
            kit.CallEnd = now + EngageTimeout;
        }
        if (kit.Caller != null) CheckCaller(kit, now);
    }

    private void CheckCaller(Kit kit, float now)
    {
        Aircraft c = kit.Caller;
        if (c == null || c.disabled || !AiFlyable(c) || SlotBusy(kit, c) || !Needs(kit, c))
        {
            kit.Caller = null;
            return;
        }
        if (now < kit.CallEnd) return;
        strikes.TryGetValue(c, out int count);
        strikes[c] = ++count;
        cooldown[c] = now + Mathf.Min(MaxStrikeCooldown, StrikeCooldown * count);
        kit.Caller = null;
    }

    private void BeginApproach(Kit kit, Aircraft r, float now)
    {
        SkywellBoard.Rel(kit.Tanker, r, out Vector3 rel, out _, out _, out _);
        Bounds b = SkywellBoard.LocalBounds(r);
        var belly = new Vector3(rel.x, rel.y + b.min.y - SkywellTender.Under, rel.z);
        Vector3 from = SkywellTender.HomeEstimate(kit.TenderAt, now - kit.TenderSince);
        kit.Receiver = r;
        kit.Caller = null;
        kit.Exit.Reset();
        kit.HotUntil = kit.LostUntil = 0f;
        kit.Flags = 0;
        kit.PitTenths = 0;
        kit.TenderAt = belly;
        kit.TenderSince = float.MaxValue;
        PlanPreview(kit, r);
        Enter(kit, TenderState.Approach, now + SkywellTender.ArrivalSeconds(Vector3.Distance(belly, from)), now);
    }

    private bool Needs(Kit kit, Aircraft r) => NeedsService(OrderFor(kit, r), kit.FuelKg, kit.Rounds, r);

    internal static bool NeedsService(PitOrder order, float fuelStockKg, int rounds, Aircraft r)
    {
        if (order != PitOrder.Munitions)
        {
            float need = FuelNeedKg(r);
            if (need > Mathf.Max(PitPlan.FuelNeedFloorKg, 0.15f * FuelCapacityKg(r)) && fuelStockKg >= PitPlan.FuelNeedFloorKg) return true;
        }
        if (order == PitOrder.Fuel || rounds <= 0) return false;
        SkywellStations.Collect(r, stationScratch);
        return HasMissingStores();
    }

    private static bool HasMissingStores()
    {
        foreach (PitStation s in stationScratch)
            if (!s.Skip && s.Missing > 0 && SkywellMagazine.Payload(s) >= s.GroupSize) return true;
        return false;
    }

    private bool Busy(Aircraft r, Kit asking)
    {
        if (kits.ContainsKey(r)) return true;
        foreach (Kit k in kits.Values)
            if (k.Receiver == r || (k != asking && (k.Caller == r || k.ReservedFor == r))) return true;
        return false;
    }

    private void AdvanceServing(Kit kit, float now)
    {
        Aircraft r = kit.Receiver;

        if (r == null || r.disabled || r.NetworkHQ != kit.Tanker.NetworkHQ)
        {
            Drop(kit, PitRelease.Aborted);
            return;
        }
        SkywellBoard.Rel(kit.Tanker, r, out Vector3 rel, out float relSpeed, out _, out float roll);
        bool stable = !kit.OverSpeed && SkywellZone.Contains(rel, relSpeed, roll);
        float pausedSince = kit.Exit.OutSince;
        if (kit.Exit.Update(stable, now))
        {
            kit.LostUntil = now + LostFlagSeconds;
            Drop(kit, PitRelease.ZoneLost);
            return;
        }
        // The grace period is time to recover formation, never time to finish a handoff.
        if (!stable)
        {
            if (pausedSince == 0f) Publish(kit);
            return;
        }
        if (pausedSince > 0f)
        {
            float pause = now - pausedSince;
            kit.StateStart += pause;
            kit.StateEnd += pause;
            kit.JobStart += pause;
            kit.JobEnd += pause;
            Publish(kit);
        }
        switch (kit.State)
        {
            case TenderState.Approach:
                if (now >= kit.StateEnd) Enter(kit, TenderState.Station, now + SkywellTender.StationSeconds, now);
                break;
            case TenderState.Station:
                if (now >= kit.StateEnd) BeginStop(kit, r, now);
                break;
            case TenderState.Service:
                RunJobs(kit, r, now);
                break;
        }
    }

    private static void Enter(Kit kit, TenderState state, float end, float now)
    {
        SetState(kit, state, end, now);
        Publish(kit);
    }

    private static void SetState(Kit kit, TenderState state, float end, float now)
    {
        kit.State = state;
        kit.StateStart = now;
        kit.StateEnd = end;
    }

    private void Drop(Kit kit, byte why, float cooldownSeconds = -1f)
    {
        Aircraft r = kit.Receiver;
        float now = Time.timeSinceLevelLoad;
        // A remote owner applies fuel from the view; send the last of it while the view still names the receiver.
        if (r != null && kit.FuelGiven > kit.FuelShown + 0.5f) Publish(kit);
        if (r != null)
        {
            bool capped = (kit.Flags & PitFlags.Capped) != 0;
            float wait = cooldownSeconds >= 0f ? cooldownSeconds
                : why == PitRelease.HotBreak ? HotBreakCooldown
                : why == PitRelease.Served ? (capped ? CappedCooldown : ReceiverCooldown)
                : AbortCooldown;
            cooldown[r] = now + wait;
            if (why == PitRelease.HotBreak) lockout[r] = now + HotBreakCooldown;
            if (why == PitRelease.Served) strikes.Remove(r);
            kit.InZone.Remove(r);
            if (prefs.TryGetValue(r, out PitPrefs p)) p.Priority = -1;
            kit.ReleasedId = r.persistentID.Id;
            kit.ReleaseKind = why;
            kit.ReleasedUntil = now + wait;

            if (r.Player == null && (why == PitRelease.Served || why == PitRelease.ZoneLost) && !r.disabled)
                breaks[r] = new BreakOrder { Tanker = kit.Tanker, Offset = SkywellZone.BreakSlot(kit.NextLane++ & 3), Until = now + SkywellZone.BreakSeconds };
        }
        kit.ReservedFor = null;
        kit.Receiver = null;
        kit.Jobs.Clear();
        kit.JobIndex = 0;
        kit.Replan = kit.JobCommitted = false;
        kit.Exit.Reset();
        if (SkywellTender.Serving(kit.State))
        {
            kit.TenderSince = now;
            SetState(kit, TenderState.Return, now + SkywellTender.ReturnSeconds(kit.TenderAt), now);
        }
        Publish(kit);
    }

    internal static float FuelCapacityKg(Aircraft a)
    {
        float capacity = 0f;
        foreach (FuelTank tank in a.GetFuelTanks()) capacity += tank.GetCapacity();
        return capacity;
    }

    internal static float FuelNeedKg(Aircraft a)
    {
        float capacity = FuelCapacityKg(a);
        // Only the owner simulates its tanks; for a remote player the server uses the owner's last report.
        float held = !a.LocalSim && instance != null && instance.fuelReports.TryGetValue(a, out float level) ? level * capacity : a.GetFuelQuantity();
        return Mathf.Max(0f, a.fuelLevel * capacity - held);
    }

    internal static void ReportFuel(Aircraft a, float level)
    {
        if (instance != null && a != null && !a.LocalSim) instance.fuelReports[a] = Mathf.Clamp01(level);
    }

    private static void Publish(Kit kit)
    {
        bool serving = kit.Receiver != null && kit.State == TenderState.Service && kit.JobIndex < kit.Jobs.Count;
        kit.FuelShown = kit.FuelGiven;

        PitJob job = serving ? kit.Jobs[kit.JobIndex]
            : kit.Receiver != null && (kit.State == TenderState.Approach || kit.State == TenderState.Station) ? kit.Preview : default;
        float now = Time.timeSinceLevelLoad;
        int flags = kit.Flags;
        if (now < kit.HotUntil) flags |= PitFlags.HotBreak;
        if (now < kit.LostUntil) flags |= PitFlags.ZoneLost;
        if (now < kit.RefusedUntil) flags |= PitFlags.Refused;
        if (kit.OverSpeed) flags |= PitFlags.OverSpeed;
        if (kit.Reeling) flags |= PitFlags.AutoReel;
        if (kit.Exit.OutSince > 0f) flags |= PitFlags.Paused;
        float elapsed = (kit.Exit.OutSince > 0f ? kit.Exit.OutSince : now) - (serving ? kit.JobStart : kit.StateStart);
        SkywellBoard.Set(new SkywellView
        {
            Tanker = kit.Tanker.persistentID.Id,
            State = kit.State,
            Receiver = kit.Receiver != null ? kit.Receiver.persistentID.Id : 0u,
            FuelKg = (ushort)Mathf.Clamp(Mathf.RoundToInt(kit.FuelKg), 0, ushort.MaxValue),
            Rounds = (byte)Mathf.Clamp(kit.Rounds, 0, SkywellMagazine.Rounds),
            Order = kit.Receiver != null && instance != null ? instance.OrderFor(kit, kit.Receiver) : PitOrder.Both,
            Job = job.Kind,
            JobStation = job.Kind == PitJobKind.Handoff || job.Kind == PitJobKind.Cassette ? (byte)Mathf.Clamp(job.Station, 0, 254) : (byte)255,
            JobIndex = (byte)Mathf.Clamp(kit.JobIndex, 0, 255),
            JobCount = (byte)Mathf.Clamp(kit.Jobs.Count, 0, 255),
            JobTenths = (ushort)Mathf.Clamp(Mathf.RoundToInt(job.Seconds * 10f), 0, ushort.MaxValue),
            StateTenths = (ushort)Mathf.Clamp(Mathf.RoundToInt(elapsed * 10f), 0, ushort.MaxValue),
            WorkTenths = job.Kind == PitJobKind.Handoff || job.Kind == PitJobKind.Cassette ? (byte)Mathf.Clamp(Mathf.RoundToInt(job.Work * 10f), 0, 255) : (byte)0,
            Flags = (ushort)flags,
            PitTenths = kit.PitTenths,
            FuelGiven = (ushort)Mathf.Clamp(Mathf.RoundToInt(kit.FuelGiven), 0, ushort.MaxValue),
            FuelWant = (ushort)Mathf.Clamp(Mathf.RoundToInt(kit.FuelWant), 0, ushort.MaxValue),
            Released = kit.ReleasedId,
            ReleaseKind = kit.ReleaseKind,
            Cooldown = (byte)Mathf.Clamp(Mathf.CeilToInt(kit.ReleasedUntil - now), 0, 255),
        });
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }
}

internal struct SkywellView
{
    public uint Tanker;
    public TenderState State;
    public uint Receiver;
    public ushort FuelKg;
    public byte Rounds;

    public PitOrder Order;
    public PitJobKind Job;
    public byte JobStation;
    public byte JobIndex;
    public byte JobCount;
    public ushort JobTenths;
    public ushort StateTenths;
    // The current handoff's arm time, without travel.
    public byte WorkTenths;
    public ushort Flags;
    public ushort PitTenths;
    // Kilograms flowed so far in this stop and planned for it. The receiver's owner applies FuelGiven itself.
    public ushort FuelGiven, FuelWant;

    public uint Released;
    public byte ReleaseKind;
    public byte Cooldown;
    public float At;

    public bool Active => State != TenderState.Stowed;

    // During service the phase clock describes the current job, including any interrupted hold.
    internal SkywellTimers Timers => new SkywellTimers(StateTenths, Cooldown, (Flags & PitFlags.Paused) != 0, At, Time.timeSinceLevelLoad);

    public float StateAge => Timers.Age;

    public float CooldownLeft(uint id) =>
        Released != 0u && Released == id ? Timers.CooldownLeft : 0f;
}

internal static class SkywellBoard
{
    public static readonly Dictionary<uint, SkywellView> Views = new Dictionary<uint, SkywellView>();
    public static System.Action<SkywellView> Changed;

    public static float HotLockUntil;

    public static Aircraft Resolve(uint id) =>
        id != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) ? u as Aircraft : null;

    public static void Set(SkywellView view)
    {
        view.At = Time.timeSinceLevelLoad;
        Views[view.Tanker] = view;
        Changed?.Invoke(view);
    }

    public static WeaponStation KitStation(Aircraft a) => KitStation(a, out _);

    // A kit store's station, or on a carrier the cargo station whose hold has the SKYWELL pallet aboard (hold set).
    public static WeaponStation KitStation(Aircraft a, out UnitCargo hold)
    {
        hold = null;
        if (a == null || a.weaponStations == null) return null;
        bool carrier = SkywellCargo.Carries(a);
        for (int i = 0; i < a.weaponStations.Count; i++)
        {
            WeaponStation s = a.weaponStations[i];
            if (carrier && s?.Weapons != null)
                foreach (Weapon w in s.Weapons)
                    if (w is UnitCargo c && c.IsAttached() && SkywellCargo.Pallet(c) != null)
                    {
                        hold = c;
                        return s;
                    }
            if (!IsKit(s?.WeaponInfo)) continue;
            if (s.Weapons == null || s.Weapons.Count == 0 || s.Weapons[0] == null) continue;
            Weapon weapon = s.Weapons[0];
            if (!weapon.IsAttached()) continue;
            Transform exterior = ExteriorAnchor(weapon.transform);
            if (exterior != null && AircraftParts.OwnerOf(exterior) != a) continue;
            return s;
        }
        return null;
    }

    private static readonly Dictionary<WeaponInfo, bool> KitInfos = new Dictionary<WeaponInfo, bool>();

    // Game 0.35 dropped MountedCargo, the kit's bundled weapon: a plain Weapon keeps the kit's station, and the mount
    // stops claiming a vehicle hold (a Cargo mount must carry a UnitCargo, and all cargo shares one station).
    internal static void FitKitMount(WeaponMount mount)
    {
        if (mount == null || mount.prefab == null || !IsKit(mount.info)) return;
        mount.Cargo = false;
        if (mount.prefab.GetComponentInChildren<Weapon>(true) != null) return;
        Weapon kit = mount.prefab.AddComponent<Weapon>();
        kit.info = mount.info;
        kit.ammo = 1;  // stations add up Weapon.ammo; the kit counts as one store
        kit.Rearmable = false;
    }

    public static bool IsKit(WeaponInfo info)
    {
        if (info == null) return false;
        if (!KitInfos.TryGetValue(info, out bool kit)) KitInfos[info] = kit = info.name.Contains(VanguardKeys.SkywellInfo);
        return kit;
    }

    public static Transform Mount(Aircraft tanker)
    {
        WeaponStation s = KitStation(tanker, out UnitCargo hold);
        if (hold != null) return hold.transform;
        return s != null && s.Weapons.Count > 0 && s.Weapons[0] != null ? s.Weapons[0].transform : tanker.transform;
    }

    // Where the kit's art lives: the pallet in a hold, else the kit store itself.
    public static Transform KitRoot(Aircraft tanker)
    {
        KitStation(tanker, out UnitCargo hold);
        CarriedUnit pallet = SkywellCargo.Pallet(hold);
        return pallet != null ? pallet.transform : Mount(tanker);
    }

    internal static Transform ExteriorAnchor(Transform mount)
    {
        SkywellDeckAnchor deck = mount.GetComponentInParent<SkywellDeckAnchor>(true);
        return deck != null ? deck.transform : null;
    }

    public static Vector3 Anchor(Aircraft tanker) => ServiceAnchor(tanker, out _).position;

    // A carrier with its own exterior dock cruises faster than a kit-carrying transport (the Groza tops out at 170 m/s).
    public static float SpeedMargin(Aircraft tanker)
    {
        ServiceAnchor(tanker, out bool external);
        return external ? SkywellZone.ExteriorSpeedMargin : 0f;
    }

    private static Transform ServiceAnchor(Aircraft tanker, out bool external)
    {
        Transform mount = Mount(tanker);
        Transform exterior = ExteriorAnchor(mount);
        external = exterior != null;
        return external ? exterior : mount;
    }

    public static void Rel(Aircraft tanker, Aircraft receiver, out Vector3 rel, out float relSpeed, out float relForward, out float roll)
    {
        Transform tt = tanker.transform, rt = receiver.transform;
        Transform deck = ServiceAnchor(tanker, out bool exterior);
        rel = tt.InverseTransformDirection(rt.position - deck.position);
        Vector3 dv = ReferenceVelocity(receiver, exterior) - ReferenceVelocity(tanker, exterior);
        relSpeed = dv.magnitude;
        relForward = Vector3.Dot(dv, tt.forward);
        roll = SkywellZone.Roll(tt.right, tt.up, tt.forward, rt.forward, rt.up);
    }

    internal static Vector3 TankerVelocity(Aircraft tanker)
    {
        if (!tanker.remoteSim) return Velocity(tanker);
        ServiceAnchor(tanker, out bool exterior);
        return ReferenceVelocity(tanker, exterior);
    }

    private static Vector3 ReferenceVelocity(Aircraft aircraft, bool exterior) =>
        exterior && aircraft.rb != null ? aircraft.rb.linearVelocity : Velocity(aircraft);

    private struct Track
    {
        public GlobalPosition Pos;
        public float Time;
        public Vector3 Vel;
    }

    private static readonly Dictionary<Aircraft, Track> tracks = new Dictionary<Aircraft, Track>();
    private const float VelocityBaseline = 0.4f;

    public static Vector3 Velocity(Aircraft a)
    {
        if (a.rb != null && !a.remoteSim) return a.rb.linearVelocity;
        float now = UnityEngine.Time.timeSinceLevelLoad;
        GlobalPosition p = a.GlobalPosition();
        if (tracks.TryGetValue(a, out Track t))
        {
            float dt = now - t.Time;
            if (dt < VelocityBaseline && dt >= 0f) return t.Vel;
            if (dt < 2f && dt > 0f) t.Vel = Vector3.Lerp(t.Vel, (p - t.Pos) / dt, 0.7f);
            else t.Vel = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
        }
        else
        {
            if (tracks.Count > 64) tracks.Clear();
            t.Vel = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
        }
        t.Pos = p;
        t.Time = now;
        tracks[a] = t;
        return t.Vel;
    }

    public static Vector3 FuelPoint(Aircraft receiver)
    {
        Bounds b = LocalBounds(receiver);
        return receiver.transform.TransformPoint(new Vector3(b.center.x, b.min.y + 0.25f, b.center.z + b.extents.z * 0.2f));
    }

    public static Vector3 PylonPoint(Aircraft receiver)
    {
        Bounds b = LocalBounds(receiver);
        return receiver.transform.TransformPoint(new Vector3(-b.extents.x * 0.3f, b.min.y + 0.3f, b.center.z + 0.5f));
    }

    private struct CachedBounds
    {
        public Bounds Bounds;
        public float Until;
    }

    private static readonly Dictionary<Aircraft, CachedBounds> boundsCache = new Dictionary<Aircraft, CachedBounds>();

    private static readonly Bounds GenericAirframe = new Bounds(Vector3.zero, new Vector3(11f, 3.5f, 16f));

    private static bool GearHangs(Aircraft a) =>
        a.gearState == LandingGear.GearState.LockedExtended || a.gearState == LandingGear.GearState.Extending || a.gearState == LandingGear.GearState.Retracting;

    public static Bounds LocalBounds(Aircraft a)
    {
        float now = UnityEngine.Time.unscaledTime;
        if (boundsCache.TryGetValue(a, out CachedBounds cached) && now < cached.Until) return cached.Bounds;
        if (boundsCache.Count > 64) boundsCache.Clear();
        Transform root = a.transform;
        bool any = false;
        var b = new Bounds();

        foreach (Renderer rd in AircraftParts.Find<Renderer>(a, false))
        {
            if (!(rd is MeshRenderer) && !(rd is SkinnedMeshRenderer)) continue;
            if (rd.GetComponentInParent<Weapon>() != null) continue;
            Add(root, rd.transform, rd.localBounds, 80f, ref b, ref any);
        }
        if (!any || b.size.magnitude < 8f)
        {
            any = false;
            foreach (Collider c in AircraftParts.Find<Collider>(a, false))
                if (c is BoxCollider box) Add(root, c.transform, new Bounds(box.center, box.size), 80f, ref b, ref any);
                else if (c is MeshCollider mc && mc.sharedMesh != null && !c.isTrigger) Add(root, c.transform, mc.sharedMesh.bounds, 80f, ref b, ref any);
        }
        if (!any || b.size.magnitude < 8f) b = GenericAirframe;
        boundsCache[a] = new CachedBounds { Bounds = b, Until = GearHangs(a) ? now + 0.5f : float.PositiveInfinity };
        return b;
    }

    private static void Add(Transform root, Transform from, Bounds local, float maxSize, ref Bounds into, ref bool any)
    {
        if (Vector3.Scale(local.size, from.lossyScale).magnitude > maxSize) return;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 p = root.InverseTransformPoint(from.TransformPoint(corner));
            if (p.magnitude > 60f) continue;
            if (!any) into = new Bounds(p, Vector3.zero);
            else into.Encapsulate(p);
            any = true;
        }
    }

    public static void Clear()
    {
        Views.Clear();
        KitInfos.Clear();
        tracks.Clear();
        boundsCache.Clear();
        HotLockUntil = 0f;
    }
}

internal readonly struct SkywellSlot
{
    public readonly Aircraft Tanker;
    public readonly Vector3 Offset;

    public SkywellSlot(Aircraft tanker, Vector3 offset)
    {
        Tanker = tanker;
        Offset = offset;
    }

    public Vector3 World => SkywellBoard.Anchor(Tanker) + Tanker.transform.TransformDirection(Offset);
}

internal static class SkywellStations
{
    private static readonly Dictionary<WeaponInfo, string> Names = new Dictionary<WeaponInfo, string>();

    public static void Clear() => Names.Clear();

    public static bool Skip(WeaponStation s)
    {
        WeaponInfo info = s?.WeaponInfo;
        if (info == null || info.cargo || SkywellBoard.IsKit(info) || info.nuclear || info.massPerRound <= 0f ||
            s.Weapons == null || s.Weapons.Count == 0) return true;
        foreach (Weapon w in s.Weapons)
            if (w == null || !w.Rearmable || !w.IsAttached()) return true;
        return false;
    }

    // The game's rearm RPC also reads the first member and total of every unselected station.
    public static bool ValidRoster(Aircraft r)
    {
        if (r == null || r.weaponStations == null) return false;
        foreach (WeaponStation station in r.weaponStations)
        {
            if (station?.Weapons == null || station.Weapons.Count == 0) return false;
            foreach (Weapon w in station.Weapons) if (w == null) return false;
        }
        return true;
    }

    public static PitStation Read(WeaponStation s, int index)
    {
        if (Skip(s)) return new PitStation { Index = index, Skip = true };
        bool belt = !(s.Weapons[0] is MountedMissile);
        int group = belt ? s.Weapons.Count : 1;
        int missing = s.FullAmmo - s.GetAmmoTotal();
        if (belt)
            foreach (Weapon w in s.Weapons)
                missing = Mathf.Min(missing, (w.GetFullAmmo() - w.GetAmmoTotal()) * group);
        return new PitStation
        {
            Index = index, Missing = Mathf.Max(0, missing), Full = s.FullAmmo, Belt = belt, GroupSize = group,
            MassPerRound = s.WeaponInfo.massPerRound, CostPerRound = Mathf.Max(0f, s.WeaponInfo.costPerRound),
        };
    }

    public static void Collect(Aircraft r, List<PitStation> into)
    {
        into.Clear();
        if (!ValidRoster(r)) return;
        for (int i = 0; i < r.weaponStations.Count; i++)
            into.Add(Read(r.weaponStations[i], i));
    }

    public static Weapon NextEmpty(WeaponStation s)
    {
        if (s == null || s.Weapons == null || s.Weapons.Count == 0) return null;
        if (s.Weapons[0] is MountedMissile)
            for (int i = s.Weapons.Count - 1; i >= 0; i--)
                if (s.Weapons[i] != null && s.Weapons[i].GetAmmoLoaded() != 1) return s.Weapons[i];
        return s.Weapons[0];
    }

    public static Vector3 StationPoint(Aircraft r, int index)
    {
        if (r == null) return Vector3.zero;
        Weapon w = r.weaponStations != null && index >= 0 && index < r.weaponStations.Count ? NextEmpty(r.weaponStations[index]) : null;
        if (w == null) return SkywellBoard.PylonPoint(r);
        Transform t = w.transform;
        Vector3 p = w is MountedMissile mounted && t.parent != null
            ? t.parent.TransformPoint(mounted.mountedPosition)
            : t.position;

        return (p - r.transform.position).sqrMagnitude < 0.25f ? SkywellBoard.PylonPoint(r) : p;
    }

    public static string Describe(WeaponStation s)
    {
        WeaponInfo info = s?.WeaponInfo;
        if (info == null) return "STATION";
        if (Names.TryGetValue(info, out string cached)) return cached;
        string name = (!string.IsNullOrEmpty(info.shortName) ? info.shortName : info.weaponName ?? "STATION").ToUpperInvariant();
        return Names[info] = name.Length <= 14 ? name : name.Substring(0, 14);
    }
}

internal sealed partial class SkywellService
{
    private const float HotBreakCheckInterval = 0.5f;
    private const float HotFlagSeconds = 3f;

    private sealed class PitPrefs
    {
        public PitOrder Order = PitOrder.Both;
        public int Priority = -1;
        public PitTally Tally;
    }

    internal struct PitTally
    {
        public int Stops, Handoffs, FuelJobs, PriorityFirst, Tenths;
        public int[] PerStation;
    }

    private readonly Dictionary<Aircraft, PitPrefs> prefs = new Dictionary<Aircraft, PitPrefs>();
    private readonly Dictionary<Aircraft, float> fuelReports = new Dictionary<Aircraft, float>();
    private static readonly List<PitStation> stationScratch = new List<PitStation>(16);
    private static readonly List<PitJob> planScratch = new List<PitJob>(16);
    private static readonly List<Missile> inbound = new List<Missile>(8);
    private static readonly List<Aircraft> pruneScratch = new List<Aircraft>(8);

    internal static event Action<Aircraft, Aircraft> TransferStarted;

    private PitPrefs PrefsOf(Aircraft receiver)
    {
        if (!prefs.TryGetValue(receiver, out PitPrefs p)) prefs[receiver] = p = new PitPrefs();
        return p;
    }

    private PitOrder OrderFor(Kit kit, Aircraft receiver) => kit.ReservedFor == receiver ? PitOrder.Both :
        prefs.TryGetValue(receiver, out PitPrefs p) ? p.Order : PitOrder.Both;

    private void PruneState()
    {
        float now = Time.timeSinceLevelLoad;
        PruneTimers(cooldown, now);
        PruneTimers(lockout, now);
        foreach (Kit kit in kits.Values) PruneGone(kit.InZone);
        PruneGone(strikes);
        PruneGone(fuelReports);
        if (breaks.Count > 0)
        {
            pruneScratch.Clear();
            foreach (KeyValuePair<Aircraft, BreakOrder> pair in breaks)
                if (pair.Key == null || pair.Key.disabled || now >= pair.Value.Until) pruneScratch.Add(pair.Key);
            foreach (Aircraft a in pruneScratch) breaks.Remove(a);
        }
        if (prefs.Count < 32) return;
        pruneScratch.Clear();
        foreach (Aircraft a in prefs.Keys)
            if (a == null || a.disabled) pruneScratch.Add(a);
        foreach (Aircraft a in pruneScratch) prefs.Remove(a);
    }

    private static void PruneGone<T>(Dictionary<Aircraft, T> map)
    {
        if (map.Count == 0) return;
        pruneScratch.Clear();
        foreach (Aircraft a in map.Keys)
            if (a == null || a.disabled) pruneScratch.Add(a);
        foreach (Aircraft a in pruneScratch) map.Remove(a);
    }

    private static void PruneTimers(Dictionary<Aircraft, float> timers, float now)
    {
        if (timers.Count == 0) return;
        pruneScratch.Clear();
        foreach (KeyValuePair<Aircraft, float> pair in timers)
            if (pair.Key == null || pair.Key.disabled || now >= pair.Value) pruneScratch.Add(pair.Key);
        foreach (Aircraft a in pruneScratch) timers.Remove(a);
    }

    public static bool SetPrefs(Aircraft receiver, PitOrder order, int priority)
    {
        if (!GameAccess.IsServer() || instance == null || receiver == null || (byte)order > (byte)PitOrder.Munitions) return false;
        PitPrefs p = instance.PrefsOf(receiver);
        p.Order = order;
        bool accepted = true;
        if (priority < 0) p.Priority = -1;
        else if (receiver.weaponStations != null && priority < receiver.weaponStations.Count && !SkywellStations.Skip(receiver.weaponStations[priority]))
            p.Priority = priority;
        else accepted = false;
        foreach (Kit kit in instance.kits.Values)
            if (kit.Receiver == receiver && kit.State == TenderState.Service) kit.Replan = true;
        return accepted;
    }

    private void BeginStop(Kit kit, Aircraft r, float now)
    {
        kit.Jobs.Clear();
        kit.JobIndex = 0;
        kit.Flags = 0;
        kit.Replan = kit.JobCommitted = false;
        kit.JobFuel = kit.JobGiven = kit.FuelGiven = kit.FuelWant = kit.FuelShown = kit.FuelPublishAt = 0f;
        PrefsOf(r).Tally.Stops++;
        BuildPlan(kit, r);
        if (kit.Jobs.Count == 0)
        {
            kit.Flags |= PitFlags.Nothing;
            kit.PitTenths = 0;
            Drop(kit, PitRelease.Served);
            return;
        }
        kit.TransferStart = kit.JobStart = now;
        kit.JobEnd = now + kit.Jobs[0].Seconds;
        Enter(kit, TenderState.Service, 0f, now);
        TransferStarted?.Invoke(kit.Tanker, r);
    }

    private void Plan(Kit kit, Aircraft r, List<PitJob> jobs, out bool capped, int completed = 0)
    {
        SkywellStations.Collect(r, stationScratch);
        PitPrefs p = PrefsOf(r);
        Player player = r.Player;
        float fuelKg = PlannedFuelKg(r);
        // One fuel contact per stop: a remote receiver's fuel report lags what was just delivered.
        for (int i = 0; i < completed && i < jobs.Count; i++)
            if (jobs[i].Kind == PitJobKind.Fuel) fuelKg = 0f;
        PitPlan.Plan(OrderFor(kit, r), fuelKg, FuelFraction(r), kit.FuelKg, stationScratch, p.Priority,
            kit.Rounds, player != null ? player.Allocation : 0f, player == null, jobs, out capped, completed);
    }

    // A top-up under 8 % of the tanks is not worth a contact.
    private static float PlannedFuelKg(Aircraft r)
    {
        float need = FuelNeedKg(r);
        return need < Mathf.Max(PitPlan.FuelNeedFloorKg, 0.08f * FuelCapacityKg(r)) ? 0f : need;
    }

    private float FuelFraction(Aircraft r) => !r.LocalSim && fuelReports.TryGetValue(r, out float level) ? level : r.GetFuelLevel();

    private void PlanPreview(Kit kit, Aircraft r)
    {
        Plan(kit, r, planScratch, out _);
        kit.Preview = planScratch.Count > 0 ? planScratch[0] : default;
    }

    private void BuildPlan(Kit kit, Aircraft r)
    {
        PitPrefs p = PrefsOf(r);
        float need = FuelNeedKg(r);
        Plan(kit, r, kit.Jobs, out bool capped, kit.JobIndex);
        if (capped) kit.Flags |= PitFlags.Capped;
        kit.FuelWant = kit.FuelGiven;
        for (int i = kit.JobIndex; i < kit.Jobs.Count; i++)
            if (kit.Jobs[i].Kind == PitJobKind.Fuel) kit.FuelWant += kit.Jobs[i].Kg;

        PitOrder order = OrderFor(kit, r);
        if (order != PitOrder.Munitions && need >= PitPlan.FuelNeedFloorKg && kit.FuelKg < PitPlan.FuelNeedFloorKg) kit.Flags |= PitFlags.FuelStockOut;
        if (order != PitOrder.Fuel && kit.Rounds <= 0 && HasMissingStores()) kit.Flags |= PitFlags.MunitionStockOut;
        if (p.Priority >= 0 && kit.JobIndex == 0)
            foreach (PitJob job in kit.Jobs)
                if (job.Kind == PitJobKind.Handoff || job.Kind == PitJobKind.Cassette)
                {
                    if (job.Station == p.Priority)
                    {
                        p.Tally.PriorityFirst++;
                    }
                    break;
                }
    }

    private void RunJobs(Kit kit, Aircraft r, float now)
    {
        if (kit.JobIndex >= kit.Jobs.Count)
        {
            Finish(kit, r, now);
            return;
        }
        PitJob job = kit.Jobs[kit.JobIndex];

        if (job.Kind == PitJobKind.Fuel) Flow(kit, r, job, Mathf.Min(now, kit.JobEnd));
        else if (!kit.JobCommitted && now >= kit.JobStart + job.Commit) Commit(kit, r, job);
        if (now < kit.JobEnd) return;
        if (job.Kind == PitJobKind.Fuel)
        {
            if (kit.JobGiven < 1f) kit.Flags |= PitFlags.Unfilled;
            kit.JobFuel = kit.JobGiven = 0f;
        }
        else if (!kit.JobCommitted) Commit(kit, r, job);
        kit.JobIndex++;
        kit.JobCommitted = false;
        if (kit.Replan)
        {
            kit.Replan = false;
            BuildPlan(kit, r);
        }
        if (kit.JobIndex >= kit.Jobs.Count)
        {
            Finish(kit, r, now);
            return;
        }
        kit.JobStart = Mathf.Max(kit.JobEnd, now - 0.25f);
        kit.JobEnd = kit.JobStart + kit.Jobs[kit.JobIndex].Seconds;
        Publish(kit);
    }

    private void Commit(Kit kit, Aircraft r, PitJob job)
    {
        kit.JobCommitted = true;
        if (!CommitRearm(kit, r, job)) kit.Flags |= PitFlags.Unfilled;
        Publish(kit);
    }

    private void Finish(Kit kit, Aircraft r, float now)
    {
        kit.PitTenths = (ushort)Mathf.Clamp(Mathf.RoundToInt((now - kit.TransferStart) * 10f), 0, ushort.MaxValue);
        PitPrefs p = PrefsOf(r);
        p.Tally.Tenths = kit.PitTenths;
        p.Priority = -1;
        Drop(kit, PitRelease.Served);
    }

    private void Flow(Kit kit, Aircraft r, PitJob job, float now)
    {
        float before = kit.JobFuel;
        kit.JobGiven += Pass(kit, r, job, now - kit.JobStart, ref kit.JobFuel);
        if (kit.JobFuel > before) PublishFlow(kit, job, kit.JobFuel, now, kit.JobEnd);
    }

    // Fuel flows while the boom is latched. What has flowed stays delivered if the stop ends early. A remote
    // owner simulates its own tanks and applies FuelGiven from the view (SkywellFuel.OwnerSync). Returns what went in.
    private float Pass(Kit kit, Aircraft r, PitJob job, float elapsed, ref float flowed)
    {
        float step = Mathf.Min(PitPlan.FuelDue(job, elapsed) - flowed, kit.FuelKg);
        if (step <= 0.01f) return 0f;
        if (flowed <= 0f) PrefsOf(r).Tally.FuelJobs++;
        float added = r.LocalSim ? SkywellFuel.Add(r, step) : step;
        flowed += step;
        kit.FuelGiven += added;
        kit.FuelKg = Mathf.Max(0f, kit.FuelKg - added);
        return added;
    }

    // The flow ends before the unplug: send the full amount then, not at the next job.
    private static void PublishFlow(Kit kit, PitJob job, float flowed, float now, float end)
    {
        bool done = flowed >= job.Kg - 0.01f || kit.FuelKg <= 0.01f;
        if (now < kit.FuelPublishAt && now < end && !done) return;
        kit.FuelPublishAt = now + FuelPublishInterval;
        Publish(kit);
    }

    private bool CommitRearm(Kit kit, Aircraft r, PitJob job)
    {
        if (!SkywellStations.ValidRoster(r) || job.Station < 0 || job.Station >= r.weaponStations.Count) return false;
        WeaponStation station = r.weaponStations[job.Station];
        PitStation live = SkywellStations.Read(station, job.Station);
        if (live.Skip || live.Missing <= 0 || live.Belt != (job.Kind == PitJobKind.Cassette)) return false;
        if (!live.Belt && SkywellStations.NextEmpty(station).gameObject.activeSelf) return false;
        if (kit.Rounds <= 0)
        {
            kit.Flags |= PitFlags.MunitionStockOut;
            return false;
        }
        Player player = r.Player;
        float funds = player != null ? player.Allocation : 0f;
        int take = PitPlan.Afford(live, Mathf.Min(job.Rounds, SkywellMagazine.Payload(live)), ref funds, player == null);
        if (take <= 0) return false;
        var rounds = new int[r.weaponStations.Count];
        rounds[job.Station] = take;
        int before = station.GetAmmoTotal();
        r.RpcRearm(new RearmEventArgs { Rearmer = kit.Tanker, Stations = rounds });
        if (r.IsServerOnly && station.GetAmmoTotal() == before) station.Rearm(take);
        int delivered = station.GetAmmoTotal() - before;
        if (delivered <= 0) return false;
        if (player != null && live.CostPerRound > 0f) player.AddAllocation(-delivered * live.CostPerRound);
        kit.Rounds--;
        PitPrefs prefsOf = PrefsOf(r);
        prefsOf.Tally.Handoffs++;
        (prefsOf.Tally.PerStation ??= new int[32])[Mathf.Clamp(job.Station, 0, 31)]++;
        return true;
    }

    private bool HotBreakCheck(Kit kit, float now)
    {
        if (kit.Receiver == null || !SkywellTender.Serving(kit.State) || now < kit.NextHotCheck) return false;
        kit.NextHotCheck = now + HotBreakCheckInterval;
        if (!HostileInbound(kit.Receiver, kit.Tanker) && !HostileInbound(kit.Tanker, kit.Tanker)) return false;
        kit.HotUntil = now + HotFlagSeconds;

        Drop(kit, PitRelease.HotBreak);
        return true;
    }

    private static bool HostileInbound(Unit host, Aircraft tanker)
    {
        ThreatScan.Inbound(host, inbound);
        Vector3 hostVelocity = host.rb != null ? host.rb.linearVelocity : Vector3.zero;
        foreach (Missile m in inbound)
        {
            if (m.NetworkHQ == tanker.NetworkHQ) continue;
            Vector3 velocity = m.rb != null ? m.rb.linearVelocity : m.transform.forward * m.speed;
            if (PitPlan.TimeToImpact(host.transform.position, hostVelocity, m.transform.position, velocity) < PitPlan.HotBreakTti) return true;
        }
        return false;
    }
}

// Fuel goes into the receiver's tanks on the peer that simulates them: the server for its own and AI aircraft, the
// owner for a remote player (OwnerSync, from the broadcast view).
internal static class SkywellFuel
{
    private static uint syncTanker;
    private static float synced;

    // Raises every tank towards the aircraft's selected fuel level, each by its share of the room left, the way the
    // game's own refuel fills all tanks to one ratio. Returns the kilograms that went in (a leaking tank takes none).
    internal static float Add(Aircraft a, float kg)
    {
        if (a == null || kg <= 0f) return 0f;
        float target = Mathf.Clamp01(a.fuelLevel), room = 0f;
        List<FuelTank> tanks = a.GetFuelTanks();
        foreach (FuelTank t in tanks) room += Mathf.Max(0f, target * t.GetCapacity() - t.GetLevel());
        if (room <= 0f) return 0f;
        float share = Mathf.Min(1f, kg / room), added = 0f;
        foreach (FuelTank t in tanks)
        {
            float capacity = t.GetCapacity(), level = t.GetLevel(), add = share * Mathf.Max(0f, target * capacity - level);
            if (capacity > 0f && add > 0f && t.Refuel((level + add) / capacity)) added += add;
        }
        return added;
    }

    internal static void OwnerSync(SkywellView v)
    {
        if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled || !me.LocalSim) return;
        if (v.Receiver != me.persistentID.Id || v.State != TenderState.Service)
        {
            if (v.Tanker == syncTanker) syncTanker = 0;
            return;
        }
        if (v.Tanker != syncTanker || v.FuelGiven < synced)
        {
            syncTanker = v.Tanker;
            synced = 0f;
        }
        if (v.FuelGiven - synced < 1f) return;
        Add(me, v.FuelGiven - synced);
        synced = v.FuelGiven;
    }

    internal static void ResetForScene()
    {
        syncTanker = 0;
        synced = 0f;
    }
}
