using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

internal static class HelmetMath
{
    public const float DefaultCurvature = .55f;
    public const float DefaultReflection = 1f;

    public static float Sanitize(float value, float fallback) =>
        Scalar.IsFinite(value) ? Scalar.Clamp01(value) : fallback;

    public static float ElectroTint(float sunElevationDeg, float sunFacing01, float ambient01)
    {
        float elevation = VisorMath.SunVisor(sunElevationDeg);
        float facing = Scalar.Clamp01(sunFacing01);
        float ambient = Scalar.Clamp01(ambient01);
        return Scalar.Clamp01(elevation * (.45f + .55f * facing) * (.35f + .65f * ambient));
    }
}

internal static class VisorMath
{
    public const float Idle = .003f;

    public static float SunVisor(float sunElevationDeg) =>
        Scalar.IsFinite(sunElevationDeg) ? Scalar.Clamp01((sunElevationDeg + 2f) / 12f) : 0f;

    public static float Brow(float loadG) => Scalar.IsFinite(loadG) ? Scalar.Clamp01((loadG - 6f) / 3f) : 0f;

    public static float Ease(float current, float target, float dt, float seconds)
    {
        if (!Scalar.IsFinite(target) || !(dt > 0f) || !Scalar.IsFinite(dt)) return current;
        if (!(seconds > 0f)) return target;
        return current + (target - current) * Scalar.Clamp01(dt / seconds);
    }

    public static bool FogsOnExhale(float exertion01, float temperatureC, bool temperatureKnown) =>
        exertion01 > .5f || (temperatureKnown && temperatureC < -10f);
}

internal static class VisorMask
{
    public static byte[] Build(int width, int height, int seed = 7319)
    {
        if (width < 16 || height < 16 || width > 4096 || height > 4096) return null;
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            float v = y / (float)(height - 1);
            for (int x = 0; x < width; x++)
            {
                float u = x / (float)(width - 1);
                float edge = Smooth(.15f, 0f, System.Math.Min(u, 1f - u)) * Smooth(.6f, 0f, v);
                float fog = System.Math.Min(1f, Smooth(.34f, 0f, v) * (.7f + .3f * Noise(x, y, seed)) + .25f * edge);
                float arch = .03f * (1f - (2f * u - 1f) * (2f * u - 1f));
                float brow = Smooth(.93f - arch, 1f, v);
                int p = (y * width + x) * 4;
                rgba[p + 1] = (byte)(fog * 255f + .5f);
                rgba[p + 2] = (byte)(brow * 255f + .5f);
            }
        }
        return rgba;
    }

    private static float Smooth(float edge0, float edge1, float x) => Scalar.SmoothStep(edge0, edge1, x);

    private static float Noise(int x, int y, int seed)
    {
        float fx = x / 16f, fy = y / 16f;
        int ix = (int)fx, iy = (int)fy;
        float tx = fx - ix, ty = fy - iy;
        tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
        float a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        return a + (b - a) * tx + (c - a) * ty + (a - b - c + d) * tx * ty;
    }

    private static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 144269);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }
}

internal struct FogPulse
{
    public float Value;
    private float peak;
    private bool rising;

    public void Trigger(float strength)
    {
        if (!Scalar.IsFinite(strength)) return;
        peak = System.Math.Max(Value, Scalar.Clamp01(strength));
        rising = true;
    }

    public void Step(float dt)
    {
        if (!(dt > 0f) || !Scalar.IsFinite(dt)) return;
        if (rising)
        {
            Value = System.Math.Min(peak, Value + dt / .25f);
            if (Value >= peak) rising = false;
            return;
        }
        Value *= (float)System.Math.Exp(-dt / .3f);
        if (Value < VisorMath.Idle) Value = 0f;
    }
}

internal static class KneeboardCard
{
    public const int Width = 28, MaxLines = 14, WeaponRows = 6;
    private const int LabelWidth = 10;

    public static string[] Lines(string unitName, string airframe, IReadOnlyList<KeyValuePair<string, int>> loadout,
        string home, string mission, float timeOfDayHours)
    {
        SplitUnit(unitName, out string callsign, out string unitAirframe);
        var lines = new List<string>(MaxLines)
        {
            "MISSION CARD",
            Row("CALLSIGN", callsign),
            Row("AIRFRAME", string.IsNullOrWhiteSpace(airframe) ? unitAirframe : airframe),
            Row("HOME", home),
            Row("MISSION", mission),
            Row("TIME", Clock(timeOfDayHours)),
            "LOADOUT"
        };
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        if (loadout != null)
            foreach (KeyValuePair<string, int> station in loadout)
            {
                if (string.IsNullOrWhiteSpace(station.Key) || station.Value <= 0) continue;
                string name = station.Key.Trim().ToUpperInvariant();
                totals[name] = (totals.TryGetValue(name, out int sum) ? sum : 0) + station.Value;
            }
        var weapons = new List<KeyValuePair<string, int>>(totals);
        weapons.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
        int shown = weapons.Count > WeaponRows ? WeaponRows - 1 : weapons.Count;
        for (int i = 0; i < shown; i++) lines.Add(Fit("  " + weapons[i].Value + "x " + weapons[i].Key));
        if (weapons.Count > shown) lines.Add("  +" + (weapons.Count - shown) + " MORE");
        if (weapons.Count == 0) lines.Add("  NONE");
        return lines.ToArray();
    }

    private static void SplitUnit(string unitName, out string callsign, out string airframe)
    {
        callsign = unitName; airframe = null;
        if (string.IsNullOrEmpty(unitName)) return;
        int open = unitName.LastIndexOf(" [", StringComparison.Ordinal);
        if (open < 0 || !unitName.EndsWith(']')) return;
        callsign = unitName.Substring(0, open);
        airframe = unitName.Substring(open + 2, unitName.Length - open - 3);
    }

    private static string Row(string label, string value) =>
        Fit(label.PadRight(LabelWidth) + (string.IsNullOrWhiteSpace(value) ? "-" : value.Trim().ToUpperInvariant()));

    private static string Clock(float hours)
    {
        if (float.IsNaN(hours) || float.IsInfinity(hours)) return "--:--";
        double wrapped = hours % 24.0;
        if (wrapped < 0) wrapped += 24.0;
        int minutes = System.Math.Min(24 * 60 - 1, (int)System.Math.Floor(wrapped * 60.0));
        return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00") + " L";
    }

    public static int Wrap(int index, int count) => count <= 0 ? 0 : ((index % count) + count) % count;

    private static string Fit(string line) => line.Length <= Width ? line : line.Substring(0, Width - 3) + "...";
}

internal sealed class KneeboardSchedule
{
    public const float WarmBudgetMs = 2f;
    private int aircraft, renders;
    private bool attempted, dirty;

    public bool UseCamera { get; private set; } = true;

    public bool BeginBind()
    {
        if (attempted) return false;
        attempted = true;
        return true;
    }

    public void Bound(int aircraftId)
    {
        if (aircraftId == aircraft) return;
        aircraft = aircraftId;
        dirty = true;
        renders = 0;
        UseCamera = true;
    }

    public void MarkDirty() => dirty = true;

    public bool TakeRender()
    {
        if (!dirty) return false;
        dirty = false;
        return true;
    }

    public void Recorded(float milliseconds)
    {
        renders++;
        if (renders > 1 && !(milliseconds <= WarmBudgetMs)) UseCamera = false;
    }

    public void Detach() => attempted = false;

    public void Reset()
    {
        aircraft = renders = 0;
        attempted = dirty = false;
        UseCamera = true;
    }
}

internal static class VegetationRules
{
    public const float ShrubMultiplier = .006f;
    public const float ShrubMinScale = .75f;
    public const float ShrubHeightFactor = .75f;

    public static bool CanRedistribute(float dominantMultiplier, float dominantExponent,
        float dominantThreshold, float shrubMultiplier, float shrubExponent, float shrubThreshold) =>
        Finite(dominantMultiplier) && Finite(dominantExponent) && Finite(dominantThreshold) &&
        Finite(shrubMultiplier) && Finite(shrubExponent) && Finite(shrubThreshold) &&
        dominantThreshold >= 0f && shrubThreshold <= 1f && dominantThreshold <= shrubThreshold &&
        dominantExponent > 0f && dominantExponent <= shrubExponent &&
        shrubMultiplier >= 0f && shrubMultiplier <= dominantMultiplier &&
        ShrubMultiplier <= dominantMultiplier;

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
