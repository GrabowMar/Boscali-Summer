using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum GearLamp { Unknown, Up, Down, Moving }

internal enum LampState { Dark, On, Caution, Warning }

internal struct SystemStates
{
    public GearLamp Gear;
    public bool? FlightAssist, AutoHover, RadarEmitting, NightVision;

    public bool? Laser;

    public FuelState Fuel;
    public DamageState Damage;

    public float Heat;
    public bool AcesInbound;

    public string NvgLegend;
}

internal struct Lamp
{
    public string Legend;
    public LampState State;
    public bool Flash;
    public bool Present;
}

internal static class HudLamps
{
    public const int Count = 8;

    public const int Fuel = 0, Dmg = 1, Ace = 2, Gear = 3, Rdr = 4, Nvg = 5, Hovr = 6, FaOff = 7;

    public const float AceCaution = 0.75f;

    public const int NvgMaxLegend = 5;

    public static void Fill(in SystemStates s, Lamp[] lamps)
    {
        lamps[Fuel] = s.Fuel.Valid && (s.Fuel.Joker || s.Fuel.Bingo)
            ? new Lamp { Legend = s.Fuel.Bingo ? "BINGO" : "JOKER", Present = true, State = s.Fuel.Bingo ? LampState.Warning : LampState.Caution, Flash = s.Fuel.Bingo }
            : Mode("LASR", s.Laser, LampState.On);
        SystemsHeadline h = SystemsMath.Headline(s.Damage, default(FuelState));
        ScopeTone tone = SystemsMath.HeadlineTone(h, s.Damage);
        lamps[Dmg] = new Lamp
        {
            Legend = DamageWord(h), Present = s.Fuel.Valid,
            State = tone == ScopeTone.Red ? LampState.Warning : tone == ScopeTone.Amber ? LampState.Caution : LampState.Dark,
            Flash = h == SystemsHeadline.Fire,
        };
        lamps[Ace] = AceLamp(s.Heat, s.AcesInbound);
        lamps[Gear] = new Lamp
        {
            Legend = "GEAR", Present = s.Gear != GearLamp.Unknown,
            State = s.Gear == GearLamp.Down ? LampState.On : s.Gear == GearLamp.Moving ? LampState.Caution : LampState.Dark,
            Flash = s.Gear == GearLamp.Moving,
        };
        lamps[Rdr] = Mode("RDR", s.RadarEmitting, LampState.On);
        lamps[Nvg] = Mode(s.NightVision == true && s.NvgLegend != null && s.NvgLegend.Length <= NvgMaxLegend ? s.NvgLegend : "NVG", s.NightVision, LampState.On);
        lamps[Hovr] = Mode("HOVR", s.AutoHover, LampState.On);
        lamps[FaOff] = Mode("FA OFF", s.FlightAssist.HasValue ? !s.FlightAssist.Value : (bool?)null, LampState.On);
    }

    public static string DamageWord(SystemsHeadline h) =>
        h == SystemsHeadline.Fire ? "FIRE" : h == SystemsHeadline.EngineOut ? "ENG" : h == SystemsHeadline.FuelLeak ? "LEAK" : h == SystemsHeadline.Structure ? "STR" : "DMG";

    public static void Slot(int i, float w, out float x, out int row) { x = (i % 4) * (w / 4f); row = i / 4; }

    public static Lamp AceLamp(float heat, bool hunting) => new Lamp
    {
        Legend = "ACE", Present = !float.IsNaN(heat),
        State = !float.IsNaN(heat) && (heat >= AceCaution || hunting) ? LampState.Caution : LampState.Dark,
    };

    public static bool Drawn(LampState state, bool changed, bool showDark) => showDark || changed || state != LampState.Dark;

    private static Lamp Mode(string legend, bool? on, LampState lit) =>
        new Lamp { Legend = legend, Present = on.HasValue, State = on == true ? lit : LampState.Dark };
}

internal static class LampLine
{
    public const float Marker = 0f, SlotGap = 10f, PackedGap = 14f, MinGap = 4f;

    public static float Width(int letters) => Marker + (float)Math.Ceiling(letters * 7.8f * HudType.BoardBoost);

    public static float PlaceRight(ReadOnlySpan<float> widths, float right, bool slots, Span<float> xs)
    {
        if (widths.Length == 0) return right;
        float sum = 0f, gap = slots ? SlotGap : PackedGap;
        foreach (float w in widths) sum += w;
        int gaps = widths.Length - 1;
        if (gaps > 0 && sum + gaps * gap > right) gap = Math.Max(MinGap, (right - sum) / gaps);
        float x = right - sum - gaps * gap, left = x;
        for (int i = 0; i < widths.Length; i++) { xs[i] = x; x += widths[i] + gap; }
        return left;
    }
}

/// <summary>
/// Estimates fuel endurance from a smoothed burn rate and raises JOKER, then BINGO, when the fuel left nears what the
/// flight to the nearest field needs plus a reserve.
/// </summary>
internal sealed class FuelEndurance
{
    public const float RateTau = 60f, ReserveFraction = 0.1f, ClearMargin = 0.05f, MinSpeed = 50f, JokerMargin = 0.15f;

    public const float CautionLevel = 0.25f, WarningLevel = 0.10f;

    private float lastFuel = float.NaN, rate = float.NaN, need;

    public bool Bingo { get; private set; }
    public bool Joker { get; private set; }

    public bool JokerNow { get; private set; }

    public float EnduranceSeconds => float.IsNaN(rate) || rate <= 0f || float.IsNaN(lastFuel) ? float.PositiveInfinity : lastFuel / rate;

    public float Need => need;

    public bool HasNeed { get; private set; }

    public bool Update(float fuel, float distanceToField, float cruiseSpeed, float dt, bool afterburner = false)
    {
        JokerNow = false;
        if (!float.IsNaN(lastFuel) && dt > 0f && !afterburner)
        {
            float instant = Math.Max(0f, (lastFuel - fuel) / dt);
            rate = float.IsNaN(rate) ? instant : rate + (instant - rate) * Math.Min(1f, dt / RateTau);
        }
        lastFuel = fuel;
        if (float.IsNaN(distanceToField))
        {
            Bingo = Joker = HasNeed = false;
            return false;
        }
        if (float.IsNaN(rate) || rate <= 0f) return false;
        float needed = rate * distanceToField / Math.Max(cruiseSpeed, MinSpeed) + ReserveFraction;
        need = needed;
        HasNeed = true;
        if (Joker && fuel > needed + JokerMargin + ClearMargin) Joker = false;
        if (!Joker && fuel < needed + JokerMargin)
        {
            Joker = true;
            JokerNow = fuel >= needed;
        }
        if (Bingo && fuel > needed + ClearMargin) Bingo = false;
        if (Bingo || fuel >= needed) return false;
        Bingo = true;
        return true;
    }

    public void Reset()
    {
        lastFuel = rate = float.NaN;
        need = 0f;
        Bingo = Joker = JokerNow = HasNeed = false;
    }

    public static HudTone Tone(float level, bool bingo, bool joker)
    {
        if (bingo || (float.IsFinite(level) && level <= WarningLevel)) return HudTone.Warning;
        if (joker || (float.IsFinite(level) && level <= CautionLevel)) return HudTone.Caution;
        return HudTone.Info;
    }
}

internal struct FuelState
{
    public bool Valid;

    public float Level;

    public float EnduranceS;
    public bool Bingo, Joker;

    public string Field;
    public float FieldM;

    public float FieldRelDeg;

    public float FieldBearingDeg;

    public bool HasNeed;
    public float Need;
    public HudTone Tone;
}

internal static class FuelText
{
    public static string Legend(bool bingo, bool joker, HudTone tone) =>
        bingo ? "BINGO" : joker ? "JOKER" : tone != HudTone.Info ? "LOW" : "FUEL";
}

[Flags]
internal enum DamageFlags : byte { None = 0, EngineDamaged = 1, FuelLeak = 2, Fire = 4 }

internal struct DamageState
{
    public DamageFlags Flags;

    public int Engines, EnginesOut;

    public float DetachedRatio;

    public byte EngineSlots, EngineOut, Leak, Fire, WingLoss;
}

[Flags]
internal enum ZoneSide : byte { None = 0, Left = 1, Centre = 2, Right = 4 }

internal static class HudDamage
{
    public const int MaxLamps = 4;

    public const float StructureCaution = 0.10f, StructureWarning = 0.25f;

    public static int Fill(in DamageState s, Lamp[] lamps)
    {
        int n = 0;
        if ((s.Flags & DamageFlags.Fire) != 0) lamps[n++] = new Lamp { Legend = "FIRE", Present = true, State = LampState.Warning, Flash = true };
        bool engineOut = s.EnginesOut > 0;
        if (engineOut && n < MaxLamps)
            lamps[n++] = new Lamp
            {
                Legend = s.Engines > 1 && s.EnginesOut < s.Engines ? s.EnginesOut + (s.EnginesOut == 1 ? " ENGINE OUT" : " ENGINES OUT") : "ENGINE OUT",
                Present = true, State = LampState.Warning,
            };
        if ((s.Flags & DamageFlags.FuelLeak) != 0 && n < MaxLamps) lamps[n++] = new Lamp { Legend = "FUEL LEAK", Present = true, State = LampState.Caution };
        if (s.DetachedRatio >= StructureCaution && n < MaxLamps)
        {
            int left = (int)Math.Round((1f - Math.Min(1f, s.DetachedRatio)) * 100f, MidpointRounding.AwayFromZero);
            lamps[n++] = new Lamp
            {
                Legend = "HULL " + left + "%", Present = true,
                State = s.DetachedRatio >= StructureWarning ? LampState.Warning : LampState.Caution,
            };
        }
        if ((s.Flags & DamageFlags.EngineDamaged) != 0 && !engineOut && n < MaxLamps)
            lamps[n++] = new Lamp { Legend = "ENGINE HIT", Present = true, State = LampState.Caution };
        for (int i = n; i < lamps.Length; i++) lamps[i] = default;
        return n;
    }
}

internal struct CmStation
{
    public string Tag;
    public int Ammo, Max;

    public bool Chargeable;

    public byte Mask;

    public float Charge;
    public bool Active;

    public bool Selected;

    public int Icon;
}

internal enum CmLevel : byte { Ok, Low, Empty }

internal static class HudCm
{
    public const int MaxStations = 6;

    public const float LowShare = 0.25f;
    public const byte IrMask = 1, RadarMask = 2;

    public static byte MaskOf(bool ir, bool radar) => (byte)((ir ? IrMask : 0) | (radar ? RadarMask : 0));

    public static byte SeekerMask(string seeker) =>
        seeker == "IR" ? IrMask : seeker == "ARH" || seeker == "SARH" ? RadarMask : (byte)0;

    public static string TagOf(byte mask, bool chargeable, string name)
    {
        if (!string.IsNullOrEmpty(name) && name.IndexOf("VEIL", StringComparison.OrdinalIgnoreCase) >= 0) return "SMK";
        if ((mask & IrMask) != 0) return "IR";
        if ((mask & RadarMask) != 0) return chargeable ? "JAM" : "RDR";
        if (string.IsNullOrEmpty(name)) return "CM";
        if (chargeable && name == "TAC CAMO") return "CAMO";
        string upper = name.Trim().ToUpperInvariant();
        return upper.Length <= 3 ? upper : upper.Substring(0, 3);
    }

    public static int CycleRank(string name, string[] cycle, int known)
    {
        for (int i = 0; i < known; i++) if (cycle[i] == name) return i;
        return known;
    }

    public static void CycleOrder(int[] rank, int count, int[] order)
    {
        for (int i = 0; i < count; i++) order[i] = i;
        for (int a = 1; a < count; a++)
            for (int b = a; b > 0 && rank[order[b]] < rank[order[b - 1]]; b--) (order[b], order[b - 1]) = (order[b - 1], order[b]);
    }

    public static CmLevel Level(in CmStation s)
    {
        if (s.Chargeable) return CmLevel.Ok;
        if (s.Ammo <= 0) return CmLevel.Empty;
        return s.Max > 0 && s.Ammo <= (int)Math.Ceiling(s.Max * LowShare) ? CmLevel.Low : CmLevel.Ok;
    }

    public static string Word(in CmStation s) => s.Tag == "IR" ? "FLR" : s.Tag == "RDR" ? "CHF" : s.Tag ?? "CM";
}

internal struct ThreatPicture
{
    public int Missiles;
    public float SinceLock, SinceSpike;

    public bool HasBearing;
    public float BearingDeg, ElevationDeg;
    public bool BearingIsMissile;

    public static ThreatPicture Clear => new ThreatPicture
    {
        SinceLock = float.PositiveInfinity, SinceSpike = float.PositiveInfinity,
    };
}

internal static class HudThreats
{
    public const int Count = 3;
    public const float LockHold = 2f, LockFlash = 1f, SpikeHold = 1.5f;

    public const float ContactHoldS = 6f;

    public static void Fill(in ThreatPicture t, Lamp[] lamps)
    {
        bool locked = t.SinceLock < LockHold;
        lamps[0] = new Lamp { Legend = "LOCK", Present = true, State = locked ? LampState.Warning : LampState.Dark, Flash = locked && t.SinceLock < LockFlash };
        lamps[1] = new Lamp { Legend = "SPK", Present = true, State = t.SinceSpike < SpikeHold ? LampState.Caution : LampState.Dark };
        lamps[2] = new Lamp
        {
            Legend = t.Missiles > 1 ? "MSL " + Math.Min(t.Missiles, 9) : "MSL", Present = true,
            State = t.Missiles > 0 ? LampState.Warning : LampState.Dark, Flash = t.Missiles > 0,
        };
    }

    public static bool Retained(float now, float lockAt, float spikeAt, float hold) => now - Math.Max(lockAt, spikeAt) < hold;

    public static void Clock(float x, float y, float z, out float bearingDeg, out float elevationDeg)
    {
        bearingDeg = (float)(Math.Atan2(x, z) * 180.0 / Math.PI);
        elevationDeg = (float)(Math.Atan2(y, Math.Sqrt(x * x + z * z)) * 180.0 / Math.PI);
    }
}

internal enum ShotState { Empty, InFlight, Hit, Miss, Defeated }

internal static class ShotRules
{
    public const float MinDeliveryBlast = 3f;

    public static bool IsDelivery(float blastDamage, bool jammer) => !jammer && blastDamage >= MinDeliveryBlast;

    public static bool Hit(bool hitArmor, bool useUnit) => hitArmor || useUnit;
}

/// <summary>
/// Records the fate of the missiles and bombs you launched (in flight, hit, miss, defeated) with time and place, for the
/// shot page and the HIT, MISSED and DECOYED callouts.
/// </summary>
internal sealed class ShotLedger
{
    public const int Capacity = 8;
    public const float KeepSeconds = 60f, LostGrace = 3f;

    private readonly int[] ids = new int[Capacity];
    private readonly ShotState[] states = new ShotState[Capacity];
    private readonly bool[] bombs = new bool[Capacity], placed = new bool[Capacity], defeatedFlag = new bool[Capacity];
    private readonly string[] names = new string[Capacity];
    private readonly long[] order = new long[Capacity];
    private readonly float[] times = new float[Capacity], seen = new float[Capacity], x = new float[Capacity], y = new float[Capacity], z = new float[Capacity];
    private long next;
    public int Version { get; private set; }

    public ShotState State(int i) => states[i];
    public int Id(int i) => ids[i];
    public string Name(int i) => names[i];

    public float Time(int i) => times[i];

    public int IndexOf(int id)
    {
        for (int i = 0; i < Capacity; i++) if (states[i] != ShotState.Empty && ids[i] == id) return i;
        return -1;
    }

    public int InOrder(int[] into)
    {
        int n = 0;
        for (int i = 0; i < Capacity && n < into.Length; i++) if (states[i] != ShotState.Empty) into[n++] = i;
        for (int a = 1; a < n; a++)
            for (int b = a; b > 0 && order[into[b]] < order[into[b - 1]]; b--) { int t = into[b]; into[b] = into[b - 1]; into[b - 1] = t; }
        return n;
    }

    public bool TryPlace(int i, out float px, out float py, out float pz)
    {
        px = x[i]; py = y[i]; pz = z[i];
        return states[i] != ShotState.Empty && states[i] != ShotState.InFlight && placed[i];
    }

    public void Launch(int id, bool bomb, string name, float now)
    {
        int slot = Array.IndexOf(states, ShotState.Empty);
        if (slot < 0) slot = OldestResolved();
        if (slot < 0) return;
        ids[slot] = id; bombs[slot] = bomb; names[slot] = name; states[slot] = ShotState.InFlight; times[slot] = now; seen[slot] = now;
        order[slot] = ++next; placed[slot] = false; defeatedFlag[slot] = false;
        Version++;
    }

    public void MarkLost(int id, bool lost = true)
    {
        int i = IndexOf(id);
        if (i >= 0 && states[i] == ShotState.InFlight) defeatedFlag[i] = lost;
    }

    public void Detonate(int id, bool hit, float now, float px = float.NaN, float py = float.NaN, float pz = float.NaN)
    {
        int i = IndexOf(id);
        if (i < 0 || states[i] != ShotState.InFlight) return;
        Resolve(i, hit ? ShotState.Hit : defeatedFlag[i] ? ShotState.Defeated : ShotState.Miss, now, px, py, pz);
    }

    public void Expire(float now, Func<int, bool> flying)
    {
        for (int i = 0; i < Capacity; i++)
        {
            if (states[i] == ShotState.InFlight)
            {
                if (flying != null && flying(ids[i])) seen[i] = now;
                else if (now - seen[i] > LostGrace) Resolve(i, defeatedFlag[i] ? ShotState.Defeated : ShotState.Miss, now, float.NaN, float.NaN, float.NaN);
            }
            else if (states[i] != ShotState.Empty && now - times[i] > KeepSeconds) { states[i] = ShotState.Empty; Version++; }
        }
    }

    public void Clear()
    {
        Array.Clear(states, 0, Capacity);
        Version++;
    }

    private void Resolve(int i, ShotState state, float now, float px, float py, float pz)
    {
        states[i] = state;
        times[i] = now;
        placed[i] = !float.IsNaN(px);
        x[i] = px; y[i] = py; z[i] = pz;
        Version++;
    }

    private int OldestResolved()
    {
        int best = -1;
        for (int i = 0; i < Capacity; i++)
            if (states[i] != ShotState.Empty && states[i] != ShotState.InFlight && (best < 0 || times[i] < times[best])) best = i;
        return best;
    }
}

internal static class LampTest
{
    public const float Step = 0.1f, Hold = 1.2f;

    public static bool Running(float t) => t >= 0f && t < Hold;

    public static bool Lit(int index, float t) => Running(t) && t > Step * index;
}

internal static class Attitude
{
    public static float Bank(float rightY, float upY) => (float)(Math.Atan2(-rightY, upY) * 180.0 / Math.PI);

    public static float Slip(float vx, float vz) =>
        vx * vx + vz * vz < 400f ? 0f : (float)(Math.Atan2(vx, Math.Abs(vz)) * 180.0 / Math.PI);
}

internal enum ThreatKind : byte { None, Spike, Lock, Missile }

internal struct ThreatContact
{
    public ThreatKind Kind;

    public string Name;

    public string Seeker;

    public bool Locked;
    public float RangeM, ClosureMps, TtiS;

    public float AgeS;

    public float BearingDeg, ElevationDeg;
}

internal static class ThreatRank
{
    public const int MaxRows = 2;

    public const float MinClosureMps = 15f;

    public const float MaxTtiS = 99f;

    public static float Tti(float rangeM, float closureMps)
    {
        if (float.IsNaN(rangeM) || float.IsNaN(closureMps) || closureMps < MinClosureMps || rangeM < 0f) return float.NaN;
        float t = rangeM / closureMps;
        return t > MaxTtiS ? float.NaN : t;
    }

    public static int Compare(in ThreatContact a, in ThreatContact b)
    {
        if (a.Kind != b.Kind) return a.Kind > b.Kind ? -1 : 1;
        if (a.Kind == ThreatKind.Missile)
        {
            bool ta = !float.IsNaN(a.TtiS), tb = !float.IsNaN(b.TtiS);
            if (ta != tb) return ta ? -1 : 1;
            if (ta && a.TtiS != b.TtiS) return a.TtiS < b.TtiS ? -1 : 1;
            if (a.Locked != b.Locked) return a.Locked ? -1 : 1;
        }
        bool ra = !float.IsNaN(a.RangeM), rb = !float.IsNaN(b.RangeM);
        if (ra != rb) return ra ? -1 : 1;
        if (ra && a.RangeM != b.RangeM) return a.RangeM < b.RangeM ? -1 : 1;
        return a.AgeS < b.AgeS ? -1 : a.AgeS > b.AgeS ? 1 : 0;
    }

    public static int Insert(ThreatContact[] rows, int count, in ThreatContact c)
    {
        int at = 0;
        while (at < count && Compare(rows[at], c) <= 0) at++;
        if (at >= rows.Length) return count;
        int last = Math.Min(count, rows.Length - 1);
        for (int i = last; i > at; i--) rows[i] = rows[i - 1];
        rows[at] = c;
        return Math.Min(rows.Length, count + 1);
    }
}

internal struct MissileTrack
{
    public int Id;
    public string Name;
    public float OwnM;
    public float TargetM;
    public bool HasTarget;
    public string TargetName;
    public float AgeS;
}

internal static class MissileTracks
{
    public const int MaxShown = 3;

    private static readonly char[] Scratch = new char[64];

    public static string Status(int count, float closestOwnM, AvUnits units)
    {
        if (count <= 0) return string.Empty;
        char[] buf = Scratch;
        int len = AvNumFormat.Write(buf, 0, count, 0);
        len = AvNumFormat.Append(buf, len, count == 1 ? " MSL · " : " MSL · CLOSEST ");
        len = AvUnitTable.DistanceReading(buf, len, closestOwnM, units);
        return new string(buf, 0, len);
    }
}
