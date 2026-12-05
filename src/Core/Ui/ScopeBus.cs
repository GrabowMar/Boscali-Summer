using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Core.Ui;

public enum ScopeTone : byte { Ink, Hi, Dim, Faint, Amber, Red, Plate, Bg, White }

public enum GaugeKind : byte { Arc, Ring, Bars, Bar, Needle, Mode }

public struct GaugeSpec
{
    public string Id;
    public string Label, Text, Sub;
    public string Inner;
    public GaugeKind Kind;
    public float Value;
    public float Angle;
    public ScopeTone Tone;
    public bool Flash, Ready;
    public int Rank;
    public float[] Ticks;
    public int TickCount;
    public ScopeTone TickTone;
}

internal enum ApproachStage : byte { Intercept, Glide, Flare, Rollout }

internal static class ApproachWords
{
    public static readonly string[] Runway = { "INTERCEPT", "GLIDE", "FLARE", "ROLLOUT" };
    public static readonly string[] Pad = { "APPROACH", "DESCENT", "TOUCHDOWN" };

    public static string Of(ApproachStage stage, bool pad) =>
        pad ? Pad[(int)stage < Pad.Length ? (int)stage : Pad.Length - 1] : Runway[(int)stage];
}

internal struct ApproachScope
{
    public bool Autoland;
    public bool Pad;
    public ApproachStage Stage;
    public string Field, Runway;
    public float RunwayLength, RunwayWidth, AimM;
    public float AlongM, CrossM, HeightM, RadarAltM, PathDeg;
    public bool HasIls;
    public float LocDeg, GsDeg;
    public float SlopeDeg;
    public float SpeedMps, GroundMps, SinkMps, TargetMps;
    public bool HasTarget;
    public float TouchdownS;
    public bool HasWind;
    public float CrosswindMps;
    public bool GearDown, GearMoving, Airbrake;
    public bool Occupied;
    public float PadX, PadY;
    public float DistanceM;
    public bool HasBearing;
    public float BearingDeg;
}

internal struct ObjectiveScope
{
    public int Id;
    public string Title, Target;
    public ObjectiveContact Contact;
    public bool HasMarker;
    public float X, Z, Radius;
    public float OwnX, OwnZ, OwnHeading, OwnAgl;
    public float Left, Total;
    public int Money, Xp;
    public float Multiplier;
    public ObjectivePhase[] Phases;
    public int PhaseCount, Current;
    public string NextAction, Blocker;
    public bool HasGates, GateRange, GateAlt, GateLos, GateTrack;
    public int RingCount;
    public AirDefenceRing[] Rings;
}

internal enum StrikeKind : byte { Rod, Prsm, Cruise, Emp, Decoy }

internal enum PerkFront : byte { Space, Cyber, Sof }

internal enum PerkPhase : byte { Cooling, Ready, Armed }

internal enum ChainNodeKind : byte { Radar, SamC2, Relay, Uplink, DataCenter }

internal struct StrikeTrack
{
    public int Id;
    public StrikeKind Kind;
    public float Eta;
    public float Lead;
    public float Linger;
    public float RangeM, BearingDeg;
    public int Legs;
    public float RadiusM;
    public string Target;
}

internal struct PerkTile
{
    public string Name;
    public PerkFront Front;
    public PerkPhase State;
    public float Cooldown, Total;
}

internal struct StrikeScope
{
    public int TrackCount;
    public StrikeTrack[] Tracks;
    public int PerkCount;
    public PerkTile[] Perks;

    public bool SatOpen, SatCamera;
    public float SatLeft, SatTotal;
    public int SatContacts;

    public bool CyberLive, CyberHopping;
    public int ChainCount, ChainHeld;
    public ChainNodeKind[] Chain;
    public float HopProgress, HopLeft;

    public float Trace, TraceRate;

    public bool HasAlloc;
    public float Alloc;
    public int RodCost;
    public float[] AllocCosts;
    public int AllocCostCount;

    public bool HasBird;
    public float BirdFuel;

    public bool HasSof;
    public float SofLeft, SofTotal;
    public string SofName, SofMission;
}

internal enum DockPhase : byte { Cue, Capture, Engage, Transfer, Served }

internal struct DockScope
{
    public DockPhase Phase;

    public bool ServiceZone, ZoneReady;
    public string JobName;
    public int StockRounds;

    public bool Docked;

    public string Tanker;

    public float RelX, RelY, RelZ;

    public float RangeM, ClosureMps;

    public float CueM, CaptureM, EngageM, MaxClosingMps;

    public float Fuel, FuelTarget, FuelNeedKg;
    public int Ammo, AmmoFull;

    public float TransferT;

    public bool HasMoved;
    public float MovedFuelKg;
    public int MovedRounds;

    public bool HasStock;
    public float StockFuelKg, StockFuelMaxKg;

    public float TankerBearingDeg;
}

internal enum WingState : byte { Form, Join, Engage, Defend, Winch, Rtb, Refit, Damaged, Ground, Land }

internal struct WingBoardMember
{
    public int Number;
    public string Name;
    public WingState State;
    public float X, Y;

    public float HeadingDeg;

    public bool HasSlot;
    public float SlotX, SlotY, SlotErrM;

    public float Fuel, Ammo;
    public bool Bingo, Joker;

    public bool Damaged;

    public bool HasHull;
    public float Hull;

    public bool HasField;
    public float FieldM;
    public string Field;

    public bool HasTarget;
    public float TargetBearingDeg, TargetRangeM;
    public string TargetName;

    public bool HasThreat;
    public float ThreatX, ThreatY, ThreatTtiS;
    public string ThreatSeeker, ThreatReply;
}

internal struct WingBoardAck
{
    public string Who, Text;

    public float Id;
    public float AgeS;
    public bool Accepted;
}

internal struct WingBoardScope
{
    public int Count;
    public WingBoardMember[] Members;

    public string Shape;
    public bool Engaged;
    public bool Client;
    public int AckCount;
    public WingBoardAck[] Acks;

    public bool HasAutopilot;
    public string ApText, ApSub;

    public float ApProgress;
}

public delegate bool ScopeProvider<T>(out T data);
public delegate bool GaugeProvider(out GaugeSpec spec);

internal static class ScopeBus
{
    private static class Slot<T>
    {
        public static ScopeProvider<T> Provider;
        public static bool Hooked;

        public static void EnsureClearHook()
        {
            if (Hooked) return;
            Hooked = true;
            slotClearers.Add(Clear);
        }

        private static void Clear() => Provider = null;
    }

    private sealed class GaugeEntry
    {
        public string Id;
        public Func<GaugeSpec?> FuncProvider;
        public GaugeProvider OutProvider;
        public Exception LastError;
    }

    private static readonly List<Action> slotClearers = new List<Action>(16);
    private static readonly List<GaugeEntry> gauges = new List<GaugeEntry>(16);

    public static Action<string, Exception> OnError;

    public static void Register<T>(ScopeProvider<T> provider)
    {
        if (provider == null) return;
        Slot<T>.EnsureClearHook();
        Slot<T>.Provider = provider;
    }

    public static void Unregister<T>(ScopeProvider<T> provider)
    {
        if (provider != null && Slot<T>.Provider == provider)
            Slot<T>.Provider = null;
    }

    public static bool TryRead<T>(out T data)
    {
        ScopeProvider<T> p = Slot<T>.Provider;
        if (p != null)
        {
            try { if (p(out data)) return true; }
            catch (Exception e) { OnError?.Invoke("ScopeFeed." + typeof(T).Name, e); }
        }
        data = default;
        return false;
    }

    public static int GaugeCount => gauges.Count;

    public static void RegisterGauge(string id, Func<GaugeSpec?> provider)
    {
        if (string.IsNullOrEmpty(id) || provider == null) return;
        int idx = IndexOfGauge(id);
        if (idx >= 0)
        {
            gauges[idx].FuncProvider = provider;
            gauges[idx].OutProvider = null;
            gauges[idx].LastError = null;
            return;
        }
        gauges.Add(new GaugeEntry { Id = id, FuncProvider = provider });
    }

    public static void RegisterGauge(string id, GaugeProvider provider)
    {
        if (string.IsNullOrEmpty(id) || provider == null) return;
        int idx = IndexOfGauge(id);
        if (idx >= 0)
        {
            gauges[idx].OutProvider = provider;
            gauges[idx].FuncProvider = null;
            gauges[idx].LastError = null;
            return;
        }
        gauges.Add(new GaugeEntry { Id = id, OutProvider = provider });
    }

    public static void UnregisterGauge(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        int idx = IndexOfGauge(id);
        if (idx >= 0) gauges.RemoveAt(idx);
    }

    public static void UnregisterGauge(string id, GaugeProvider provider)
    {
        if (string.IsNullOrEmpty(id)) return;
        int idx = IndexOfGauge(id);
        if (idx >= 0 && (provider == null || gauges[idx].OutProvider == provider))
            gauges.RemoveAt(idx);
    }

    public static bool TryReadGauge(string id, out GaugeSpec spec) => TryReadGauge(IndexOfGauge(id), out spec);

    public static bool TryReadGauge(int index, out GaugeSpec spec)
    {
        if (index >= 0 && index < gauges.Count && TryReadEntry(gauges[index], out spec)) return true;
        spec = default;
        return false;
    }

    public static void ReadGauges(List<GaugeSpec> destination)
    {
        if (destination == null) return;
        for (int i = 0; i < gauges.Count; i++)
            if (TryReadEntry(gauges[i], out GaugeSpec spec))
                destination.Add(spec);
    }

    public static void Reset()
    {
        for (int i = 0; i < slotClearers.Count; i++) slotClearers[i]();
        gauges.Clear();
    }

    private static int IndexOfGauge(string id)
    {
        for (int i = 0; i < gauges.Count; i++)
            if (string.Equals(gauges[i].Id, id, StringComparison.Ordinal)) return i;
        return -1;
    }

    private static bool TryReadEntry(GaugeEntry entry, out GaugeSpec spec)
    {
        try
        {
            if (entry.OutProvider != null)
            {
                if (!entry.OutProvider(out spec)) return false;
                if (string.IsNullOrEmpty(spec.Id)) spec.Id = entry.Id;
                return true;
            }
            if (entry.FuncProvider != null)
            {
                GaugeSpec? result = entry.FuncProvider();
                if (result.HasValue)
                {
                    spec = result.Value;
                    if (string.IsNullOrEmpty(spec.Id)) spec.Id = entry.Id;
                    return true;
                }
            }
        }
        catch (Exception e)
        {
            if (entry.LastError == null)
            {
                entry.LastError = e;
                OnError?.Invoke("ScopeGauge." + entry.Id, e);
            }
        }
        spec = default;
        return false;
    }
}
