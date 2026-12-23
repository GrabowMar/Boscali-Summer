using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.Airframes.Domain;

// What an aircraft is picked for. One aircraft can have two roles.
[Flags]
internal enum HangarRole : byte { None = 0, Fighter = 1, Attack = 2, Bomber = 4, Rotor = 8, Support = 16 }

internal static class HangarRoles
{
    public static readonly HangarRole[] All =
        { HangarRole.Fighter, HangarRole.Attack, HangarRole.Bomber, HangarRole.Rotor, HangarRole.Support };

    // The game's own role weights are copied between types (five aircraft carry the trainer's), so these are sorted by hand.
    private static readonly Dictionary<string, HangarRole> Known = new(StringComparer.Ordinal)
    {
        ["COIN"] = HangarRole.Attack,
        ["trainer"] = HangarRole.Attack,
        ["VTOLTrainer1"] = HangarRole.Attack,
        ["CAS1"] = HangarRole.Attack,
        ["BS_Skylark"] = HangarRole.Attack,
        ["BS_KR37Rosomakha"] = HangarRole.Attack,
        ["UCAV1"] = HangarRole.Fighter,
        ["Fighter1"] = HangarRole.Fighter,
        ["SmallFighter1"] = HangarRole.Fighter,
        ["Multirole1"] = HangarRole.Fighter | HangarRole.Attack,
        ["BS_Nightjar"] = HangarRole.Fighter,
        ["BS_HX42Lingfeng"] = HangarRole.Fighter,
        ["BS_FS76BlackKite"] = HangarRole.Fighter | HangarRole.Attack,
        ["Darkreach"] = HangarRole.Bomber,
        ["FastBomber1"] = HangarRole.Bomber,
        ["BS_CB43Petrel"] = HangarRole.Bomber,
        ["AttackHelo1"] = HangarRole.Rotor | HangarRole.Attack,
        ["BS_RH68Sparrowhawk"] = HangarRole.Rotor | HangarRole.Attack,
        ["BS_VX77Stargazer"] = HangarRole.Rotor | HangarRole.Attack,
        ["UtilityHelo1"] = HangarRole.Rotor | HangarRole.Support,
        ["QuadVTOL1"] = HangarRole.Rotor | HangarRole.Support,
        ["BS_CH56Condor"] = HangarRole.Rotor | HangarRole.Support,
        ["BS_SV78Shearwater"] = HangarRole.Rotor | HangarRole.Support,
        ["EW1"] = HangarRole.Support,
        ["CargoJet1"] = HangarRole.Support,
        ["BS_Megaplane"] = HangarRole.Support,
        ["BS_Palaglider"] = HangarRole.Support,
    };

    // An aircraft added by a later game version is sorted by its figures until it is listed above.
    public static HangarRole Of(string key, float topKmh, float g, float maxKg, bool vertical)
    {
        if (key != null && Known.TryGetValue(key, out HangarRole role)) return role;
        if (vertical && topKmh < 650f) return HangarRole.Rotor;
        if (maxKg >= 45000f) return topKmh >= 980f ? HangarRole.Bomber : HangarRole.Support;
        return topKmh >= 1300f && g >= 8f ? HangarRole.Fighter : HangarRole.Attack;
    }

    public static string Label(HangarRole roles)
    {
        string text = "";
        foreach (HangarRole role in All)
            if ((roles & role) != 0) text += text.Length == 0 ? role.ToString() : " / " + role;
        return text;
    }
}

internal enum HangarStat : byte { Speed, Agility, Load, Stealth }

internal static class HangarStats
{
    public const int Count = 4;

    // Bars only compare aircraft with each other. Payload and radar return span several orders of magnitude.
    public static float Fraction(HangarStat stat, float value) => stat switch
    {
        HangarStat.Speed => Clamp01(value / 2500f),
        HangarStat.Agility => Clamp01(value / 12f),
        HangarStat.Load => Span(value, 300f, 400000f),
        _ => 1f - Span(value, .0005f, 30f),
    };

    private static float Span(float value, float low, float high) =>
        value <= low ? 0f : Clamp01((float)(Math.Log(value / low) / Math.Log(high / low)));

    private static float Clamp01(float value) => !(value > 0f) ? 0f : value < 1f ? value : 1f;

    // "+12%" up to a factor of two, "3.4x more" beyond it.
    public static string Delta(float value, float other, bool smallerIsBetter, out int better)
    {
        better = 0;
        if (!(value > 0f) || !(other > 0f)) return "";
        float ratio = value / other;
        int percent = (int)Math.Round((ratio - 1f) * 100f);
        if (percent == 0) return "same";
        better = percent > 0 != smallerIsBetter ? 1 : -1;
        if (ratio < 2f && ratio > .5f) return (percent > 0 ? "+" : "") + percent.ToString(CultureInfo.InvariantCulture) + "%";
        float times = ratio >= 1f ? ratio : 1f / ratio;
        return times.ToString(times < 10f ? "0.#" : "0", CultureInfo.InvariantCulture) + (ratio >= 1f ? "x more" : "x less");
    }
}

// The stores one setup carries, by what they are for.
internal struct HangarStores
{
    public int Air, Ground, Bombs, Guns;
    public bool Nuclear, Jammer, Cargo, Troops;

    // Names a setup the player saved without typing a name.
    public readonly string Purpose =>
        Nuclear ? "Nuclear strike"
        : Troops ? "Troops"
        : Cargo ? "Cargo"
        : Jammer ? "Jamming"
        : Air > 0 && Ground + Bombs > 0 ? "Multirole"
        : Air > 0 ? "Air to air"
        : Ground > 0 ? "Strike"
        : Bombs > 0 ? "Bombing"
        : Guns > 0 ? "Guns only" : "Clean";

    public readonly string Text
    {
        get
        {
            string text = "";
            Add(ref text, Nuclear, "nuclear");
            Add(ref text, Air > 0, Air + " AAM");
            Add(ref text, Ground > 0, Ground + " AGM");
            Add(ref text, Bombs > 0, Bombs + (Bombs == 1 ? " bomb" : " bombs"));
            Add(ref text, Guns > 0, "gun");
            Add(ref text, Jammer, "jammer");
            Add(ref text, Cargo, "cargo");
            Add(ref text, Troops, "troops");
            return text.Length == 0 ? "no stores" : text;
        }
    }

    private static void Add(ref string text, bool carried, string item)
    {
        if (carried) text += text.Length == 0 ? item : ", " + item;
    }
}

internal static class HangarMap
{
    private const float Border = .06f;

    // The smallest view that holds every airfield, widened to the frame's shape as far as the picture reaches.
    // mapAspect and frameAspect are width over height. The view's own shape is w * mapAspect / h.
    public static void Fit(float minX, float minY, float maxX, float maxY, float mapAspect, float frameAspect,
        out float x, out float y, out float w, out float h)
    {
        w = Math.Min(1f, Math.Max(0f, maxX - minX) + 2f * Border);
        h = Math.Min(1f, Math.Max(0f, maxY - minY) + 2f * Border);
        if (w * mapAspect < h * frameAspect) w = Math.Min(1f, h * frameAspect / mapAspect);
        else h = Math.Min(1f, w * mapAspect / frameAspect);
        x = Math.Max(0f, Math.Min((minX + maxX - w) * .5f, 1f - w));
        y = Math.Max(0f, Math.Min((minY + maxY - h) * .5f, 1f - h));
    }

    // Puts a label beside its dot where it stays on the map and covers no dot and no other label, right side first.
    // Every figure is in the map's own units from the top left corner. False when there is no such place.
    public static bool Label(float x, float y, float w, float h, float mapW, float mapH,
        List<(float X, float Y, float W, float H)> taken, out float left, out float top)
    {
        // Clear of the marks round the chosen airfield.
        const float gap = 14f;
        for (int side = 0; side < 4; side++)
        {
            left = side == 0 ? x + gap : side == 1 ? x - gap - w : x - w * .5f;
            top = side < 2 ? y - h * .5f : side == 2 ? y - gap - h : y + gap;
            if (left < 0f || top < 0f || left + w > mapW || top + h > mapH) continue;
            bool free = true;
            foreach ((float X, float Y, float W, float H) box in taken)
                if (left < box.X + box.W && box.X < left + w && top < box.Y + box.H && box.Y < top + h) { free = false; break; }
            if (!free) continue;
            taken.Add((left, top, w, h));
            return true;
        }
        left = top = 0f;
        return false;
    }

    // Cut a window out of the theatre picture around a point and keep it inside the picture near the edges.
    // Every figure is a fraction of the picture, or of the window for the mark, from the south-west corner.
    public static void Window(float at, float size, out float from, out float mark)
    {
        size = Math.Min(size, 1f);
        from = Math.Max(0f, Math.Min(at - size * .5f, 1f - size));
        mark = Math.Max(0f, Math.Min((at - from) / size, 1f));
    }
}
