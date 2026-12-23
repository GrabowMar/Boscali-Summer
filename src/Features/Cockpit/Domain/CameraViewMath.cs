using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>The camera presets of the radial menu's VIEWS list.</summary>
internal enum CameraViewKind : byte { None, Pilot, Tail, Wingtip, Belly, Ground, Enemy, Weapon }

/// <summary>An airframe's extents and its pilot's eye in the aircraft's own space: x to the right, y up, z to the nose.</summary>
internal readonly struct AirframeBox
{
    public readonly Vec3 Min, Max, Eye;

    public AirframeBox(Vec3 min, Vec3 max, Vec3 eye)
    {
        Min = min;
        Max = max;
        Eye = eye;
    }

    public Vec3 Center => (Min + Max) * 0.5f;
    public float Length => Max.Z - Min.Z;
    public float Height => Max.Y - Min.Y;

    /// <summary>The longest of length, span and height: a paramotor's is its wing, a gunship's its fuselage.</summary>
    public float Size => Math.Max(Length, Math.Max(Max.X - Min.X, Height));

    /// <summary>A canopy far above the pilot, as on a paramotor: the views step back to hold the whole rig.</summary>
    public bool Overhead => Max.Y - Eye.Y > Size * 0.4f;
}

internal readonly struct ViewPose
{
    public readonly Vec3 Position, LookAt;
    public readonly float Fov;

    public ViewPose(Vec3 position, Vec3 lookAt, float fov)
    {
        Position = position;
        LookAt = lookAt;
        Fov = fov;
    }
}

/// <summary>Where each preset camera stands and looks. Pure: the runtime puts the poses into the world.</summary>
internal static class CameraViewMath
{
    public const float PilotNearest = 1.7f, PilotClose = 8f, PilotFarthest = 30f;
    public const int PilotSteps = 3;

    /// <summary>Directions from the helmet for the pilot view, flattest first: the runtime takes the first one that clears the nose.</summary>
    public static Vec3 PilotDirection(int step, float eyeX)
    {
        float side = eyeX < -0.05f ? -1f : 1f;
        return new Vec3(side * (0.2f + step * 0.05f), step == 0 ? 0.22f : step == 1 ? 0.6f : 1.3f, 1f).Normalized;
    }

    /// <param name="hull">How far the airframe reaches from the eye along the direction.</param>
    public static ViewPose Pilot(in AirframeBox box, Vec3 direction, float hull)
    {
        float distance = Scalar.Clamp(hull + 0.4f, PilotNearest, PilotFarthest);
        // From further out the lens closes in, so the helmet keeps its size in the picture (45 degrees up to 2.5 m).
        float fov = distance <= 2.5f ? 45f : (float)(Math.Atan(2.5 * 0.41421 / distance) * 360.0 / Math.PI);
        return new ViewPose(box.Eye + direction * distance, box.Eye - Vec3.Up * 0.08f, fov);
    }

    public static ViewPose Tail(in AirframeBox box)
    {
        Vec3 c = box.Center;
        if (box.Overhead)
            return new ViewPose(new Vec3(0f, c.Y, box.Min.Z - Math.Max(3f, box.Height * 0.9f)), new Vec3(0f, c.Y, c.Z), 60f);
        float back = Math.Max(2.5f, box.Size * 0.15f);
        float lift = Scalar.Clamp(box.Max.Y - box.Eye.Y + box.Size * 0.04f + 0.4f, 1.2f, Math.Max(2.5f, box.Size * 0.25f));
        return new ViewPose(new Vec3(0f, box.Eye.Y + lift, box.Min.Z - back), new Vec3(0f, box.Eye.Y, box.Eye.Z + box.Size), 60f);
    }

    /// <summary>Past the right wingtip, looking in at the cockpit.</summary>
    public static ViewPose Wingtip(in AirframeBox box)
    {
        Vec3 c = box.Center;
        float margin = Math.Max(0.8f, box.Size * 0.04f);
        if (box.Overhead)
            return new ViewPose(new Vec3(Math.Max(box.Max.X + margin, box.Height * 1.3f), c.Y, c.Z), new Vec3(0f, c.Y, c.Z), 60f);
        return new ViewPose(
            new Vec3(box.Max.X + margin, box.Eye.Y + 0.5f + box.Size * 0.03f, box.Eye.Z - box.Size * 0.12f),
            new Vec3(0f, box.Eye.Y - 0.2f, Scalar.Lerp(box.Eye.Z, c.Z, 0.4f)), 60f);
    }

    /// <summary>Below and a little aft, looking up at bays and gear.</summary>
    public static ViewPose Belly(in AirframeBox box)
    {
        Vec3 c = box.Center;
        return new ViewPose(
            new Vec3(0f, box.Min.Y - Math.Max(1f, box.Size * 0.12f), c.Z - box.Length * 0.35f),
            new Vec3(0f, box.Min.Y + box.Height * 0.3f, c.Z + box.Length * 0.15f), 70f);
    }

    /// <summary>A point inside the airframe goes above it instead: a camera behind a just released weapon would sit in the wing.</summary>
    public static Vec3 OutOfBox(in AirframeBox box, Vec3 p, float margin)
    {
        bool inside = p.X > box.Min.X - margin && p.X < box.Max.X + margin && p.Y > box.Min.Y - margin &&
            p.Y < box.Max.Y + margin && p.Z > box.Min.Z - margin && p.Z < box.Max.Z + margin;
        return inside ? new Vec3(p.X, box.Max.Y + margin, p.Z) : p;
    }

    /// <summary>How far ahead of the flight path the ground camera is put.</summary>
    public static float Ahead(float speed, float size) => Scalar.Clamp(Math.Max(size * 4f, speed * 4f), 30f, 1500f);

    /// <summary>The ground camera's spot before it is set down on the terrain; side is +1 (right) or -1.</summary>
    public static Vec3 GroundSpot(Vec3 position, Vec3 heading, float speed, float size, float side)
    {
        Vec3 h = heading.Horizontal.Normalized;
        if (h.SqrLength < 0.5f) h = Vec3.Forward;
        float off = Scalar.Clamp(Math.Max(size * 2f, speed * 1.2f), 15f, 360f);
        return position + h * Ahead(speed, size) + new Vec3(h.Z, 0f, -h.X) * (off * side);
    }

    /// <summary>The aircraft has flown well past the spot (or ended up far from it some other way).</summary>
    public static bool Passed(Vec3 spot, Vec3 position, Vec3 velocity, float ahead)
    {
        Vec3 away = (position - spot).Horizontal;
        float past = ahead * 1.2f, lost = ahead * 3f;
        return away.SqrLength > lost * lost || (away.SqrLength > past * past && Vec3.Dot(away, velocity.Horizontal) > 0f);
    }

    /// <summary>A zoom that keeps the aircraft about a third of the frame high however far it is.</summary>
    public static float LensFov(float size, float distance) =>
        Scalar.Clamp(2f * (float)Math.Atan(1.5f * size / Math.Max(distance, 1f)) * Scalar.Rad2Deg, 1.5f, 45f);

    private const float LongLens = 7f;

    /// <summary>A long lens when far apart: the target keeps its size, only the aircraft behind it grows.</summary>
    public static float EnemyFov(float ownRadius, float distance) =>
        Scalar.Clamp(2f * (float)Math.Atan(12f * ownRadius / Math.Max(distance, 1f)) * Scalar.Rad2Deg, LongLens, 50f);

    /// <summary>Behind the target as seen from the aircraft, a little above and beside the line, so neither hides the other.</summary>
    public static Vec3 EnemyCamera(Vec3 own, Vec3 target, float targetRadius, float fov)
    {
        Vec3 u = (own - target).Normalized;
        if (u.SqrLength < 0.5f) u = Vec3.Forward;
        Vec3 up = Vec3.Up - u * u.Y;
        if (up.SqrLength < 0.04f) up = Vec3.Forward - u * u.Z;
        up = up.Normalized;
        float d = EnemyStandoff(targetRadius, fov);
        return target - u * d + up * (d * Tan(fov * 0.25f)) + Vec3.Cross(up, u) * (d * Tan(fov * 0.1f));
    }

    /// <summary>For a target on the ground with the aircraft high above: the line behind it would be underground.</summary>
    public static Vec3 EnemyCameraLow(Vec3 own, Vec3 target, float targetRadius, float fov)
    {
        Vec3 flat = (own - target).Horizontal.Normalized;
        if (flat.SqrLength < 0.5f) flat = Vec3.Forward;
        // Close in: the view widens to hold both, and from any further the target would be a speck in it.
        float d = Math.Max(12f, targetRadius * 12f);
        return target - flat * d + Vec3.Up * Math.Max(2f, targetRadius) + Vec3.Cross(Vec3.Up, flat) * (d * Tan(fov * 0.1f));
    }

    /// <summary>A field of view that holds both, from a camera that is not on their line.</summary>
    public static float HoldBoth(Vec3 camera, Vec3 own, Vec3 target, float fov) =>
        Scalar.Clamp(Math.Max(fov, Separation(camera, own, target) * 1.35f), LongLens, 75f);

    /// <summary>The point to look at: between the two, the aircraft never further than 0.4 of the view from the middle.</summary>
    // shortcut: a ground target almost straight below leaves the frame, pull the camera back if anyone minds.
    public static Vec3 Between(Vec3 camera, Vec3 own, Vec3 target, float fov)
    {
        Vec3 a = (own - camera).Normalized, b = (target - camera).Normalized;
        float apart = Separation(camera, own, target);
        float t = apart > 0.01f ? Math.Min(0.5f, 0.4f * fov / apart) : 0.5f;
        return camera + (a + (b - a) * t).Normalized * 100f;
    }

    /// <summary>Behind and a little above something in flight; up is the camera's own up, for a weapon diving straight down.</summary>
    public static ViewPose Chase(Vec3 position, Vec3 heading, float radius, out Vec3 up)
    {
        Vec3 dir = heading.Normalized;
        if (dir.SqrLength < 0.5f) dir = Vec3.Forward;
        up = Vec3.Up - dir * dir.Y;
        if (up.SqrLength < 0.04f) up = Vec3.Forward - dir * dir.Z;
        up = up.Normalized;
        float back = Math.Max(4f, radius * 4f);
        return new ViewPose(position - dir * back + up * (back * 0.3f), position + dir * back, 60f);
    }

    private static float EnemyStandoff(float targetRadius, float fov) => Math.Max(6f, targetRadius / Tan(fov * 0.12f));

    private static float Tan(float degrees) => (float)Math.Tan(degrees * Scalar.Deg2Rad);

    private static float Separation(Vec3 camera, Vec3 a, Vec3 b) =>
        (float)Math.Acos(Scalar.Clamp(Vec3.Dot((a - camera).Normalized, (b - camera).Normalized), -1f, 1f)) * Scalar.Rad2Deg;
}
