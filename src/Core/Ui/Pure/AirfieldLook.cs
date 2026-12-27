using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>Whether the player can fly from an airfield now, and if not, why.</summary>
public enum AirfieldUse : byte { Open, Busy, NoAircraft, NoHangars, OutOfAction, Enemy, Neutral }

/// <summary>A box in the units of the map that draws it, y pointing up.</summary>
public readonly struct AirfieldBox
{
    public readonly float X, Y, W, H;
    public AirfieldBox(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    public bool Overlaps(in AirfieldBox o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;
    public bool Holds(float x, float y) => x >= X && x <= X + W && y >= Y && y <= Y + H;
}

public readonly struct AirfieldInks
{
    public readonly Rgba Side, Casing, Hover, Chosen;
    public AirfieldInks(Rgba side, Rgba casing, Rgba hover, Rgba chosen) { Side = side; Casing = casing; Hover = hover; Chosen = chosen; }
}

/// <summary>
/// The one look of an airfield a player can pick, shared by the big map, the quick map and the hangar: a disc in the
/// side's colour, a white ring under the pointer, a gold ring round the chosen one and the name beside it. A gold centre
/// marks the home field while the ring is on another. Sizes are in the drawing map's units before its own symbol scale.
/// </summary>
public static class AirfieldLook
{
    public const float Radius = 8f;
    public const float HoverRadius = 12.5f;
    public const float ChosenRadius = 16f;
    /// <summary>A click this near the middle of a disc picks it.</summary>
    public const float Reach = 22f;
    public const float LabelHeight = 18f;
    private const int Segments = 20;
    private const float Soft = .8f;

    /// <summary>Room one mark and its name plate can take in a quad buffer.</summary>
    public const int Quads = Segments * 3 * 6 + 1;

    public static bool Usable(AirfieldUse use) => use <= AirfieldUse.Busy;

    /// <summary>Optional host-bound localizer for airfield-unavailable copy.</summary>
    public static System.Func<AirfieldUse, string> WhyResolver { get; set; }

    /// <summary>The reason an airfield cannot be used, in a few words. Empty when it can.</summary>
    public static string Why(AirfieldUse use) =>
        WhyResolver != null ? WhyResolver(use) : use switch
        {
            AirfieldUse.NoAircraft => "no aircraft here",
            AirfieldUse.NoHangars => "no hangars left",
            AirfieldUse.OutOfAction => "out of action",
            AirfieldUse.Enemy => "enemy",
            AirfieldUse.Neutral => "neutral",
            _ => ""
        };

    public static string Caption(string name, AirfieldUse use)
    {
        string why = Why(use);
        return why.Length == 0 ? name : name + "  ·  " + why;
    }

    public static void Paint(AvQuadBuffer b, float x, float y, float scale, bool usable, bool hovered, bool chosen,
        in AirfieldInks inks, bool home = false)
    {
        float soft = Soft * scale;
        if (chosen) Ring(b, x, y, ChosenRadius * scale, 3f * scale, inks.Chosen, inks.Casing, soft);
        if (hovered) Ring(b, x, y, HoverRadius * scale, 2f * scale, inks.Hover, inks.Casing, soft);
        float r = Radius * scale;
        Disc(b, x, y, r + 1.8f * scale, usable ? inks.Casing : inks.Casing.WithAlpha(inks.Casing.A * .6f), soft);
        if (usable) Disc(b, x, y, r, inks.Side, soft);
        else AvStrokes.Arc(b, x, y, r - scale, 0f, 360f, Segments, 2f * scale, inks.Side.WithAlpha(inks.Side.A * .65f), soft);
        if (!home || chosen) return;
        Disc(b, x, y, r * .7f, inks.Casing, soft);
        Disc(b, x, y, r * .5f, inks.Chosen, soft);
    }

    private static void Ring(AvQuadBuffer b, float x, float y, float radius, float width, Rgba ink, Rgba casing, float soft)
    {
        AvStrokes.Arc(b, x, y, radius, 0f, 360f, Segments, width + 2.5f * soft, casing, soft);
        AvStrokes.Arc(b, x, y, radius, 0f, 360f, Segments, width, ink, soft);
    }

    // A ring as wide as its own radius is a filled circle.
    private static void Disc(AvQuadBuffer b, float x, float y, float radius, Rgba ink, float soft) =>
        AvStrokes.Arc(b, x, y, radius * .5f, 0f, 360f, Segments, radius, ink, soft);

    /// <summary>
    /// Puts a name beside its disc where it stays on the map and covers nothing already there: right, left, above,
    /// below. <paramref name="force"/> (the chosen or pointed field) takes a side even when none is free.
    /// </summary>
    public static bool TryLabel(float x, float y, float w, float h, float gap, in AirfieldBox map,
        List<AirfieldBox> taken, bool force, out AirfieldBox label)
    {
        for (int side = 0; side < 4; side++)
        {
            float left = side == 0 ? x + gap : side == 1 ? x - gap - w : x - w * .5f;
            float bottom = side < 2 ? y - h * .5f : side == 2 ? y + gap : y - gap - h;
            if (left < map.X || bottom < map.Y || left + w > map.X + map.W || bottom + h > map.Y + map.H) continue;
            label = new AirfieldBox(left, bottom, w, h);
            bool free = true;
            for (int i = 0; i < taken.Count; i++)
                if (label.Overlaps(taken[i])) { free = false; break; }
            if (!free) continue;
            taken.Add(label);
            return true;
        }
        if (!force) { label = default; return false; }
        float x0 = x + gap + w <= map.X + map.W ? x + gap : x - gap - w;
        label = new AirfieldBox(System.Math.Max(map.X, x0), System.Math.Max(map.Y, System.Math.Min(y - h * .5f, map.Y + map.H - h)), w, h);
        taken.Add(label);
        return true;
    }
}
