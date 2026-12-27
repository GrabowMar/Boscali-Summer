namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    // Cockpit HUD pages, AoA gauge, fuel/throttle arcs, combat alerts, and radial/dock menu chrome.
    internal static class Hud
    {
        public const string AoaBleed = "BLEED";
        public const string AoaRecov = "RECOV";
        public const string AoaBuffet = "BUFFET";
        public const string AoaEnergy = "ENERGY";
        public const string AoaOverride = "AOA OVRD";
        public const string AoaLimit = "AOA LIM";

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
}
