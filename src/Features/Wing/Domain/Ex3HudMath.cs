using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>
/// Pure-domain formatting and camera framing helpers for EX-3 «Rys» HUD &amp; camera presentation.
/// Zero Unity, NuclearOption, Mirage, or cross-feature dependencies.
/// </summary>
internal static class Ex3HudMath
{
    public const string ControlHint = "SPACE JUMP/FLY  SHIFT DASH  CTRL SLIDE/SLAM  Q HOVER  F DEFLECT  X CRUISE  LMB GUN";
    public const float LowFuelThreshold01 = 0.25f;
    public const float HighHeatThreshold01 = 0.72f;
    public const float DefaultAirbornePivotLiftM = 0.30f;
    public const float CockpitExteriorCullRadiusM = 0.52f;

    public static bool ShouldCullCockpitExterior(float cockpitScale, UnitCockpitRide ride) =>
        cockpitScale >= 0.99f && ride == UnitCockpitRide.Commander;

    public static string ModeLabel(Ex3FlightMode mode, bool overheated, out bool caution)
    {
        if (overheated || mode == Ex3FlightMode.Overheated)
        {
            caution = true;
            return "HOT";
        }

        caution = false;
        switch (mode)
        {
            case Ex3FlightMode.Hover: return "HOVER";
            case Ex3FlightMode.Cruise: return "JET";
            case Ex3FlightMode.Jump: return "JUMP";
            case Ex3FlightMode.Dash: return "DASH";
            case Ex3FlightMode.Slide: return "SLIDE";
            case Ex3FlightMode.Slam:
                caution = true;
                return "SLAM";
            default: return "WALK";
        }
    }

    public static bool IsFuelLow(float fuel01) => fuel01 < LowFuelThreshold01;

    public static bool IsHeatHigh(float heat01, bool overheated) => overheated || heat01 >= HighHeatThreshold01;

    public static float DashPipFill(int pipIndex, byte charges, float cooldown01)
    {
        if (pipIndex < 0) return 0f;
        if (pipIndex < charges) return 1f;
        if (pipIndex == charges)
        {
            return float.IsNaN(cooldown01) || float.IsInfinity(cooldown01) ? 0f : Scalar.Clamp01(cooldown01);
        }
        return 0f;
    }

    public static string DeflectState(bool active, float cooldown01, out bool ready, out bool caution, out int readyPct)
    {
        if (active)
        {
            ready = false;
            caution = true;
            readyPct = 100;
            return "DEFLECT ON";
        }

        float c = float.IsNaN(cooldown01) || float.IsInfinity(cooldown01) ? 0f : Scalar.Clamp01(cooldown01);
        if (c >= 0.99f)
        {
            ready = true;
            caution = false;
            readyPct = 100;
            return "DEFLECT RDY";
        }

        ready = false;
        caution = false;
        readyPct = (int)System.Math.Round(c * 100f);
        return "DEFLECT ";
    }

    public static float ClampFovKick(float fovKickDeg)
    {
        if (float.IsNaN(fovKickDeg) || float.IsInfinity(fovKickDeg)) return 0f;
        return Scalar.Clamp(fovKickDeg, -2f, 18f);
    }

    public static float PivotLiftOffset(bool grounded, float overrideOffsetM)
    {
        if (!float.IsNaN(overrideOffsetM) && !float.IsInfinity(overrideOffsetM) && System.Math.Abs(overrideOffsetM) > 0.001f)
            return Scalar.Clamp(overrideOffsetM, -1.2f, 2.5f);
        return grounded ? 0f : DefaultAirbornePivotLiftM;
    }
}
