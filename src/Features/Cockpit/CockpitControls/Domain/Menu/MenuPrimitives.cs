using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Cockpit.CockpitControls.Domain.Menu;

internal enum MenuMode : byte { Hold, Latched }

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

    public static string Upper(string text, int max = 22)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string upper = text.Trim().ToUpperInvariant();
        return upper.Length <= max ? upper : upper.Substring(0, max - 1) + "\u2026";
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

internal readonly struct MenuHintParts
{
    public MenuHintParts(string mode, string live, string back, bool warn) { Mode = mode; Live = live; Back = back; Warn = warn; }
    public string Mode { get; }
    public string Live { get; }
    public string Back { get; }
    public bool Warn { get; }
}

internal readonly struct MenuReadout
{
    public MenuReadout(string title, string desc) { Title = title; Desc = desc; }
    public string Title { get; }
    public string Desc { get; }
}

internal static class MenuHint
{
    public static string BackGlyph(MenuDevice d) => d == MenuDevice.Mouse ? "RMB" : d == MenuDevice.Pad ? "STICK" : "BKSP";
    public static string Press(MenuDevice d) => d == MenuDevice.Pad ? "PRESS" : d == MenuDevice.Mouse ? "CLICK" : "ENTER";
    public static string RowLabel(MenuRow r) => (r.Verb != null ? r.Verb + " " : "") + r.Label;

    public static string RootLine(MenuController c)
    {
        int count = c.Model != null ? c.Model.Categories.Count : 8;
        string keys = "1\u2013" + Math.Min(9, count);
        if (c.Device == MenuDevice.Pad)
            return (c.PadSteps ? "HAT LEFT/RIGHT" : "STICK") + " \u00b7 AIM CATEGORY \u00b7 CANCEL CLOSE";
        if (c.Mode == MenuMode.Hold)
        {
            string rel = c.OpenKeyName.Length > 0 && c.OpenKeyName.Length <= 4 ? "RELEASE " + c.OpenKeyName : "RELEASE";
            return "POINT OR " + keys + " \u00b7 " + rel + " LATCH \u00b7 ESC CLOSE";
        }
        if (c.Recalled != null)
            return "CLICK OR " + keys + " \u00b7 SPACE " + c.Recalled.Label + " \u00b7 ESC CLOSE";
        return "CLICK OR " + keys + " \u00b7 ESC CLOSE";
    }

    public static string DockFooter(MenuController c, out bool warn, out bool danger)
    {
        warn = false;
        danger = false;
        MenuRow row = c.FocusedRow;
        if (c.Hold != null)
        {
            danger = true;
            return "HOLDING " + c.Hold.Row.Label + " \u00b7 RELEASE TO ARM";
        }
        if (c.Refusal != null)
        {
            warn = true;
            return c.Refusal;
        }
        if (row != null)
        {
            if (row == MenuRow.BackRow) return "BACK TO " + (c.Category != null ? c.Category.Label : "");
            if (row.IsBlocked) { warn = true; return row.BlockedText; }
            if (c.IsDangerArmed(row))
            {
                danger = true;
                return "ARMED \u00b7 CLICK OR PRESS AGAIN NOW TO " + row.Label;
            }
            if (row.NeedsHold)
            {
                warn = true;
                return "CLICK TWICE OR HOLD 0.45S \u00b7 " + row.Desc;
            }
            return row.Desc;
        }
        int n = Math.Min(c.Items.Count, c.Cap);
        string num = n > 1 ? "1\u2013" + n : n == 1 ? "1" : "";
        if (c.Device == MenuDevice.Pad)
            return (c.PadSteps ? "HAT STEP \u00b7 HAT UP" : "HOLD STICK") + " \u00b7 RUN \u00b7 CANCEL BACK";
        if (c.Device == MenuDevice.Key)
            return (num.Length > 0 ? "\u2191\u2193 ROW \u00b7 " + num + " \u00b7 " : "") + "\u2190\u2192 RING \u00b7 BKSP BACK";
        return (num.Length > 0 ? "CLICK OR " + num + " \u00b7 " : "CLICK \u00b7 ") + "RMB BACK \u00b7 ESC CLOSE";
    }

    public static MenuHintParts Parts(MenuController c)
    {
        bool hold = c.Mode == MenuMode.Hold, pad = c.Device == MenuDevice.Pad;
        bool warn = false, danger = false;
        string line = c.Cat < 0 ? RootLine(c) : DockFooter(c, out warn, out danger);
        string back = pad ? (c.Cat >= 0 ? "CANCEL \u00b7 BACK" : "CANCEL \u00b7 CLOSE")
            : BackGlyph(c.Device) + " BACK \u00b7 ESC CLOSE";
        return new MenuHintParts(hold ? "HOLD" : "LATCHED", line, back, c.Cat >= 0 && (warn || danger));
    }

    public static string FooterLeft(MenuController c) =>
        c.Cat >= 0 ? DockFooter(c, out _, out _) : RootLine(c);

    public static string FooterRight(MenuController c) => "";

    public static MenuReadout? Readout(MenuController c)
    {
        MenuRow row = c.FocusedRow;
        if (row == null) return null;
        if (row == MenuRow.BackRow) return new MenuReadout("BACK", "BACK TO " + (c.Category != null ? c.Category.Label : ""));
        return new MenuReadout(RowLabel(row), row.IsBlocked ? row.BlockedText : row.Desc);
    }

    public static string Crumb(MenuController c) => c.Sub != null ? c.Category.Crumb : "";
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

internal static class MenuLeader
{
    public const int MaxPoints = 6;

    public static int Compute(MenuLayout l, int cat, MenuCategory c, DockLayout dock, float[] pts)
    {
        float t = l.T, rho = l.Rho;
        int side = MenuLayout.DockSide(c);
        float x = l.DiscX[cat], y = l.DiscY[cat];
        MenuRect plate = l.Plate(cat, c.Badge);
        float yAtt = Math.Max(dock.Rect.T + 6f * t, Math.Min(dock.Rect.B - 6f * t, y));
        float xe = side > 0 ? dock.Rect.L : dock.Rect.R;
        float xp = side > 0 ? plate.R : plate.L;
        float exitY = Math.Max(y - plate.H / 2f + 4f * t, Math.Min(y + plate.H / 2f - 4f * t, yAtt));
        float dy = Math.Abs(yAtt - exitY), stub = 16f * rho;
        int n = 0;
        n = Add(pts, n, l.Cx, l.Cy);
        n = Add(pts, n, x, y);
        n = Add(pts, n, xp, exitY);
        if (dy > 0.5f)
        {
            float x1 = xp + side * stub, x2 = xe - side * stub, dxj = Math.Min(dy, Math.Max(0f, Math.Abs(x2 - x1)));
            n = Add(pts, n, x1, exitY);
            n = Add(pts, n, x1 + side * dxj, yAtt);
        }
        return Add(pts, n, xe, yAtt);
    }

    private static int Add(float[] pts, int n, float x, float y) { pts[n * 2] = x; pts[n * 2 + 1] = y; return n + 1; }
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
    public bool Closed => Op == IconOp.Closed || Op == IconOp.Filled;
    public bool Filled => Op == IconOp.Filled;
    public float[] Points { get; }
}

internal static class MenuIcons
{
    public const float Stroke = 1.75f;

    public static readonly Dictionary<string, IconPoly[]> Table = Load();

    // Line format: "<id> <o|c|f|r|d|a> <coords...>", 24x24 box, '#' comments allowed.
    private static Dictionary<string, IconPoly[]> Load()
    {
        string raw = AssetStore.Text("BoscaliSummer.CockpitControls.menu-icons.txt");
        if (string.IsNullOrEmpty(raw)) return new Dictionary<string, IconPoly[]>();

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
        var table = new Dictionary<string, IconPoly[]>(lists.Count);
        foreach (KeyValuePair<string, List<IconPoly>> e in lists)
            table[e.Key] = e.Value.ToArray();
        return table;
    }
}
