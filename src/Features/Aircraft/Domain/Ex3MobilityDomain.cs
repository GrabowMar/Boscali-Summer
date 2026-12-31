using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class Ex3MobilityConfig
{
    public const float Gravity = 9.81f;
    public const float MassKg = 6400f;
    public const float DorsalMaxKn = 96.0f; // 2x48 kN conformal dorsal lift micro-turbines
    public const float HeelMaxKn = 20.0f;   // 2x10 kN calf/ankle vernier micro-jets
    public const float TotalMaxKn = DorsalMaxKn + HeelMaxKn;
    public const float TwrPeak = TotalMaxKn * 1000f / (MassKg * Gravity);

    public const float FuelCapacityKg = 380.0f;
    public const float HoverBurnKgS = 1.6f;
    public const float WotBurnKgS = 2.9572f;

    public const float RocketJumpMps = 14.5f;
    public const float DoubleJumpMps = 12.0f;
    public const float FlightCruiseSpeedMps = 50.0f; // middle of 45..55 m/s band
    public const float FlightMaxSpeedMps = 55.0f;
    public const float FlightClimbMps = 18.0f;
    public const float FlightThermalMaxS = 8.0f;     // 6..10 s envelope
    public const float HoverThermalMaxS = 5.0f;      // 4..6 s envelope
    public const float CoolRateAirPerS = 0.14f;      // ~7.1 s cool down
    public const float CoolRateGroundPerS = 0.22f;
    public const float OverheatResumeHeat01 = 0.32f;

    public const byte MaxDashCharges = 2;
    public const float DashRechargeS = 3.5f;
    public const float DashDurationS = 0.28f;
    public const float DashSpeedMps = 34.0f;
    public const float DashHeatCost = 0.12f;

    public const float SlidePelvisDropM = -0.55f;
    public const float SlideMinEntrySpeedMps = 6.5f;
    public const float SlideBoostSpeedMps = 26.0f;
    public const float SlideDurationMaxS = 1.15f;

    public const float SlamMinAglM = 6.0f;
    public const float SlamDiveSpeedMps = 38.0f;
    public const float SlamPelvisDropM = -0.68f;
    public const float SlamRetroKn = 240.0f;
    public const float SlamStopDistM = 13.8661f;
    public const float SlamBlastRadiusM = 12.0f;
    public const float SlamBaseDamage = 85.0f;
    public const float SlamImpactPulseS = 0.55f;

    public const float DeflectorActiveS = 2.5f;
    public const float DeflectorCooldownS = 12.0f;
    public const float DeflectorDamageReduction = 0.60f;

    public const float WaterFloorClearanceM = 2.5f;
    public const float JetTakeOverMps = 5.0f; // a held jump key lights the jets once the leap has slowed to this
    public const float AirTurnDps = 140.0f;   // the hull turns to where the pilot looks while the jets carry it
}

// Whether its feet carry it. A walking machine keeps its footing over a bump or a dip and up any slope: it has lost the ground
// only when that stays away, or is far below. One that comes down has it back when it is near and no longer runs away from it.
internal struct Ex3Footing
{
    private const float NearM = 0.45f, FarM = 1.1f, HoldS = 0.22f, LeavingMps = 3.5f, StumbleDeg = 10f;
    private float lastAgl, off;
    private bool seen;

    public bool Step(float dt, float aglM, bool walking)
    {
        float leaving = seen ? (aglM - lastAgl) / Math.Max(dt, 1e-3f) : 0f;
        lastAgl = aglM;
        seen = true;
        off = aglM <= NearM ? 0f : off + dt;
        return walking ? aglM <= FarM && off < HoldS : aglM <= NearM && leaving <= LeavingMps;
    }

    // Leaning well past both plumb and square to the slope underfoot. Anywhere between the two is a normal stance on a hill.
    public static bool Toppling(float fromPlumbDeg, float fromSlopeDeg, float slopeDeg) =>
        fromPlumbDeg + fromSlopeDeg - slopeDeg > 2f * StumbleDeg;
}

internal struct Ex3EnvSample
{
    public bool Grounded;
    public bool PlayerControlled;
    public float AglMeters;
    public float HeightAboveSeaM;
    public float SpeedMps;
    public float VerticalSpeedMps;
    public float AltitudeM;
    public Vec3 Velocity;
    public Vec3 Forward;
    public Vec3 Right;
}

internal struct Ex3MobilityCommand
{
    public Ex3FlightMode Mode;
    public Ex3DriveOverride DriveOverride;
    public Ex3Telemetry Telemetry;
    public bool OverrideVelocity;
    public Vec3 TargetVelocity;
    public float VerticalImpulseMps;
    public bool TriggerJumpFx;
    public bool TriggerDashFx;
    public bool TriggerSlamImpact;
    public float SlamImpactSpeedMps;
    public bool TriggerDeflectorFx;
    public float DorsalThrust01;
    public float HeelThrust01;
    public bool Crouching;
}

// Pure C# server-authoritative mobility/thermal/ability state machine for EX-3 Rys.
internal sealed class Ex3MobilityMachine
{
    private Ex3FlightMode mode = Ex3FlightMode.Walk;
    private float fuelKg = Ex3MobilityConfig.FuelCapacityKg;
    private float heat01;
    private bool overheated;
    private byte dashCharges = Ex3MobilityConfig.MaxDashCharges;
    private float dashRechargeTimer;
    private float dashTimer;
    private Vec3 dashDir;
    private float slideTimer;
    private Vec3 slideDir;
    private bool doubleJumpUsed;
    private bool hoverLatched;
    private bool cruiseLatched;
    private float hoverTargetAltM;
    private float peakSlamSpeedMps;
    private float deflectorActiveTimer;
    private float deflectorCooldownTimer;
    private float fovKickDeg;
    private float shakeStrength;
    private uint shakeSeq;
    private uint lastInputSeq;
    private bool hasJumpBuffer;
    private float jumpBufferTimer;
    private float postSlamTimer;

    public Ex3FlightMode Mode => mode;
    public float Fuel01 => fuelKg / Ex3MobilityConfig.FuelCapacityKg;
    public float Heat01 => heat01;
    public bool Overheated => overheated;
    public byte DashCharges => dashCharges;
    public bool DeflectorActive => deflectorActiveTimer > 0f;
    public float DamageMultiplier => deflectorActiveTimer > 0f ? (1f - Ex3MobilityConfig.DeflectorDamageReduction) : 1f;

    public void Reset()
    {
        mode = Ex3FlightMode.Walk;
        fuelKg = Ex3MobilityConfig.FuelCapacityKg;
        heat01 = 0f;
        overheated = false;
        dashCharges = Ex3MobilityConfig.MaxDashCharges;
        dashRechargeTimer = 0f;
        dashTimer = 0f;
        dashDir = Vec3.Zero;
        slideTimer = 0f;
        slideDir = Vec3.Zero;
        doubleJumpUsed = false;
        hoverLatched = false;
        cruiseLatched = false;
        hoverTargetAltM = 0f;
        peakSlamSpeedMps = 0f;
        deflectorActiveTimer = 0f;
        deflectorCooldownTimer = 0f;
        fovKickDeg = 0f;
        shakeStrength = 0f;
        shakeSeq = 0;
        lastInputSeq = 0;
        hasJumpBuffer = false;
        jumpBufferTimer = 0f;
        postSlamTimer = 0f;
    }

    public void SetRefueled()
    {
        fuelKg = Ex3MobilityConfig.FuelCapacityKg;
        heat01 = 0f;
        overheated = false;
        dashCharges = Ex3MobilityConfig.MaxDashCharges;
        dashRechargeTimer = 0f;
        deflectorCooldownTimer = 0f;
    }

    // Several frames can pass between two steps: a key pressed in one of them has to wait for the next step.
    public Ex3AbilityInput Keep(in Ex3AbilityInput waiting, Ex3AbilityInput next)
    {
        const Ex3ActionFlags held = Ex3ActionFlags.JumpHeld | Ex3ActionFlags.BoostHeld | Ex3ActionFlags.CrouchHeld;
        if (waiting.Seq != lastInputSeq) next.Flags |= waiting.Flags & ~held;
        return next;
    }

    public void Step(float dt, in Ex3AbilityInput input, in Ex3EnvSample env, out Ex3MobilityCommand cmd)
    {
        cmd = default;
        if (!(dt > 0f)) dt = 0.02f;
        if (dt > 0.1f) dt = 0.1f;

        bool fresh = input.Seq != 0 && input.Seq != lastInputSeq;
        if (fresh) lastInputSeq = input.Seq;

        Ex3ActionFlags flags = input.Flags;
        bool jumpPressed = fresh && (flags & Ex3ActionFlags.JumpPressed) != 0;
        bool dashPressed = fresh && (flags & Ex3ActionFlags.DashPressed) != 0;
        bool slamPressed = fresh && (flags & Ex3ActionFlags.SlamPressed) != 0;
        bool deflectorPressed = fresh && (flags & Ex3ActionFlags.DeflectorPressed) != 0;
        bool hoverToggle = fresh && (flags & Ex3ActionFlags.HoverTogglePressed) != 0;
        bool cruiseToggle = fresh && (flags & Ex3ActionFlags.CruiseTogglePressed) != 0;
        bool jumpHeld = (flags & Ex3ActionFlags.JumpHeld) != 0;
        bool boostHeld = (flags & Ex3ActionFlags.BoostHeld) != 0;
        bool crouchHeld = (flags & Ex3ActionFlags.CrouchHeld) != 0;

        if (jumpPressed)
        {
            hasJumpBuffer = true;
            jumpBufferTimer = 0.14f;
        }
        else if (hasJumpBuffer)
        {
            jumpBufferTimer -= dt;
            if (jumpBufferTimer <= 0f) hasJumpBuffer = false;
        }

        // Recharge dashes and deflector timers independently of mode.
        if (dashCharges < Ex3MobilityConfig.MaxDashCharges)
        {
            dashRechargeTimer += dt;
            if (dashRechargeTimer >= Ex3MobilityConfig.DashRechargeS)
            {
                dashRechargeTimer -= Ex3MobilityConfig.DashRechargeS;
                dashCharges++;
                if (dashCharges >= Ex3MobilityConfig.MaxDashCharges) dashRechargeTimer = 0f;
            }
        }
        else
        {
            dashRechargeTimer = 0f;
        }

        if (deflectorActiveTimer > 0f) deflectorActiveTimer = Math.Max(0f, deflectorActiveTimer - dt);
        if (deflectorCooldownTimer > 0f) deflectorCooldownTimer = Math.Max(0f, deflectorCooldownTimer - dt);
        if (postSlamTimer > 0f) postSlamTimer = Math.Max(0f, postSlamTimer - dt);

        if (deflectorPressed && deflectorCooldownTimer <= 0f && deflectorActiveTimer <= 0f)
        {
            deflectorActiveTimer = Ex3MobilityConfig.DeflectorActiveS;
            deflectorCooldownTimer = Ex3MobilityConfig.DeflectorCooldownS;
            cmd.TriggerDeflectorFx = true;
        }

        Vec3 fwd = env.Forward.Horizontal.Normalized;
        if (fwd.SqrLength < 1e-4f) fwd = Vec3.Forward;
        Vec3 right = env.Right.Horizontal.Normalized;
        if (right.SqrLength < 1e-4f) right = Vec3.Right;
        Vec3 moveDir = fwd * input.MoveForward + right * input.MoveRight;
        if (moveDir.SqrLength > 1e-4f) moveDir = moveDir.Normalized;
        else moveDir = Vec3.Zero;

        bool canBurn = !overheated && fuelKg > 0.05f;

        // Ground landing transition (includes Slam impact trigger).
        if (env.Grounded)
        {
            if (mode == Ex3FlightMode.Slam)
            {
                float impactSpeed = Math.Max(peakSlamSpeedMps, Math.Abs(env.VerticalSpeedMps));
                cmd.TriggerSlamImpact = true;
                cmd.SlamImpactSpeedMps = impactSpeed;
                postSlamTimer = Ex3MobilityConfig.SlamImpactPulseS;
                EmitShake(0.9f);
                mode = Ex3FlightMode.Walk;
                peakSlamSpeedMps = 0f;
                hoverLatched = false;
                cruiseLatched = false;
            }
            doubleJumpUsed = false;
            if (mode == Ex3FlightMode.Jump || mode == Ex3FlightMode.Hover || mode == Ex3FlightMode.Cruise)
            {
                if (!hoverLatched && !cruiseLatched) mode = Ex3FlightMode.Walk;
            }
        }

        // Handle toggles.
        if (hoverToggle && canBurn)
        {
            hoverLatched = !hoverLatched;
            if (hoverLatched)
            {
                cruiseLatched = false;
                hoverTargetAltM = env.AltitudeM + (env.Grounded ? 3.5f : 0f);
                mode = Ex3FlightMode.Hover;
            }
            else if (mode == Ex3FlightMode.Hover)
            {
                mode = env.Grounded ? Ex3FlightMode.Walk : Ex3FlightMode.Jump;
            }
        }
        if (cruiseToggle && canBurn)
        {
            cruiseLatched = !cruiseLatched;
            if (cruiseLatched)
            {
                hoverLatched = false;
                mode = Ex3FlightMode.Cruise;
            }
            else if (mode == Ex3FlightMode.Cruise)
            {
                mode = env.Grounded ? Ex3FlightMode.Walk : Ex3FlightMode.Jump;
            }
        }

        // Directional boost-dash (2 charges).
        if (dashPressed && dashCharges > 0 && canBurn && mode != Ex3FlightMode.Slam)
        {
            dashCharges--;
            dashTimer = Ex3MobilityConfig.DashDurationS;
            dashDir = moveDir.SqrLength > 1e-4f ? moveDir : fwd;
            hoverLatched = false;
            cruiseLatched = false;
            mode = Ex3FlightMode.Dash;
            AddHeat(Ex3MobilityConfig.DashHeatCost);
            BurnFuel(Ex3MobilityConfig.WotBurnKgS * 0.35f);
            EmitShake(0.42f);
            cmd.TriggerDashFx = true;
        }

        // Jump / Double-jump.
        if (hasJumpBuffer && mode != Ex3FlightMode.Dash && mode != Ex3FlightMode.Slam)
        {
            if (env.Grounded)
            {
                hasJumpBuffer = false;
                hoverLatched = false;
                cruiseLatched = false;
                slideTimer = 0f;
                mode = Ex3FlightMode.Jump;
                cmd.VerticalImpulseMps = Ex3MobilityConfig.RocketJumpMps;
                cmd.TriggerJumpFx = true;
                BurnFuel(0.8f);
                AddHeat(0.05f);
                EmitShake(0.28f);
            }
            else if (!doubleJumpUsed && canBurn)
            {
                hasJumpBuffer = false;
                doubleJumpUsed = true;
                hoverLatched = false;
                cruiseLatched = false;
                mode = Ex3FlightMode.Jump;
                cmd.VerticalImpulseMps = Ex3MobilityConfig.DoubleJumpMps;
                cmd.TriggerJumpFx = true;
                BurnFuel(0.9f);
                AddHeat(0.06f);
                EmitShake(0.32f);
            }
        }

        // Slam initiation (airborne >= 6 m AGL) or Ground Boost-Slide (sprinting on ground).
        if ((slamPressed || (crouchHeld && !env.Grounded && env.AglMeters >= Ex3MobilityConfig.SlamMinAglM && !hoverLatched))
            && !env.Grounded && env.AglMeters >= Ex3MobilityConfig.SlamMinAglM && mode != Ex3FlightMode.Slam)
        {
            hoverLatched = false;
            cruiseLatched = false;
            dashTimer = 0f;
            mode = Ex3FlightMode.Slam;
            peakSlamSpeedMps = Ex3MobilityConfig.SlamDiveSpeedMps;
        }
        else if (crouchHeld && env.Grounded && mode == Ex3FlightMode.Walk && env.SpeedMps >= Ex3MobilityConfig.SlideMinEntrySpeedMps)
        {
            slideTimer = Ex3MobilityConfig.SlideDurationMaxS;
            slideDir = moveDir.SqrLength > 1e-4f ? moveDir : fwd;
            mode = Ex3FlightMode.Slide;
            AddHeat(0.04f);
        }

        // Execute active state.
        bool thrusting = false;
        float desiredFovKick = 0f;
        Ex3DriveOverride ov = default;

        if (mode == Ex3FlightMode.Dash)
        {
            dashTimer -= dt;
            cmd.OverrideVelocity = true;
            cmd.TargetVelocity = dashDir * Ex3MobilityConfig.DashSpeedMps + new Vec3(0f, env.Grounded ? 2.5f : Math.Max(0f, env.VerticalSpeedMps * 0.25f), 0f);
            cmd.DorsalThrust01 = 1f;
            cmd.HeelThrust01 = 0.85f;
            desiredFovKick = 11f;
            thrusting = true;
            ov.SuppressGroundDrive = true;
            ov.SuppressStationarySleep = true;
            ov.SkipUprightTorque = true;
            ov.ClearSuspensionRay = true;
            ov.ForceWake = true;
            if (dashTimer <= 0f) mode = env.Grounded ? Ex3FlightMode.Walk : Ex3FlightMode.Jump;
        }
        else if (mode == Ex3FlightMode.Slam)
        {
            Vec3 dive = new Vec3(env.Velocity.X * 0.35f, -Ex3MobilityConfig.SlamDiveSpeedMps, env.Velocity.Z * 0.35f);
            cmd.OverrideVelocity = true;
            cmd.TargetVelocity = dive;
            cmd.DorsalThrust01 = env.AglMeters < 14f ? 0.9f : 0.35f;
            cmd.HeelThrust01 = env.AglMeters < 14f ? 1f : 0f;
            desiredFovKick = 8f;
            peakSlamSpeedMps = Math.Max(peakSlamSpeedMps, Math.Abs(env.VerticalSpeedMps));
            ov.SuppressGroundDrive = true;
            ov.SuppressStationarySleep = true;
            ov.SkipUprightTorque = true;
            ov.ClearSuspensionRay = true;
            ov.ForceWake = true;
            ov.PivotHeightOffsetM = Ex3MobilityConfig.SlamPelvisDropM;
        }
        else if (mode == Ex3FlightMode.Slide)
        {
            slideTimer -= dt;
            float decay = Clamp01(slideTimer / Ex3MobilityConfig.SlideDurationMaxS);
            float spd = Ex3MobilityConfig.SlideBoostSpeedMps * (0.55f + 0.45f * decay);
            cmd.OverrideVelocity = true;
            cmd.TargetVelocity = slideDir * spd + new Vec3(0f, env.VerticalSpeedMps, 0f);
            cmd.DorsalThrust01 = 0.65f;
            cmd.HeelThrust01 = 0.3f;
            cmd.Crouching = true;
            desiredFovKick = 6.5f;
            thrusting = true;
            BurnFuel(Ex3MobilityConfig.HoverBurnKgS * 0.5f * dt);
            AddHeat(0.06f * dt);
            ov.SuppressGroundDrive = true;
            ov.SuppressStationarySleep = true;
            ov.ForceWake = true;
            ov.PivotHeightOffsetM = Ex3MobilityConfig.SlidePelvisDropM;
            if (!crouchHeld || slideTimer <= 0f || !env.Grounded)
                mode = env.Grounded ? Ex3FlightMode.Walk : Ex3FlightMode.Jump;
        }
        else if ((cruiseLatched || (!env.Grounded && (boostHeld || jumpHeld && env.VerticalSpeedMps < Ex3MobilityConfig.JetTakeOverMps ||
            (jumpHeld && mode == Ex3FlightMode.Cruise)))) && canBurn)
        {
            mode = Ex3FlightMode.Cruise;
            Vec3 aim = input.AimDir.SqrLength > 1e-4f ? input.AimDir.Normalized : fwd;
            Vec3 flightVel = moveDir * Ex3MobilityConfig.FlightCruiseSpeedMps;
            if (moveDir.SqrLength < 1e-4f && cruiseLatched) flightVel = fwd * Ex3MobilityConfig.FlightCruiseSpeedMps * 0.85f;
            float vy = jumpHeld ? Ex3MobilityConfig.FlightClimbMps : (crouchHeld ? -Ex3MobilityConfig.FlightClimbMps : aim.Y * (cruiseLatched ? 24f : 12f));
            if (env.HeightAboveSeaM < Ex3MobilityConfig.WaterFloorClearanceM + 1.5f && vy < 4f) vy = 6f;
            flightVel = new Vec3(flightVel.X, vy, flightVel.Z);
            if (flightVel.Length > Ex3MobilityConfig.FlightMaxSpeedMps)
                flightVel = flightVel.Normalized * Ex3MobilityConfig.FlightMaxSpeedMps;
            cmd.OverrideVelocity = true;
            cmd.TargetVelocity = flightVel;
            cmd.DorsalThrust01 = 1f;
            cmd.HeelThrust01 = 0.7f;
            desiredFovKick = 10f;
            thrusting = true;
            BurnFuel(Ex3MobilityConfig.WotBurnKgS * dt);
            AddHeat(dt / Ex3MobilityConfig.FlightThermalMaxS);
            ov.SuppressGroundDrive = true;
            ov.SuppressStationarySleep = true;
            ov.SkipUprightTorque = true;
            ov.ClearSuspensionRay = true;
            ov.ForceWake = true;
            ov.PivotHeightOffsetM = 0.25f;
        }
        else if (hoverLatched && canBurn)
        {
            mode = Ex3FlightMode.Hover;
            if (jumpHeld) hoverTargetAltM += 6f * dt;
            else if (crouchHeld) hoverTargetAltM -= 6f * dt;
            float altErr = hoverTargetAltM - env.AltitudeM;
            float vy = Clamp(altErr * 2.2f, -6f, 8f);
            if (env.HeightAboveSeaM < Ex3MobilityConfig.WaterFloorClearanceM + 1.5f && vy < 2f) vy = 4f;
            cmd.OverrideVelocity = true;
            cmd.TargetVelocity = moveDir * 16.0f + new Vec3(0f, vy, 0f);
            cmd.DorsalThrust01 = 0.7f;
            cmd.HeelThrust01 = 0.9f;
            desiredFovKick = 2.5f;
            thrusting = true;
            BurnFuel(Ex3MobilityConfig.HoverBurnKgS * dt);
            AddHeat(dt / Ex3MobilityConfig.HoverThermalMaxS);
            ov.SuppressGroundDrive = true;
            ov.SuppressStationarySleep = true;
            ov.SkipUprightTorque = true;
            ov.ClearSuspensionRay = true;
            ov.ForceWake = true;
            ov.PivotHeightOffsetM = 0.15f;
        }
        else if (!env.Grounded || cmd.VerticalImpulseMps > 0f)
        {
            mode = overheated && cmd.VerticalImpulseMps <= 0f ? Ex3FlightMode.Overheated : Ex3FlightMode.Jump;
            cmd.DorsalThrust01 = cmd.VerticalImpulseMps > 0f ? 0.9f : (overheated ? 0.15f : 0.25f);
            cmd.HeelThrust01 = cmd.VerticalImpulseMps > 0f ? 0.5f : 0f;
            ov.SuppressGroundDrive = true;
            ov.SuppressStationarySleep = true;
            ov.SkipUprightTorque = true;
            ov.ClearSuspensionRay = true;
            ov.ForceWake = true;
        }
        else
        {
            mode = overheated ? Ex3FlightMode.Overheated : Ex3FlightMode.Walk;
            cmd.Crouching = crouchHeld || postSlamTimer > 0f;
            if (cmd.Crouching)
                ov.PivotHeightOffsetM = postSlamTimer > 0f ? Ex3MobilityConfig.SlamPelvisDropM : Ex3MobilityConfig.SlidePelvisDropM;
        }

        // Cool down when not actively thrusting.
        if (!thrusting)
        {
            float cool = env.Grounded ? Ex3MobilityConfig.CoolRateGroundPerS : Ex3MobilityConfig.CoolRateAirPerS;
            heat01 = Math.Max(0f, heat01 - cool * dt);
            if (overheated && heat01 <= Ex3MobilityConfig.OverheatResumeHeat01)
                overheated = false;
        }

        // Auto-cancel latched flight if fuel ran dry or thermal lockout fired.
        if (overheated || fuelKg <= 0.05f)
        {
            hoverLatched = false;
            cruiseLatched = false;
        }

        // Smooth FOV kick and shake decay.
        fovKickDeg += (desiredFovKick - fovKickDeg) * Math.Min(dt * 8f, 1f);
        shakeStrength = Math.Max(0f, shakeStrength - dt * 2.5f);

        cmd.Mode = mode;
        cmd.DriveOverride = ov;
        cmd.Telemetry = new Ex3Telemetry
        {
            Valid = true,
            Overheated = overheated,
            DeflectorActive = deflectorActiveTimer > 0f,
            Grounded = env.Grounded,
            Mode = mode,
            Fuel01 = Clamp01(Fuel01),
            Heat01 = Clamp01(heat01),
            DashCooldown01 = dashCharges >= Ex3MobilityConfig.MaxDashCharges ? 1f : Clamp01(dashRechargeTimer / Ex3MobilityConfig.DashRechargeS),
            DeflectorCooldown01 = deflectorCooldownTimer <= 0f ? 1f : Clamp01(1f - deflectorCooldownTimer / Ex3MobilityConfig.DeflectorCooldownS),
            AglMeters = Math.Max(0f, env.AglMeters),
            SpeedMps = Math.Max(0f, env.SpeedMps),
            FovKickDeg = fovKickDeg,
            ShakeStrength = shakeStrength,
            DashCharges = dashCharges,
            MaxDashCharges = Ex3MobilityConfig.MaxDashCharges,
            ShakeSeq = shakeSeq,
        };
    }

    private void BurnFuel(float kg) => fuelKg = Math.Max(0f, fuelKg - Math.Max(0f, kg));

    private void AddHeat(float delta)
    {
        heat01 = Clamp01(heat01 + Math.Max(0f, delta));
        if (heat01 >= 1f) overheated = true;
    }

    private void EmitShake(float strength)
    {
        shakeStrength = Math.Max(shakeStrength, strength);
        shakeSeq++;
    }

    private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}

internal struct Ex3AiHopQuery
{
    public uint UnitId;
    public float NowS;
    public bool Grounded;
    public bool HasTarget;
    public float TargetRangeM;
    public float StuckS;
    public float TimeSinceDamageS;
    public bool ObstacleAhead;
    public Vec3 ForwardDir;
    public Vec3 FlankDir;
}

internal struct Ex3AiHopPlan
{
    public bool ShouldHop;
    public Vec3 LaunchVelocity;
    public float ApexM;
    public float BoundM;
    public float NextCooldownS;
}

// Conservative deterministic AI rocket-hop planner (NO continuous jet-flight, hover-strafe, dash-spam, or ground-slam).
internal static class Ex3AiJumpDomain
{
    public const float CooldownMinS = 10.0f;
    public const float CooldownMaxS = 16.0f;
    public const float ApexMinM = 8.0f;
    public const float ApexMaxM = 12.0f;
    public const float BoundMinM = 25.0f;
    public const float BoundMaxM = 45.0f;
    public const float EngageRangeMinM = 400.0f;
    public const float EngageRangeMaxM = 1800.0f;
    public const float MinWaterClearanceM = 3.0f;
    public const float MaxLandingSlopeDeg = 32.0f;
    public const float MaxLandingDropM = 10.0f;

    // Stuck is wanting to go and not moving: one that is parked, told to hold or asleep is not.
    public static float StuckFor(float stuckS, float dt, bool awakeOnFeet, float throttle, float speedMps) =>
        awakeOnFeet && Math.Abs(throttle) > 0.1f && speedMps < 1.1f ? stuckS + dt : 0f;

    public static bool IsSafeLanding(float landingHeightAboveSeaM, float landingDropM, float landingSlopeDeg) =>
        landingHeightAboveSeaM >= MinWaterClearanceM &&
        landingDropM <= MaxLandingDropM &&
        landingSlopeDeg <= MaxLandingSlopeDeg;

    public static Ex3AiHopPlan Evaluate(
        in Ex3AiHopQuery query,
        float nextReadyS,
        int hopIndex,
        Func<Vec3, (bool Valid, float HeightAboveSeaM, float DropM, float SlopeDeg)> probeLanding)
    {
        if (!query.Grounded || query.NowS < nextReadyS) return default;

        bool obstacleVault = query.StuckS >= 1.8f || query.ObstacleAhead;
        bool evadeDamage = query.TimeSinceDamageS >= 0f && query.TimeSinceDamageS <= 1.2f;
        bool combatFlank = query.HasTarget && query.TargetRangeM >= EngageRangeMinM && query.TargetRangeM <= EngageRangeMaxM;
        if (!obstacleVault && !evadeDamage && !combatFlank) return default;

        float r0 = Hash01(query.UnitId, (uint)(hopIndex * 3 + 1));
        float r1 = Hash01(query.UnitId, (uint)(hopIndex * 3 + 2));
        float r2 = Hash01(query.UnitId, (uint)(hopIndex * 3 + 3));

        float apexM = ApexMinM + (ApexMaxM - ApexMinM) * r0;
        float boundM = BoundMinM + (BoundMaxM - BoundMinM) * r1;
        float cooldownS = CooldownMinS + (CooldownMaxS - CooldownMinS) * r2;

        Vec3 dir = obstacleVault ? query.ForwardDir : (query.FlankDir.SqrLength > 1e-4f ? query.FlankDir : query.ForwardDir);
        dir = dir.Horizontal.Normalized;
        if (dir.SqrLength < 1e-4f) return default;

        // Water/cliff check at projected landing spot before committing impulse.
        if (probeLanding != null)
        {
            var probe = probeLanding(dir * boundM);
            if (!probe.Valid || !IsSafeLanding(probe.HeightAboveSeaM, probe.DropM, probe.SlopeDeg))
                return default;
        }

        float vy = (float)Math.Sqrt(2.0 * Ex3MobilityConfig.Gravity * apexM);
        float flightS = 2.0f * vy / Ex3MobilityConfig.Gravity;
        float vh = boundM / Math.Max(flightS, 0.5f);

        return new Ex3AiHopPlan
        {
            ShouldHop = true,
            LaunchVelocity = new Vec3(dir.X * vh, vy, dir.Z * vh),
            ApexM = apexM,
            BoundM = boundM,
            NextCooldownS = cooldownS,
        };
    }

    private static float Hash01(uint a, uint b)
    {
        uint x = a * 747796405u + b * 2891336453u + 277803737u;
        x = ((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u;
        x = (x >> 22) ^ x;
        return (x & 0xFFFFFFu) / 16777216f;
    }
}
