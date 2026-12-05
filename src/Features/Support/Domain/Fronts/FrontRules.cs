using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Fronts;

internal enum Front : byte { Space = 0, Cyber = 1, Sof = 2 }

internal enum FrontDirective : byte { Recon = 0, Strike = 1, Defend = 2, Balanced = 3, Attack = 4, Sabotage = 5, Hold = 6 }

internal enum ProgrammeId : byte
{
    Readiness = 0, LaunchSatellite = 1, UplinkSite = 2, Asat = 3, DataCenter = 4, EwTruck = 5, ZeroDay = 6, TrainTeam = 7, Camp = 8, Fob = 9
}

internal enum BuildClass : byte { Infrastructure, Asset, Operation }

internal readonly struct FrontProgramme
{
    public readonly ProgrammeId Id;
    public readonly Front? Front;
    public readonly string Name;
    public readonly float Cost;
    public readonly float BuildSeconds;
    public readonly string Requires;

    public FrontProgramme(ProgrammeId id, Front? front, string name, float cost, float build, string requires)
    { Id = id; Front = front; Name = name; Cost = cost; BuildSeconds = build; Requires = requires; }
}

internal static class FrontRules
{
    public const int FrontCount = 3, MaxQueue = 4, TeamCap = 4, LogCapacity = 8;
    public const int PadCap = 3, BirdsPerPad = 3, BirdCap = 9, DataCenterCap = 2, TruckCap = 2, CampCap = 2, TeamsPerBase = 2;
    public const float SeedFunds = 500f, BudgetCap = 1000f, MaxSeed = BudgetCap, QuartermasterIdleSeconds = 180f,
        TruckReachMetres = 20000f, TruckPackSeconds = 45f, PadPickMetres = 8000f, FobPickMetres = 1000f;
    public const float DefaultShare = 0.03f, DefaultShareCap = 250f, MaxShareCap = 5000f,
        DonateRate = 3f, MaxShare = 0.10f, ShareIntervalSeconds = 60f, LockSeconds = 60f;

    public static float ClampShare(float share) => float.IsNaN(share) ? DefaultShare : Math.Clamp(share, 0f, MaxShare);

    public static readonly FrontProgramme[] Programmes =
    {
        new FrontProgramme(ProgrammeId.Readiness, null, "READINESS", 0f, 0f, "RETIRED"),
        new FrontProgramme(ProgrammeId.LaunchSatellite, Front.Space, "SATELLITE", 300f, 90f, "A FREE PAD SLOT AND A KIND NOT UP"),
        new FrontProgramme(ProgrammeId.UplinkSite, Front.Space, "LAUNCH PAD", 200f, 90f, "A PAD BELOW MAX"),
        new FrontProgramme(ProgrammeId.Asat, Front.Space, "ASAT", 450f, 120f, ""),
        new FrontProgramme(ProgrammeId.DataCenter, Front.Cyber, "DATA CENTER", 250f, 120f, "A DATA CENTER BELOW MAX"),
        new FrontProgramme(ProgrammeId.EwTruck, Front.Cyber, "EW TRUCK", 120f, 90f, "A DATA CENTER WITH NO TRUCK"),
        new FrontProgramme(ProgrammeId.ZeroDay, Front.Cyber, "ZERO-DAY", 600f, 180f, ""),
        new FrontProgramme(ProgrammeId.TrainTeam, Front.Sof, "TEAM", 120f, 90f, "A CAMP OR FOB WITH ROOM"),
        new FrontProgramme(ProgrammeId.Camp, Front.Sof, "CAMP", 150f, 120f, "A CAMP BELOW MAX"),
        new FrontProgramme(ProgrammeId.Fob, Front.Sof, "FOB", 700f, 180f, "A HELD BUILDING"),
    };

    public static BuildClass Class(ProgrammeId id) =>
        id == ProgrammeId.UplinkSite || id == ProgrammeId.DataCenter || id == ProgrammeId.Camp || id == ProgrammeId.Fob ? BuildClass.Infrastructure :
        id == ProgrammeId.LaunchSatellite || id == ProgrammeId.EwTruck || id == ProgrammeId.TrainTeam ? BuildClass.Asset : BuildClass.Operation;

    public static FrontProgramme Info(ProgrammeId id) => Programmes[(int)id];

    public static bool BelongsTo(Front front, ProgrammeId id) =>
        (int)id < Programmes.Length && id != ProgrammeId.Readiness && Programmes[(int)id].Front == front;

    public static float Cost(ProgrammeId id, float scale) => Math.Max(1f, (float)Math.Round(Info(id).Cost * Sane(scale)));

    public static float BuildSeconds(ProgrammeId id) => Info(id).BuildSeconds;

    internal static float Sane(float scale) => float.IsFinite(scale) && scale > 0f ? scale : 1f;

    public static bool IsValid(Front front, FrontDirective d)
    {
        switch (front)
        {
            case Front.Space: return d == FrontDirective.Recon || d == FrontDirective.Strike || d == FrontDirective.Defend;
            case Front.Cyber: return d == FrontDirective.Defend || d == FrontDirective.Balanced || d == FrontDirective.Attack;
            case Front.Sof: return d == FrontDirective.Recon || d == FrontDirective.Sabotage || d == FrontDirective.Hold;
            default: return false;
        }
    }

    public static FrontDirective DefaultDirective(Front front) => front == Front.Cyber ? FrontDirective.Balanced : FrontDirective.Recon;

    public static string Name(Front f) => f == Front.Space ? "SPACE" : f == Front.Cyber ? "CYBER" : "SOF";

    public static string Name(FrontDirective d) => d.ToString().ToUpperInvariant();

    public static string Clock(float seconds)
    {
        if (!float.IsFinite(seconds)) return "0:00";
        int s = (int)Math.Ceiling(Math.Min(Math.Max(0f, seconds), 1e9f));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }
}

internal struct FrontSides
{
    public int BirdsUp;
    public int UplinksLive, UplinksTotal;
    public bool JamsOpponent;
    public int HeldEnemyNodes;
    public int AnchorsLive;
    public float Trace;
    public int TeamsAfield, HeldBuildings, CampsLive;
}

internal static class FrontSuperiority
{
    public static int Compute(Front front, in FrontSides own, in FrontSides enemy)
    {
        float sum;
        switch (front)
        {
            case Front.Space:
                sum = SpaceKinds(own, enemy) + SpacePads(own, enemy);
                break;
            case Front.Cyber:
                sum = Clamp(50f * (own.HeldEnemyNodes - enemy.HeldEnemyNodes) / 4f, 50f) +
                      Clamp(30f * (own.AnchorsLive - enemy.AnchorsLive) / 4f, 30f) +
                      Clamp(20f * (enemy.Trace - own.Trace), 20f);
                break;
            default:
                sum = Clamp(40f * (own.TeamsAfield - enemy.TeamsAfield) / 4f, 40f) +
                      Clamp(40f * (own.HeldBuildings - enemy.HeldBuildings) / 4f, 40f) +
                      Clamp(20f * (own.CampsLive - enemy.CampsLive) / 2f, 20f);
                break;
        }
        return (int)Math.Round(Clamp(sum, 100f), MidpointRounding.AwayFromZero);
    }

    public static byte Terms(Front front, in FrontSides own, in FrontSides enemy)
    {
        float a, b, c;
        switch (front)
        {
            case Front.Space:
                a = SpaceKinds(own, enemy); b = SpacePads(own, enemy); c = 0f;
                break;
            case Front.Cyber:
                a = Clamp(50f * (own.HeldEnemyNodes - enemy.HeldEnemyNodes) / 4f, 50f);
                b = Clamp(30f * (own.AnchorsLive - enemy.AnchorsLive) / 4f, 30f);
                c = Clamp(20f * (enemy.Trace - own.Trace), 20f);
                break;
            default:
                a = Clamp(40f * (own.TeamsAfield - enemy.TeamsAfield) / 4f, 40f);
                b = Clamp(40f * (own.HeldBuildings - enemy.HeldBuildings) / 4f, 40f);
                c = Clamp(20f * (own.CampsLive - enemy.CampsLive) / 2f, 20f);
                break;
        }
        return (byte)(Term(a) | (Term(b) << 2) | (Term(c) << 4));
    }

    private static float SpaceKinds(in FrontSides own, in FrontSides enemy) => Clamp(60f * (own.BirdsUp - enemy.BirdsUp) / 3f, 60f);

    private static float SpacePads(in FrontSides own, in FrontSides enemy) =>
        Clamp(40f * (Frac(own.UplinksLive, own.UplinksTotal) - Frac(enemy.UplinksLive, enemy.UplinksTotal)), 40f);

    private static int Term(float v) => v > 0.5f ? 1 : v < -0.5f ? 2 : 0;

    public static float Strength(Front front, in FrontSides s) =>
        front == Front.Space ? s.BirdsUp * 10f + s.UplinksLive :
        front == Front.Cyber ? s.HeldEnemyNodes * 10f + s.AnchorsLive : s.TeamsAfield * 10f + s.HeldBuildings * 3f + s.CampsLive;

    private static float Frac(int live, int total) => total <= 0 ? 0f : Math.Clamp((float)live / total, 0f, 1f);

    private static float Clamp(float v, float limit) => float.IsNaN(v) ? 0f : Math.Max(-limit, Math.Min(limit, v));

    public static float Power(int s)
    {
        float v = Math.Clamp(s, -100, 100);
        if (v <= -40f) return 0.6f + 0.2f * (v + 100f) / 60f;
        if (v <= 0f) return 0.8f + 0.2f * (v + 40f) / 40f;
        if (v <= 40f) return 1f + 0.25f * v / 40f;
        return 1.25f + 0.25f * (v - 40f) / 60f;
    }

    public static string PowerLine(int s) => PowerWord(s) + " · " + Word(s);

    public static string PowerWord(int s) => "POWER ×" + Power(s).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static string Word(int s) => s >= 60 ? "DOMINANT" : s >= 20 ? "AHEAD" : s > -20 ? "CONTESTED" : s > -60 ? "BEHIND" : "LOST";

    public static bool CounterActive(int s) => s >= 40;
}

internal static class PerkPower
{
    public static int Count(int baseCount, float power, int cap = int.MaxValue) =>
        Math.Max(1, Math.Min(cap, (int)Math.Round(baseCount * Sane(power), MidpointRounding.AwayFromZero)));

    public static float Damage(float power) => Sane(power);

    public static float Cooldown(float seconds, float power)
    {
        power = Sane(power);
        return power > 1f ? seconds / power : seconds;
    }

    public static float JamFactor(float baseFactor, float power)
    {
        if (!(baseFactor < 1f)) return baseFactor;
        return Math.Clamp(1f - (1f - baseFactor) * Sane(power), 0.1f, 1f);
    }

    public static float SatCameraRadius(float radius, int birdsCovering) => radius * (1f + 0.15f * Math.Max(0, birdsCovering - 1));

    public static float SamNetDuration(float seconds, int heldEnemyNodes) => seconds * Math.Min(1.6f, 1f + 0.15f * Math.Max(0, heldEnemyNodes));

    public static float ClampOdds(float odds) => float.IsNaN(odds) ? 0.2f : Math.Clamp(odds, 0.2f, 0.95f);

    public static float SabotageOdds(float power, int liveCamps) => ClampOdds(0.7f * Sane(power) + Math.Min(0.15f, 0.05f * Math.Max(0, liveCamps)));

    public static float OverwatchRadius(float power) => 3000f * Sane(power);

    public static int OverwatchUnits(float power) => Count(4, power);

    public static float OverwatchSeconds(float power) => 60f * Sane(power);

    internal static float Sane(float power) => Math.Clamp(FrontRules.Sane(power), 0.6f, 1.5f);
}

internal static class FrontPlacement
{
    internal readonly struct Base
    {
        public readonly int Id;
        public readonly float X, Z;
        public readonly bool Ours, Carrier, Land;

        public Base(int id, float x, float z, bool ours, bool carrier, bool land) { Id = id; X = x; Z = z; Ours = ours; Carrier = carrier; Land = land; }
    }

    private static float Dist(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }

    public static int NearestHeld(IReadOnlyList<Base> bases, float x, float z, float within, bool allowCarrier)
    {
        int best = -1; float bestD = within;
        for (int i = 0; i < bases.Count; i++)
        {
            Base b = bases[i];
            if (!b.Ours || (b.Carrier && !allowCarrier)) continue;
            float d = Dist(x, z, b.X, b.Z);
            if (d <= bestD) { bestD = d; best = i; }
        }
        return best;
    }

    public static bool OwnGround(IReadOnlyList<Base> bases, float x, float z)
    {
        bool ours = false; float bestD = float.PositiveInfinity;
        for (int i = 0; i < bases.Count; i++)
        {
            if (!bases[i].Land) continue;
            float d = Dist(x, z, bases[i].X, bases[i].Z);
            if (d < bestD) { bestD = d; ours = bases[i].Ours; }
        }
        return ours;
    }

    public static readonly float[] CampRings = { 400f, 800f, 1500f };
    public const int CampBearings = 12;

    public static void CampSpots(IReadOnlyList<Base> bases, float x, float z, List<(float X, float Z)> into) =>
        Spots(x, z, into, (cx, cz) => OwnGround(bases, cx, cz));

    public static void TruckSpots(IReadOnlyList<(float X, float Z)> centers, float x, float z, float reach, List<(float X, float Z)> into) =>
        Spots(x, z, into, (cx, cz) => WithinReach(centers, cx, cz, reach));

    private static void Spots(float x, float z, List<(float X, float Z)> into, Func<float, float, bool> keep)
    {
        into.Clear();
        if (keep(x, z)) into.Add((x, z));
        foreach (float r in CampRings)
            for (int step = 0; step < CampBearings; step++)
            {
                double angle = step * 5 % CampBearings * 2.0 * Math.PI / CampBearings;
                float cx = x + (float)(Math.Sin(angle) * r), cz = z + (float)(Math.Cos(angle) * r);
                if (keep(cx, cz)) into.Add((cx, cz));
            }
    }

    public static bool WithinReach(IReadOnlyList<(float X, float Z)> centers, float x, float z, float reach)
    {
        for (int i = 0; i < centers.Count; i++) if (Dist(x, z, centers[i].X, centers[i].Z) <= reach) return true;
        return false;
    }
}

internal enum FrontOutcome : byte
{
    None = 0, Ok = 1, Queued = 2, Donated = 3, DirectiveSet = 4, PrioritySet = 5, FocusSet = 6, FocusCleared = 7,
    NotAProgramme = 8, AlreadyQueued = 9, QueueFull = 10, BirdsUp = 12, UplinksMax = 13, DataCentersMax = 15,
    TrucksMax = 16, TeamCap = 17, CampsMax = 18, NoHeldBuilding = 19, NoSamNet = 20, NotQueued = 21, BadAmount = 22, LowAllocation = 23,
    NoDonations = 24, Locked = 25, BadPosture = 26, BadWeights = 27, Offline = 28, Unavailable = 29, RateLimited = 30, BadFront = 31,
    Relocated = 32, NoFuel = 33, Burning = 34, NoMove = 35, BirdLost = 36, NoSite = 37,
    NoPad = 38, PadFull = 39, KindUp = 40, NoDataCenter = 41, DataCenterFull = 42, NoCamp = 43, CampFull = 44, NotHeld = 45,
    NotOwnGround = 46, TooFar = 47, FobMax = 48, NoSpot = 49, Packing = 50, TruckBusy = 51, NoEnemyTrack = 52,
    Rephased = 53, PassBooked = 54, PassCancelled = 55, NoPass = 56, NoDeltaV = 57,
    DriverTooLight = 58, NeedsSensor = 59, PadBusy = 60, OpsDisabled = 61, DeorbitBlocked = 62, Scrubbed = 63, SatDark = 64,
    NoFreePad = 65, PadTooClose = 66, PadCooling = 67, ShipBase = 68,
    AirLaunchUnavailable = 69, SpaceFundsLow = 70, NeedsTier2Pad = 71
}

internal static class FrontWords
{
    public const byte MaxOutcome = (byte)FrontOutcome.NeedsTier2Pad;

    public static bool Good(FrontOutcome o) => (o >= FrontOutcome.Ok && o <= FrontOutcome.FocusCleared) || o == FrontOutcome.Relocated ||
        o == FrontOutcome.Rephased || o == FrontOutcome.PassBooked || o == FrontOutcome.PassCancelled;

    public static string Callsign(Front f) => f == Front.Space ? "DARKSTAR" : f == Front.Cyber ? "HEXWARD" : "SHADOW";

    public static string Programme(ProgrammeId id) => FrontRules.Info(id).Name;

    public static string Programme(ProgrammeId id, byte kind)
    {
        if (id == ProgrammeId.LaunchSatellite && GeoSpace.TryUnpackLaunch(kind, out BirdKind bird, out SatelliteBus bus))
            return Programme(id) + " · " + Bird((int)bird) + (bus == SatelliteBus.Balanced ? "" : " · " + SpaceProgression.Drive(bus).Name);
        if (id == ProgrammeId.Asat && kind > 0 && kind <= SpaceProgression.MaxPads)
            return Programme(id) + " · " + SpaceProgression.PadName(kind - 1);
        return Programme(id);
    }

    public static string TruckMove(FrontOutcome code) =>
        code == FrontOutcome.Ok ? "TRUCK PACKING UP · REDEPLOYS IN " + FrontRules.Clock(FrontRules.TruckPackSeconds)
        : code == FrontOutcome.NoSite ? "THAT TRUCK IS NOT STANDING" : Outcome(code, Front.Cyber);

    public static string Refusal(FrontOutcome code, Front front)
    {
        switch (code)
        {
            case FrontOutcome.NotAProgramme: return "NOT A " + FrontRules.Name(front) + " PROGRAMME";
            case FrontOutcome.AlreadyQueued: return "ALREADY QUEUED";
            case FrontOutcome.QueueFull: return "QUEUE FULL, WAIT FOR A PROGRAMME TO FINISH";
            case FrontOutcome.BirdsUp: return "ALL SATELLITES ARE UP";
            case FrontOutcome.UplinksMax: return "PADS AT MAX";
            case FrontOutcome.DataCentersMax: return "DATA CENTERS AT MAX";
            case FrontOutcome.TrucksMax: return "EW TRUCK LIMIT: 2";
            case FrontOutcome.TeamCap: return "TEAM CAP REACHED";
            case FrontOutcome.CampsMax: return "CAMPS AT MAX";
            case FrontOutcome.NoHeldBuilding: return "HOLD A BUILDING FIRST";
            case FrontOutcome.NoSamNet: return "NO SAM NET REVEALED YET, SWEEP FOR ONE";
            case FrontOutcome.NoSite: return "NO HELD AIRBASE";
            case FrontOutcome.NoPad: return "BUILD A LAUNCH PAD FIRST";
            case FrontOutcome.PadFull: return "PADS FULL · BUILD ANOTHER PAD";
            case FrontOutcome.KindUp: return "THAT SATELLITE IS ALREADY UP OR QUEUED";
            case FrontOutcome.NoDataCenter: return "BUILD A DATA CENTER FIRST";
            case FrontOutcome.DataCenterFull: return "EACH DATA CENTER RUNS ONE TRUCK";
            case FrontOutcome.NoCamp: return "BUILD A CAMP FIRST";
            case FrontOutcome.CampFull: return "CAMPS FULL · BUILD ANOTHER CAMP";
            case FrontOutcome.NotHeld: return "PICK A HELD AIRBASE";
            case FrontOutcome.NotOwnGround: return "PICK GROUND YOU HOLD";
            case FrontOutcome.TooFar: return "WITHIN 20 KM OF A DATA CENTER";
            case FrontOutcome.FobMax: return "A FOB IS ALREADY UP";
            case FrontOutcome.NoSpot: return "NO ROOM THERE · PICK ANOTHER SPOT";
            case FrontOutcome.Packing: return "TRUCK IS PACKING UP";
            case FrontOutcome.TruckBusy: return "TRUCK IS BUSY";
            case FrontOutcome.NoEnemyTrack: return "NO CONFIRMED HOSTILE SATELLITE TRACK";
            case FrontOutcome.NoPass: return "NO USABLE PASS FOR THIS ORDER";
            case FrontOutcome.DriverTooLight: return "NEEDS STANDARD OR HEAVY DRIVE";
            case FrontOutcome.NeedsSensor: return "NEEDS A SENSOR UP";
            case FrontOutcome.PadBusy: return "PAD BUSY · WAIT FOR TURNAROUND";
            case FrontOutcome.OpsDisabled: return "OPERATIONS ARE OFF";
            case FrontOutcome.DeorbitBlocked: return "DEORBIT LOCKED · ASAT INBOUND";
            case FrontOutcome.SatDark: return "SATELLITE IS DARK";
            case FrontOutcome.NoFreePad: return "NO LIVE PAD WITH ROOM";
            case FrontOutcome.PadTooClose: return "TOO CLOSE TO ANOTHER PAD";
            case FrontOutcome.PadCooling: return "PAD COOLING · REBUILD SOON";
            case FrontOutcome.ShipBase: return "SHIP BASE · PICK A LAND AIRBASE";
            case FrontOutcome.AirLaunchUnavailable: return "AIR INTERCEPT REQUIRES A FLYING BOOSTER-EQUIPPED INTERCEPTOR AT RELEASE ALTITUDE";
            case FrontOutcome.SpaceFundsLow: return "INSUFFICIENT SPACE FRONT FUNDS";
            case FrontOutcome.NeedsTier2Pad: return "UPGRADE A PAD TO TIER 2 IN STEP 1 FIRST";
            default: return "";
        }
    }

    public static string Outcome(FrontOutcome code, Front front, int detail = 0, string by = "", int amount = 0)
    {
        string r = Refusal(code, front);
        if (r.Length > 0) return r;
        switch (code)
        {
            case FrontOutcome.Ok: return "DONE";
            case FrontOutcome.Queued: return "PROGRAMME QUEUED";
            case FrontOutcome.Donated: return "FUNDED " + amount + " AP → " + (int)Math.Round(amount * FrontRules.DonateRate) + " FUNDS";
            case FrontOutcome.DirectiveSet: return FrontRules.Name(front) + " POSTURE SET";
            case FrontOutcome.PrioritySet: return "FUNDING PRIORITY SET";
            case FrontOutcome.FocusSet: return "FOCUS PIN SET";
            case FrontOutcome.FocusCleared: return "FOCUS PIN CLEARED";
            case FrontOutcome.NotQueued: return "THAT PROGRAMME IS NOT QUEUED";
            case FrontOutcome.BadAmount: return "NOTHING TO FUND";
            case FrontOutcome.LowAllocation: return "NEEDS " + Math.Max(1, detail) + " ALLOCATION";
            case FrontOutcome.NoDonations: return "DONATIONS ARE OFF ON THIS SERVER";
            case FrontOutcome.Locked: return "LOCKED " + FrontRules.Clock(detail) + " BY " + (string.IsNullOrEmpty(by) ? "?" : by);
            case FrontOutcome.BadPosture: return "NOT A " + FrontRules.Name(front) + " POSTURE";
            case FrontOutcome.BadWeights: return "GIVE AT LEAST ONE FRONT A SHARE";
            case FrontOutcome.Offline: return "FRONTS ARE OFFLINE";
            case FrontOutcome.RateLimited: return "TOO FAST, WAIT A MOMENT";
            case FrontOutcome.BadFront: return "NO SUCH FRONT";
            case FrontOutcome.Relocated: return "BURN STARTED · ETA " + FrontRules.Clock(detail) + " · FUEL -" + amount + " %";
            case FrontOutcome.Rephased: return "PASS RETIMING · ETA " + FrontRules.Clock(detail) + " · RESERVE -" + amount + " M/S";
            case FrontOutcome.PassBooked: return "COLLECTION BOOKED · T-" + FrontRules.Clock(detail);
            case FrontOutcome.PassCancelled: return "COLLECTION CANCELLED";
            case FrontOutcome.NoDeltaV: return "INSUFFICIENT MANEUVER RESERVE";
            case FrontOutcome.Scrubbed: return "LAUNCH SCRUBBED · HALF REFUNDED";
            case FrontOutcome.NoFuel: return "NOT ENOUGH FUEL · NEEDS " + Math.Max(1, detail) + " %";
            case FrontOutcome.Burning: return "BIRD IS MID-BURN · WAIT FOR IT TO PARK";
            case FrontOutcome.NoMove: return "ALREADY OVER THAT POINT";
            case FrontOutcome.BirdLost: return "THAT SATELLITE IS LOST";
            default: return "FRONTS UNAVAILABLE";
        }
    }

    private static string Anchor(ProgrammeId id) =>
        id == ProgrammeId.LaunchSatellite ? "SATELLITE" : id == ProgrammeId.UplinkSite ? "UPLINK" : id == ProgrammeId.DataCenter ? "DATA CENTER" :
        id == ProgrammeId.EwTruck ? "EW TRUCK" : id == ProgrammeId.Camp ? "CAMP" : FrontRules.Info(id).Name;

    public static string Bird(int kind) => GeoSpace.Names[Math.Clamp(kind, 0, GeoSpace.Names.Length - 1)];

    public static string CounterEffect(Front f) =>
        f == Front.Space ? "ENEMY SOF EXPOSURE +50 %" : f == Front.Cyber ? "ENEMY SPACE COOLDOWNS x1.5" : "ENEMY CYBER TRACE +30 %";

    public static string Line(Front f, in FrontLogRow row, string directiveBy = "")
    {
        string call = Callsign(f) + " · ";
        var id = (ProgrammeId)Math.Max(0, Math.Min(FrontRules.Programmes.Length - 1, (int)row.A));
        switch ((FrontLogCode)row.Code)
        {
            case FrontLogCode.Queued: return call + Programme(id) + " QUEUED";
            case FrontLogCode.Started: return call + Programme(id) + " FUNDED, BUILD " + FrontRules.Clock(row.B);
            case FrontLogCode.Done:
                return call + (id == ProgrammeId.LaunchSatellite ? "SATELLITE BUILT" : Programme(id) + " COMPLETE");
            case FrontLogCode.Effect: return call + "SATELLITE ON THE PAD · " + Bird(row.B);
            case FrontLogCode.Failed:
                string cause = Refusal((FrontOutcome)(byte)row.B, f);
                return call + Programme(id) + " FAILED · " + (cause.Length > 0 ? cause : "NOTHING TO DO") + " · FUNDS RETURNED";
            case FrontLogCode.Directive:
                return FrontRules.Name(f) + " POSTURE " + FrontRules.Name((FrontDirective)Math.Clamp((int)row.A, 0, 6)) +
                    (string.IsNullOrEmpty(directiveBy) ? "" : " BY " + directiveBy);
            case FrontLogCode.Priority:
                return "FUNDING SPACE " + row.A + " · CYBER " + row.B + " · SOF " + Math.Max(0, 100 - row.A - row.B);
            case FrontLogCode.Focus: return call + "FOCUS PIN SET";
            case FrontLogCode.Rebuild: return call + Anchor(id) + " LOST, REBUILD QUEUED";
            case FrontLogCode.Counter:
                return call + (row.A != 0 ? "COUNTER PRESSURE ACTIVE · " + CounterEffect(f) : "COUNTER PRESSURE LAPSED");
            case FrontLogCode.Siphon: return call + "SIPHON · +" + Math.Max(0, (int)row.A) + " FUNDS TAKEN FROM THE ENEMY BUDGETS";
            case FrontLogCode.Siphoned: return call + "SIPHONED · -" + Math.Max(0, (int)row.A) + " FUNDS TAKEN BY THE ENEMY";
            default: return "";
        }
    }
}
