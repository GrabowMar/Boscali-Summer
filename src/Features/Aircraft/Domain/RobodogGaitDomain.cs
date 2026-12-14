using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum RobodogLeg : byte { FL = 0, FR = 1, RL = 2, RR = 3 }

internal enum GaitDetailTier : byte { Off = 0, Low = 1, Medium = 2, Full = 3 }

internal readonly struct LegJointAngles
{
    public readonly float AbductDeg;
    public readonly float HipPitchDeg;
    public readonly float KneePitchDeg;
    public readonly float PawPitchDeg;

    public LegJointAngles(float abductDeg, float hipPitchDeg, float kneePitchDeg, float pawPitchDeg)
    {
        AbductDeg = abductDeg;
        HipPitchDeg = hipPitchDeg;
        KneePitchDeg = kneePitchDeg;
        PawPitchDeg = pawPitchDeg;
    }
}

internal readonly struct RobodogPose
{
    public readonly LegJointAngles FL;
    public readonly LegJointAngles FR;
    public readonly LegJointAngles RL;
    public readonly LegJointAngles RR;
    public readonly float BodyBobY;
    public readonly float BodyPitchDeg;
    public readonly float BodyRollDeg;
    public readonly float AntennaDeploy;

    public RobodogPose(
        LegJointAngles fl, LegJointAngles fr, LegJointAngles rl, LegJointAngles rr,
        float bodyBobY, float bodyPitchDeg, float bodyRollDeg, float antennaDeploy)
    {
        FL = fl;
        FR = fr;
        RL = rl;
        RR = rr;
        BodyBobY = bodyBobY;
        BodyPitchDeg = bodyPitchDeg;
        BodyRollDeg = bodyRollDeg;
        AntennaDeploy = antennaDeploy;
    }

    public LegJointAngles Leg(RobodogLeg leg) => leg switch
    {
        RobodogLeg.FL => FL,
        RobodogLeg.FR => FR,
        RobodogLeg.RL => RL,
        _ => RR,
    };
}

/// <summary>
/// Pure-C# kinematics, gait oscillator, air-drop posture, LOD gating, and combat spec math for Q-UGV-4 Fenrir.
/// Keeps zero GroundVehicle/Mirage/Burst references so offline CoreCLR unit tests run cleanly.
/// </summary>
internal static class RobodogGaitDomain
{
    // Q-UGV-4 Fenrir physical & combat specification
    public const float SpecMassKg = 340f;
    public const float PhysicsMassKg = 650f;
    public const float TopSpeedOnroadKmh = 36f;
    public const float TopSpeedOffroadKmh = 34f;
    public const float TopSpeedMps = TopSpeedOnroadKmh / 3.6f; // 10.0 m/s
    public const float SpringRate = 18000f;
    public const float DampingRate = 3200f;
    // GroundVehicle's single spring settles SpecMassKg * g / SpringRate under its travel (the job takes definition.mass),
    // so this travel rides the root, the art's hip plane, at StandingHipHeight with the paws on the ground.
    public const float SuspensionTravel = StandingHipHeight + SpecMassKg * 9.81f / SpringRate;
    public const float ChassisLength = 1.90f;
    public const float ChassisWidth = 0.88f;
    public const float BackHeight = 1.28f;
    public const float RwsCrownHeight = 1.66f;
    public const float RadarSize = 0.25f;
    public const float VisibleRange = 800f;
    public const float ArmorTier = 0.5f;
    public const float DamageTolerance = 0.12f;

    // Recon & ATGM combat envelopes
    public const float OpticalSpotRangeM = 3500f;
    public const float AutoLaseRangeM = 2500f;
    public const float AtgmMinRangeM = 120f;
    public const float AtgmMaxRangeM = 2200f;
    public const float AtgmCooldownS = 6f;
    public const int AtgmCapacity = 2;
    public const float HmgRangeM = 1600f;

    // Articulated leg geometry (Boston Dynamics LS3 / DARPA inward-V X-configuration)
    // Front knees (FL/FR) bend AFT; hind knees (RL/RR) bend FORWARD so elbows point toward mid-body.
    public const float ThighLength = 0.52f;
    public const float ShinLength = 0.54f;
    public const float StandingHipHeight = 0.88f;
    public const float CrouchHipHeight = 0.42f;
    // Stowed crouch: knees fold OUT to the hull ends and the paws tuck this far in from the hips (concept art), which
    // keeps the knee motors within the 1.90 m hull length.
    public const float StowPawTuck = 0.18f;
    public const float SquatHipHeight = 0.56f;
    public const float BraceHipHeight = 0.94f;
    public const float MinReachMargin = 0.04f;
    public const float MaxReachMargin = 0.02f;
    public const float MaxAbductDeg = 18f;
    public const float StrideLift = 0.16f;
    public const float MaxStrideLength = 0.44f;
    public const float BaseTrotHz = 1.55f;
    public const float MaxTrotHz = 2.85f;
    public const float MoveThresholdMps = 0.25f;
    public const float YawTurnThresholdRad = 0.08f;

    // Unit.displayDetail = 1000 / cameraDistance
    public const float FullDetailThreshold = 4f;   // <= 250 m: full 2-bone IK + step-plant terrain raycasts
    public const float MediumDetailThreshold = 1f; // 250..1000 m: analytical trot (zero raycasts)

    public static float MinReach => Mathf.Abs(ThighLength - ShinLength) + MinReachMargin;
    public static float MaxReach => ThighLength + ShinLength - MaxReachMargin;

    public static bool IsFront(RobodogLeg leg) => leg == RobodogLeg.FL || leg == RobodogLeg.FR;
    public static bool IsRight(RobodogLeg leg) => leg == RobodogLeg.FR || leg == RobodogLeg.RR;

    /// <summary>Diagonal trot phase offset: FL+RR in sync (0.0), FR+RL antiphase (0.5).</summary>
    public static float TrotPhaseOffset(RobodogLeg leg) =>
        leg == RobodogLeg.FL || leg == RobodogLeg.RR ? 0f : 0.5f;

    public static GaitDetailTier DetailTier(float displayDetail, bool batchMode)
    {
        if (batchMode || !float.IsFinite(displayDetail)) return GaitDetailTier.Off;
        if (displayDetail >= FullDetailThreshold) return GaitDetailTier.Full;
        if (displayDetail >= MediumDetailThreshold) return GaitDetailTier.Medium;
        return GaitDetailTier.Low;
    }

    public static float TrotFrequencyHz(float forwardSpeedMps, float yawRateRadPerSec)
    {
        float speedNorm = Mathf.Clamp01(Mathf.Abs(forwardSpeedMps) / TopSpeedMps);
        float yawNorm = Mathf.Clamp01(Mathf.Abs(yawRateRadPerSec) / 1.8f);
        float drive = Mathf.Max(speedNorm, yawNorm * 0.65f);
        return Mathf.Lerp(BaseTrotHz, MaxTrotHz, drive);
    }

    public static bool ShouldStep(float forwardSpeedMps, float yawRateRadPerSec) =>
        Mathf.Abs(forwardSpeedMps) >= MoveThresholdMps || Mathf.Abs(yawRateRadPerSec) >= YawTurnThresholdRad;

    /// <summary>
    /// Evaluates one leg's 3D target foot offset relative to its hip socket in chassis-local coordinates
    /// (+X right, +Y up, +Z forward) for a given trot phase in [0, 1).
    /// </summary>
    public static Vector3 FootTargetLocal(
        RobodogLeg leg, float cyclePhase01, float forwardSpeedMps, float yawRateRadPerSec,
        float hipHeight = StandingHipHeight, float groundHeightOffsetY = 0f)
    {
        float p = Mathf.Repeat(cyclePhase01 + TrotPhaseOffset(leg), 1f);
        bool moving = ShouldStep(forwardSpeedMps, yawRateRadPerSec);
        float speedFactor = Mathf.Clamp(forwardSpeedMps / TopSpeedMps, -1f, 1f);
        float yawFactor = Mathf.Clamp(yawRateRadPerSec / 1.8f, -1f, 1f);

        float strideZ = moving ? MaxStrideLength * speedFactor : 0f;
        float lateralSign = IsFront(leg) ? 1f : -1f;
        float turnZ = moving && Mathf.Abs(forwardSpeedMps) < MoveThresholdMps
            ? (IsRight(leg) ? -1f : 1f) * 0.14f * yawFactor
            : 0f;
        float turnX = moving ? lateralSign * 0.12f * yawFactor : 0f;
        float stanceHalfZ = (strideZ + turnZ) * 0.5f;
        float stanceHalfX = turnX * 0.5f;

        // First half [0, 0.5): swing phase (foot lifts parabolically and advances aft -> fore).
        // Second half [0.5, 1.0): stance phase (foot planted on ground sweeping fore -> aft).
        float along;
        float lift;
        if (!moving)
        {
            along = 0f;
            lift = 0f;
        }
        else if (p < 0.5f)
        {
            float s = p * 2f; // 0..1
            float smooth = s * s * (3f - 2f * s);
            along = Mathf.Lerp(-1f, 1f, smooth);
            float amplitude = Mathf.Clamp01(Mathf.Max(Mathf.Abs(speedFactor), Mathf.Abs(yawFactor) * 0.7f));
            lift = Mathf.Sin(s * Mathf.PI) * StrideLift * Mathf.Lerp(0.45f, 1f, amplitude);
        }
        else
        {
            float s = (p - 0.5f) * 2f; // 0..1
            along = Mathf.Lerp(1f, -1f, s);
            lift = 0f;
        }

        // Subtle natural X-stance splay: front paws slightly forward, rear paws slightly aft.
        float neutralZ = IsFront(leg) ? 0.06f : -0.06f;
        float neutralX = IsRight(leg) ? 0.03f : -0.03f;
        float x = neutralX + stanceHalfX * along;
        float z = neutralZ + stanceHalfZ * along;
        float y = -Mathf.Max(0.18f, hipHeight) + groundHeightOffsetY + lift;
        return new Vector3(x, y, z);
    }

    /// <summary>
    /// Analytical Law-of-Cosines 2-bone IK solver for an inward-V quadruped leg in hip-local frame (+X right, +Y up, +Z forward).
    /// Guaranteed finite (zero NaN) across all inputs via reach clamping.
    /// Convention: positive pitch swings segment forward (+Z); front thighs angle aft with forward-closing shins
    /// (positive KneePitchDeg) and hind thighs angle forward with aft-closing shins (negative KneePitchDeg) so
    /// all four knees point inward toward mid-body in the signature inward-V X silhouette. kneesOut flips that, so the
    /// knees point at the hull ends (the stowed crouch).
    /// </summary>
    public static LegJointAngles SolveLegIk(RobodogLeg leg, Vector3 hipToFootLocal, float groundSlopePitchDeg = 0f, bool kneesOut = false)
    {
        float x = float.IsFinite(hipToFootLocal.x) ? hipToFootLocal.x : 0f;
        float y = float.IsFinite(hipToFootLocal.y) ? hipToFootLocal.y : -StandingHipHeight;
        float z = float.IsFinite(hipToFootLocal.z) ? hipToFootLocal.z : 0f;
        float slope = float.IsFinite(groundSlopePitchDeg) ? Mathf.Clamp(groundSlopePitchDeg, -35f, 35f) : 0f;

        // Lateral abduction rolls the hip plane so the leg reaches x in the Y-X plane.
        float down = Mathf.Max(0.10f, -y);
        float abductRad = Mathf.Atan2(x, down);
        float abductDeg = Mathf.Clamp(abductRad * Mathf.Rad2Deg, -MaxAbductDeg, MaxAbductDeg);
        float planarDown = Mathf.Sqrt(x * x + down * down);

        // Clamp 2D sagittal reach strictly inside [MinReach, MaxReach] so acos argument stays in [-1, 1].
        float rawDist = Mathf.Sqrt(planarDown * planarDown + z * z);
        float dist = Mathf.Clamp(rawDist, MinReach, MaxReach);

        // Base angle of hip->foot vector measured from straight down (-Y) toward forward (+Z).
        float targetAngleRad = Mathf.Atan2(z, planarDown);

        float l1 = ThighLength;
        float l2 = ShinLength;
        float cosHipOffset = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
        float hipOffsetRad = Mathf.Acos(cosHipOffset);

        float cosKneeInner = Mathf.Clamp((l1 * l1 + l2 * l2 - dist * dist) / (2f * l1 * l2), -1f, 1f);
        float kneeBendRad = Mathf.PI - Mathf.Acos(cosKneeInner); // >= 0, 0 = straight leg

        // Inward-V X configuration:
        // Front legs: thigh angles FORWARD (+hipOffset), knee bends AFT (-kneeBend) -> knee apex points aft toward body center!
        // Wait: if thigh goes aft (-hipOffset) and shin goes forward (+kneeBend), the knee joint points AFT (inward-V!).
        // Check geometry:
        //   Front leg (FL/FR): hip is near front of chassis. To make knee point AFT (inward toward chassis center),
        //   thigh swings AFT (-hipOffset from down) and shin bends FORWARD (+kneeBend) back to the paw!
        //   Hind leg (RL/RR): hip is near rear of chassis. To make knee point FORWARD (inward toward chassis center),
        //   thigh swings FORWARD (+hipOffset from down) and shin bends AFT (-kneeBend) back to the paw!
        float kneeSign = (IsFront(leg) ? 1f : -1f) * (kneesOut ? -1f : 1f);
        float hipPitchRad = targetAngleRad - kneeSign * hipOffsetRad;
        float kneePitchRad = kneeSign * kneeBendRad;

        float hipPitchDeg = hipPitchRad * Mathf.Rad2Deg;
        float kneePitchDeg = kneePitchRad * Mathf.Rad2Deg;
        // Keep paw pad level with terrain slope.
        float pawPitchDeg = -(hipPitchDeg + kneePitchDeg) + slope;

        return new LegJointAngles(abductDeg, hipPitchDeg, kneePitchDeg, pawPitchDeg);
    }

    /// <summary>Reconstructs hip-to-foot 2D sagittal position (z, y) from IK angles for kinematic self-checks.</summary>
    public static Vector2 ForwardKinematicsSagittal(float hipPitchDeg, float kneePitchDeg)
    {
        float a1 = hipPitchDeg * Mathf.Deg2Rad;
        float a2 = (hipPitchDeg + kneePitchDeg) * Mathf.Deg2Rad;
        float z = ThighLength * Mathf.Sin(a1) + ShinLength * Mathf.Sin(a2);
        float y = -(ThighLength * Mathf.Cos(a1) + ShinLength * Mathf.Cos(a2));
        return new Vector2(z, y);
    }

    public static RobodogPose NeutralPose() =>
        EvaluateTrot(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);

    public static RobodogPose EvaluateTrot(
        float cyclePhase01, float forwardSpeedMps, float yawRateRadPerSec, float recoil01,
        float flGroundY = 0f, float frGroundY = 0f, float rlGroundY = 0f, float rrGroundY = 0f,
        float slopePitchDeg = 0f)
    {
        float recoil = Mathf.Clamp01(recoil01);
        float hipHeight = StandingHipHeight - recoil * 0.10f;
        bool moving = ShouldStep(forwardSpeedMps, yawRateRadPerSec);
        float speedNorm = Mathf.Clamp01(Mathf.Abs(forwardSpeedMps) / TopSpeedMps);

        LegJointAngles fl = SolveLegIk(RobodogLeg.FL, FootTargetLocal(RobodogLeg.FL, cyclePhase01, forwardSpeedMps, yawRateRadPerSec, hipHeight, flGroundY), slopePitchDeg);
        LegJointAngles fr = SolveLegIk(RobodogLeg.FR, FootTargetLocal(RobodogLeg.FR, cyclePhase01, forwardSpeedMps, yawRateRadPerSec, hipHeight, frGroundY), slopePitchDeg);
        LegJointAngles rl = SolveLegIk(RobodogLeg.RL, FootTargetLocal(RobodogLeg.RL, cyclePhase01, forwardSpeedMps, yawRateRadPerSec, hipHeight, rlGroundY), slopePitchDeg);
        LegJointAngles rr = SolveLegIk(RobodogLeg.RR, FootTargetLocal(RobodogLeg.RR, cyclePhase01, forwardSpeedMps, yawRateRadPerSec, hipHeight, rrGroundY), slopePitchDeg);

        float bob = moving ? Mathf.Sin(cyclePhase01 * 4f * Mathf.PI) * 0.032f * Mathf.Lerp(0.35f, 1f, speedNorm) : 0f;
        bob -= recoil * 0.07f;
        float pitch = (moving ? Mathf.Clamp(forwardSpeedMps * 0.35f, -3.5f, 3.5f) : 0f) - recoil * 4.5f;
        float roll = moving ? Mathf.Clamp(-yawRateRadPerSec * 4f, -6f, 6f) : 0f;

        return new RobodogPose(fl, fr, rl, rr, bob, pitch, roll, antennaDeploy: 1f);
    }

    /// <summary>Aerodynamic tucked crouch while carried under Hadrian clip-on wing kit: knees folded out to the hull ends,
    /// paws tucked in under the belly, antennas folded flat.</summary>
    public static RobodogPose StowedCrouchPose()
    {
        var fl = SolveLegIk(RobodogLeg.FL, new Vector3(-0.04f, -CrouchHipHeight, -StowPawTuck), kneesOut: true);
        var fr = SolveLegIk(RobodogLeg.FR, new Vector3(0.04f, -CrouchHipHeight, -StowPawTuck), kneesOut: true);
        var rl = SolveLegIk(RobodogLeg.RL, new Vector3(-0.04f, -CrouchHipHeight, StowPawTuck), kneesOut: true);
        var rr = SolveLegIk(RobodogLeg.RR, new Vector3(0.04f, -CrouchHipHeight, StowPawTuck), kneesOut: true);
        return new RobodogPose(fl, fr, rl, rr, bodyBobY: -(StandingHipHeight - CrouchHipHeight), bodyPitchDeg: 0f, bodyRollDeg: 0f, antennaDeploy: 0f);
    }

    /// <summary>Transitions from stowed aerodynamic crouch to wide braced 4-leg landing stance under parachute.
    /// Blended in joint space: the stowed knees point out and the brace's point in, so the legs swing down through
    /// straight instead of snapping over.</summary>
    public static RobodogPose ChuteBracePose(float extend01)
    {
        float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(extend01));
        RobodogPose stowed = StowedCrouchPose();
        const float splayX = 0.14f, splayZ = 0.16f;
        var fl = Blend(stowed.FL, SolveLegIk(RobodogLeg.FL, new Vector3(-splayX, -BraceHipHeight, splayZ)), u);
        var fr = Blend(stowed.FR, SolveLegIk(RobodogLeg.FR, new Vector3(splayX, -BraceHipHeight, splayZ)), u);
        var rl = Blend(stowed.RL, SolveLegIk(RobodogLeg.RL, new Vector3(-splayX, -BraceHipHeight, -splayZ)), u);
        var rr = Blend(stowed.RR, SolveLegIk(RobodogLeg.RR, new Vector3(splayX, -BraceHipHeight, -splayZ)), u);
        float bob = Mathf.Lerp(stowed.BodyBobY, 0.05f, u);
        return new RobodogPose(fl, fr, rl, rr, bodyBobY: bob, bodyPitchDeg: Mathf.Lerp(0f, -4f, u), bodyRollDeg: 0f, antennaDeploy: u);
    }

    private static LegJointAngles Blend(in LegJointAngles a, in LegJointAngles b, float t) => new(
        Mathf.Lerp(a.AbductDeg, b.AbductDeg, t), Mathf.Lerp(a.HipPitchDeg, b.HipPitchDeg, t),
        Mathf.Lerp(a.KneePitchDeg, b.KneePitchDeg, t), Mathf.Lerp(a.PawPitchDeg, b.PawPitchDeg, t));

    /// <summary>Shock-absorbing 4-leg compression at parachute touchdown: peaks around t = 0.28 then recovers to standing by t = 1.0.</summary>
    public static RobodogPose LandingSquatPose(float touchdown01)
    {
        float t = Mathf.Clamp01(touchdown01);
        // Smooth impact compression curve peaking at 1.0 near t = 0.28 and recovering smoothly to 0.0 at t = 1.0.
        float compress = t < 0.28f
            ? Mathf.SmoothStep(0f, 1f, t / 0.28f)
            : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.28f) / 0.72f);
        float hip = Mathf.Lerp(StandingHipHeight, SquatHipHeight, compress);
        float splayX = Mathf.Lerp(0.03f, 0.13f, compress);
        float splayZ = Mathf.Lerp(0.06f, 0.14f, compress);
        var fl = SolveLegIk(RobodogLeg.FL, new Vector3(-splayX, -hip, splayZ));
        var fr = SolveLegIk(RobodogLeg.FR, new Vector3(splayX, -hip, splayZ));
        var rl = SolveLegIk(RobodogLeg.RL, new Vector3(-splayX, -hip, -splayZ));
        var rr = SolveLegIk(RobodogLeg.RR, new Vector3(splayX, -hip, -splayZ));
        float bob = -(StandingHipHeight - hip);
        return new RobodogPose(fl, fr, rl, rr, bodyBobY: bob, bodyPitchDeg: -5f * compress, bodyRollDeg: 0f, antennaDeploy: 1f);
    }

    /// <summary>Disabled/destroyed collapse pose folding legs asymmetrically onto the terrain.</summary>
    public static RobodogPose CollapsedPose(float collapse01)
    {
        float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(collapse01));
        float hip = Mathf.Lerp(StandingHipHeight, 0.28f, u);
        var fl = SolveLegIk(RobodogLeg.FL, new Vector3(-0.18f * u, -hip, 0.12f * u));
        var fr = SolveLegIk(RobodogLeg.FR, new Vector3(0.06f * u, -hip, -0.08f * u));
        var rl = SolveLegIk(RobodogLeg.RL, new Vector3(-0.14f * u, -hip, -0.14f * u));
        var rr = SolveLegIk(RobodogLeg.RR, new Vector3(0.12f * u, -hip, 0.06f * u));
        return new RobodogPose(fl, fr, rl, rr, bodyBobY: -(StandingHipHeight - hip), bodyPitchDeg: 6f * u, bodyRollDeg: -14f * u, antennaDeploy: 1f - 0.6f * u);
    }

    /// <summary>Priority scoring for Fenrir 2.5 km auto-lase &amp; 2.2 km AT-145 micro-ATGM target selection.</summary>
    public static float TargetPriority(float distanceM, float armorTier, bool isRadarOrSam, bool isShip, bool isAircraft)
    {
        if (!float.IsFinite(distanceM) || distanceM < 0f || distanceM > AutoLaseRangeM) return 0f;
        if (isAircraft) return 0f; // Auto-lase and ATGM prioritize surface/radar/armor threats; 12.7 mm RWS handles air/drones
        float baseScore = isRadarOrSam ? 120f : isShip ? 100f : armorTier >= 2f ? 95f : armorTier >= 1f ? 65f : 35f;
        float rangeFactor = 1f - Mathf.Clamp01(distanceM / AutoLaseRangeM) * 0.5f;
        return baseScore * rangeFactor;
    }

    public static bool CanFireAtgm(int remaining, float sinceLastShotS, float distanceM, float armorTier, bool isRadarOrSam, bool isShip) =>
        remaining > 0 &&
        sinceLastShotS >= AtgmCooldownS &&
        distanceM >= AtgmMinRangeM &&
        distanceM <= AtgmMaxRangeM &&
        (isRadarOrSam || isShip || armorTier >= 1.2f);
}
