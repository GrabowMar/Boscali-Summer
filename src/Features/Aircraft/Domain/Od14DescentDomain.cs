using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Od14Phase : byte
{
    PlasmaEntry = 0,
    AeroBrake = 1,
    RetroHover = 2,
    TouchdownCrush = 3,
    UnpackDeploy = 4,
    Deployed = 5,
}

// Pure 5-phase orbital descent and unpacking sample for OD-14 Redoubt.
// Zero UnityEngine references so this file compiles in AvionicsLib and BoscaliSummer.Tests.
internal readonly struct Od14DescentState
{
    public readonly float TimeS;
    public readonly Od14Phase Phase;

    // Trajectory relative to target ground touchdown point and approach direction (+uprange = before target).
    public readonly float AltitudeM;
    public readonly float UprangeM;
    public readonly float VerticalSpeedMs;   // negative while descending
    public readonly float HorizontalSpeedMs; // positive toward target while uprange > 0
    public readonly float SpeedMs;
    public readonly float DecelG;

    // Attitude in degrees (+PitchDeg leans nose forward toward target; 0 = upright).
    public readonly float PitchDeg;
    public readonly float BankDeg;

    // Thermal / aerodynamic / propulsion scalars in [0, 1] (DynamicPressureKpa in kPa).
    public readonly float DynamicPressureKpa;
    public readonly float HeatFlux01;
    public readonly float Plasma01;
    public readonly float EmberGlow01;
    public readonly float VaporCone01;
    public readonly float RetroThrottle01;
    public readonly float GroundBlast01;
    public readonly float PurgeGas01;

    // Articulation scalars (matches spec.json MECH controls) and physical honeycomb crush.
    public readonly float GridFins01;
    public readonly float Speedbrakes01;
    public readonly float LandingLegs01;
    public readonly float CrushStrokeM;      // 0..0.460 m leg honeycomb crush
    public readonly float CrushDropM;        // 0..0.241 m vertical body settle on touchdown
    public readonly float NoseCollar01;
    public readonly float NoseCollarDeg;     // 0..130 deg
    public readonly float RwsLift01;
    public readonly float RwsLiftM;          // 0..0.860 m
    public readonly float Mast01;
    public readonly float MastExtendM;       // 0..1.650 m
    public readonly float SidePetals01;
    public readonly float Ramps01;
    public readonly bool TurretInterlockClear;
    public readonly int UgvReleasedCount;
    public readonly int FenrirReleasedCount;
    public readonly int InfantryReleasedCount;

    public Od14DescentState(
        float timeS,
        Od14Phase phase,
        float altitudeM,
        float uprangeM,
        float verticalSpeedMs,
        float horizontalSpeedMs,
        float speedMs,
        float decelG,
        float pitchDeg,
        float bankDeg,
        float dynamicPressureKpa,
        float heatFlux01,
        float plasma01,
        float emberGlow01,
        float vaporCone01,
        float retroThrottle01,
        float groundBlast01,
        float purgeGas01,
        float gridFins01,
        float speedbrakes01,
        float landingLegs01,
        float crushStrokeM,
        float crushDropM,
        float noseCollar01,
        float noseCollarDeg,
        float rwsLift01,
        float rwsLiftM,
        float mast01,
        float mastExtendM,
        float sidePetals01,
        float ramps01,
        bool turretInterlockClear,
        int ugvReleasedCount,
        int fenrirReleasedCount,
        int infantryReleasedCount)
    {
        TimeS = timeS;
        Phase = phase;
        AltitudeM = altitudeM;
        UprangeM = uprangeM;
        VerticalSpeedMs = verticalSpeedMs;
        HorizontalSpeedMs = horizontalSpeedMs;
        SpeedMs = speedMs;
        DecelG = decelG;
        PitchDeg = pitchDeg;
        BankDeg = bankDeg;
        DynamicPressureKpa = dynamicPressureKpa;
        HeatFlux01 = heatFlux01;
        Plasma01 = plasma01;
        EmberGlow01 = emberGlow01;
        VaporCone01 = vaporCone01;
        RetroThrottle01 = retroThrottle01;
        GroundBlast01 = groundBlast01;
        PurgeGas01 = purgeGas01;
        GridFins01 = gridFins01;
        Speedbrakes01 = speedbrakes01;
        LandingLegs01 = landingLegs01;
        CrushStrokeM = crushStrokeM;
        CrushDropM = crushDropM;
        NoseCollar01 = noseCollar01;
        NoseCollarDeg = noseCollarDeg;
        RwsLift01 = rwsLift01;
        RwsLiftM = rwsLiftM;
        Mast01 = mast01;
        MastExtendM = mastExtendM;
        SidePetals01 = sidePetals01;
        Ramps01 = ramps01;
        TurretInterlockClear = turretInterlockClear;
        UgvReleasedCount = ugvReleasedCount;
        FenrirReleasedCount = fenrirReleasedCount;
        InfantryReleasedCount = infantryReleasedCount;
    }
}

internal static class Od14DescentDomain
{
    public const float G0 = 9.81f;

    // Locked Mk.II contract & od14_spec.py geometry (13.6 m hull / 21.6 m stance / 16.8 m tall / 78 t).
    public const float RideHeightM = 4.20f;
    public const float BaseDiameterM = 13.6f;
    public const float PadSquareM = 15.3f;
    public const float PadRadiusM = 10.8f;
    public const float MassKg = 78000f;
    public const float MaxTerrainSlopeDeg = 12.0f;
    public const float CrushStrokeMaxM = 1.15f;
    public const float CrushVerticalMaxM = 0.62f;
    public const float NoseCollarMaxDeg = 148.0f;
    public const float RwsLiftMaxM = 2.00f;
    public const float MastExtendMaxM = 3.20f;
    public const float SidePetalOpenDeg = 119.18f;
    public const float RampOpenDeg = 114.97f;
    public const float GridFinDeployDeg = 90.0f;
    public const float GridFinStowDeg = -204.84f; // upward-inward along upper prow slope
    public const float GridFinSweepDeg = 114.84f; // -90 deg horizontal deployed -> -204.84 deg stowed
    public const float SpeedbrakeOpenDeg = 52.0f;
    public const float LegDeployDeg = 150.0f;
    public const float LegCrushDeg = 9.6f;
    public const float TurretInterlockThreshold01 = 0.90f;

    public const int RetroPodCount = 4;
    public const int RetroNozzleCount = 8;
    public const float RetroCantDeg = 18.0f;
    public const float RetroPodRadiusM = 7.033f;
    public const float RetroPodHeightBlenderM = 7.221f;
    public const float RetroTwinOffsetM = 0.58f;
    public const float RetroForeTwinOffsetM = 1.92f; // Pod 0 (+Y) straddles chest command-gallery slit.
    public const float BlastRingStartAltM = 240.0f;
    public const float ScorchDiameterM = 42.0f;

    // 5-phase orbital descent timing.
    public const float StartAltM = 6400.0f;
    public const float UprangeOffsetM = 2300.0f;
    public const float PlasmaEndS = 5.2f;
    public const float AeroEndS = 8.2f;
    public const float RetroEndS = 11.4f;
    public const float CrushEndS = 12.6f;
    public const float DeployEndS = 17.2f;

    // Combined-arms rollout schedule: 2 combat UGVs + 4 Fenrir scouts + 3 infantry fireteam emplacements.
    public const int UgvCount = 2;
    public static readonly float[] UgvReleaseTimesS = { 14.30f, 14.70f };
    public const int FenrirCount = 4;
    public static readonly float[] FenrirReleaseTimesS = { 14.80f, 15.20f, 15.60f, 16.00f };
    public const int InfantryCount = 3;
    public static readonly float[] InfantryReleaseTimesS = { 15.80f, 16.15f, 16.50f };

    // Exact C1 cubic Hermite knots for a steep ~69.3 deg Mach 4.1 plunge (~1,272 m/s entry, ~15.4 G peak aero decel,
    // ~8.55 G retro burn) from 6,400 m / 2,300 m uprange to 4.0 m/s vertical touchdown in 11.4 s.
    private const float Alt0 = StartAltM, Alt1 = 1662.0f, Alt2 = 372.0f, Alt3 = 0.0f;
    private const float VAlt0 = -1190.3f, VAlt1 = -632.0f, VAlt2 = -228.5f, VAlt3 = -4.0f;

    private const float Up0 = UprangeOffsetM, Up1 = 574.45f, Up2 = 130.0f, Up3 = 0.0f;
    private const float VUp0 = -448.7f, VUp1 = -215.0f, VUp2 = -81.25f, VUp3 = 0.0f;

    // Sub-phase articulation windows.
    private const float FinStartS = 4.90f, FinEndS = 6.10f;
    private const float BrakeStartS = 5.25f, BrakeEndS = 6.45f;
    private const float LegStartS = 8.05f, LegEndS = 9.45f;
    private const float CollarStartS = 12.60f, CollarEndS = 13.55f;
    private const float PetalStartS = 12.75f, PetalEndS = 14.00f;
    private const float RampStartS = 12.95f, RampEndS = 14.20f;
    private const float MastStartS = 13.30f, MastEndS = 14.65f;
    private const float RwsStartS = 13.50f, RwsEndS = 14.35f; // starts only after NoseCollar01 >= 0.90
    private const float RetractBrakesStartS = 10.60f, RetractBrakesEndS = 12.20f;

    // 17 locked actuator IDs from spec.json (4 legs, 4 ramps, 2 petals, 2 caps, 4 brakes, 1 gun).
    public static readonly string[] ActuatorIds =
    {
        "leg_ram_0", "leg_ram_1", "leg_ram_2", "leg_ram_3",
        "ramp_ram_F_L", "ramp_ram_F_R", "ramp_ram_A_L", "ramp_ram_A_R",
        "petal_ram_L", "petal_ram_R",
        "cap_ram_L", "cap_ram_R",
        "brake_ram_0", "brake_ram_1", "brake_ram_2", "brake_ram_3",
        "gun_elev",
    };

    public static Od14Phase PhaseAt(float timeS)
    {
        if (timeS < PlasmaEndS) return Od14Phase.PlasmaEntry;
        if (timeS < AeroEndS) return Od14Phase.AeroBrake;
        if (timeS < RetroEndS) return Od14Phase.RetroHover;
        if (timeS < CrushEndS) return Od14Phase.TouchdownCrush;
        if (timeS < DeployEndS) return Od14Phase.UnpackDeploy;
        return Od14Phase.Deployed;
    }

    public static bool IsTurretInterlockClear(float noseCollar01) => noseCollar01 >= TurretInterlockThreshold01;

    // Differential honeycomb crush across pad square (5.374 m) partially levels a slope up to 12 deg.
    public static float ComputeResidualTiltDeg(float terrainSlopeDeg)
    {
        float slope = Math.Clamp(terrainSlopeDeg, 0f, MaxTerrainSlopeDeg);
        float maxRecoverDeg = (float)(Math.Asin(CrushStrokeMaxM / PadSquareM) * (180.0 / Math.PI));
        return Math.Max(0f, slope - maxRecoverDeg);
    }

    public static int CountReleasedUgvs(float timeS) => CountAt(timeS, UgvReleaseTimesS);

    public static int CountReleasedFenrirs(float timeS) => CountAt(timeS, FenrirReleaseTimesS);

    public static int CountReleasedInfantry(float timeS) => CountAt(timeS, InfantryReleaseTimesS);

    private static int CountAt(float timeS, float[] times)
    {
        int count = 0;
        for (int i = 0; i < times.Length; i++)
            if (timeS >= times[i]) count++;
        return count;
    }

    /// <summary>
    /// How far into the fall a pod is, from where it hangs: <paramref name="heightAt"/> gives its height over the landing
    /// point that a given uprange distance implies.
    /// </summary>
    public static float SolveTimeS(Func<float, float> heightAt)
    {
        float lo = 0f, hi = RetroEndS;
        for (int i = 0; i < 16; i++)
        {
            float mid = (lo + hi) * 0.5f;
            Od14DescentState s = Evaluate(mid);
            if (heightAt(s.UprangeM) < s.AltitudeM) lo = mid;
            else hi = mid;
        }
        return hi;
    }

    /// <summary>Whole 5 degrees, so that a heading sent over the network at low precision comes out the same.</summary>
    public static float SnapHeadingDeg(float deg) => MathF.Round(deg / 5f) * 5f;

    public static Od14DescentState Evaluate(float rawTimeS)
    {
        float t = rawTimeS < 0f ? 0f : rawTimeS;
        Od14Phase phase = PhaseAt(t);

        float altM, upM, vyMs, vuMs, ayMs2, auMs2;
        if (t < PlasmaEndS)
        {
            EvalHermite(t, 0f, PlasmaEndS, Alt0, VAlt0, Alt1, VAlt1, out altM, out vyMs, out ayMs2);
            EvalHermite(t, 0f, PlasmaEndS, Up0, VUp0, Up1, VUp1, out upM, out vuMs, out auMs2);
        }
        else if (t < AeroEndS)
        {
            EvalHermite(t, PlasmaEndS, AeroEndS, Alt1, VAlt1, Alt2, VAlt2, out altM, out vyMs, out ayMs2);
            EvalHermite(t, PlasmaEndS, AeroEndS, Up1, VUp1, Up2, VUp2, out upM, out vuMs, out auMs2);
        }
        else if (t < RetroEndS)
        {
            EvalHermite(t, AeroEndS, RetroEndS, Alt2, VAlt2, Alt3, VAlt3, out altM, out vyMs, out ayMs2);
            EvalHermite(t, AeroEndS, RetroEndS, Up2, VUp2, Up3, VUp3, out upM, out vuMs, out auMs2);
        }
        else
        {
            altM = 0f;
            upM = 0f;
            vyMs = 0f;
            vuMs = 0f;
            ayMs2 = 0f;
            auMs2 = 0f;
        }

        if (altM < 0f) altM = 0f;
        if (upM < 0f) upM = 0f;

        float speedMs = (float)Math.Sqrt((double)vyMs * vyMs + (double)vuMs * vuMs);
        float decelG;
        if (t < RetroEndS)
        {
            float ax = auMs2;
            float ay = ayMs2 + G0;
            decelG = (float)Math.Sqrt((double)ax * ax + (double)ay * ay) / G0;
        }
        else if (t < CrushEndS)
        {
            // Short triangular deceleration pulse matching spec.json peak crush (~5.2 g).
            float u = Smooth01((t - RetroEndS) / (CrushEndS - RetroEndS));
            float pulse = (float)Math.Sin(Math.PI * u);
            decelG = 1.0f + 4.22f * pulse * pulse;
        }
        else
        {
            decelG = 1.0f;
        }

        // Dynamic pressure using exponential scale height (Savra ~7,800 m).
        float rho = 1.225f * (float)Math.Exp(-altM / 7800.0);
        float qDynKpa = 0.5f * rho * speedMs * speedMs * 0.001f;

        // Attitude: steep heatshield-first lean during plasma entry -> gravity turn -> upright hover before touchdown.
        float pitchDeg;
        if (t < PlasmaEndS)
            pitchDeg = Lerp(34.0f, 22.0f, Smooth01(t / PlasmaEndS));
        else if (t < AeroEndS)
            pitchDeg = Lerp(22.0f, 8.5f, Smooth01((t - PlasmaEndS) / (AeroEndS - PlasmaEndS)));
        else if (t < RetroEndS)
            pitchDeg = Lerp(8.5f, 0.0f, Smooth01((t - AeroEndS) / (RetroEndS - AeroEndS)));
        else
            pitchDeg = 0.0f;

        // Subtle bank-angle S-turn during entry/aero damping out to zero before retro burn.
        float bankEnv = t < RetroEndS ? 1f - Smooth01((t - PlasmaEndS) / (AeroEndS - PlasmaEndS + 1.0f)) : 0f;
        float bankDeg = t < AeroEndS + 1.0f ? (float)Math.Sin(t * 0.92f) * 8.5f * bankEnv : 0f;

        // Thermal, plasma sheath, transonic vapor, retro throttle, and ground-blast scalars.
        float heatFlux01 = t < PlasmaEndS + 1.2f
            ? Clamp01((speedMs - 260f) / 960f) * (1f - Smooth01((t - (PlasmaEndS - 0.5f)) / 1.7f))
            : 0f;
        float plasma01 = t < PlasmaEndS + 0.35f
            ? (t < 0.25f ? Smooth01(t / 0.25f) : 1f - Smooth01((t - (PlasmaEndS - 1.15f)) / 1.50f))
            : 0f;
        if (t < 0.25f) heatFlux01 = Math.Max(heatFlux01, 0.72f * Smooth01(t / 0.25f));
        float emberGlow01 = t < RetroEndS + 0.5f
            ? Math.Max(plasma01 * 0.95f, 0.85f * (1f - Smooth01((t - PlasmaEndS) / (RetroEndS - PlasmaEndS + 0.5f))))
            : 0f;

        // Supersonic vapor cone blooms as speed sweeps across transonic regime in aero brake.
        float vaporCone01 = 0f;
        if (t >= PlasmaEndS - 0.2f && t <= AeroEndS + 0.2f)
        {
            float machBand = 1f - Math.Abs(speedMs - 340f) / 145f;
            vaporCone01 = Clamp01(machBand) * Smooth01((t - (PlasmaEndS - 0.2f)) / 0.6f) *
                          (1f - Smooth01((t - (AeroEndS - 0.6f)) / 0.8f));
        }

        // Retro burn lights cleanly at AeroEndS (8.2 s), throttles near max through hoverslam, sharp MECO at RetroEndS (11.4 s).
        float retro01 = 0f;
        if (t >= AeroEndS && t < RetroEndS)
        {
            float ignite = Smooth01((t - AeroEndS) / 0.22f);
            float cutoff = 1f - Smooth01((t - (RetroEndS - 0.14f)) / 0.14f);
            float profile = Lerp(0.76f, 1.0f, Smooth01((t - AeroEndS) / 1.4f));
            retro01 = ignite * cutoff * profile;
        }

        float groundBlast01 = 0f;
        if (retro01 > 0.01f && altM <= BlastRingStartAltM)
            groundBlast01 = retro01 * Smooth01(1f - altM / BlastRingStartAltM);
        else if (t >= RetroEndS && t < CrushEndS + 0.6f)
            groundBlast01 = 1f - Smooth01((t - RetroEndS) / 1.8f);

        // Cold-gas N2 purge clouds vent right after MECO at touchdown.
        float purge01 = 0f;
        if (t >= RetroEndS && t <= CrushEndS + 1.2f)
            purge01 = Smooth01((t - RetroEndS) / 0.12f) * (1f - Smooth01((t - (RetroEndS + 0.45f)) / 1.95f));

        // Articulation schedule aligned with od14_spec.py POSES and actuator limits (grid fins stay deployed in POSE0).
        float gridFins01 = Smooth01((t - FinStartS) / (FinEndS - FinStartS));

        float speedbrakes01 = t < RetractBrakesStartS
            ? Smooth01((t - BrakeStartS) / (BrakeEndS - BrakeStartS))
            : 1f - Smooth01((t - RetractBrakesStartS) / (RetractBrakesEndS - RetractBrakesStartS));

        float landingLegs01 = Smooth01((t - LegStartS) / (LegEndS - LegStartS));

        // Plastic honeycomb crush core absorbs landing impulse monotonically (never rebounds).
        float crush01 = t < RetroEndS ? 0f : Smooth01((t - RetroEndS) / 0.58f);
        float crushStrokeM = crush01 * CrushStrokeMaxM;
        float crushDropM = crush01 * CrushVerticalMaxM;

        float noseCollar01 = Smooth01((t - CollarStartS) / (CollarEndS - CollarStartS));
        float sidePetals01 = Smooth01((t - PetalStartS) / (PetalEndS - PetalStartS));
        float ramps01 = Smooth01((t - RampStartS) / (RampEndS - RampStartS));
        float mast01 = Smooth01((t - MastStartS) / (MastEndS - MastStartS));

        // Hard interlock: RWS elevator remains at 0 until nose collar >= 0.90.
        bool interlockClear = IsTurretInterlockClear(noseCollar01);
        float rwsLift01 = interlockClear ? Smooth01((t - RwsStartS) / (RwsEndS - RwsStartS)) : 0f;

        // Enforce exact settled beachhead_deployed pose once >= DeployEndS.
        if (t >= DeployEndS)
        {
            gridFins01 = 1f;
            speedbrakes01 = 0f;
            landingLegs01 = 1f;
            crushStrokeM = CrushStrokeMaxM;
            crushDropM = CrushVerticalMaxM;
            noseCollar01 = 1f;
            sidePetals01 = 1f;
            ramps01 = 1f;
            mast01 = 1f;
            rwsLift01 = 1f;
            interlockClear = true;
            retro01 = 0f;
            groundBlast01 = 0f;
            purge01 = 0f;
            plasma01 = 0f;
            heatFlux01 = 0f;
            emberGlow01 = 0f;
            vaporCone01 = 0f;
        }

        return new Od14DescentState(
            t,
            phase,
            altM,
            upM,
            vyMs,
            vuMs == 0f ? 0f : -vuMs,
            speedMs,
            decelG,
            pitchDeg,
            bankDeg,
            qDynKpa,
            Clamp01(heatFlux01),
            Clamp01(plasma01),
            Clamp01(emberGlow01),
            Clamp01(vaporCone01),
            Clamp01(retro01),
            Clamp01(groundBlast01),
            Clamp01(purge01),
            Clamp01(gridFins01),
            Clamp01(speedbrakes01),
            Clamp01(landingLegs01),
            crushStrokeM,
            crushDropM,
            Clamp01(noseCollar01),
            Clamp01(noseCollar01) * NoseCollarMaxDeg,
            Clamp01(rwsLift01),
            Clamp01(rwsLift01) * RwsLiftMaxM,
            Clamp01(mast01),
            Clamp01(mast01) * MastExtendMaxM,
            Clamp01(sidePetals01),
            Clamp01(ramps01),
            interlockClear,
            CountReleasedUgvs(t),
            CountReleasedFenrirs(t),
            CountReleasedInfantry(t));
    }

    private static void EvalHermite(
        float t,
        float t0,
        float t1,
        float p0,
        float v0,
        float p1,
        float v1,
        out float p,
        out float v,
        out float a)
    {
        float dt = t1 - t0;
        float s = Clamp01((t - t0) / dt);
        float s2 = s * s;
        float s3 = s2 * s;
        float m0 = v0 * dt;
        float m1 = v1 * dt;

        float h00 = 2f * s3 - 3f * s2 + 1f;
        float h10 = s3 - 2f * s2 + s;
        float h01 = -2f * s3 + 3f * s2;
        float h11 = s3 - s2;
        p = h00 * p0 + h10 * m0 + h01 * p1 + h11 * m1;

        float dh00 = 6f * s2 - 6f * s;
        float dh10 = 3f * s2 - 4f * s + 1f;
        float dh01 = -6f * s2 + 6f * s;
        float dh11 = 3f * s2 - 2f * s;
        v = (dh00 * p0 + dh10 * m0 + dh01 * p1 + dh11 * m1) / dt;

        float ddh00 = 12f * s - 6f;
        float ddh10 = 6f * s - 4f;
        float ddh01 = -12f * s + 6f;
        float ddh11 = 6f * s - 2f;
        a = (ddh00 * p0 + ddh10 * m0 + ddh01 * p1 + ddh11 * m1) / (dt * dt);
    }

    private static float Smooth01(float x)
    {
        float c = Clamp01(x);
        return c * c * (3f - 2f * c);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float Clamp01(float x)
    {
        if (x < 0f) return 0f;
        if (x > 1f) return 1f;
        return x;
    }
}
