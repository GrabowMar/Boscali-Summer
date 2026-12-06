using System;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Tactical;

public enum MissileGuard { Off, Self, Wing, Lead }
public enum MissileResponse { Break, Press }
public enum FormationInterval { Close, Standard, Open }
public enum TargetPolicy { Hold, Air, Ground, Both, Cover }
public enum EngagementReach { Slot, Long }
public enum DoctrineAllow { None, AirOnly, GroundOnly, AirAndGround }
public enum WeaponsPolicy { Auto, Missiles, Guns, NoAirToGround }
public enum RadarPolicy { On, Silent, Off }

internal enum DoctrineAxis : byte { Guard, Response, Interval, Spread, Targets, Reach, Weapons, Radar }
internal enum StoreClass : byte { Other, AirMissile, StrikeMissile, Bomb, Gun, Ecm }
internal enum StandingMode : byte { None, Cover, Opportunity }
internal enum WinchesterAction : byte { Rejoin, Rtb, Refit }
internal enum BingoAction : byte { Rtb, Refit }
internal enum NativeExit : byte { None, Landing, Transport }
internal enum TacticalExitReason : byte { None, Fuel, NoTarget, Winchester, Leash }

public readonly struct WingDoctrine : IEquatable<WingDoctrine>
{
    public readonly MissileGuard Guard;
    public readonly MissileResponse Response;
    public readonly FormationInterval Interval;
    public readonly bool SpreadWhenThreatened;
    public readonly TargetPolicy Targets;
    public readonly EngagementReach Reach;
    public readonly WeaponsPolicy Weapons;
    public readonly RadarPolicy Radar;

    public WingDoctrine(MissileGuard guard, MissileResponse response, FormationInterval interval,
        bool spreadWhenThreatened, TargetPolicy targets, EngagementReach reach, WeaponsPolicy weapons, RadarPolicy radar)
    {
        Guard = guard == MissileGuard.Off ? MissileGuard.Off : MissileGuard.Self;
        Response = guard == MissileGuard.Off ? MissileResponse.Break : response;
        Interval = interval;
        SpreadWhenThreatened = spreadWhenThreatened;
        Targets = targets;
        Reach = reach;
        Weapons = weapons;
        Radar = radar;
    }

    public static WingDoctrine Reserve => new WingDoctrine(
        MissileGuard.Self, MissileResponse.Press, FormationInterval.Close, true,
        TargetPolicy.Hold, EngagementReach.Slot, WeaponsPolicy.Auto, RadarPolicy.On);

    public static WingDoctrine Escort => new WingDoctrine(
        MissileGuard.Self, MissileResponse.Break, FormationInterval.Standard, true,
        TargetPolicy.Cover, EngagementReach.Slot, WeaponsPolicy.Auto, RadarPolicy.On);

    public static WingDoctrine Sweep => new WingDoctrine(
        MissileGuard.Self, MissileResponse.Break, FormationInterval.Open, true,
        TargetPolicy.Both, EngagementReach.Long, WeaponsPolicy.Auto, RadarPolicy.On);

    public string PatternName
    {
        get
        {
            if (SameProfile(Reserve)) return "RESERVE";
            if (SameProfile(Escort)) return "ESCORT";
            if (SameProfile(Sweep)) return "SWEEP";
            return "CUSTOM";
        }
    }

    public WingDoctrine NextPattern()
    {
        if (SameProfile(Reserve)) return Escort;
        if (SameProfile(Escort)) return Sweep;
        return Reserve;
    }

    private bool SameProfile(WingDoctrine p) =>
        Guard == p.Guard && Response == p.Response && Interval == p.Interval &&
        SpreadWhenThreatened == p.SpreadWhenThreatened && Targets == p.Targets && Reach == p.Reach;

    internal byte Get(DoctrineAxis axis)
    {
        switch (axis)
        {
            case DoctrineAxis.Guard: return (byte)Guard;
            case DoctrineAxis.Response: return (byte)Response;
            case DoctrineAxis.Interval: return (byte)Interval;
            case DoctrineAxis.Spread: return (byte)(SpreadWhenThreatened ? 1 : 0);
            case DoctrineAxis.Targets: return (byte)Targets;
            case DoctrineAxis.Reach: return (byte)Reach;
            case DoctrineAxis.Weapons: return (byte)Weapons;
            default: return (byte)Radar;
        }
    }

    internal WingDoctrine With(DoctrineAxis axis, byte value) => new WingDoctrine(
        axis == DoctrineAxis.Guard ? (MissileGuard)value : Guard,
        axis == DoctrineAxis.Response ? (MissileResponse)value : Response,
        axis == DoctrineAxis.Interval ? (FormationInterval)value : Interval,
        axis == DoctrineAxis.Spread ? value != 0 : SpreadWhenThreatened,
        axis == DoctrineAxis.Targets ? (TargetPolicy)value : Targets,
        axis == DoctrineAxis.Reach ? (EngagementReach)value : Reach,
        axis == DoctrineAxis.Weapons ? (WeaponsPolicy)value : Weapons,
        axis == DoctrineAxis.Radar ? (RadarPolicy)value : Radar);

    internal static string ValueName(DoctrineAxis axis, byte v)
    {
        switch (axis)
        {
            case DoctrineAxis.Guard: return Name((MissileGuard)v);
            case DoctrineAxis.Response: return Name((MissileResponse)v);
            case DoctrineAxis.Interval: return Name((FormationInterval)v);
            case DoctrineAxis.Spread: return v == 0 ? "NoSpread" : v == 1 ? "Spread" : null;
            case DoctrineAxis.Targets: return Name((TargetPolicy)v);
            case DoctrineAxis.Reach: return Name((EngagementReach)v);
            case DoctrineAxis.Weapons: return Name((WeaponsPolicy)v);
            default: return Name((RadarPolicy)v);
        }
    }

    private static string Name<T>(T value) where T : struct => Enum.IsDefined(typeof(T), value) ? value.ToString() : null;

    internal static bool TryAxisValue(DoctrineAxis axis, string text, out byte value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        bool ok;
        switch (axis)
        {
            case DoctrineAxis.Guard:
                MissileGuard g = MissileGuard.Self;
                ok = text.Trim().Equals("On", StringComparison.OrdinalIgnoreCase) || TryName(text, out g);
                value = (byte)g;
                break;
            case DoctrineAxis.Response: ok = TryName(text, out MissileResponse r); value = (byte)r; break;
            case DoctrineAxis.Interval: ok = TryInterval(text, out FormationInterval i) && Word(text); value = (byte)i; break;
            case DoctrineAxis.Spread: ok = TrySpread(text, out bool s); value = (byte)(s ? 1 : 0); break;
            case DoctrineAxis.Targets: ok = TryName(text, out TargetPolicy t); value = (byte)t; break;
            case DoctrineAxis.Reach: ok = TryName(text, out EngagementReach e); value = (byte)e; break;
            case DoctrineAxis.Weapons: ok = TryName(text, out WeaponsPolicy w); value = (byte)w; break;
            default: ok = TryName(text, out RadarPolicy p); value = (byte)p; break;
        }
        return ok;
    }

    private static bool TryName<T>(string text, out T value) where T : struct =>
        TryToken(text, out value) && Word(text) && Enum.IsDefined(typeof(T), value);

    private static bool Word(string text)
    {
        string t = text.Trim();
        return t.Length > 0 && char.IsLetter(t[0]);
    }

    public static bool TryParse(string text, out WingDoctrine value)
    {
        value = Reserve;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text.Trim();
        if (trimmed.Equals("Reserve", StringComparison.OrdinalIgnoreCase)) { value = Reserve; return true; }
        if (trimmed.Equals("Escort", StringComparison.OrdinalIgnoreCase)) { value = Escort; return true; }
        if (trimmed.Equals("Sweep", StringComparison.OrdinalIgnoreCase)) { value = Sweep; return true; }

        string[] parts = trimmed.Split(',');
        if (parts.Length != 6 && parts.Length != 8) return false;
        if (!TryToken(parts[0], out MissileGuard guard)) return false;
        if (!TryToken(parts[1], out MissileResponse response)) return false;
        if (!TryInterval(parts[2], out FormationInterval interval)) return false;
        if (!TrySpread(parts[3], out bool spread)) return false;
        if (!TryToken(parts[4], out TargetPolicy targets)) return false;
        if (!TryToken(parts[5], out EngagementReach reach)) return false;
        WeaponsPolicy weapons = WeaponsPolicy.Auto;
        RadarPolicy radar = RadarPolicy.On;
        if (parts.Length == 8 && (!TryName(parts[6], out weapons) || !TryName(parts[7], out radar))) return false;
        value = new WingDoctrine(guard, response, interval, spread, targets, reach, weapons, radar);
        return true;
    }

    public override string ToString()
    {
        if (Equals(Reserve)) return "Reserve";
        if (Equals(Escort)) return "Escort";
        if (Equals(Sweep)) return "Sweep";
        string spread = SpreadWhenThreatened ? "Spread" : "NoSpread";
        return Guard + "," + Response + "," + Interval + "," + spread + "," + Targets + "," + Reach + "," + Weapons + "," + Radar;
    }

    public bool Equals(WingDoctrine other) =>
        SameProfile(other) && Weapons == other.Weapons && Radar == other.Radar;

    public override bool Equals(object obj) => obj is WingDoctrine other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = (int)Guard;
            hash = (hash * 397) ^ (int)Response;
            hash = (hash * 397) ^ (int)Interval;
            hash = (hash * 397) ^ (SpreadWhenThreatened ? 1 : 0);
            hash = (hash * 397) ^ (int)Targets;
            hash = (hash * 397) ^ (int)Reach;
            hash = (hash * 397) ^ (int)Weapons;
            hash = (hash * 397) ^ (int)Radar;
            return hash;
        }
    }

    public static bool operator ==(WingDoctrine left, WingDoctrine right) => left.Equals(right);
    public static bool operator !=(WingDoctrine left, WingDoctrine right) => !left.Equals(right);

    private static bool TryToken<T>(string text, out T value) where T : struct =>
        Enum.TryParse(text.Trim(), ignoreCase: true, out value);

    private static bool TryInterval(string text, out FormationInterval interval)
    {
        string token = text.Trim();
        if (token.Equals("Std", StringComparison.OrdinalIgnoreCase))
        {
            interval = FormationInterval.Standard;
            return true;
        }
        return TryToken(token, out interval);
    }

    private static bool TrySpread(string text, out bool spread)
    {
        string token = text.Trim();
        if (token.Equals("Spread", StringComparison.OrdinalIgnoreCase)) { spread = true; return true; }
        if (token.Equals("NoSpread", StringComparison.OrdinalIgnoreCase)) { spread = false; return true; }
        spread = false;
        return false;
    }
}

internal static class WingDoctrineRules
{
    public static float IntervalClose = 0.75f, IntervalOpen = 1.5f;
    public static float ReachSlotMetres = 6000f, ReachLongMetres = 12000f;

    public static float SpacingScale(FormationInterval interval) =>
        interval == FormationInterval.Close ? IntervalClose : interval == FormationInterval.Open ? IntervalOpen : 1f;

    public static float EngageRange(EngagementReach reach) =>
        reach == EngagementReach.Long ? ReachLongMetres : ReachSlotMetres;

    public static DoctrineAllow StandingAllow(TargetPolicy targets)
    {
        switch (targets)
        {
            case TargetPolicy.Air: return DoctrineAllow.AirOnly;
            case TargetPolicy.Ground: return DoctrineAllow.GroundOnly;
            case TargetPolicy.Both: return DoctrineAllow.AirAndGround;
            default: return DoctrineAllow.None;
        }
    }
}

internal static class StoreClasses
{
    public static StoreClass Of(bool gun, bool jammer, bool missile, bool bomb, float antiAir, float antiSurface)
    {
        if (gun) return StoreClass.Gun;
        if (jammer) return StoreClass.Ecm;
        if (missile) return antiAir >= antiSurface ? StoreClass.AirMissile : StoreClass.StrikeMissile;
        return bomb ? StoreClass.Bomb : StoreClass.Other;
    }
}

internal static class WeaponsFilter
{
    public static string Refusal(WeaponsPolicy policy, bool anyGun, bool anyMissile) =>
        policy == WeaponsPolicy.Guns && !anyGun ? "carries no gun"
        : policy == WeaponsPolicy.Missiles && !anyMissile ? "carries no missiles"
        : null;

    public static bool AllowsStation(WeaponsPolicy policy, StoreClass store, bool sarh, bool radarWanted)
    {
        if (store == StoreClass.Ecm) return true;
        if (sarh && !radarWanted) return false;
        switch (policy)
        {
            case WeaponsPolicy.Missiles: return store == StoreClass.AirMissile || store == StoreClass.StrikeMissile;
            case WeaponsPolicy.Guns: return store == StoreClass.Gun;
            default: return true;
        }
    }

    public static bool AllowsTarget(WeaponsPolicy policy, bool air) => policy != WeaponsPolicy.NoAirToGround || air;

    public static bool Restricts(WeaponsPolicy policy, bool radarWanted) => policy != WeaponsPolicy.Auto || !radarWanted;
}

internal static class StandingFire
{
    public static float CheckSeconds = 0.5f, FireSeconds = 4f;

    public static StandingMode Decide(TargetPolicy targets, out DoctrineAllow allow)
    {
        allow = WingDoctrineRules.StandingAllow(targets);
        if (targets == TargetPolicy.Cover) return StandingMode.Cover;
        return allow == DoctrineAllow.None ? StandingMode.None : StandingMode.Opportunity;
    }

    public static bool Saturated(int committed, int inFlight, float attacksNeeded) =>
        committed + inFlight >= System.Math.Max(1f, attacksNeeded);

    public static bool Allows(DoctrineAllow allow, bool air) =>
        allow == DoctrineAllow.AirAndGround || (air ? allow == DoctrineAllow.AirOnly : allow == DoctrineAllow.GroundOnly);

    public static bool InEnvelope(float range, float minRange, float maxRange, float targetAlt, float minAlt, float maxAlt,
        float offBoresightDeg, float maxOffBoresightDeg, float ownSpeed, float minOwnSpeed)
    {
        if (maxRange > 0f && range > maxRange) return false;
        if (range < minRange) return false;
        float floor = maxRange > 0f ? minAlt * range / maxRange : minAlt;
        if (targetAlt < floor || targetAlt > maxAlt || ownSpeed < minOwnSpeed) return false;
        return offBoresightDeg < maxOffBoresightDeg;
    }
}

internal sealed class FireCadence
{
    private float check, sinceShot = float.MaxValue;

    public bool Due(float dt, float intervalScale = 1f)
    {
        check += dt;
        if (sinceShot < float.MaxValue) sinceShot += dt;
        if (check < StandingFire.CheckSeconds - 1e-4f) return false;
        check = 0f;
        return sinceShot >= StandingFire.FireSeconds * intervalScale - 1e-4f;
    }

    public void Fired() => sinceShot = 0f;
}

internal static class AirTactics
{
    public static float HotShare = 0.8f, ColdShare = 0.4f;
    public static float CrankMinRange = 4500f, BracketMinRange = 6000f, HotAspectDeg = 60f, CrankDeg = 45f, BracketDeg = 30f;
    public static float MenaceRange = 3000f, MenaceConeDeg = 40f, CoverBonus = 2f, KeepBonus = 1.15f, PairBonus = 1.5f;
    public static float BreakSeconds = 3f, BreakDistance = 1000f, BreakClimb = 0.2f;
    public static float SwapMarginDeg = 15f, SupportRange = 20000f;

    public static bool BreakNow(Vec3 missileToUs, Vec3 missileVelMinusOurs)
    {
        float range = missileToUs.Length;
        if (range < 1f) return false;
        float closing = Vec3.Dot(missileToUs / range, missileVelMinusOurs);
        return closing > 1f && range / closing < BreakSeconds;
    }

    public static Vec3 Beam(Vec3 missileToUs, Vec3 ownVel)
    {
        Vec3 h = missileToUs.Horizontal;
        if (h.SqrLength < 1f) h = ownVel.Horizontal;
        if (h.SqrLength < 1e-6f) return Vec3.Right;
        var side = new Vec3(h.Z, 0f, -h.X).Normalized;
        return Vec3.Dot(side, ownVel) < 0f ? -side : side;
    }

    public static float AspectDeg(Vec3 toTarget, Vec3 targetVel)
    {
        if (targetVel.SqrLength < 1f || toTarget.SqrLength < 1f) return 0f;
        float cos = Vec3.Dot(targetVel.Normalized, -toTarget.Normalized);
        return (float)(System.Math.Acos(System.Math.Max(-1f, System.Math.Min(1f, cos))) * 180.0 / System.Math.PI);
    }

    public static float ShotRange(float maxRange, float aspectDeg) =>
        maxRange * (HotShare + (ColdShare - HotShare) * System.Math.Max(0f, System.Math.Min(1f, aspectDeg / 180f)));

    public static int Role(float myAspectDeg, float otherAspectDeg) =>
        myAspectDeg + SwapMarginDeg < otherAspectDeg ? -1 : otherAspectDeg + SwapMarginDeg < myAspectDeg ? 1 : 0;

    public static float OffsetDeg(float range, float aspectDeg, bool missileOut, bool paired, int role = 0) =>
        range < CrankMinRange || aspectDeg > HotAspectDeg ? 0f
        : missileOut || role < 0 ? CrankDeg
        : role > 0 ? 0f
        : paired && range > BracketMinRange ? BracketDeg
        : 0f;

    public static Vec3 Offset(Vec3 v, float deg)
    {
        double rad = deg * System.Math.PI / 180.0;
        float c = (float)System.Math.Cos(rad), s = (float)System.Math.Sin(rad);
        return new Vec3(v.X * c + v.Z * s, v.Y, v.Z * c - v.X * s);
    }

    public static Vec3 OffsetToward(Vec3 v, float deg, Vec3 nose)
    {
        Vec3 a = Offset(v, deg), b = Offset(v, -deg);
        return Vec3.Dot(a, nose) >= Vec3.Dot(b, nose) ? a : b;
    }

    public static bool Menaces(Vec3 friendToHostile, Vec3 friendFwd, Vec3 hostileFwd)
    {
        float sq = friendToHostile.SqrLength;
        if (sq > MenaceRange * MenaceRange || sq < 1f) return false;
        Vec3 dir = friendToHostile.Normalized;
        return Vec3.Dot(dir, friendFwd) < 0f && Vec3.Dot(hostileFwd, -dir) > (float)System.Math.Cos(MenaceConeDeg * System.Math.PI / 180.0);
    }
}

internal static class CombatDoctrine
{
    public static bool FollowOn(TacticalExitReason reason, WinchesterAction winchester, BingoAction bingo, out RecoveryIntent intent)
    {
        intent = RecoveryIntent.Rtb;
        if (reason == TacticalExitReason.Fuel)
        {
            intent = bingo == BingoAction.Refit ? RecoveryIntent.Refit : RecoveryIntent.Rtb;
            return true;
        }
        if (reason != TacticalExitReason.Winchester || winchester == WinchesterAction.Rejoin) return false;
        intent = winchester == WinchesterAction.Refit ? RecoveryIntent.Refit : RecoveryIntent.Rtb;
        return true;
    }
}

internal sealed class OutnumberedJudge
{
    public static float DwellSeconds = 5f, ConfirmSeconds = 10f, RadiusMetres = 15000f;
    public static float ThreatMinRadarAlt = 10f, ThreatMinAntiAir = 0.2f;

    private float clock, refusedAt = float.NegativeInfinity;

    public bool Overridden { get; private set; }

    public static bool Outnumbered(int hostiles, int members, float ratio) =>
        ratio > 0f && members > 0 && hostiles >= ratio * members;

    public static bool IsAirThreat(bool accurate, float radarAlt, float antiAir) =>
        accurate && radarAlt > ThreatMinRadarAlt && antiAir >= ThreatMinAntiAir;

    public bool Update(int hostiles, int members, float ratio, float dt)
    {
        if (Overridden || !Outnumbered(hostiles, members, ratio))
        {
            clock = 0f;
            return false;
        }
        clock += dt;
        if (clock < DwellSeconds) return false;
        clock = 0f;
        return true;
    }

    public bool Holds(int hostiles, int members, float ratio) => !Overridden && Outnumbered(hostiles, members, ratio);

    public bool AllowEngage(int hostiles, int members, float ratio, float now)
    {
        if (!Outnumbered(hostiles, members, ratio)) return true;
        if (now >= refusedAt && now - refusedAt <= ConfirmSeconds)
        {
            Overridden = true;
            return true;
        }
        refusedAt = now;
        return false;
    }

    public void Reset()
    {
        clock = 0f;
        refusedAt = float.NegativeInfinity;
        Overridden = false;
    }

    public void Idle() => clock = 0f;
}

internal struct CombatSituation
{
    public float AnchorDistance;
    public float Ammo;
    public bool Bingo, AnchorPresent;
    public NativeExit Exit;
    public float NoTargetSeconds;
    public float LeashMetres;
}

internal static class CombatSupervisor
{
    public static float LeashMetres = 20000f, NoTargetSeconds = 15f;

    public static bool TakeBack(in CombatSituation s, out TacticalExitReason reason)
    {
        reason = s.Bingo ? TacticalExitReason.Fuel
            : s.Exit != NativeExit.None || s.NoTargetSeconds > NoTargetSeconds ? TacticalExitReason.NoTarget
            : s.Ammo <= 0f ? TacticalExitReason.Winchester
            : s.AnchorPresent && s.AnchorDistance > (s.LeashMetres > 0f ? s.LeashMetres : LeashMetres) ? TacticalExitReason.Leash
            : TacticalExitReason.None;
        return reason != TacticalExitReason.None;
    }
}
