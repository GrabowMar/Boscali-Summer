using System;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal enum FrontOutcome : byte
    {
        None = 0, Ok = 1, Queued = 2, Donated = 3, DirectiveSet = 4, PrioritySet = 5, FocusSet = 6, FocusCleared = 7,
        NotAProgramme = 8, AlreadyQueued = 9, QueueFull = 10,  BirdsUp = 12, UplinksMax = 13,  DataCentersMax = 15,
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
}
