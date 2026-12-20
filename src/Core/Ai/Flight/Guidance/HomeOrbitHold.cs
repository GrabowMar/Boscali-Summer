using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Guidance;

/// <summary>
/// Pure geometry and throttle rules for holding a mothership aircraft safely near its capture point
/// (closed-loop right-hand orbit for fixed-wing, station hover for rotary/tiltwing) while the player
/// controls a remote drone.
/// </summary>
internal struct HomeOrbitHold
{
    public const float DefaultOrbitRadiusM = 3200f;
    public const float OrbitLeadRad = 0.65f;
    public const float MinSafePlaneRadarAlt = 300f;
    public const float MinSafeHeloRadarAlt = 80f;
    public const float MinHoldSpeedMps = 90f;

    public Vec3 Center;
    public Vec3 Heading;
    public float Altitude;
    public float Radius;
    public bool IsRotary;

    public static HomeOrbitHold Capture(
        Vec3 position, Vec3 forward, float radarAlt, bool isRotary, float radius = DefaultOrbitRadiusM)
    {
        Vec3 flat = forward.Horizontal;
        Vec3 heading = flat.SqrLength > 1e-4f ? flat.Normalized : Vec3.Forward;
        float minRadar = isRotary ? MinSafeHeloRadarAlt : MinSafePlaneRadarAlt;
        float safeRadar = Scalar.IsFinite(radarAlt) ? radarAlt : minRadar;
        float holdAlt = position.Y + System.Math.Max(0f, minRadar - safeRadar);
        float r = Scalar.IsFinite(radius) && radius > 200f ? radius : DefaultOrbitRadiusM;

        Vec3 center;
        if (isRotary)
        {
            center = new Vec3(position.X, holdAlt, position.Z);
        }
        else
        {
            // Left-handed Unity coordinates (+X right, +Y up, +Z forward):
            // Cross(Up, heading) = (heading.Z, 0, -heading.X) points starboard for smooth right-hand entry.
            Vec3 right = new Vec3(heading.Z, 0f, -heading.X);
            center = new Vec3(position.X + right.X * r, holdAlt, position.Z + right.Z * r);
        }

        return new HomeOrbitHold
        {
            Center = center,
            Heading = heading,
            Altitude = holdAlt,
            Radius = r,
            IsRotary = isRotary,
        };
    }

    public readonly Vec3 AimPoint(Vec3 currentPos, float radarAlt, out bool climbingForTerrain)
    {
        float minRadar = IsRotary ? MinSafeHeloRadarAlt : MinSafePlaneRadarAlt;
        float aimY = Altitude;
        climbingForTerrain = false;
        if (Scalar.IsFinite(radarAlt) && radarAlt < minRadar * 0.85f)
        {
            float safeY = currentPos.Y + (minRadar - radarAlt);
            if (safeY > aimY)
            {
                aimY = safeY;
                climbingForTerrain = true;
            }
        }

        if (IsRotary)
            return new Vec3(Center.X, aimY, Center.Z);

        float r = Radius > 200f ? Radius : DefaultOrbitRadiusM;
        float rx = currentPos.X - Center.X;
        float rz = currentPos.Z - Center.Z;
        float angle = (rx * rx + rz * rz) > 1f
            ? (float)System.Math.Atan2(rz, rx)
            : (float)System.Math.Atan2(Heading.X, -Heading.Z);
        float leadAngle = angle - OrbitLeadRad;

        return new Vec3(
            Center.X + (float)System.Math.Cos(leadAngle) * r,
            aimY,
            Center.Z + (float)System.Math.Sin(leadAngle) * r);
    }

    public static float HoldSpeed(float currentSpeed, float minAirframeSpeed, float cornerSpeed)
    {
        float safeFloor = Scalar.IsFinite(minAirframeSpeed) && minAirframeSpeed > 10f
            ? System.Math.Max(minAirframeSpeed * 1.35f, MinHoldSpeedMps)
            : MinHoldSpeedMps;
        float ceiling = Scalar.IsFinite(cornerSpeed) && cornerSpeed > 40f
            ? System.Math.Max(safeFloor + 20f, cornerSpeed * 0.95f)
            : System.Math.Max(safeFloor + 20f, 200f);
        float target = Scalar.IsFinite(currentSpeed) && currentSpeed > 1f ? currentSpeed : ceiling;
        return Scalar.Clamp(target, safeFloor, ceiling);
    }
}
