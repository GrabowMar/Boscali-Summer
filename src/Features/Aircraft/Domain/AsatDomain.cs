using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>ASAT-79 Apogee: zoom-climb launch envelope, motor, and the flight timeline every peer shows.</summary>
internal static class ApogeeRules
{
    public const string Info = "WI_" + VanguardKeys.Apogee;
    public const int PrefabHash = 0x56474150; // "VGAP"

    public const float Mass = 920f, Thrust = 80000f, BurnTime = 14f, FuelMass = 380f;

    public const float MinAltitude = 8500f, MinMach = 1f, MinClimbDeg = 20f, MaxClimbDeg = 75f;
    public const float ClimbDeg = 68f;
    public const float HoldSeconds = 2f;
    public const float KillAltitude = 30000f;
    public const float AbortAt = 5f;
    public const float Lifetime = 90f;

    public const float BoosterSeparation = 5.5f, ShroudJettison = 9f;
    // The stage-2 nozzle sits this far ahead of the booster nozzle (model Y_SEP - Y_TAIL).
    public const float StageGap = 1.81f;

    /// <summary>Null inside the launch envelope, else the first limit the shot misses, for the HUD.</summary>
    public static string Shortfall(float altitudeM, float mach, float climbDeg)
    {
        if (altitudeM < MinAltitude)
            return "ALT " + (altitudeM / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM - NEED 8.5";
        if (mach < MinMach)
            return "M" + mach.ToString("0.00", CultureInfo.InvariantCulture) + " - NEED M1.0";
        if (climbDeg < MinClimbDeg || climbDeg > MaxClimbDeg)
            return "CLIMB " + Mathf.RoundToInt(climbDeg) + " DEG - NEED 20-75";
        return null;
    }

    public static string Verdict(float altitudeM, Vector3 velocity, float speedOfSound)
    {
        float speed = velocity.magnitude;
        float climb = speed > 1f ? Mathf.Asin(Mathf.Clamp(velocity.y / speed, -1f, 1f)) * Mathf.Rad2Deg : 0f;
        return Shortfall(altitudeM, speed / Mathf.Max(1f, speedOfSound), climb);
    }

    public static Vector3 ClimbDirection(Vector3 flatBearing)
    {
        float pitch = ClimbDeg * Mathf.Deg2Rad;
        return flatBearing * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch);
    }

    public static string Altitude(float altitudeM) =>
        (altitudeM / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " / " + (KillAltitude / 1000f).ToString("0", CultureInfo.InvariantCulture) + " KM";
}
