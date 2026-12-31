using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum MenuDevice : byte { Mouse, Key, Pad }

internal enum PressSource : byte { None, Lmb, Enter, Space, Pad, Digit }

internal struct MenuInput
{
    public float Time;
    public bool CHeld;
    public bool CanOpen;
    public float DeltaX, DeltaY;
    public float PointerX, PointerY;
    public bool PointerMoved;
    public int Digit;
    public bool Left, Right, Up, Down;
    public bool FromPad;
    public bool Press;
    public PressSource PressSource;
    public bool Back;
    public bool PadBack;
    public int Wheel;
    public bool Rmb, Lmb, Esc;
    public bool LmbHeld, EnterHeld, SpaceHeld, PadAHeld;
    public int DigitHeld;
    public float StickX, StickY;

    public static MenuInput Idle(float time) => new MenuInput { Time = time, Digit = -1, DigitHeld = -1 };
}

internal enum MenuCommandKind : byte { Execute, Close, Back, Pulse }

internal readonly struct MenuCommand
{
    public MenuCommand(MenuCommandKind kind, MenuRow row = null) { Kind = kind; Row = row; }
    public MenuCommandKind Kind { get; }
    public MenuRow Row { get; }
}

internal static class MenuText
{
    public const string Dot = " \u00b7 ";
    public const string Times = "\u00d7";

    public const int LabelCap = 32;

    public static string Upper(string text, int max = LabelCap)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string upper = text.Trim().ToUpperInvariant();
        return upper.Length <= max ? upper : upper.Substring(0, max - 1) + "\u2026";
    }

    // Short names that stay in capitals; a word with a digit in it, like AGM-48, does too.
    private static readonly HashSet<string> Acronyms = new HashSet<string>
    {
        "ACS", "AESA", "AGM", "AAM", "AI", "AN", "AOA", "ASM", "AWACS", "BDF", "BKSP", "CCA", "CRZ", "DIRCM", "DRFM", "DVEPS", "DZ", "EMCON", "ESC", "EV", "EW",
        "FOB", "HQ", "HUD", "LO", "MFD", "MSL", "NOE", "NVG", "PALA", "POV", "RCS", "RMB", "ROE", "RPM", "RTB", "RWR", "SAM", "SEAD", "TFR", "UAV", "VLS", "VTOL", "XVS",
    };

    /// <summary>Words given in capitals as a sentence: a line of capitals is slow to read. Text that already has small letters stays.</summary>
    public static string Sentence(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (char c in text) if (char.IsLower(c)) return text;
        char[] all = text.ToCharArray();
        bool first = true;
        for (int i = 0; i < all.Length;)
        {
            if (!char.IsLetterOrDigit(all[i])) { i++; continue; }
            int from = i;
            bool digit = false;
            for (; i < all.Length && (char.IsLetterOrDigit(all[i]) || all[i] is '-' or '/' or '.' && i + 1 < all.Length && char.IsLetterOrDigit(all[i + 1])); i++) digit |= char.IsDigit(all[i]);
            if (!digit && !Acronyms.Contains(new string(all, from, i - from)))
                for (int k = first ? from + 1 : from; k < i; k++) all[k] = char.ToLowerInvariant(all[k]);
            first = false;
        }
        return new string(all);
    }

    public static string FirstWord(string text, int max)
    {
        string upper = Upper(text, 64);
        int space = upper.IndexOf(' ');
        string word = space > 0 ? upper.Substring(0, space) : upper;
        return word.Length <= max ? word : word.Substring(0, max);
    }

    public static string Ammo(int n)
    {
        if (n < 1000) return n.ToString(CultureInfo.InvariantCulture);
        float k = n / 1000f;
        return (k == (int)k ? ((int)k).ToString(CultureInfo.InvariantCulture) : k.ToString("0.#", CultureInfo.InvariantCulture)) + "K";
    }

    public static string Slug(string text)
    {
        var sb = new StringBuilder(text?.Length ?? 0);
        bool dash = false;
        foreach (char c in text ?? string.Empty)
        {
            if (char.IsLetterOrDigit(c)) { sb.Append(char.ToLowerInvariant(c)); dash = false; }
            else if (!dash && sb.Length > 0) { sb.Append('-'); dash = true; }
        }
        return sb.ToString().TrimEnd('-');
    }

    public static string Distance(float km) =>
        km < 1f ? ((int)(km * 1000f / 10f) * 10).ToString(CultureInfo.InvariantCulture) + " M"
                : km.ToString("0.#", CultureInfo.InvariantCulture) + " KM";

    public static string Plural(int n, string one, string many) => n + " " + (n == 1 ? one : many);
}

/// <summary>
/// Words the radial menu's help line and header: the row's description, blocked reason or arming prompt, or the controls
/// for mouse, keyboard or pad, plus breadcrumb and title.
/// </summary>
internal static class MenuHint
{
    public static string BackGlyph(MenuController c) => c.Device == MenuDevice.Mouse ? "RMB" : c.Device == MenuDevice.Pad ? c.PadBackName : "BKSP";

    /// <summary>What the reading in the middle says about the row aimed at.</summary>
    public static string About(MenuController c, out bool warn, out bool danger)
    {
        warn = danger = false;
        MenuRow row = c.FocusedRow;
        if (c.Refusal != null) { warn = true; return c.Refusal; }
        if (row == null || row == MenuRow.BackRow) return "";
        if (row.IsBlocked) { warn = true; return row.BlockedText; }
        if (c.Hold != null && c.Hold.Row == row) { danger = true; return "KEEP HOLDING"; }
        if (c.IsDangerArmed(row)) { danger = true; return "ARMED \u00b7 PRESS AGAIN"; }
        if (row.NeedsHold) { warn = true; return "HOLD OR PRESS TWICE"; }
        return !string.IsNullOrEmpty(row.Desc) ? row.Desc : row.State;
    }

    /// <summary>How to choose, for the hand on the menu right now.</summary>
    public static string Help(MenuController c) =>
        c.Device == MenuDevice.Pad ? (c.Steps ? "HAT \u00b7 " : "AIM \u00b7 ") + c.PadRunName
        : c.Device == MenuDevice.Key ? "ARROWS \u00b7 ENTER" : "CLICK";

    public static string Title(MenuController c) => c.Sub != null ? c.Sub.Label : c.Category.Label;

    public static string Context(MenuController c)
    {
        MenuCategory cat = c.Category;
        if (cat == null || !cat.Available) return "";
        if (c.Sub == null) return cat.Context;
        if (c.Sub.Context != null) return c.Sub.ContextTail;
        int dot = cat.Context.LastIndexOf(" \u00b7 ", StringComparison.Ordinal);
        return dot >= 0 ? cat.Context.Substring(dot + 3) : cat.Context;
    }
}

internal static class MenuReadoutFit
{
    public static List<string> Wrap(string text, float width, IMenuMetrics m, MenuFont font, float t)
    {
        var lines = new List<string>(3);
        if (string.IsNullOrEmpty(text)) return lines;
        string line = "";
        float used = 0f, space = m.Width(" ", font) * t;
        foreach (string word in text.Split(' '))
        {
            float ww = m.Width(word, font) * t;
            if (line.Length == 0) { line = word; used = ww; }
            else if (used + space + ww <= width) { line += " " + word; used += space + ww; }
            else { lines.Add(line); line = word; used = ww; }
        }
        lines.Add(line);
        return lines;
    }
}

internal enum IconOp : byte { Open, Closed, Filled, Ring, Disc, Arc }

internal readonly struct IconPoly
{
    public IconPoly(IconOp op, float[] points)
    {
        Op = op;
        Points = points;
    }

    public IconOp Op { get; }
    public float[] Points { get; }
}

internal static class MenuIcons
{
    public const float Stroke = 1.75f;

    public static readonly Dictionary<string, IconPoly[]> Table = new Dictionary<string, IconPoly[]>();
    private static bool loaded;

    public static void EnsureLoaded(string raw)
    {
        if (loaded) return;
        loaded = true;
        Load(raw);
    }

    // Line format: "<id> <o|c|f|r|d|a> <coords...>", 24x24 box, '#' comments allowed.
    private static void Load(string raw)
    {
        Table.Clear();
        if (string.IsNullOrEmpty(raw)) return;

        var lists = new Dictionary<string, List<IconPoly>>(128);
        using (var reader = new StringReader(raw))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed[0] == '#') continue;
                string[] f = trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 3) continue;
                IconOp op;
                switch (f[1])
                {
                    case "o": op = IconOp.Open; break;
                    case "c": op = IconOp.Closed; break;
                    case "f": op = IconOp.Filled; break;
                    case "r": op = IconOp.Ring; break;
                    case "d": op = IconOp.Disc; break;
                    case "a": op = IconOp.Arc; break;
                    default: continue;
                }
                var points = new float[f.Length - 2];
                for (int i = 0; i < points.Length; i++)
                    points[i] = float.Parse(f[i + 2], CultureInfo.InvariantCulture);
                if (!lists.TryGetValue(f[0], out List<IconPoly> polys))
                    lists[f[0]] = polys = new List<IconPoly>(4);
                polys.Add(new IconPoly(op, points));
            }
        }
        foreach (KeyValuePair<string, List<IconPoly>> e in lists)
            Table[e.Key] = e.Value.ToArray();
        // A jet with a chevron behind it: the packed picture was a plain "i".
        Table["clear-six"] = new[] { new IconPoly(IconOp.Closed, new[] { 12f, 2f, 17.5f, 13f, 12f, 10.5f, 6.5f, 13f }), new IconPoly(IconOp.Open, new[] { 6.5f, 21f, 12f, 16.5f, 17.5f, 21f }) };
    }
}
