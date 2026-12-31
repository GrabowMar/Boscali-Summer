using BoscaliSummer.Core.Math;
using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed partial class SkywellHud : MonoBehaviour, ISceneService
{
    private const string Owner = "vanguard.skywell";
    private const string Channel = "vg.skywell";
    private const float CueRange = 800f;
    private const float Refresh = 0.2f;

    private HudLineHandle line;
    private float next;
    private uint serving;
    private float engageFrom = 1f;

    private static void ReleaseLine(ref HudLineHandle handle)
    {
        handle?.Release();
        handle = null;
    }

    private void ReleaseAllLines()
    {
        ReleaseLine(ref line);
        ReleaseLine(ref pitLine);
    }

    public void ResetForScene()
    {
        ReleaseAllLines();
        lastFlags.Clear();
        serving = 0;
        pitAvailable = false;
        slots.Clear();
        slotSignature = 0;
        priority = -1;
        order = 0;
        orderOwner = null;
    }

    private void OnDestroy() => ResetForScene();

    public bool Carried => Local(out Aircraft a) && SkywellBoard.KitStation(a) != null;

    public bool Deployed => Local(out Aircraft a) && SkywellBoard.Views.TryGetValue(a.persistentID.Id, out SkywellView v) && v.Active;

    public string Stock
    {
        get
        {
            if (!Local(out Aircraft a)) return "";
            return SkywellBoard.Views.TryGetValue(a.persistentID.Id, out SkywellView v)
                ? $"FUEL {v.FuelKg / 1000f:0.0}T  {PitCopy.Rounds(v.Rounds)}"
                : $"FUEL {SkywellService.StockKg(a) / 1000f:0.0}T  {PitCopy.Rounds(SkywellMagazine.Rounds)}";
        }
    }

    public void Toggle()
    {
        if (Local(out Aircraft a) && SkywellBoard.KitStation(a) != null) SkywellNet.RequestToggle(a);
    }

    private static bool Local(out Aircraft a)
    {
        if (MissionProfile.AllowsModule("vanguard") && GameManager.GetLocalAircraft(out a) && a != null && !a.disabled) return true;
        a = null;
        return false;
    }

    private void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + Refresh;
        if (!HudBus.Bound) return;
        if (!MissionProfile.AllowsModule("vanguard"))
        {
            pitAvailable = false;
            ReleaseAllLines();
            return;
        }
        VanguardHudFeeds.DeclareChannel(Channel, "SKYWELL");
        bool shown = false;
        pitAvailable = false;
        if (Local(out Aircraft me))
        {
            if (me != orderOwner) NewAircraft(me);
            if (SkywellBoard.KitStation(me) != null) shown = Tanker(me);
            else
            {
                shown = Receiver(me);
                RefreshSlots(me);
            }
        }
        if (!shown) ReleaseAllLines();
    }

    private HudLineHandle Line() => line ??= VanguardHudFeeds.Acquire(Owner, Channel, "status");

    private HudLineHandle PitLine() => pitLine ??= VanguardHudFeeds.Acquire(Owner, Channel, "pit");

    private bool Tanker(Aircraft me)
    {
        bool known = SkywellBoard.Views.TryGetValue(me.persistentID.Id, out SkywellView v);
        if (known) Edges(v, true, me);
        WeaponStation selected = me.weaponManager != null ? me.weaponManager.currentWeaponStation : null;
        if (!v.Active && (selected == null || selected != SkywellBoard.KitStation(me))) return false;
        float fuel = known ? v.FuelKg : SkywellService.StockKg(me);
        int rounds = known ? v.Rounds : SkywellMagazine.Rounds;
        string stock = fuel > 0f || rounds > 0 ? $"FUEL {fuel / 1000f:0.0} t  ·  {PitCopy.Rounds(rounds)}" : "STOCK DEPLETED";
        float speed = SkywellBoard.TankerVelocity(me).magnitude;
        float margin = SkywellBoard.SpeedMargin(me);
        if (!v.Active)
        {
            float deploySpeed = SkywellZone.AutoReelSpeed + margin;
            string cue = me.radarAlt < SkywellZone.DeployAltitude ? "CLIMB ABOVE " + UnitConverter.AltitudeReading(SkywellZone.DeployAltitude) + " AGL"
                : speed > deploySpeed ? "SLOW BELOW " + UnitConverter.SpeedReading(deploySpeed) : "FIRE TO DEPLOY";
            Line()?.Set(HudTone.Info, "SKYWELL  STOWED", cue + "  ·  " + stock, 0f);
            return true;
        }
        if ((v.Flags & PitFlags.AutoReel) != 0)
            Line()?.Set(HudTone.Warning, "SKYWELL  TETHER REELING IN", stock, 0f);
        else if (v.State == TenderState.Deploying || v.State == TenderState.Stowing)
            Line()?.Set(HudTone.Caution, v.State == TenderState.Deploying ? "SKYWELL  DEPLOYING" : "SKYWELL  STOWING", stock,
                Mathf.Clamp01(v.StateAge / SkywellTender.DeploySeconds));
        else if ((v.Flags & PitFlags.OverSpeed) != 0)
            Line()?.Set(HudTone.Warning, "SKYWELL  TETHER LIMIT  " + UnitConverter.SpeedReading(speed),
                "SLOW TO " + UnitConverter.SpeedReading(SkywellZone.MaxTankerSpeed + margin) + "  ·  REELS IN ABOVE " + UnitConverter.SpeedReading(SkywellZone.AutoReelSpeed + margin), 0f);
        else if ((v.Flags & PitFlags.HotBreak) != 0)
            Line()?.Set(HudTone.Warning, "SKYWELL  HOT BREAK", "SERVICE PAUSED  ·  " + stock, 0f);
        else if (v.Receiver == 0)
            Line()?.Set(HudTone.Info, (v.Flags & PitFlags.ZoneLost) != 0 ? "SKYWELL  ZONE LOST" : v.State == TenderState.Return ? "SKYWELL  TENDER RETURNING" : "SKYWELL  DEPLOYED  ·  AWAITING RECEIVER", stock, 0f);
        else if (v.State == TenderState.Service)
        {
            Aircraft receiver = SkywellBoard.Resolve(v.Receiver);
            string who = receiver != null ? receiver.unitName : "RECEIVER";
            string tender = v.Job == PitJobKind.None ? null
                : $"JOB {v.JobIndex + 1}/{v.JobCount}  ·  {(v.Job == PitJobKind.Fuel ? $"FUEL {PitCopy.Kg(v.FuelGiven)}/{PitCopy.Kg(v.FuelWant)} KG" : "STA " + (v.JobStation + 1))}";
            Line()?.Set(HudTone.Caution, "SKYWELL  SERVING  " + who, Join(tender, stock), TankerJobProgress(v));
        }
        else
            Line()?.Set(HudTone.Caution, v.State == TenderState.Approach ? "SKYWELL  TENDER TO RECEIVER" : "SKYWELL  TENDER ON STATION", stock, 0f);
        return true;
    }

    private bool Receiver(Aircraft me)
    {
        uint id = me.persistentID.Id;
        foreach (SkywellView v in SkywellBoard.Views.Values)
            if (v.Receiver == id && SkywellTender.Serving(v.State)) return pitAvailable = Served(me, v);
        if (serving != 0)
        {
            SkywellBoard.Views.TryGetValue(serving, out SkywellView gone);
            byte why = gone.Released == id ? gone.ReleaseKind : PitRelease.None;
            // Fuel that flowed before a break stays delivered: report it with the reason.
            if (why != PitRelease.None) lastFuelGiven = gone.FuelGiven;
            if (why == PitRelease.HotBreak)
            {
                Notice("SKYWELL  HOT BREAK  MISSILE INBOUND", HudTone.Warning);
                FinishJob(me);
                SkywellBoard.HotLockUntil = Time.timeSinceLevelLoad + SkywellService.HotBreakCooldown;
            }
            else if (why == PitRelease.ZoneLost)
            {
                Notice("SKYWELL  ZONE LOST", HudTone.Warning);
                FinishJob(me);
            }
            else if (why == PitRelease.Served)
            {
                FinishJob(me);
                if ((gone.Flags & PitFlags.Nothing) != 0) Notice("SKYWELL  NO SERVICE AVAILABLE", HudTone.Caution);
                else if ((gone.Flags & PitFlags.Unfilled) != 0) Notice("SKYWELL  SERVICE INCOMPLETE", HudTone.Caution);
                else Notice($"SKYWELL  SERVICE COMPLETE  {gone.PitTenths / 10f:0.0} s", HudTone.Info);
            }
            else Notice("SKYWELL  CONTACT LOST", HudTone.Info);
            lastFlags.Remove(serving);
            serving = 0;
            priority = -1;
            ReleaseLine(ref pitLine);
        }
        return Approach(me);
    }

    private bool Served(Aircraft me, SkywellView v)
    {
        Aircraft tanker = SkywellBoard.Resolve(v.Tanker);
        if (tanker == null) return false;
        float gap = SkywellVisuals.TenderGap(v.Tanker);
        if (serving != v.Tanker)
        {
            serving = v.Tanker;
            engageFrom = Mathf.Max(gap, 1f);
            ResetStop();
            if (SkywellService.ReservedTanker(me) == null) order = (byte)v.Order;
        }
        Edges(v, false, me);
        SkywellBoard.Rel(tanker, me, out Vector3 rel, out float relSpeed, out float relForward, out float roll);
        if ((v.Flags & PitFlags.Paused) != 0 || !SkywellZone.Contains(rel, relSpeed, roll))
        {
            string cue = (v.Flags & PitFlags.OverSpeed) != 0 ? "TANKER TOO FAST" : SkywellZone.Director(rel, relSpeed, relForward, roll, UnitConverter.DistanceReading);
            Line()?.Set(HudTone.Warning, "SKYWELL  SERVICE PAUSED", cue, 0f);
            ReleaseLine(ref pitLine);
            return true;
        }
        switch (v.State)
        {
            case TenderState.Approach:
                Line()?.Set(HudTone.Caution, "SKYWELL  HOLD STEADY", gap < 90f ? "TENDER " + UnitConverter.DistanceReading(gap) : "TENDER INBOUND",
                    Mathf.Clamp01(1f - gap / engageFrom));
                break;
            case TenderState.Station:
                Line()?.Set(HudTone.Caution, "SKYWELL  TENDER ON STATION", "HOLD STEADY", 1f);
                break;
            default:
                PitJobLines(me, v);
                break;
        }
        return true;
    }

    private bool Approach(Aircraft me)
    {
        Aircraft assigned = SkywellService.ReservedTanker(me);
        if (assigned != null)
        {
            pitAvailable = true;
            float speed = AircraftCapabilityState.Skywell.ServiceSpeed(assigned);
            float distance = Vector3.Distance(me.transform.position, SkywellBoard.Anchor(assigned));
            string cue = me.radarAlt < SkywellZone.DeployAltitude ? "CLIMB ABOVE " + UnitConverter.AltitudeReading(SkywellZone.DeployAltitude) + " AGL" :
                me.speed >= speed ? "SLOW BELOW " + UnitConverter.SpeedReading(speed) : "HOLD COURSE AND SPEED";
            Line()?.Set(HudTone.Info, "SKYWELL  WINGMAN JOINING  " + UnitConverter.DistanceReading(distance), cue + "  ·  FUEL AND STORES", 0f);
            return true;
        }
        Aircraft best = null;
        float bestDist = CueRange;
        SkywellView bestView = default;
        float waitingDist = CueRange;
        SkywellView waitingView = default;
        foreach (SkywellView v in SkywellBoard.Views.Values)
        {
            if (!v.Active) continue;
            Aircraft tanker = SkywellBoard.Resolve(v.Tanker);
            if (tanker == null || tanker.disabled || tanker == me || tanker.NetworkHQ != me.NetworkHQ) continue;
            float d = Vector3.Distance(me.transform.position, SkywellBoard.Anchor(tanker));
            if (d >= CueRange) continue;
            pitAvailable = true;
            bool open = SkywellTender.Flying(v.State) && v.Receiver == 0 && (v.Flags & (PitFlags.AutoReel | PitFlags.OverSpeed | PitFlags.HotBreak)) == 0;
            if (open && d < bestDist)
            {
                bestDist = d;
                best = tanker;
                bestView = v;
            }
            else if (!open && d < waitingDist)
            {
                waitingDist = d;
                waitingView = v;
            }
        }
        if (best == null)
        {
            if (waitingDist >= CueRange) return false;
            string reason = (waitingView.Flags & PitFlags.HotBreak) != 0 ? "HOT BREAK"
                : (waitingView.Flags & PitFlags.AutoReel) != 0 || waitingView.State == TenderState.Stowing ? "TETHER REELING IN"
                : (waitingView.Flags & PitFlags.OverSpeed) != 0 ? "TANKER TOO FAST"
                : waitingView.State == TenderState.Deploying ? "TENDER DEPLOYING" : "RECEIVER ON STATION";
            Line()?.Set(HudTone.Caution, "SKYWELL  STAND BY", reason + "  ·  KEEP CLEAR", 0f);
            return true;
        }
        SkywellBoard.Rel(best, me, out Vector3 rel, out float relSpeed, out float relForward, out float roll);
        if (SkywellZone.Contains(rel, relSpeed, roll))
        {
            float lockLeft = SkywellBoard.HotLockUntil - Time.timeSinceLevelLoad;
            float waitLeft = bestView.CooldownLeft(me.persistentID.Id);
            bool needs = SkywellService.NeedsService((PitOrder)order, bestView.FuelKg, bestView.Rounds, me);
            if (lockLeft > 0f)
                Line()?.Set(HudTone.Warning, "SKYWELL  HOT BREAK  CLEARING", "RE-ENTER IN " + Mathf.CeilToInt(lockLeft) + " s", 0f);
            else if (needs && waitLeft > 0.5f)
                Line()?.Set(HudTone.Caution, "SKYWELL  SERVICE IN " + Mathf.CeilToInt(waitLeft) + " s", "STAND BY  ·  ORDER " + OrderWord(), 0f);
            else if (needs)
                Line()?.Set(HudTone.Warning, "SKYWELL  HOLD STEADY", "IN ZONE  ·  ORDER " + OrderWord(), 1f);
            else
                Line()?.Set(HudTone.Info, "SKYWELL  IN ZONE", "NOTHING TO SERVE  ·  ORDER " + OrderWord(), 1f);
            return true;
        }
        Line()?.Set(HudTone.Info, "SKYWELL  TANKER  " + UnitConverter.DistanceReading(bestDist), SkywellZone.Director(rel, relSpeed, relForward, roll, UnitConverter.DistanceReading),
            Mathf.Clamp01(1f - ((rel - SkywellZone.Tow).magnitude - SkywellZone.Radius) / (CueRange - SkywellZone.Radius)));
        return true;
    }

    private void Notice(string text, HudTone tone) => HudBus.Notice(Channel, tone, text);

    internal static void Caution(string text) => HudBus.Notice(Channel, HudTone.Caution, text);

    private static string Join(string a, string b) => a == null ? b : b == null ? a : a + "  ·  " + b;
}

internal sealed partial class SkywellHud
{
    private const int MaxSlots = 8;

    private struct Slot
    {
        public int Index;
        public string Label, Status, StatusFirst;
    }

    private HudLineHandle pitLine;
    private bool pitAvailable;
    private byte order;
    private int priority = -1;
    private readonly List<Slot> slots = new List<Slot>(MaxSlots);
    private int slotSignature;
    private Aircraft orderOwner;
    private readonly Dictionary<uint, ushort> lastFlags = new Dictionary<uint, ushort>();
    private readonly Dictionary<int, int> runMissing = new Dictionary<int, int>();

    private PitJobKind jobKind;
    private byte jobStation, jobIndex;
    // FuelGiven when the current fuel job began, and the latest value seen.
    private float jobKg, lastFuelGiven;
    private int missingBefore;

    private string OrderWord() => order == 1 ? "FUEL" : order == 2 ? "MUNITIONS" : "BOTH";

    private void ResetStop()
    {
        jobKind = PitJobKind.None;
        jobIndex = 0;
        jobKg = 0f;
        runMissing.Clear();
    }

    private void PitJobLines(Aircraft me, SkywellView v)
    {
        lastFuelGiven = v.FuelGiven;
        if (v.Job != jobKind || v.JobStation != jobStation || v.JobIndex != jobIndex)
        {
            if (v.JobIndex > jobIndex) CommitNotice(me);
            jobKind = v.Job;
            jobStation = v.JobStation;
            jobIndex = v.JobIndex;
            if (v.Job == PitJobKind.Fuel) jobKg = v.FuelGiven;
            else if (v.Job != PitJobKind.None)
            {
                int missing = MissingAt(me, v.JobStation);
                missingBefore = missing;
                if (!runMissing.TryGetValue(v.JobStation, out int began) || missing > began) runMissing[v.JobStation] = missing;
            }
        }
        float total = Mathf.Max(v.JobTenths / 10f, 0.1f), elapsed = v.StateAge;
        float left = Mathf.Max(0f, total - elapsed), bar = Mathf.Clamp01(elapsed / total);
        if (v.Job == PitJobKind.Fuel)
        {
            // Server-counted kilograms; the receiver's tanks lag them by one update at most.
            float want = Mathf.Max(1f, v.FuelWant - jobKg), given = Mathf.Clamp(v.FuelGiven - jobKg, 0f, want);
            string phase = given < 1f ? "BOOM CONTACT" : given >= want - 0.5f ? "DISCONNECT" : $"{PitPlan.FuelFlowKgS:0} KG/S";
            Line()?.Set(HudTone.Caution, $"SKYWELL  FUEL  {PitCopy.Kg(given)} / {PitCopy.Kg(want)} KG", $"{phase}  ·  {left:0} s", given / want);
        }
        else
        {
            int missing = MissingAt(me, v.JobStation);
            string title = $"SKYWELL  HANDOFF STA {v.JobStation + 1}";
            if (v.Job == PitJobKind.Cassette) Line()?.Set(HudTone.Caution, title, $"{StationName(me, v.JobStation)}  ·  CASSETTE  ·  {missing} SHORT", bar);
            else
            {
                runMissing.TryGetValue(v.JobStation, out int began);
                int of = Mathf.Max(began, 1);
                Line()?.Set(HudTone.Caution, title, $"{StationName(me, v.JobStation)}  {Mathf.Clamp(of - missing + 1, 1, of)}/{of}  ·  {left:0.0} s", bar);
            }
        }
        PitLine()?.Set(HudTone.Info, PitCopy.Pips(v.JobIndex, v.JobCount) + "  JOB " + Mathf.Min(v.JobIndex + 1, v.JobCount) + "/" + v.JobCount, null, 0f);
    }

    private void FinishJob(Aircraft me)
    {
        if (jobKind == PitJobKind.None) return;
        CommitNotice(me);
        jobKind = PitJobKind.None;
    }

    private void CommitNotice(Aircraft me)
    {
        if (jobKind == PitJobKind.Fuel)
        {
            float added = lastFuelGiven - jobKg;
            if (added >= 1f) Notice($"SKYWELL  FUEL +{PitCopy.Kg(added)} KG", HudTone.Info);
        }
        else if (jobKind == PitJobKind.Handoff || jobKind == PitJobKind.Cassette)
        {
            int added = missingBefore - MissingAt(me, jobStation);
            if (added > 0) Notice($"SKYWELL  STA {jobStation + 1}  {StationName(me, jobStation)}  +{added}", HudTone.Info);
        }
    }

    private void Edges(SkywellView v, bool tanker, Aircraft me)
    {
        lastFlags.TryGetValue(v.Tanker, out ushort was);
        int rose = v.Flags & ~was;
        lastFlags[v.Tanker] = v.Flags;
        if (tanker && (rose & PitFlags.HotBreak) != 0) Notice("SKYWELL  HOT BREAK  MISSILE INBOUND", HudTone.Warning);
        if ((rose & PitFlags.Nothing) != 0) Notice("SKYWELL  NOTHING TO SERVE", HudTone.Caution);
        if ((rose & PitFlags.FuelStockOut) != 0) Notice("SKYWELL  TENDER FUEL EMPTY", HudTone.Caution);
        if ((rose & PitFlags.Unfilled) != 0) Notice("SKYWELL  HANDOFF INCOMPLETE", HudTone.Caution);
        if ((rose & PitFlags.MunitionStockOut) != 0) Notice("SKYWELL  MAGAZINE EMPTY", HudTone.Caution);
        if ((rose & PitFlags.Capped) != 0) Notice("SKYWELL  PIT STOP CAPPED  FLY THE ZONE AGAIN", HudTone.Caution);
        if (!tanker) return;
        if ((rose & PitFlags.ZoneLost) != 0) Notice("SKYWELL  ZONE LOST", HudTone.Warning);
        if ((rose & PitFlags.Refused) != 0)
            Notice(me != null && me.radarAlt < SkywellZone.DeployAltitude ? "SKYWELL  DEPLOY ABOVE " + UnitConverter.AltitudeReading(SkywellZone.DeployAltitude)
                : SkywellCargo.RampBlocked(me) ? "SKYWELL  RAMP BLOCKED  ·  DROP THE CARGO AFT FIRST" : "SKYWELL  TOO FAST TO DEPLOY", HudTone.Caution);
        if ((rose & PitFlags.AutoReel) != 0) Notice("SKYWELL  REELING IN  " + (me != null && me.radarAlt < SkywellZone.StowAltitude ? "TOO LOW" : "TOO FAST"), HudTone.Warning);
    }

    private static float TankerJobProgress(SkywellView v) =>
        v.Job == PitJobKind.None ? 0f : Mathf.Clamp01((v.JobIndex + Mathf.Clamp01(v.StateAge / Mathf.Max(v.JobTenths / 10f, 0.1f))) / Mathf.Max(v.JobCount, 1));

    private static int MissingAt(Aircraft a, int station) =>
        a.weaponStations != null && station >= 0 && station < a.weaponStations.Count && a.weaponStations[station] != null
            ? Mathf.Max(0, a.weaponStations[station].FullAmmo - a.weaponStations[station].GetAmmoTotal()) : 0;

    private static string StationName(Aircraft a, int station) =>
        a.weaponStations != null && station >= 0 && station < a.weaponStations.Count ? SkywellStations.Describe(a.weaponStations[station]) : "STATION";

    private void NewAircraft(Aircraft me)
    {
        orderOwner = me;
        order = 0;
        priority = -1;
        serving = 0;
        lastFlags.Clear();
        ResetStop();
        ReleaseLine(ref pitLine);
        slots.Clear();
        slotSignature = 0;
    }

    private void RefreshSlots(Aircraft me)
    {
        if (!pitAvailable || me.weaponStations == null)
        {
            slots.Clear();
            slotSignature = 0;
            return;
        }
        int signature = me.GetInstanceID();
        for (int i = 0; i < me.weaponStations.Count; i++)
        {
            WeaponStation s = me.weaponStations[i];
            if (SkywellStations.Read(s, i).Missing <= 0) continue;
            signature = signature * 31 + i * 1009 + s.GetAmmoTotal() * 17 + s.FullAmmo;
        }
        if (signature == slotSignature) return;
        slotSignature = signature;
        slots.Clear();
        for (int i = 0; i < me.weaponStations.Count && slots.Count < MaxSlots; i++)
        {
            WeaponStation s = me.weaponStations[i];
            if (SkywellStations.Read(s, i).Missing <= 0) continue;
            string status = "x" + s.GetAmmoTotal() + "/" + s.FullAmmo;
            slots.Add(new Slot { Index = i, Label = SkywellStations.Describe(s), Status = status, StatusFirst = status + " FIRST" });
        }
    }

    private int SlotOf(int station)
    {
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].Index == station) return i;
        return -1;
    }

    public bool PitAvailable => pitAvailable;

    public byte PitMode => order;

    public void SetPitMode(byte mode)
    {
        if (mode > (byte)PitOrder.Munitions) return;
        order = mode;
        Notice("SKYWELL  ORDER  " + PitCopy.OrderLabel((PitOrder)mode), HudTone.Info);
        Push();
    }

    public int PitStationCount => slots.Count;

    public int PitStationAt(int slot) => slot >= 0 && slot < slots.Count ? slots[slot].Index : -1;

    public string PitStationLabel(int station)
    {
        int at = SlotOf(station);
        if (at >= 0) return slots[at].Label;

        return Local(out Aircraft a) && a.weaponStations != null && station >= 0 && station < a.weaponStations.Count
            ? SkywellStations.Describe(a.weaponStations[station]) : "";
    }

    public string PitStationStatus(int station)
    {
        int at = SlotOf(station);
        return at < 0 ? "" : station == priority ? slots[at].StatusFirst : slots[at].Status;
    }

    public void PrioritiseStation(int station)
    {
        priority = station >= 0 ? station : -1;
        Notice(priority >= 0 ? $"SKYWELL  HANDOFF FIRST  STA {priority + 1}" : "SKYWELL  ORDER  AUTO", HudTone.Info);
        Push();
    }

    private void Push()
    {
        if (Local(out Aircraft a)) SkywellNet.RequestOrder(a, order, priority);
    }
}

internal sealed class SkywellScopeFeed : MonoBehaviour, ISceneService
{
    private const float CueRange = 800f;
    private ScopeProvider<DockScope> provider;
    private GaugeProvider gauge;
    private Aircraft trackedReceiver, namedTanker;
    private uint trackedTanker;
    private bool transferSeen;
    private int roundsAtStart, jobIndex = -1, jobStation = -1;
    private PitJobKind jobKind;
    private string tankerName, jobName = "";
    private int gaugeKey = int.MinValue;
    private string gaugeText = "", gaugeSub = "";
    private bool gaugeImperial;

    private void Awake()
    {
        provider = Read;
        gauge = ReadGauge;
        ScopeBus.Register(provider);
        ScopeBus.RegisterGauge("sky", gauge);
    }

    private void OnDestroy()
    {
        ScopeBus.Unregister(provider);
        ScopeBus.UnregisterGauge("sky", gauge);
    }

    public void ResetForScene()
    {
        trackedReceiver = namedTanker = null;
        trackedTanker = 0;
        transferSeen = false;
        jobIndex = jobStation = -1;
        jobKind = PitJobKind.None;
        jobName = "";
        gaugeKey = int.MinValue;
    }

    private bool Read(out DockScope d)
    {
        d = default;
        if (!MissionProfile.AllowsModule("vanguard") || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled || SkywellBoard.KitStation(me) != null) return false;
        uint id = me.persistentID.Id;
        SkywellView view = default;
        Aircraft tanker = null;
        bool serving = false, served = false;
        foreach (SkywellView v in SkywellBoard.Views.Values)
            if (v.Receiver == id) { view = v; tanker = SkywellBoard.Resolve(v.Tanker); serving = true; break; }
        if (!serving)
            foreach (SkywellView v in SkywellBoard.Views.Values)
                if (v.Released == id && v.ReleaseKind == PitRelease.Served && v.StateAge < 8f)
                { view = v; tanker = SkywellBoard.Resolve(v.Tanker); served = true; break; }
        if (tanker == null)
        {
            float best = CueRange;
            foreach (SkywellView v in SkywellBoard.Views.Values)
            {
                if (!v.Active || v.Receiver != 0) continue;
                Aircraft t = SkywellBoard.Resolve(v.Tanker);
                if (t == null || t.disabled || t == me || t.NetworkHQ != me.NetworkHQ) continue;
                float distance = Vector3.Distance(me.transform.position, SkywellBoard.Anchor(t));
                if (distance < best) { best = distance; tanker = t; view = v; }
            }
        }
        if (tanker == null || tanker.disabled) { trackedTanker = 0; return false; }

        SkywellBoard.Rel(tanker, me, out Vector3 rel, out float speed, out float forward, out float roll);
        Vector3 error = rel - SkywellZone.HoldSlot;
        bool inside = SkywellZone.Contains(rel, speed, roll);
        bool available = SkywellTender.Flying(view.State) && (view.Flags & (PitFlags.AutoReel | PitFlags.HotBreak | PitFlags.OverSpeed)) == 0;
        bool ready = inside && (serving || available);
        int rounds = 0, full = 0;
        if (me.weaponStations != null)
            foreach (WeaponStation station in me.weaponStations)
                if (!SkywellStations.Skip(station)) { rounds += station.GetAmmoTotal(); full += station.FullAmmo; }

        if (trackedReceiver != me || trackedTanker != view.Tanker || (!serving && !served))
        {
            trackedReceiver = me;
            trackedTanker = view.Tanker;
            transferSeen = false;
            jobIndex = -1;
        }
        if (serving && view.State == TenderState.Service)
        {
            if (!transferSeen)
            {
                roundsAtStart = rounds;
                transferSeen = true;
            }
            if (jobIndex != view.JobIndex || jobKind != view.Job || jobStation != view.JobStation)
            {
                jobIndex = view.JobIndex;
                jobKind = view.Job;
                jobStation = view.JobStation;
                jobName = view.Job == PitJobKind.Fuel ? "FUEL"
                    : view.Job == PitJobKind.None ? "SERVICE" : "HANDOFF STA " + (view.JobStation + 1);
            }
        }
        else if (serving) { transferSeen = false; jobIndex = -1; }

        d.ServiceZone = true;
        d.ZoneReady = ready;
        d.Docked = serving;
        d.Phase = served ? DockPhase.Served : serving && view.State == TenderState.Service ? DockPhase.Transfer
            : serving || ready ? DockPhase.Engage : error.magnitude <= SkywellZone.Radius ? DockPhase.Capture : DockPhase.Cue;
        d.Tanker = TankerName(tanker);
        d.RelX = error.x; d.RelY = error.y; d.RelZ = error.z;
        d.RangeM = error.magnitude;
        d.ClosureMps = forward;
        d.CueM = CueRange;
        d.CaptureM = SkywellZone.Radius;
        d.EngageM = SkywellZone.Radius;
        d.MaxClosingMps = SkywellZone.MaxRelSpeed;
        d.Fuel = Mathf.Clamp01(me.GetFuelLevel());
        d.FuelTarget = Mathf.Clamp01(Mathf.Max(me.fuelLevel, d.Fuel));
        d.FuelNeedKg = SkywellService.FuelNeedKg(me);
        d.Ammo = rounds; d.AmmoFull = full;
        Vector3 toTanker = SkywellBoard.Anchor(tanker) - me.transform.position;
        d.TankerBearingDeg = Vector3.SignedAngle(new Vector3(me.transform.forward.x, 0f, me.transform.forward.z), new Vector3(toTanker.x, 0f, toTanker.z), Vector3.up);
        d.JobName = jobName;
        if (d.Phase == DockPhase.Transfer)
            d.TransferT = Mathf.Clamp01(view.StateAge / Mathf.Max(view.JobTenths / 10f, 0.1f));
        if (served)
        {
            d.TransferT = 1f;
            d.HasMoved = transferSeen;
            d.MovedFuelKg = transferSeen ? view.FuelGiven : 0f;
            d.MovedRounds = transferSeen ? Mathf.Max(0, rounds - roundsAtStart) : 0;
        }
        d.HasStock = true;
        d.StockFuelKg = view.FuelKg;
        d.StockFuelMaxKg = SkywellService.StockKg(tanker);
        d.StockRounds = view.Rounds;
        return true;
    }

    private string TankerName(Aircraft tanker)
    {
        if (!ReferenceEquals(tanker, namedTanker))
        {
            namedTanker = tanker;
            tankerName = string.IsNullOrWhiteSpace(tanker.unitName) ? "SKYWELL" : tanker.unitName.Trim().ToUpperInvariant();
        }
        return tankerName;
    }

    private bool ReadGauge(out GaugeSpec spec)
    {
        spec = default;
        if (!MissionProfile.AllowsModule("vanguard") || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled || SkywellBoard.KitStation(me) == null) return false;
        if (!SkywellBoard.Views.TryGetValue(me.persistentID.Id, out SkywellView v) || !v.Active) return false;
        bool imperial = PlayerSettings.unitSystem != PlayerSettings.UnitSystem.Metric;
        int key = (int)(v.FuelKg / 10f) * 10 + v.Rounds;
        if (key != gaugeKey || imperial != gaugeImperial)
        {
            gaugeKey = key; gaugeImperial = imperial;
            gaugeText = Mass(v.FuelKg, imperial);
            gaugeSub = PitCopy.Rounds(v.Rounds);
        }
        spec = new GaugeSpec { Id = "sky", Label = "SKYWELL", Kind = GaugeKind.Bar, Value = Mathf.Clamp01(v.FuelKg / SkywellService.StockKg(me)), Text = gaugeText, Sub = gaugeSub, Tone = ScopeTone.Ink, Rank = 5 };
        return true;
    }

    private static string Mass(float kg, bool imperial) => imperial ? (int)(Mathf.Round(kg * 2.20462f / 100f) * 100f) + " LB" : (int)(Mathf.Round(kg / 10f) * 10f) + " KG";
}

[DefaultExecutionOrder(1000)]
internal sealed partial class SkywellVisuals : MonoBehaviour, ISceneService
{
    private const int StageTow = -1, StageBelly = 0, StageFuel = 1, StageStation = 2;
    private const float Leash = SkywellZone.MaxTether + 10f;
    private const int TetherPoints = 16;
    private const float RampOpenSeconds = 2.5f;

    private sealed class Joint
    {
        public readonly Transform T;
        public readonly Vector3 Pos;
        public readonly Quaternion Rot;
        public readonly Vector3 Scale;
        public readonly Quaternion ParentRot0;

        public Joint(Transform t)
        {
            T = t;
            Pos = t != null ? t.localPosition : Vector3.zero;
            Rot = t != null ? t.localRotation : Quaternion.identity;
            Scale = t != null ? t.localScale : Vector3.one;
            ParentRot0 = t != null && t.parent != null ? t.parent.rotation : Quaternion.identity;
        }

        public bool Ok => T != null;

        public void Reset()
        {
            if (T == null) return;
            T.SetLocalPositionAndRotation(Pos, Rot);
            T.localScale = Scale;
        }

        public Vector3 Axis(Quaternion body0, Vector3 bodyAxis) => Quaternion.Inverse(ParentRot0) * (body0 * bodyAxis);

        public void Hinge(Quaternion body0, Vector3 bodyAxis, float deg)
        {
            if (T != null) T.localRotation = Quaternion.AngleAxis(deg, Axis(body0, bodyAxis)) * Rot;
        }
    }

    private sealed class Rig
    {
        public Aircraft Tanker;
        public Joint Deck, Winch, Tender, WingL, WingR, Magazine;
        public Joint FuelBase, FuelBoom, FuelTele, Nozzle, LoadBase, LoadUpper, LoadFore, Gripper;
        public readonly Joint[] Nacelles = new Joint[4], Fans = new Joint[4], Rounds = new Joint[SkywellMagazine.Rounds];
        public Transform TetherPoint, ExteriorAnchor;
        // A hold kit leaves over this ramp: the tender clears its lip and the tether runs over it.
        public CargoRamp Ramp;
        public bool RampHeld;
        // A hold pallet rolls aft to the ramp before the deck slides out (null for a kit store).
        public Transform Pallet;
        public float PalletRoll;
        public Joint[] All;
        public Quaternion Body0;
        public Quaternion K;
        public Quaternion TankerRot0;
        public bool UnderDeck;
        public int Colliders;
        public Vector3 FuelOff, LoadOff;
        public float Upper = SkywellRig.DefaultUpper, Lower = SkywellRig.DefaultLower, BoomLen = 1.8f, TeleMax = SkywellRig.TeleTravel;
        public float ArmReach => Upper + Lower;
        public float BoomReach => BoomLen + TeleMax;
        public readonly float[] SlotAngle = new float[SkywellMagazine.Rounds + 1];

        public bool Primed;
        public Vector3 PosLocal, VelLocal, TargetLocal;
        public Quaternion RotLocal = Quaternion.identity;
        public int TargetKey;
        public float Gap;

        public Aircraft PoseRx;
        public int PoseStage = StageTow, PoseStation;
        public Vector3 PoseRail;
        public Vector3 WantSmooth;
        public bool WantSmoothed;
        public float ArmClock;
        public bool ArmStowed = true;

        public float Tilt = SkywellTender.FoldedTilt, FanAngle, Swing, Reach, Unfold, MagAngle, TetherAvoid, TetherBlue, NextDoor;
        public float Speed;

        public TenderState LastState;
        public uint LastReceiver;
        public PitJobKind LastJob;
        public byte LastStation, LastIndex, LastRounds = SkywellMagazine.Rounds;
        public float CommitFlash = -10f;
        public int CarrySlot = -1;
        public readonly bool[] RoundShown = new bool[SkywellMagazine.Rounds];
        public SkywellGlow GlowDeck, GlowTender, GlowNozzle, GlowGripper;
        public readonly SkywellGlow[] GlowFans = new SkywellGlow[4];
        public LineRenderer Tether;

        public void Dispose()
        {
            if (Tether != null) UnityEngine.Object.Destroy(Tether.gameObject);
        }
    }

    internal static string Probe = "none";

    private readonly Dictionary<uint, Rig> rigs = new Dictionary<uint, Rig>();
    private readonly Dictionary<uint, float> unbuilt = new Dictionary<uint, float>();
    private readonly List<uint> gone = new List<uint>();
    private readonly HashSet<Aircraft> reinforcedRamps = new HashSet<Aircraft>();

    public void ResetForScene()
    {
        foreach (Rig rig in rigs.Values) rig.Dispose();
        rigs.Clear();
        unbuilt.Clear();
        reinforcedRamps.Clear();
        holds.Clear();
        Steered.Clear();
    }

    internal static float TenderGap(uint tanker) =>
        Instance != null && Instance.rigs.TryGetValue(tanker, out Rig rig) ? rig.Gap : 99f;

    internal static SkywellVisuals Instance { get; private set; }

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (Instance == this) Instance = null;
    }

    private void ReinforceRamps()
    {
        foreach (SkywellView v in SkywellBoard.Views.Values)
        {
            if (!v.Active) continue;
            Aircraft tanker = SkywellBoard.Resolve(v.Tanker);
            if (tanker == null || tanker.disabled || !tanker.LocalSim || !reinforcedRamps.Add(tanker)) continue;
            ReinforceCargoRamps(tanker);
        }
    }

    internal static void ReinforceCargoRamps(Aircraft tanker)
    {
        if (tanker == null || !tanker.LocalSim || tanker.partLookup == null) return;
        // Stock AeroPart.CreateRB unparents every jointed part, so a live ramp is never under the aircraft root.
        foreach (UnitPart unitPart in tanker.partLookup)
        foreach (CargoRamp ramp in unitPart != null ? unitPart.GetComponentsInChildren<CargoRamp>() : System.Array.Empty<CargoRamp>())
            if (ramp.rampPart is Component part && part != null)
                foreach (UnityEngine.Joint joint in part.GetComponents<UnityEngine.Joint>())
                {
                    joint.breakForce = float.PositiveInfinity;
                    joint.breakTorque = float.PositiveInfinity;
                }
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        float dt = Time.deltaTime;
        foreach (SkywellView v in SkywellBoard.Views.Values)
        {
            if (rigs.TryGetValue(v.Tanker, out Rig rig) && !rig.Tender.Ok)
            {
                rig.Dispose();
                rigs.Remove(v.Tanker);
                rig = null;
            }
            if (rig == null)
            {
                if (!v.Active) continue;
                if (unbuilt.TryGetValue(v.Tanker, out float retry) && Time.time < retry) continue;
                rig = Build(SkywellBoard.Resolve(v.Tanker));
                if (rig == null)
                {
                    unbuilt[v.Tanker] = Time.time + 5f;
                    continue;
                }
                rigs[v.Tanker] = rig;
            }
            Pose(rig, v, dt);
        }
        gone.Clear();
        foreach (KeyValuePair<uint, Rig> pair in rigs)
            if (pair.Value.Tanker == null || !SkywellBoard.Views.ContainsKey(pair.Key)) gone.Add(pair.Key);
        for (int i = 0; i < gone.Count; i++)
        {
            rigs[gone[i]].Dispose();
            rigs.Remove(gone[i]);
        }
    }

    private static Transform Find(Dictionary<string, Transform> names, string name) =>
        names.TryGetValue(name, out Transform t) ? t : null;

    private static Rig Build(Aircraft tanker)
    {
        if (tanker == null) return null;
        Transform mount = SkywellBoard.Mount(tanker), kit = SkywellBoard.KitRoot(tanker);

        var names = new Dictionary<string, Transform>();
        foreach (Transform t in kit.GetComponentsInChildren<Transform>(true))
            if (!names.ContainsKey(t.name)) names[t.name] = t;
        if (kit.parent != null)
            foreach (Transform t in kit.parent.GetComponentsInChildren<Transform>(true))
                if (!names.ContainsKey(t.name)) names[t.name] = t;
        Joint J(string n) => new Joint(Find(names, n));

        Joint tender = J("Tender");
        if (!tender.Ok)
        {
            Plugin.Logger?.LogWarning("[SKYWELL] the kit model has no Tender joint: nothing to fly");
            return null;
        }
        var rig = new Rig
        {
            Tanker = tanker, Deck = J("Deck"), Winch = J("Winch"), Tender = tender,
            WingL = J("WingL"), WingR = J("WingR"), Magazine = J("Magazine"),
            FuelBase = J("FuelBase"), FuelBoom = J("FuelBoom"), FuelTele = J("FuelTele"), Nozzle = J("Nozzle"),
            LoadBase = J("LoadBase"), LoadUpper = J("LoadUpper"), LoadFore = J("LoadFore"), Gripper = J("Gripper"),
            TetherPoint = Find(names, "TetherPoint"), ExteriorAnchor = SkywellBoard.ExteriorAnchor(mount),
        };
        if (rig.ExteriorAnchor == null) rig.Ramp = KitRamp(SkywellBoard.KitStation(tanker));
        if (kit != mount && kit.TryGetComponent(out CarriedUnit pallet))
        {
            rig.Pallet = kit.Find(SkywellCargo.ArtName);
            rig.PalletRoll = SkywellCargo.Roll(pallet);
        }
        for (int i = 0; i < 4; i++)
        {
            rig.Nacelles[i] = J("Nacelle" + i);
            rig.Fans[i] = J("Fan" + i);
        }
        for (int i = 0; i < SkywellMagazine.Rounds; i++)
        {
            rig.Rounds[i] = J("Round" + i);
            rig.RoundShown[i] = !rig.Rounds[i].Ok || rig.Rounds[i].T.gameObject.activeSelf;
        }
        rig.Colliders = DisarmKit(kit, rig);

        var all = new List<Joint> { rig.Winch, rig.Tender, rig.WingL, rig.WingR, rig.Magazine, rig.FuelBase, rig.FuelBoom, rig.FuelTele, rig.Nozzle,
            rig.LoadBase, rig.LoadUpper, rig.LoadFore, rig.Gripper };
        all.AddRange(rig.Nacelles);
        all.AddRange(rig.Fans);
        all.AddRange(rig.Rounds);
        all.RemoveAll(j => !j.Ok);
        rig.All = all.ToArray();
        rig.UnderDeck = rig.Deck.Ok && rig.Tender.T.IsChildOf(rig.Deck.T);

        Vector3 pivot = rig.Tender.T.position;
        Quaternion body0 = tanker.transform.rotation;
        Vector3 fwd = Vector3.zero, upHint = Vector3.zero;
        if (rig.TetherPoint != null && (rig.FuelBase.Ok || rig.LoadBase.Ok || rig.Magazine.Ok))
        {
            fwd = rig.TetherPoint.position - pivot;
            int n = 0;
            foreach (Joint dorsal in new[] { rig.FuelBase, rig.LoadBase, rig.Magazine })
                if (dorsal.Ok)
                {
                    upHint += dorsal.T.position - pivot;
                    n++;
                }
            upHint /= Mathf.Max(1, n);
        }
        Vector3 up = Vector3.ProjectOnPlane(upHint, fwd);
        if (fwd.sqrMagnitude > 0.25f && up.sqrMagnitude > 1e-4f) body0 = Quaternion.LookRotation(fwd.normalized, up.normalized);
        rig.Body0 = body0;
        rig.TankerRot0 = tanker.transform.rotation;
        rig.K = Quaternion.Inverse(rig.Tender.T.rotation) * body0;

        Quaternion inv = Quaternion.Inverse(body0);
        Joint boomPivot = rig.FuelBoom.Ok ? rig.FuelBoom : rig.FuelBase;
        Joint shoulder = rig.LoadUpper.Ok ? rig.LoadUpper : rig.LoadBase;
        rig.FuelOff = boomPivot.Ok ? inv * (boomPivot.T.position - pivot) : Vector3.zero;
        rig.LoadOff = shoulder.Ok ? inv * (shoulder.T.position - pivot) : Vector3.zero;
        if (rig.FuelBoom.Ok && rig.Nozzle.Ok) rig.BoomLen = Mathf.Max(0.8f, Vector3.Distance(rig.FuelBoom.T.position, rig.Nozzle.T.position));
        if (rig.LoadUpper.Ok && rig.LoadFore.Ok && rig.Gripper.Ok)
        {
            float upper = Vector3.Distance(rig.LoadUpper.T.position, rig.LoadFore.T.position);
            float lower = Vector3.Distance(rig.LoadFore.T.position, rig.Gripper.T.position);
            if (upper > 0.3f && lower > 0.3f)
            {
                rig.Upper = upper;
                rig.Lower = lower;
            }
        }
        MeasureMagazine(rig);

        rig.GlowDeck = new SkywellGlow(rig.Deck.T);
        rig.GlowTender = new SkywellGlow(rig.Tender.T);
        rig.GlowNozzle = new SkywellGlow(rig.Nozzle.T);
        rig.GlowGripper = new SkywellGlow(rig.Gripper.T);
        for (int i = 0; i < 4; i++) rig.GlowFans[i] = new SkywellGlow(rig.Fans[i].T);

        int wings = (rig.WingL.Ok ? 1 : 0) + (rig.WingR.Ok ? 1 : 0), nacelles = 0, fans = 0, rounds = 0;
        for (int i = 0; i < 4; i++)
        {
            if (rig.Nacelles[i].Ok) nacelles++;
            if (rig.Fans[i].Ok) fans++;
        }
        foreach (Joint round in rig.Rounds)
            if (round.Ok) rounds++;
        Probe = $"tender wings={wings} nacelles={nacelles} fans={fans} fuel={(rig.FuelBoom.Ok ? 1 : 0)} loader={(rig.LoadUpper.Ok && rig.Gripper.Ok ? 1 : 0)} " +
                $"mag={(rig.Magazine.Ok ? 1 : 0)} rounds={rounds} tether={(rig.TetherPoint != null ? 1 : 0)} winch={(rig.Winch.Ok ? 1 : 0)} " +
                $"boom={rig.BoomLen:F2}+{rig.TeleMax:F1} arm={rig.Upper:F2}+{rig.Lower:F2} colliders={rig.Colliders}";
        return rig;
    }

    private static int DisarmKit(Transform mount, Rig rig)
    {
        int off = 0;
        var seen = new HashSet<Collider>();
        foreach (Transform start in new[] { mount, rig.Deck.T, rig.Tender.T, rig.Winch.T })
        {
            if (start == null) continue;
            foreach (Collider c in start.GetComponentsInChildren<Collider>(true))
                if (seen.Add(c) && c.enabled)
                {
                    c.enabled = false;
                    off++;
                }
        }
        return off;
    }

    private static void HoldDoor(Rig rig)
    {
        rig.NextDoor = Time.time + 1f;
        rig.RampHeld = true;
        HoldCargoDoors(SkywellBoard.KitStation(rig.Tanker));
    }

    // Opens in time for the tender to roll off (it reaches the hinge about 3 s into the deploy). An open ramp only has
    // its timer topped up: OpenDoor would unlatch it again and repeat the cockpit's "Unlocking Cargo Door" each second.
    private static void HoldRamp(CargoRamp ramp)
    {
        ramp.openSpeed = Mathf.Max(ramp.openSpeed, Mathf.Abs(ramp.hingeAngle) / RampOpenSeconds);
        if (ramp.rampState == CargoRamp.RampState.closing) ramp.OpenDoor(2f);
        else ramp.openTimer = Mathf.Max(ramp.openTimer, 2f);
    }

    // Vanilla only shuts an open ramp on the ground or at full power: close it once the tender is home.
    private static void CloseRamp(CargoRamp ramp)
    {
        if (ramp == null || ramp.rampState == CargoRamp.RampState.closing) return;
        ramp.openTimer = 0f;
        ramp.rampState = CargoRamp.RampState.closing;
        ramp.enabled = true;
    }

    // The ramp the kit leaves by: its hardpoint's first door, as Weapon.TryGetCargoRamp finds it.
    internal static CargoRamp KitRamp(WeaponStation station)
    {
        if (station != null)
            foreach (Weapon w in station.Weapons)
                if (w != null && w.TryGetCargoRamp(out CargoRamp ramp) && ramp != null) return ramp;
        return null;
    }

    internal static void HoldCargoDoors(WeaponStation station)
    {
        if (station != null)
            foreach (Weapon w in station.Weapons)
                if (w != null && w.hardpoint != null && w.hardpoint.GetCargoDoor() is BayDoor door && door != null)
                {
                    if (door is CargoRamp ramp) HoldRamp(ramp);
                    else door.OpenDoor(2f);
                }
    }

    private static void StationTarget(Rig rig, Aircraft r, int stage, Vector3 rail, out Vector3 want, out Quaternion wantBody)
    {
        Transform rt = r.transform;
        Bounds b = SkywellBoard.LocalBounds(r);
        wantBody = rt.rotation;
        float bellyY = b.min.y;
        Vector3 local, off;
        if (stage == StageStation)
        {
            local = new Vector3(rail.x, SkywellTender.WorkHeight(rail.y, bellyY, rig.ArmReach, SkywellTender.ArmClearance), rail.z);
            off = rig.LoadOff;
        }
        else if (stage == StageFuel)
        {
            Vector3 fuel = rt.InverseTransformPoint(SkywellBoard.FuelPoint(r));
            local = new Vector3(fuel.x, SkywellTender.WorkHeight(fuel.y, bellyY, rig.BoomReach, SkywellTender.FuelClearance), fuel.z);
            off = rig.FuelOff;
        }
        else
        {
            local = new Vector3(b.center.x, bellyY - SkywellTender.Under, b.center.z);
            off = Vector3.zero;
        }
        want = rt.TransformPoint(local) - wantBody * off;
    }

    private void Pose(Rig rig, SkywellView v, float dt)
    {
        Aircraft tanker = rig.Tanker;
        if (tanker == null) return;
        Transform tt = tanker.transform;
        TenderState state = v.State;
        float p = SkywellTender.Progress(state, v.StateAge);
        bool hot = (v.Flags & PitFlags.HotBreak) != 0;
        bool free = SkywellTender.Flying(state);
        if (rig.ExteriorAnchor == null && state != TenderState.Stowed &&
            !(state == TenderState.Stowing && p < 0.05f) && Time.time >= rig.NextDoor) HoldDoor(rig);
        else if (rig.RampHeld && state == TenderState.Stowed)
        {
            rig.RampHeld = false;
            CloseRamp(rig.Ramp);
        }

        if (rig.Pallet != null)
            rig.Pallet.localPosition = SkywellCargo.ArtShift +
                rig.Pallet.parent.InverseTransformVector(-tt.forward * (rig.PalletRoll * SkywellPallet.Out(p)));
        rig.Deck.Reset();
        foreach (Joint j in rig.All) j.Reset();
        if (rig.Deck.Ok && p > 0f)
        {
            Transform deckParent = rig.Deck.T.parent;

            Vector3 slide = -tt.forward * (SkywellTender.DeckSlide * SkywellTender.DeckOut(p));
            rig.Deck.T.localPosition = rig.Deck.Pos + (deckParent != null ? deckParent.InverseTransformVector(slide) : slide);
        }

        PitSync(rig, v);

        Aircraft served = SkywellTender.Serving(state) ? SkywellBoard.Resolve(v.Receiver) : null;
        bool serving = served != null && !served.disabled && !hot &&
                       (served.transform.position - SkywellBoard.Anchor(tanker)).sqrMagnitude < Leash * Leash;
        bool jobKnown = serving && v.Job != PitJobKind.None;
        bool working = jobKnown && state == TenderState.Service;
        int wantStage = !serving ? StageTow : !jobKnown ? StageBelly : v.Job == PitJobKind.Fuel ? StageFuel : StageStation;
        int wantStation = wantStage == StageStation ? v.JobStation : 0;
        Aircraft wantRx = serving ? served : null;

        bool heldGone = rig.PoseRx == null || rig.PoseRx.disabled;
        bool matches = wantRx == rig.PoseRx && wantStage == rig.PoseStage && wantStation == rig.PoseStation;
        if (!matches && (rig.ArmStowed || hot || heldGone || rig.PoseStage == StageTow || !free))
        {
            rig.PoseRx = wantRx;
            rig.PoseStage = wantStage;
            rig.PoseStation = wantStation;
            rig.WantSmoothed = false;
            rig.ArmClock = 0f;
            matches = true;
        }
        Aircraft px = rig.PoseRx;
        bool poseOn = px != null && !px.disabled && rig.PoseStage != StageTow;
        bool stationPose = poseOn && rig.PoseStage == StageStation;

        if (stationPose && matches && rig.Reach < 0.05f)
            rig.PoseRail = px.transform.InverseTransformPoint(SkywellStations.StationPoint(px, rig.PoseStation));

        Vector3 restPos = rig.Tender.T.position;
        Quaternion restBody = rig.Tender.T.rotation * rig.K;
        float roll = SkywellTender.RollAft(p);
        Vector3 deckPos = restPos - tt.forward * ((rig.UnderDeck ? 0f : SkywellTender.DeckSlide * SkywellTender.DeckOut(p)) + SkywellTender.RollOff * roll);
        Vector3 deckLocal = tt.InverseTransformPoint(deckPos);
        Quaternion deckBodyLocal = Quaternion.Inverse(tt.rotation) * restBody;

        Vector3 wantLocal;
        Quaternion wantBodyLocal;
        int key;
        float attach = free ? 0f : SkywellTender.Attach(p);
        if (poseOn && free)
        {
            StationTarget(rig, px, rig.PoseStage, rig.PoseRail, out Vector3 want, out Quaternion wantBody);
            wantLocal = tt.InverseTransformPoint(want);
            wantBodyLocal = Quaternion.Inverse(tt.rotation) * wantBody;
            key = px.GetInstanceID() * 131 + (rig.PoseStage + 1) * 37 + rig.PoseStation;
            if (!px.LocalSim)
            {
                rig.WantSmooth = rig.WantSmoothed ? SkywellTender.LowPass(rig.WantSmooth, wantLocal, dt, SkywellTender.TargetSmoothSeconds) : wantLocal;
                rig.WantSmoothed = true;
                wantLocal = rig.WantSmooth;
            }
            else rig.WantSmoothed = false;
        }
        else
        {
            float bob = Mathf.Sin(Time.time * 0.7f) * 0.6f;
            Vector3 tow = SkywellZone.Tow + new Vector3(Mathf.Sin(Time.time * 0.31f) * 1.2f, bob, 0f);
            if (rig.ExteriorAnchor != null) tow += tt.InverseTransformPoint(rig.ExteriorAnchor.position);
            float blend = SkywellTender.TowBlend(p);
            wantLocal = free ? tow : rig.Ramp != null ? SkywellTender.LaunchPath(deckLocal, tow, blend) : Vector3.Lerp(deckLocal, tow, blend);
            wantBodyLocal = Quaternion.identity;
            key = 0;
            rig.WantSmoothed = false;
        }

        if (!rig.Primed)
        {
            rig.PosLocal = free ? wantLocal : deckLocal;
            rig.VelLocal = Vector3.zero;
            rig.RotLocal = free ? wantBodyLocal : deckBodyLocal;
            rig.TargetLocal = wantLocal;
            rig.TargetKey = key;
            rig.Primed = true;
        }
        if (attach >= 1f || state == TenderState.Stowed)
        {
            rig.PosLocal = deckLocal;
            rig.VelLocal = Vector3.zero;
            rig.RotLocal = deckBodyLocal;
            rig.TargetLocal = wantLocal;
            rig.TargetKey = key;
        }
        else
        {
            Vector3 from = key == rig.TargetKey ? rig.TargetLocal : wantLocal;
            float maxSpeed = hot ? SkywellTender.HotSpeed : poseOn ? SkywellTender.MaxRelSpeed : SkywellTender.ReturnSpeed;
            SkywellTender.Follow(ref rig.PosLocal, ref rig.VelLocal, from, wantLocal, dt, SkywellTender.SmoothSeconds, maxSpeed);
            rig.TargetLocal = wantLocal;
            rig.TargetKey = key;
            rig.RotLocal = Quaternion.RotateTowards(rig.RotLocal, wantBodyLocal, SkywellTender.TurnDegPerSecond * dt);
        }
        rig.Gap = Vector3.Distance(rig.PosLocal, wantLocal);
        rig.Speed = rig.VelLocal.magnitude;

        Vector3 winchLocal = tt.InverseTransformPoint(rig.Winch.Ok ? rig.Winch.T.position : restPos);
        rig.PosLocal = SkywellTender.ClampTether(winchLocal, rig.PosLocal, SkywellZone.MaxTether);

        Vector3 posLocal = attach > 0f ? Vector3.Lerp(rig.PosLocal, deckLocal, attach) : rig.PosLocal;
        Quaternion bodyLocal = attach > 0f ? Quaternion.Slerp(rig.RotLocal, deckBodyLocal, attach) : rig.RotLocal;
        Vector3 pos = tt.TransformPoint(posLocal);
        Quaternion body = tt.rotation * bodyLocal;
        if (state != TenderState.Stowed) rig.Tender.T.SetPositionAndRotation(pos, body * Quaternion.Inverse(rig.K));

        bool armWork = working && matches && poseOn && p >= 1f;
        if (armWork && rig.Gap < SkywellTender.ReachGap && (v.Flags & PitFlags.Paused) == 0 && v.StateAge >= NominalStart(v)) rig.ArmClock += dt;

        PoseAirframe(rig, state, p, dt);
        PoseArms(rig, v, px, poseOn, armWork, hot, body, dt);
        float length = PoseTether(rig, tt, state, poseOn ? px : null, attach, dt);
        PoseWinch(rig, length);
        PoseGlow(rig, v, hot);
    }

    private static float NominalStart(SkywellView v)
    {
        if (v.Job == PitJobKind.Fuel) return v.JobIndex > 0 ? PitPlan.TravelSeconds : 0f;
        return Mathf.Max(0f, v.JobTenths / 10f - HandoffWork(v));
    }

    // The arm's own time for this handoff (mass-scaled on the server), without travel.
    private static float HandoffWork(SkywellView v) => v.WorkTenths > 0 ? v.WorkTenths / 10f : SkywellHandoff.BaseSeconds;

    private static void PoseAirframe(Rig rig, TenderState state, float p, float dt)
    {
        float spread = SkywellTender.Spread(p);
        rig.WingR.Hinge(rig.Body0, Vector3.up, -SkywellRig.WingFoldDeg * spread);
        rig.WingL.Hinge(rig.Body0, Vector3.up, SkywellRig.WingFoldDeg * spread);

        float tiltWant = SkywellTender.Tilt(state, p, rig.Speed);
        rig.Tilt = Mathf.MoveTowards(rig.Tilt, tiltWant, 90f * dt);
        float power = SkywellTender.FanPower(state, p);
        rig.FanAngle = Mathf.Repeat(rig.FanAngle + SkywellRig.FanDegPerSecond * power * dt, 360f);
        for (int i = 0; i < 4; i++)
        {
            rig.Nacelles[i].Hinge(rig.Body0, Vector3.right, -(SkywellRig.NacelleStowedTilt - rig.Tilt));
            rig.Fans[i].Hinge(rig.Body0, Vector3.forward, ((i & 1) == 0 ? 1f : -1f) * rig.FanAngle);
        }
    }

    private void PoseWinch(Rig rig, float length)
    {
        if (!rig.Winch.Ok || length <= 0f) return;

        Vector3 axis = rig.Winch.Axis(rig.TankerRot0, Vector3.right);
        rig.Winch.T.localRotation = Quaternion.AngleAxis(length / SkywellTender.DrumRadius * Mathf.Rad2Deg, axis) * rig.Winch.Rot;
    }
}

internal sealed partial class SkywellVisuals
{
    private static void MeasureMagazine(Rig rig)
    {
        float step = SkywellRig.MagazineStepDeg;
        if (rig.Magazine.Ok && rig.Rounds[0].Ok && rig.Rounds[1].Ok)
        {
            Vector3 axis = rig.Body0 * Vector3.forward, centre = rig.Magazine.T.position;
            Vector3 r0 = Vector3.ProjectOnPlane(rig.Rounds[0].T.position - centre, axis);
            Vector3 r1 = Vector3.ProjectOnPlane(rig.Rounds[1].T.position - centre, axis);
            float measured = r0.sqrMagnitude > 1e-4f && r1.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(r0, r1, axis) : 0f;
            if (Mathf.Abs(measured) > 5f && Mathf.Abs(measured) < 120f) step = measured;
        }
        for (int i = 0; i < rig.SlotAngle.Length; i++) rig.SlotAngle[i] = -i * step;
    }

    private static float Smooth(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    private void PoseArms(Rig rig, SkywellView v, Aircraft px, bool poseOn, bool armWork, bool hot, Quaternion body, float dt)
    {
        bool fuelWork = armWork && rig.PoseStage == StageFuel;
        bool stationWork = armWork && rig.PoseStage == StageStation;
        float t = rig.ArmClock;

        float flow = Mathf.Max(0f, v.JobTenths / 10f - PitPlan.FuelPlug - PitPlan.FuelUnplug - (v.JobIndex > 0 ? PitPlan.TravelSeconds : 0f));
        float swingTarget = fuelWork ? SkywellHandoff.Boom(t, flow) : 0f;
        bool unplugging = swingTarget < rig.Swing;
        rig.Swing = unplugging ? Mathf.MoveTowards(rig.Swing, swingTarget, dt / (hot ? 0.15f : 0.4f)) : swingTarget;
        if (rig.Swing > 0.001f && poseOn) PoseBoom(rig, body, SkywellBoard.FuelPoint(px), rig.Swing);

        float unfoldTarget = poseOn && rig.PoseStage == StageStation && rig.Gap < 8f ? 1f : 0f;
        rig.Unfold = Mathf.MoveTowards(rig.Unfold, unfoldTarget, dt / (hot ? 0.3f : 0.7f));
        float work = HandoffWork(v);
        if (stationWork) rig.Reach = SkywellHandoff.Reach(t, work);
        else rig.Reach = Mathf.MoveTowards(rig.Reach, 0f, dt / (hot ? 0.3f : 0.6f));
        PoseMagazine(rig, v, stationWork, t, dt);
        int slot = rig.CarrySlot >= 0 ? rig.CarrySlot : SkywellMagazine.NextSlot(v.Rounds);
        Vector3 pickup = slot < SkywellMagazine.Rounds && rig.Rounds[slot].Ok ? rig.Rounds[slot].T.position : rig.Gripper.Ok ? rig.Gripper.T.position : Vector3.zero;
        bool carrying = stationWork && rig.CarrySlot >= 0 && SkywellHandoff.Carrying(t, work);
        if (rig.Unfold > 0.001f && poseOn && rig.PoseStage == StageStation || rig.Reach > 0.001f && poseOn)
        {
            Vector3 pylon = px.transform.TransformPoint(rig.PoseRail);
            PoseLoader(rig, body, Vector3.Lerp(pickup, pylon, rig.Reach), Smooth(rig.Unfold));
        }
        PoseRounds(rig, v, px, carrying, t, body);
        rig.ArmStowed = rig.Reach < 0.05f && rig.Swing < 0.05f;
    }

    private static void AimYaw(Joint yawJoint, Vector3 fromDir, Vector3 toDir, Vector3 up)
    {
        if (!yawJoint.Ok) return;
        Vector3 from = Vector3.ProjectOnPlane(fromDir, up), to = Vector3.ProjectOnPlane(toDir, up);
        if (from.sqrMagnitude > 0.01f && to.sqrMagnitude > 0.01f)
            yawJoint.T.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(from, to, up), up) * yawJoint.T.rotation;
    }

    private static void AimSegment(Joint joint, Vector3 now, Vector3 want)
    {
        if (now.sqrMagnitude > 1e-4f && want.sqrMagnitude > 1e-4f)
            joint.T.rotation = Quaternion.FromToRotation(now, want) * joint.T.rotation;
    }

    private static void PoseBoom(Rig rig, Quaternion body, Vector3 point, float weight)
    {
        if (!rig.FuelBoom.Ok || !rig.Nozzle.Ok) return;
        Vector3 up = body * Vector3.up;
        Vector3 pivot = rig.FuelBoom.T.position;
        Vector3 stowed = rig.Nozzle.T.position - pivot;
        if (stowed.sqrMagnitude < 1e-4f) return;
        stowed.Normalize();
        Vector3 toPoint = point - pivot;
        float dist = toPoint.magnitude;
        if (dist < 1e-3f) return;
        Vector3 dir = Vector3.Slerp(stowed, toPoint / dist, weight);
        AimYaw(rig.FuelBase, stowed, dir, up);
        pivot = rig.FuelBoom.T.position;
        AimSegment(rig.FuelBoom, rig.Nozzle.T.position - pivot, dir);
        if (rig.FuelTele.Ok && rig.FuelTele.T.parent != null)
        {
            float extension = Mathf.Clamp(dist - rig.BoomLen, 0f, rig.TeleMax) * weight;
            rig.FuelTele.T.localPosition = rig.FuelTele.Pos + rig.FuelTele.T.parent.InverseTransformVector(dir * extension);
        }
    }

    private static void PoseLoader(Rig rig, Quaternion body, Vector3 target, float weight)
    {
        if (!rig.LoadUpper.Ok || !rig.LoadFore.Ok || !rig.Gripper.Ok) return;
        Vector3 up = body * Vector3.up;
        Vector3 pole = (body * Vector3.back + up * 0.5f).normalized;
        Vector3 elbow, end = Vector3.zero;
        for (int pass = 0; pass < 2; pass++)
        {
            Vector3 shoulder = rig.LoadUpper.T.position;
            elbow = ArmIK.Elbow(shoulder, target, pole, rig.Upper, rig.Lower, out end);
            Vector3 now = rig.LoadFore.T.position - shoulder, want = elbow - shoulder;
            if (pass == 0)
            {
                AimYaw(rig.LoadBase, now, want, up);
                shoulder = rig.LoadUpper.T.position;
                now = rig.LoadFore.T.position - shoulder;
                want = elbow - shoulder;
            }
            AimSegment(rig.LoadUpper, now, want);
        }
        AimSegment(rig.LoadFore, rig.Gripper.T.position - rig.LoadFore.T.position, end - rig.LoadFore.T.position);
        if (weight >= 0.999f) return;
        Blend(rig.LoadBase, weight);
        Blend(rig.LoadUpper, weight);
        Blend(rig.LoadFore, weight);
    }

    private static void Blend(Joint j, float weight)
    {
        if (j.Ok) j.T.localRotation = Quaternion.Slerp(j.Rot, j.T.localRotation, weight);
    }

    private static void PoseMagazine(Rig rig, SkywellView v, bool stationWork, float t, float dt)
    {
        if (!rig.Magazine.Ok) return;
        float want;
        if (rig.CarrySlot >= 0 && v.Job != PitJobKind.None && v.Job != PitJobKind.Fuel)
        {
            int s = Mathf.Clamp(rig.CarrySlot, 0, SkywellMagazine.Rounds - 1);
            want = Mathf.Lerp(rig.SlotAngle[s], rig.SlotAngle[s + 1], stationWork ? SkywellHandoff.IndexStep(t, HandoffWork(v)) : 0f);
            rig.MagAngle = want;
        }
        else
        {
            want = rig.SlotAngle[Mathf.Clamp(SkywellMagazine.NextSlot(v.Rounds), 0, SkywellMagazine.Rounds)];
            rig.MagAngle = Mathf.MoveTowards(rig.MagAngle, want, 240f * dt);
        }
        rig.Magazine.Hinge(rig.Body0, Vector3.forward, rig.MagAngle);
    }

    private static void PoseRounds(Rig rig, SkywellView v, Aircraft px, bool carrying, float t, Quaternion body)
    {
        float work = HandoffWork(v);
        bool committed = rig.CarrySlot >= 0 && !SkywellHandoff.Carrying(t, work) && rig.ArmClock > 0f;
        for (int i = 0; i < SkywellMagazine.Rounds; i++)
        {
            Joint round = rig.Rounds[i];
            if (!round.Ok) continue;
            bool shown = SkywellMagazine.Full(i, v.Rounds) && !(i == rig.CarrySlot && committed);
            if (shown != rig.RoundShown[i])
            {
                rig.RoundShown[i] = shown;
                round.T.gameObject.SetActive(shown);
            }
        }
        if (!carrying || !rig.Gripper.Ok || px == null || rig.CarrySlot < 0 || rig.CarrySlot >= SkywellMagazine.Rounds) return;
        Joint carried = rig.Rounds[rig.CarrySlot];
        if (!carried.Ok) return;

        Quaternion rel = Quaternion.Inverse(body) * carried.T.rotation;
        float lift = SkywellHandoff.Reach(t, work);
        carried.T.SetPositionAndRotation(rig.Gripper.T.position, Quaternion.Slerp(body * rel, px.transform.rotation * rel, lift));
    }
}

internal sealed partial class SkywellVisuals
{
    private sealed class SteerState
    {
        public readonly SkywellHold Hold = new SkywellHold();
        public Vector3 LastVel, Acc;
        public bool Primed, PrevAssist;
    }

    private static readonly Dictionary<Aircraft, SkywellSlot> Steered = new Dictionary<Aircraft, SkywellSlot>();
    private readonly Dictionary<Aircraft, SteerState> holds = new Dictionary<Aircraft, SteerState>();
    private readonly List<Aircraft> stale = new List<Aircraft>();

    private const float StallMargin = 1.1f;

    private static bool steering;

    internal static bool MayFilter(Aircraft a) => steering || Instance == null || !Steered.ContainsKey(a);

    private void FixedUpdate()
    {
        ReinforceRamps();
        Steered.Clear();
        SkywellService.CollectSlots(Steered);
        stale.Clear();
        foreach (KeyValuePair<Aircraft, SkywellSlot> pair in Steered)
            if (pair.Key == null || !pair.Key.LocalSim || !SkywellService.AiFlyable(pair.Key)) stale.Add(pair.Key);
        foreach (Aircraft a in stale) Steered.Remove(a);
        if (holds.Count == 0) return;
        stale.Clear();
        foreach (Aircraft a in holds.Keys)
            if (a == null || a.disabled || !Steered.ContainsKey(a)) stale.Add(a);
        foreach (Aircraft a in stale)
        {
            if (a != null && !a.disabled) a.SetFlightAssist(holds[a].PrevAssist);
            holds.Remove(a);
        }
    }

    internal static void SteerAfterPilot(Pilot pilot)
    {
        if (Steered.Count == 0 || Instance == null) return;
        Aircraft rx = pilot.aircraft;
        if (rx == null || rx.pilots == null || rx.pilots.Length == 0 || rx.pilots[0] != pilot || !Steered.TryGetValue(rx, out SkywellSlot slot)) return;
        Instance.Steer(rx, slot);
    }

    private void Steer(Aircraft rx, SkywellSlot target)
    {
        Rigidbody rb = rx.CockpitRB();
        if (rb == null) return;
        if (!holds.TryGetValue(rx, out SteerState st))
        {
            holds[rx] = st = new SteerState { PrevAssist = rx.flightAssist };
            rx.SetFlightAssist(true);
        }
        float dt = Time.fixedDeltaTime;
        Vector3 vel = rb.linearVelocity;
        if (st.Primed) st.Acc = Vector3.Lerp(st.Acc, (vel - st.LastVel) / dt, 0.2f);
        st.LastVel = vel;
        st.Primed = true;
        Transform t = rb.transform;
        Vector3 fwd = t.forward, right = t.right, up = t.up;
        Vector3 horizon = Vector3.Cross(Vector3.up, fwd).normalized;
        var state = new SkywellHold.FlightState
        {
            Pos = rx.transform.position,
            Vel = vel,
            BankDeg = Mathf.Atan2(Vector3.Dot(Vector3.Cross(right, horizon), fwd), Vector3.Dot(right, horizon)) * Mathf.Rad2Deg,
            RollRateDeg = -t.InverseTransformDirection(rb.angularVelocity).z * Mathf.Rad2Deg,
            Nz = Vector3.Dot(st.Acc, up) / 9.81f + up.y * (Scalar.Pull / Scalar.G),
            Dt = dt,
        };
        ControlInputs inputs = rx.GetInputs();
        AircraftParameters parameters = rx.definition != null ? rx.definition.aircraftParameters : null;
        float floor = parameters != null ? parameters.landingSpeed * StallMargin : 0f;
        Aircraft tanker = target.Tanker;
        Vector3 slot = target.World;
        Vector3 tankerVelocity = SkywellBoard.TankerVelocity(tanker);
        SkywellHold.Command cmd = st.Hold.Step(state, slot, tankerVelocity, inputs.throttle, floor);
        inputs.roll = cmd.Roll;
        inputs.pitch = cmd.Pitch;
        inputs.yaw = 0f;
        inputs.throttle = cmd.Throttle;
        inputs.brake = 0f;
        steering = true;
        try { rx.FilterInputs(); }
        finally { steering = false; }
    }
}

internal sealed class SkywellGlow
{
    private static readonly int BaseColor = BoscaliSummer.Core.Effects.ShaderIds.BaseColor;
    private static readonly int EmissionColor = BoscaliSummer.Core.Effects.ShaderIds.EmissionColor;

    private readonly Renderer[] renderers;
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    private Color lastColor;
    private float lastIntensity;
    private bool tinted;

    public SkywellGlow(Transform joint)
    {
        var found = new List<Renderer>();
        if (joint != null)
            foreach (Transform child in joint)
                if (child.name.StartsWith("Glow", StringComparison.Ordinal)) found.AddRange(child.GetComponentsInChildren<Renderer>(true));
        renderers = found.ToArray();
    }

    public void Set(Color color, float intensity)
    {
        if (renderers.Length == 0) return;
        if (tinted && Mathf.Abs(intensity - lastIntensity) <= 0.02f &&
            Mathf.Abs(color.r - lastColor.r) + Mathf.Abs(color.g - lastColor.g) + Mathf.Abs(color.b - lastColor.b) <= 0.02f) return;
        lastColor = color;
        lastIntensity = intensity;
        tinted = true;
        block.Clear();
        block.SetColor(BaseColor, new Color(color.r * 0.25f, color.g * 0.25f, color.b * 0.25f, 1f));
        block.SetColor(EmissionColor, color * intensity);
        foreach (Renderer r in renderers)
            if (r != null) r.SetPropertyBlock(block);
    }

    public void Clear()
    {
        if (!tinted) return;
        tinted = false;
        foreach (Renderer r in renderers)
            if (r != null) r.SetPropertyBlock(null);
    }
}

internal sealed partial class SkywellVisuals
{
    private static readonly Color Teal = new Color(0.10f, 0.85f, 0.80f);
    private static readonly Color Amber = new Color(1f, 0.55f, 0.05f);
    private static readonly Color Green = new Color(0.10f, 1f, 0.25f);
    private static readonly Color Red = new Color(1f, 0.08f, 0.05f);
    private static readonly Color Blue = new Color(0.35f, 0.80f, 1f);

    private static readonly MaterialPropertyBlock TetherBlock = new MaterialPropertyBlock();
    private Material tetherMaterial;

    private static void PitSync(Rig rig, SkywellView v)
    {
        bool receiverChanged = v.Receiver != rig.LastReceiver;
        if (v.Job != rig.LastJob || v.JobStation != rig.LastStation || v.JobIndex != rig.LastIndex || v.State != rig.LastState || receiverChanged)
        {
            if (!receiverChanged && v.JobIndex > rig.LastIndex) rig.CommitFlash = Time.time;
            rig.ArmClock = 0f;
            bool handoff = v.Job == PitJobKind.Handoff || v.Job == PitJobKind.Cassette;
            int slot = SkywellMagazine.NextSlot(v.Rounds);
            rig.CarrySlot = handoff && SkywellTender.Serving(v.State) && slot < SkywellMagazine.Rounds ? slot : -1;
            rig.LastJob = v.Job;
            rig.LastStation = v.JobStation;
            rig.LastIndex = v.JobIndex;
            rig.LastState = v.State;
            rig.LastReceiver = v.Receiver;
        }
        if (v.Rounds < rig.LastRounds) rig.CommitFlash = Time.time;
        rig.LastRounds = v.Rounds;
    }

    private static void PoseGlow(Rig rig, SkywellView v, bool hot)
    {
        float t = Time.time;
        bool blink4 = Mathf.Repeat(t * 4f, 1f) < 0.5f, blink2 = Mathf.Repeat(t * 2f, 1f) < 0.5f;
        TenderState s = v.State;
        bool moving = SkywellTender.Moving(s);

        if (hot) rig.GlowDeck.Set(Red, blink4 ? 1.8f : 0.2f);
        else if (moving) rig.GlowDeck.Set(Amber, blink2 ? 1.6f : 0.2f);
        else rig.GlowDeck.Clear();

        if (hot) rig.GlowTender.Set(Red, blink4 ? 1.5f : 0.2f);
        else if (s == TenderState.Approach || s == TenderState.Station) rig.GlowTender.Set(Amber, 1.4f);
        else if (s == TenderState.Service) rig.GlowTender.Set(Amber, 1f + 0.4f * Mathf.Sin(t * Mathf.PI * 6f));
        else if (moving) rig.GlowTender.Set(Amber, blink2 ? 1.2f : 0.2f);
        else if (s == TenderState.Stowed) rig.GlowTender.Clear();
        else rig.GlowTender.Set(Teal, 0.5f);

        float power = SkywellTender.FanPower(s, SkywellTender.Progress(s, v.StateAge));
        bool strobe = Mathf.Repeat(t, 1f) < 0.1f;
        for (int i = 0; i < 4; i++)
        {
            if (power < 0.05f) rig.GlowFans[i].Clear();
            else if (hot) rig.GlowFans[i].Set(Red, blink4 ? 1.5f : 0.2f);
            else if (strobe) rig.GlowFans[i].Set((i & 1) == 0 ? Red : Green, 1.5f);
            else rig.GlowFans[i].Set(Teal, 0.2f + 0.6f * power);
        }

        if (rig.Swing > 0.5f) rig.GlowNozzle.Set(Blue, 1.2f + 0.6f * Mathf.Sin(t * Mathf.PI * 8f));
        else rig.GlowNozzle.Set(Teal, 0.6f);

        if (t - rig.CommitFlash < 0.25f) rig.GlowGripper.Set(Green, 1.8f);
        else if (rig.Reach >= 0.1f) rig.GlowGripper.Set(Amber, 1.4f);
        else rig.GlowGripper.Set(Teal, 0.15f);
    }

    private float PoseTether(Rig rig, Transform tt, TenderState state, Aircraft receiver, float attach, float dt)
    {
        bool show = rig.Winch.Ok && state != TenderState.Stowed && attach < 0.99f;
        if (rig.Tether == null)
        {
            if (!show) return 0f;
            if (tetherMaterial == null)
            {
                Shader shader = VfxBuild.FindUnlitShader();
                if (shader == null) return 0f;
                tetherMaterial = new Material(shader) { color = new Color(0.08f, 0.085f, 0.09f) };
            }
            rig.Tether = VfxBuild.CreateLine("SkywellTether", null, tetherMaterial, TetherPoints, worldSpace: true, width: 0.07f, caps: 2);
        }
        rig.Tether.enabled = show;
        if (!show) return 0f;
        TintTether(rig, rig.Swing);
        rig.TetherAvoid = Mathf.MoveTowards(rig.TetherAvoid, receiver != null ? 1f : 0f, dt / 0.5f);
        Vector3 a = rig.Winch.T.position + tt.up * 0.15f;
        Vector3 b = rig.TetherPoint != null ? rig.TetherPoint.position : rig.Tender.T.position;
        float length = Vector3.Distance(a, b);
        float tension = state == TenderState.Tow || state == TenderState.Deploying || state == TenderState.Stowing ? 1f
            : state == TenderState.Return ? 0.8f : state == TenderState.Approach ? 0.55f : 0.25f;
        // Past the ramp the tether runs aft along the deck to the lip and hangs from there.
        Transform lip = rig.Ramp != null ? rig.Ramp.rampLatch : null;
        Vector3 lead = lip != null ? lip.position + tt.up * 0.1f : a;
        int deck = lip != null && tt.InverseTransformPoint(b).z < tt.InverseTransformPoint(lead).z - 0.5f ? 3 : 0;
        for (int i = 0; i < deck; i++) rig.Tether.SetPosition(i, Vector3.Lerp(a, lead, i / (float)deck));
        Vector3 from = deck > 0 ? lead : a;
        Vector3 control = SkywellTender.TetherControl(from, b, tension, rig.TetherAvoid, Vector3.up);
        int hang = TetherPoints - deck;
        for (int i = 0; i < hang; i++)
            rig.Tether.SetPosition(deck + i, SkywellTender.Bezier(from, control, b, i / (float)(hang - 1)));
        return deck > 0 ? Vector3.Distance(a, lead) + Vector3.Distance(lead, b) : length;
    }

    private static void TintTether(Rig rig, float connected)
    {
        if (Mathf.Abs(connected - rig.TetherBlue) <= 0.02f) return;
        rig.TetherBlue = connected;
        Color c = Color.Lerp(new Color(0.08f, 0.085f, 0.09f), new Color(0.12f, 0.35f, 0.55f), connected);
        TetherBlock.SetColor(BoscaliSummer.Core.Effects.ShaderIds.BaseColor, c);
        TetherBlock.SetColor(BoscaliSummer.Core.Effects.ShaderIds.Color, c);
        rig.Tether.SetPropertyBlock(TetherBlock);
    }
}
