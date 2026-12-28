namespace BoscaliSummer.Core.Math;

/// <summary>
/// Words the bearing, range and altitude radio call for a contact, with hot, flanking, beaming or cold aspect, in metric or
/// imperial; pure logic.
/// </summary>
internal static class Bra
{
    public static float HotDeg = 30f, FlankDeg = 70f, BeamDeg = 110f, MinAspectSpeed = 20f;

    public static string Format(Vec3 from, Vec3 target, Vec3 targetVel, bool imperial)
    {
        Vec3 to = (target - from).Horizontal;
        int bearing = (int)System.Math.Round(Vec3.HeadingDeg(to)) % 360;
        float metres = to.Length;
        string range = imperial ? $"{System.Math.Round(metres / 1852f):0}" : $"{System.Math.Round(metres / 1000f):0} kilometres";
        string altitude = imperial
            ? $"{System.Math.Round(target.Y * 3.28084f / 1000f):0} thousand"
            : $"{System.Math.Round(target.Y / 100f) * 100f:0} metres";
        string aspect = Aspect(from, target, targetVel);
        return $"BRA {bearing:000}, {range}, {altitude}{(aspect.Length > 0 ? ", " + aspect : "")}";
    }

    public static string Aspect(Vec3 from, Vec3 target, Vec3 targetVel)
    {
        Vec3 v = targetVel.Horizontal;
        if (v.Length < MinAspectSpeed) return "";
        Vec3 back = (from - target).Horizontal;
        if (back.Length < 1f) return "";
        float cos = Vec3.Dot(v, back) / (v.Length * back.Length);
        float deg = (float)(System.Math.Acos(System.Math.Max(-1f, System.Math.Min(1f, cos))) * 180.0 / System.Math.PI);
        return deg < HotDeg ? "hot" : deg < FlankDeg ? "flanking" : deg < BeamDeg ? "beaming" : "cold";
    }
}
