namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    // Cockpit HUD pages, AoA gauge, fuel/throttle arcs, combat alerts, and radial/dock menu chrome.
    internal static class Hud
    {
        public static string AoaBleed = "BLEED";
        public static string AoaRecov = "RECOVERING";
        public static string AoaBuffet = "BUFFET";
        public static string AoaEnergy = "ENERGY";
        public static string AoaOverride = "OVERRIDE ";
        public static string AoaLimit = "LIMIT ";
        public static string AoaStall = "STALL";

        public static string Fuel = "FUEL";
        public static string LowFuel = "LOW FUEL";
        public static string Throttle = "THROTTLE";

        public static string Pad = "PAD";
        public static string Runway = "RUNWAY";
        public static string PadDescent = "PAD DESCENT";
        public static string Glide = "GLIDE";
        public static string ToPad = " TO PAD";
        public static string ToThreshold = " TO THRESHOLD";
        public static string Touchdown = "TOUCHDOWN";
        public static string Flare = "FLARE";
        public static string TouchdownRollout = "TOUCHDOWN. ROLLOUT";
        public static string BrakesAuto = "BRAKES AUTO";
        public static string FastPlus = "FAST +";
        public static string SlowMinus = "SLOW -";
        public static string AirbrakeOut = "AIRBRAKE OUT";
        public static string ReducePower = "REDUCE POWER";
        public static string AddPower = "ADD POWER";
        public static string GsHigh = "GS HIGH";
        public static string GsLow = "GS LOW";
        public static string LocLeft = "LOC LEFT";
        public static string LocRight = "LOC RIGHT";
        public static string LocLPrefix = "LOC L ";
        public static string LocRPrefix = "LOC R ";
        public static string GsPrefix = "GS ";

        public static string DockCue = "CUE";
        public static string DockCapture = "CAPTURE";
        public static string DockEngage = "ENGAGE";
        public static string DockTransfer = "TRANSFER";
        public static string DockServed = "SERVED";
        public static string ServiceZoneHold = "SERVICE ZONE. HOLD STEADY";
        public static string EngagedHoldBrake = "ENGAGED. HOLD BRAKE";
        public static string ServiceZonePrefix = "SERVICE ZONE, ";
        public static string NearFunnelEdgePrefix = "NEAR FUNNEL EDGE, ";
        public static string RightPrefix = "RIGHT ";
        public static string LeftPrefix = "LEFT ";

        public static string Rtb = "RTB";
        public static string Locked = "LOCKED";
        public static string Bingo = "BINGO";

        public static string Back = "BACK";
        public static string More = "MORE";
        public static string OneLevelUp = "ONE LEVEL UP";
        public static string NextPage = "NEXT PAGE";
        public static string ClickOrPressAgain = "CLICK OR PRESS AGAIN NOW";

        public static string BelowMaskedFt = " FT IS MASKED";
        public static string BelowMaskedM = " M IS MASKED";

        public static string AutolandText = "AUTOLAND {0}";
        public static string Autoland(string target) => F(AutolandText, target);
        public static string DockClosureAftText = "CLOSURE {0} {1}, AFT";
        public static string DockClosureAft(int speed, string unit) => F(DockClosureAftText, speed, unit);
        public static string DockMaxSpeedText = "MAX {0}";
        public static string DockMaxSpeed(int speed) => F(DockMaxSpeedText, speed);
        public static string EnvelopeWarningText = "IN {0} ENVELOPE, {1}";
        public static string EnvelopeWarning(string kind, string distance) => F(EnvelopeWarningText, kind, distance);
        public static string BelowMaskedText = "BELOW {0}{1}";
        public static string BelowMasked(int alt, bool imperial) => F(BelowMaskedText, alt, imperial ? BelowMaskedFt : BelowMaskedM);
        public static string PhaseDoneText = "{0} DONE";
        public static string PhaseDone(string title) => F(PhaseDoneText, title);
        public static string ConfirmLabelText = "CONFIRM {0}";
        public static string ConfirmLabel(string label) => F(ConfirmLabelText, label);
        public static string BackToText = "TO {0}";
        public static string BackTo(string category) => F(BackToText, category);
    }

    // Words on the 3D HUD glass.
    internal static class Glass
    {
        public static string Reload = "RELOAD";
        public static string Empty = "EMPTY";
        public static string Safe = "SAFE";
        public static string InRange = "IN RNG";
        public static string NoTarget = "NO TARGET";
        public static string OneTarget = "1 TARGET";
        public static string Targets = " TARGETS";
        public static string TurretAuto = "TURRET AUTO";
        public static string GunsLinked = "GUNS LINKED";
        public static string Flares = "FLARES";
        public static string Chaff = "CHAFF";
        public static string Jammer = "JAMMER";
        public static string Aegis = "AEGIS";
        public static string Veil = "VEIL";
        public static string On = "ON";
        public static string Use = "USE";
        public static string Autopilot = "AP";

        public static string Lock = "LOCK";
        public static string SamRange = "IN SAM RANGE";
        public static string SamsInRange = "SAMS IN RANGE ";

        public static string Shots = "SHOTS";
        public static string Strikes = "STRIKES";
        public static string Shown = " SHOWN +";
        public static string More = " MORE";
        public static string InFlight = " IN FLIGHT";
        public static string Recent = "RECENT";
        public static string Close = "CLOSE";
        public static string Hit = "HIT";
        public static string Miss = "MISS";
        public static string Defeated = "DEFEATED";
        public static string Lost = "LOST";

        public static string In = " IN ";
        public static string Seconds = "s";
        public static string DangerClose = ", DANGER CLOSE";
        public static string SatellitePass = "SATELLITE PASS ";
        public static string CyberAttack = "CYBER ATTACK";

        public static string GearUp = "GEAR NOT DOWN";
        public static string ComeLeft = "COME LEFT";
        public static string ComeRight = "COME RIGHT";
        public static string TooHigh = "TOO HIGH";
        public static string TooLow = "TOO LOW";
        public static string Auto = "AUTO";
        public static string RunwayLeft = " left";
        public static string Sink = "SINK";
        public static string Speed = "SPEED";
        public static string Crosswind = "CROSSWIND";

        public static string CloseIn = "CLOSE IN";
        public static string LineUp = "LINE UP";
        public static string HoldSteady = "HOLD STEADY";
        public static string HoldBrake = "HOLD BRAKE";
        public static string Closing = "CLOSING";
        public static string InArea = "in the area";
        public static string Off = "OFF";

        public static string LaserOn = "LASER ON";
        public static string LaserOff = "LASER OFF";
        public static string RadarOn = "RADAR ON";
        public static string RadarOff = "RADAR OFF";
        public static string HoverOn = "HOVER ON";
        public static string HoverOff = "HOVER OFF";
        public static string AssistOn = "ASSIST ON";
        public static string AssistOff = "ASSIST OFF";
        public static string NvgOff = "NVG OFF";
        public static string Damage = "DAMAGE";
        public static string AceHunt = "ACE HUNT";
        public static string HighG = "HIGH G";
        public static string LowAltitude = "LOW ALTITUDE";
        public static string Locked = "LOCKED";
        public static string RadarSpike = "RADAR SPIKE";
        public static string OneMissile = " MISSILE";
        public static string SomeMissiles = " MISSILES";
        public static string Radar = "RADAR";
        public static string Select = "SELECT";
        public static string Turn = "TURN";
        public static string MissileNumber = "M";
        public static string Tti = "TTI ";

        public static string Out = " OUT";
        public static string Low = "LOW ";
        public static string Hull = "HULL ";
        public static string FuelLetter = "F";
        public static string AmmoLetter = "A";
        public static string Slot = "Slot ";
        public static string MetresOff = "m off";
        public static string FeetOff = "ft off";
        public static string ToSlot = " to slot";
        public static string Engaged = "Engaged";
        public static string NoAmmunition = "No ammunition";
        public static string Returning = "Returning";
        public static string Refitting = "Refitting";
        public static string Defending = "Defending";
        public static string OnGround = "On the ground";
        public static string Landing = "Landing";
        public static string Load = "LOAD";
        public static string Yes = "YES";
        public static string No = "NO";
        public static string Answer = "ANSWER";
        public static string GunRange = "IN GUN RANGE";

        public static string Rough = "ROUGH AIR";
        public static string Rain = "RAIN";
        public static string HeavyRain = "HEAVY RAIN";
        public static string InCloud = "IN CLOUD";
        public static string ClearSky = "CLEAR SKY";
        public static string CloudsAt = "CLOUDS ";
    }
}
