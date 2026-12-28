namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    // Cockpit HUD pages, AoA gauge, fuel/throttle arcs, combat alerts, and radial/dock menu chrome.
    internal static class Hud
    {
        public const string AoaBleed = "BLEED";
        public const string AoaRecov = "RECOVERING";
        public const string AoaBuffet = "BUFFET";
        public const string AoaOverride = "OVERRIDE ";
        public const string AoaLimit = "LIMIT ";
        public const string AoaStall = "STALL";

        public const string Fuel = "FUEL";
        public const string LowFuel = "LOW FUEL";
        public const string Throttle = "THROTTLE";

        public const string Pad = "PAD";
        public const string Runway = "RUNWAY";
        public const string PadDescent = "PAD DESCENT";
        public const string Glide = "GLIDE";
        public const string ToPad = " TO PAD";
        public const string ToThreshold = " TO THRESHOLD";
        public const string Touchdown = "TOUCHDOWN";
        public const string Flare = "FLARE";
        public const string TouchdownRollout = "TOUCHDOWN. ROLLOUT";
        public const string BrakesAuto = "BRAKES AUTO";
        public const string FastPlus = "FAST +";
        public const string SlowMinus = "SLOW -";
        public const string AirbrakeOut = "AIRBRAKE OUT";
        public const string ReducePower = "REDUCE POWER";
        public const string AddPower = "ADD POWER";
        public const string GsHigh = "GS HIGH";
        public const string GsLow = "GS LOW";
        public const string LocLeft = "LOC LEFT";
        public const string LocRight = "LOC RIGHT";
        public const string LocLPrefix = "LOC L ";
        public const string LocRPrefix = "LOC R ";
        public const string GsPrefix = "GS ";

        public const string DockCue = "CUE";
        public const string DockCapture = "CAPTURE";
        public const string DockEngage = "ENGAGE";
        public const string DockTransfer = "TRANSFER";
        public const string DockServed = "SERVED";
        public const string ServiceZoneHold = "SERVICE ZONE. HOLD STEADY";
        public const string EngagedHoldBrake = "ENGAGED. HOLD BRAKE";
        public const string ServiceZonePrefix = "SERVICE ZONE, ";
        public const string NearFunnelEdgePrefix = "NEAR FUNNEL EDGE, ";
        public const string RightPrefix = "RIGHT ";
        public const string LeftPrefix = "LEFT ";

        public const string Rtb = "RTB";
        public const string Locked = "LOCKED";
        public const string Bingo = "BINGO";

        public const string Back = "BACK";
        public const string More = "MORE";
        public const string OneLevelUp = "ONE LEVEL UP";
        public const string NextPage = "NEXT PAGE";
        public const string ClickOrPressAgain = "CLICK OR PRESS AGAIN NOW";

        public const string BelowMaskedFt = " FT IS MASKED";
        public const string BelowMaskedM = " M IS MASKED";

        public static string Autoland(string target) => "AUTOLAND " + target;
        public static string DockClosureAft(int speed, string unit) => "CLOSURE " + speed + " " + unit + ", AFT";
        public static string DockMaxSpeed(int speed) => "MAX " + speed;
        public static string EnvelopeWarning(string kind, string distance) => "IN " + kind + " ENVELOPE, " + distance;
        public static string BelowMasked(int alt, bool imperial) => "BELOW " + alt + (imperial ? BelowMaskedFt : BelowMaskedM);
        public static string PhaseDone(string title) => title + " DONE";
        public static string ConfirmLabel(string label) => "CONFIRM " + label;
        public static string BackTo(string category) => "TO " + category;
    }

    // Words on the 3D HUD glass.
    internal static class Glass
    {
        public const string Reload = "RELOAD";
        public const string Empty = "EMPTY";
        public const string Safe = "SAFE";
        public const string InRange = "IN RNG";
        public const string NoTarget = "NO TARGET";
        public const string OneTarget = "1 TARGET";
        public const string Targets = " TARGETS";
        public const string TurretAuto = "TURRET AUTO";
        public const string GunsLinked = "GUNS LINKED";
        public const string Flares = "FLARES";
        public const string Chaff = "CHAFF";
        public const string Jammer = "JAMMER";
        public const string Aegis = "AEGIS";
        public const string Veil = "VEIL";
        public const string On = "ON";
        public const string Use = "USE";
        public const string Autopilot = "AP";

        public const string Lock = "LOCK";
        public const string SamRange = "IN SAM RANGE";
        public const string SamsInRange = "SAMS IN RANGE ";

        public const string Shots = "SHOTS";
        public const string Strikes = "STRIKES";
        public const string Shown = " SHOWN +";
        public const string More = " MORE";
        public const string InFlight = " IN FLIGHT";
        public const string Recent = "RECENT";
        public const string Close = "CLOSE";
        public const string Hit = "HIT";
        public const string Miss = "MISS";
        public const string Defeated = "DEFEATED";
        public const string Lost = "LOST";

        public const string In = " IN ";
        public const string Seconds = "s";
        public const string DangerClose = ", DANGER CLOSE";
        public const string SatellitePass = "SATELLITE PASS ";
        public const string CyberAttack = "CYBER ATTACK";

        public const string GearUp = "GEAR NOT DOWN";
        public const string ComeLeft = "COME LEFT";
        public const string ComeRight = "COME RIGHT";
        public const string TooHigh = "TOO HIGH";
        public const string TooLow = "TOO LOW";
        public const string Auto = "AUTO";
        public const string RunwayLeft = " left";
        public const string Sink = "SINK";
        public const string Speed = "SPEED";
        public const string Crosswind = "CROSSWIND";

        public const string CloseIn = "CLOSE IN";
        public const string LineUp = "LINE UP";
        public const string HoldSteady = "HOLD STEADY";
        public const string HoldBrake = "HOLD BRAKE";
        public const string Closing = "CLOSING";
        public const string InArea = "in the area";
        public const string Off = "OFF";

        public const string LaserOn = "LASER ON";
        public const string LaserOff = "LASER OFF";
        public const string RadarOn = "RADAR ON";
        public const string RadarOff = "RADAR OFF";
        public const string HoverOn = "HOVER ON";
        public const string HoverOff = "HOVER OFF";
        public const string AssistOn = "ASSIST ON";
        public const string AssistOff = "ASSIST OFF";
        public const string NvgOff = "NVG OFF";
        public const string Damage = "DAMAGE";
        public const string AceHunt = "ACE HUNT";
        public const string HighG = "HIGH G";
        public const string LowAltitude = "LOW ALTITUDE";
        public const string Locked = "LOCKED";
        public const string RadarSpike = "RADAR SPIKE";
        public const string OneMissile = " MISSILE";
        public const string SomeMissiles = " MISSILES";
        public const string Radar = "RADAR";
        public const string Select = "SELECT";
        public const string Turn = "TURN";
        public const string MissileNumber = "M";
        public const string Tti = "TTI ";

        public const string Out = " OUT";
        public const string Low = "LOW ";
        public const string Hull = "HULL ";
        public const string FuelLetter = "F";
        public const string AmmoLetter = "A";
        public const string Slot = "Slot ";
        public const string MetresOff = "m off";
        public const string FeetOff = "ft off";
        public const string ToSlot = " to slot";
        public const string Engaged = "Engaged";
        public const string NoAmmunition = "No ammunition";
        public const string Returning = "Returning";
        public const string Refitting = "Refitting";
        public const string Defending = "Defending";
        public const string OnGround = "On the ground";
        public const string Landing = "Landing";
        public const string Load = "LOAD";
        public const string Yes = "YES";
        public const string No = "NO";
        public const string Answer = "ANSWER";
        public const string GunRange = "IN GUN RANGE";

        public const string Rough = "ROUGH AIR";
        public const string Rain = "RAIN";
        public const string HeavyRain = "HEAVY RAIN";
        public const string InCloud = "IN CLOUD";
        public const string ClearSky = "CLEAR SKY";
        public const string CloudsAt = "CLOUDS ";
    }
}
