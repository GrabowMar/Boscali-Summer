namespace BoscaliSummer.Core.Contracts.Scope
{
    internal enum ApproachStage : byte { Intercept, Glide, Flare, Rollout }

    internal static class ApproachWords
    {
        public static readonly string[] Runway = { "INTERCEPT", "GLIDE", "FLARE", "ROLLOUT" };
        public static readonly string[] Pad = { "APPROACH", "DESCENT", "TOUCHDOWN" };

        public static string Of(ApproachStage stage, bool pad) => pad ? Pad[(int)stage < Pad.Length ? (int)stage : Pad.Length - 1] : Runway[(int)stage];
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
}
