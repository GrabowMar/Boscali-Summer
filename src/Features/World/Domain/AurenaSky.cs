using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>Aurena's sky: the amber sun Solen B, the far white star Solen A, the small moon Kalyx and the turning stars.
/// A port of <c>sunAt</c> and <c>sky()</c> in the kit's browser preview (aurena.js), which is the reference.
/// Unity axes (x east, y up, z north), hours of the mission clock.</summary>
internal readonly struct AurenaSky
{
    private const double Rad = System.Math.PI / 180.0;
    public const float MoonRadius = .070f;                // Kalyx's drawn angular radius, radians: seven times the true one, as the approved picture shows it

    public readonly float Day;       // daylight 0..1
    public readonly float White;     // the far star's share in lighting the night 0..1
    public readonly float Glow;      // night glow of living things 0..1
    public readonly bool Night;      // the far star, not the sun, casts the shadows
    public readonly Vec3 Colour;     // the sun's light at the ground
    public readonly Vec3 Spark;      // towards the far star
    public readonly Vec3 Moon;       // towards the moon
    public readonly Vec3 Key;        // towards the light that casts the shadows
    public readonly Vec3 KeyColour;  // its light at the ground
    public readonly Vec3 Stars;      // quaternion of the turning sky: this and StarsW
    public readonly float StarsW;

    /// <param name="sun">Towards the sun, unit length.</param>
    /// <param name="pole">The axis the sky turns about.</param>
    /// <param name="sparkHour">The mission-clock hour the far star stands highest.</param>
    /// <param name="moonHour">The same for the moon.</param>
    public AurenaSky(Vec3 sun, Vec3 pole, float hour, float sparkHour, float moonHour, Vec3 tint)
    {
        Spark = Beside(sun, pole, sparkHour, .24f);
        Moon = Beside(sun, pole, moonHour, -.12f);
        Day = Smooth(-0.13, 0.17, sun.Y);
        double up = System.Math.Max(sun.Y, 0f) + 0.055;
        float strength = 3.6f * Smooth(-0.02, 0.05, sun.Y);
        Colour = new Vec3(tint.X * (float)System.Math.Exp(-0.030 / up), tint.Y * (float)System.Math.Exp(-0.095 / up),
            tint.Z * (float)System.Math.Exp(-0.230 / up)) * strength;
        White = Smooth(-0.01, 0.30, Spark.Y);
        Night = strength < 0.02f;
        Key = Night ? Spark : sun;
        KeyColour = Night ? new Vec3(.125f, .140f, .165f) * (White * (1f - Day)) : Colour;
        Glow = Smooth(0.35, 0.0, Day);
        double half = -(hour - 12f) * 15.0 * Rad / 2.0;
        Stars = pole * (float)System.Math.Sin(half);
        StarsW = (float)System.Math.Cos(half);
    }

    // A body that stands highest at `at` stands where the sun will be (12 - at) hours from now, moved a little along the pole.
    private static Vec3 Beside(Vec3 sun, Vec3 pole, float at, float off) => (Turn(sun, pole, (12f - at) * 15f) + pole * off).Normalized;

    /// <summary><paramref name="v"/> turned about the unit <paramref name="axis"/>, as Quaternion.AngleAxis turns it.</summary>
    public static Vec3 Turn(Vec3 v, Vec3 axis, float degrees)
    {
        float cos = (float)System.Math.Cos(degrees * Rad), sin = (float)System.Math.Sin(degrees * Rad);
        return v * cos + Vec3.Cross(axis, v) * sin + axis * (Vec3.Dot(axis, v) * (1f - cos));
    }

    public static Vec3 SunAt(float hour, float latitude)
    {
        double t = (hour - 12f) * 15.0 * Rad, l = latitude * Rad;
        return new Vec3((float)-System.Math.Sin(t), (float)(System.Math.Cos(t) * System.Math.Cos(l)), (float)(-System.Math.Cos(t) * System.Math.Sin(l)));
    }

    public static Vec3 Pole(float latitude) => new Vec3(0f, (float)System.Math.Sin(latitude * Rad), (float)System.Math.Cos(latitude * Rad));

    // Smoothstep from a to b; a above b runs it the other way.
    private static float Smooth(double a, double b, double x)
    {
        double t = System.Math.Max(0.0, System.Math.Min(1.0, (x - a) / (b - a)));
        return (float)(t * t * (3.0 - 2.0 * t));
    }
}
