using System;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

internal enum OnFootSurface : byte
{
    Snow = 0,
    Wood = 1,
    Metal = 2,
    Dirt = 3,
    Concrete = 4
}

// How walking on foot feels, kept apart from Unity so it can be tested: the speeds and how fast the pilot reaches and
// loses them, sprint stamina, the step rhythm the footsteps and head bob follow, and the spring the camera settles on.
internal static class OnFootMotion
{
    public const float WalkSpeed = 4.3f, SprintSpeed = 7.6f, CrouchSpeed = 2.1f;
    public const float GroundAccel = 34f, GroundBrake = 26f, AirAccel = 5f;
    public const float Gravity = 19f, JumpSpeed = 5.6f, CoyoteSeconds = .12f, JumpBufferSeconds = .14f;
    public const float EyeStand = 1.62f, EyeCrouch = 1.02f;
    // A full bar lasts about six seconds of sprinting; run it dry and sprint stays locked until it refills to SprintRecover.
    public const float SprintDrain = .17f, StaminaRegen = .3f, RegenDelay = .9f, SprintRecover = .3f;
    public const float WalkStride = 1.6f, SprintStride = 2.3f, CrouchStride = 1.1f;

    // Turns the ground velocity (vx, vz) toward the wished heading at wishSpeed. With no input it brakes on the ground and
    // keeps its momentum in the air; in the air the input only steers gently.
    public static void Accelerate(ref float vx, ref float vz, float wishX, float wishZ, float wishSpeed, bool grounded, float dt)
    {
        float length = MathF.Sqrt(wishX * wishX + wishZ * wishZ);
        float targetX = 0f, targetZ = 0f, rate;
        if (length > 1e-4f)
        {
            float scale = MathF.Min(length, 1f) * wishSpeed / length;
            targetX = wishX * scale;
            targetZ = wishZ * scale;
            rate = grounded ? GroundAccel : AirAccel;
        }
        else
        {
            if (!grounded) return;
            rate = GroundBrake;
        }
        float dx = targetX - vx, dz = targetZ - vz;
        float gap = MathF.Sqrt(dx * dx + dz * dz), step = rate * MathF.Max(dt, 0f);
        if (gap <= step)
        {
            vx = targetX;
            vz = targetZ;
            return;
        }
        vx += dx / gap * step;
        vz += dz / gap * step;
    }

    // Sprint stamina, 0..1. It drains while sprinting and refills after RegenDelay of rest; running it dry leaves the pilot
    // winded, and a winded pilot cannot sprint until the bar is back to SprintRecover.
    public static float Stamina(float stamina, bool sprinting, ref float rested, ref bool winded, float dt)
    {
        if (sprinting)
        {
            rested = 0f;
            stamina -= SprintDrain * dt;
            if (stamina <= 0f)
            {
                stamina = 0f;
                winded = true;
            }
        }
        else
        {
            rested += dt;
            if (rested >= RegenDelay) stamina += StaminaRegen * dt;
        }
        stamina = stamina < 0f ? 0f : stamina > 1f ? 1f : stamina;
        if (winded && stamina >= SprintRecover) winded = false;
        return stamina;
    }

    public static bool CanSprint(float stamina, bool winded) => !winded && stamina > 0f;

    // Advances the step phase by the distance walked; true when a foot lands (the phase passes a whole number). The phase
    // wraps every two steps, left and right, which is also the head's sway period.
    public static bool Step(ref float phase, float distance, float stride)
    {
        float next = phase + MathF.Max(distance, 0f) / MathF.Max(stride, .1f);
        bool landed = MathF.Floor(next) != MathF.Floor(phase);
        phase = next % 2f;
        return landed;
    }

    // Head bob for a step phase, in metres: the head is lowest as each foot lands and sways toward the planted foot.
    public static void Bob(float phase, float amount, out float side, out float up)
    {
        up = -amount * .5f * (1f + MathF.Cos(phase * 2f * MathF.PI));
        side = amount * .6f * MathF.Sin(phase * MathF.PI);
    }

    // Critically damped spring: x settles on target without overshoot; frequency in Hz.
    public static void Spring(ref float x, ref float velocity, float target, float frequency, float dt)
    {
        float omega = 2f * MathF.PI * MathF.Max(frequency, .01f);
        float od = omega * MathF.Max(dt, 0f);
        float decay = 1f / (1f + od + .48f * od * od + .235f * od * od * od);
        float change = x - target;
        float temp = (velocity + omega * change) * dt;
        velocity = (velocity - omega * temp) * decay;
        x = target + (change + temp) * decay;
    }

    // Which footstep a floor sounds like, from its material's name and whether it is open ground.
    // shortcut: open ground is dirt everywhere; tell grass, sand and snow apart when a map says which it has.
    public static OnFootSurface Surface(string materialName, bool openGround = false)
    {
        if (string.IsNullOrEmpty(materialName)) return openGround ? OnFootSurface.Dirt : OnFootSurface.Snow;
        if (Has(materialName, "wood") || Has(materialName, "plank") || Has(materialName, "timber")) return OnFootSurface.Wood;
        if (Has(materialName, "metal") || Has(materialName, "steel") || Has(materialName, "iron") || Has(materialName, "grat"))
            return OnFootSurface.Metal;
        if (Has(materialName, "snow") || Has(materialName, "christmas")) return OnFootSurface.Snow;
        return openGround ? OnFootSurface.Dirt : OnFootSurface.Concrete;
    }

    private static bool Has(string text, string part) => text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
}
