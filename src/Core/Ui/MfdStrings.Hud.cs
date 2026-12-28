namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    // Cockpit HUD pages, AoA gauge, fuel/throttle arcs, combat alerts, and radial/dock menu chrome.
    internal static class Hud
    {
        public static string AoaBleed = "BLEED";
        public static string AoaRecov = "RECOV";
        public static string AoaBuffet = "BUFFET";
        public static string AoaEnergy = "ENERGY";
        public static string AoaOverride = "AOA OVRD";
        public static string AoaLimit = "AOA LIM";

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
}
